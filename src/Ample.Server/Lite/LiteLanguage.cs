using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Nodes;
using Ample.Engine.Modules;
using Ample.Language;
using Ample.Lsp;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Routing;

namespace Ample.Server.Lite;

/// <summary>
/// The language tooling of Lite (plan/lite/PLAN.md, D5 and D6): the same <c>Ample.Lsp</c> server and the same component checks as Studio, over a project that the page holds and sends
/// (text files only), never over a folder of this machine.
/// </summary>
public static class LiteLanguage
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>How many chain clips one request of <c>/api/remix/notes/origins</c> works out (the page asks for the clips that are chains, a song has few).</summary>
    internal const int MaxOriginBlocks = 12;

    /// <summary>How many messages of one editor wait in the language server; the rest stays in the connection.</summary>
    private const int MaxQueuedMessages = 16;

    /// <summary>A reader for the files of a Lite project: relative paths as the language writes them (<c>./</c> and <c>\</c> tolerated), nothing outside the files that were given.</summary>
    /// <param name="files">The text files by path.</param>
    /// <returns>The reader.</returns>
    public static Func<string, string?> Reader(IReadOnlyDictionary<string, string> files)
    {
        ArgumentNullException.ThrowIfNull(files);
        return target =>
        {
            string path = (target ?? string.Empty).Replace('\\', '/');
            while (path.StartsWith("./", StringComparison.Ordinal)) path = path[2..];
            return path.Length > 0 && !path.Contains("..", StringComparison.Ordinal) && !path.StartsWith('/') && files.TryGetValue(path, out string? text) ? text : null;
        };
    }

    /// <summary>Maps the language server of Lite on <c>/lsp/remix</c> (under <c>/lsp</c>, so the token check of the server covers it) and the component checks under <c>/api/remix/components</c>.</summary>
    /// <param name="app">The web application.</param>
    /// <param name="spec">The language data.</param>
    /// <param name="limits">The limits, or null for the defaults.</param>
    /// <param name="governor">The abuse protection shared with the other Lite routes (connections and checks per client), or null for none.</param>
    /// <param name="turns">The turns that the checks of a share take too, or null for turns of its own.</param>
    public static void Map(IEndpointRouteBuilder app, SpecData spec, LiteLimits? limits = null, LiteGovernor? governor = null, LiteChecks? turns = null)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(spec);
        LiteLimits lim = limits ?? LiteLimits.Default;
        LiteChecks checks = turns ?? new(lim);
        LiteTextMemory memory = new(lim);
        app.Map("/lsp/remix", async (HttpContext context) =>
        {
            if (!context.WebSockets.IsWebSocketRequest) return Results.Json(new { error = new { code = "AMP5285", message = "The language server is a WebSocket: connect with ws://." } }, Json, statusCode: 426);
            IReadOnlyList<string> keys = LiteClient.Keys(context);   // before the socket is accepted: it can set a cookie
            IDisposable? slot = null;
            if (governor is not null)
            {
                try
                {
                    slot = governor.EnterSocket(keys, lim.MaxSockets);
                }
                catch (LiteRejectedException rejected)
                {
                    return Refused(context, rejected);
                }
            }

            using IDisposable? held = slot;
            using System.Net.WebSockets.WebSocket socket = await context.WebSockets.AcceptWebSocketAsync().ConfigureAwait(false);
            using WebSocketChannel channel = new(socket, lim.BytesAccepted + (1L * 1024 * 1024));
            ConcurrentDictionary<string, string> files = new(StringComparer.Ordinal);
            using LiteTextMemory.Share share = memory.Open(keys);
            LiteChannel lite = new(channel, files, share, lim);
            Func<string, string?> read = Reader(files);
            LspHostLimits host = new(cancellation => checks.EnterAsync(keys, cancellation), checks.Allowance, MaxQueuedMessages, lim.MaxTextBytes, lim.MaxTextBytes * 8, "AMPL905");
            await new LspServer(spec, () => ModuleService.NoteOptions(read), "/help", parseOptions: text => ModuleService.EditorOptions(text, spec, read), hostLimits: host)
                .RunAsync(lite, context.RequestAborted).ConfigureAwait(false);
            return Results.Empty;
        });
        Route("/api/remix/components/check", (read, body, _) => ComponentsApi.CheckText(spec, ModuleService.ComponentFileOptions(read), Text(body, lim)));
        Route("/api/remix/components/complete", (read, body, _) =>
        {
            int line = body.GetProperty("line").GetInt32(), character = body.GetProperty("character").GetInt32();
            return ComponentsApi.Complete(spec, ModuleService.ComponentFileOptions(read), Text(body, lim), line, character);
        });
        Route("/api/remix/notes/origins", (read, body, cancellation) =>
        {
            string song = body.TryGetProperty("text", out _) ? Text(body, lim) : string.Empty;
            string[] blocks = body.TryGetProperty("blocks", out JsonElement names) && names.ValueKind == JsonValueKind.Array
                ? [.. names.EnumerateArray().Select(n => n.GetString() ?? string.Empty).Where(n => n.Length > 0).Distinct(StringComparer.Ordinal).Take(MaxOriginBlocks)]
                : [];
            JsonObject origins = [];
            foreach ((string name, IReadOnlyList<(long At, long Len, int Pitch, NoteOrigin? Origin)> notes) in
                NoteBake.OriginsOf(song, spec, blocks, ModuleService.NoteOptions(read), cancellation))
            {
                if (notes.Count > 0) origins[name] = new JsonArray([.. notes.Select(OriginJson)]);
            }

            return new { origins };
        });

        // cast to a Delegate: as a RequestDelegate the result would be thrown away
        void Route(string path, Func<Func<string, string?>, JsonElement, CancellationToken, object> work) =>
            app.MapPost(path, (Delegate)((HttpContext context) => Check(context, lim, governor, checks, work)));
    }

    private static JsonNode? OriginJson((long At, long Len, int Pitch, NoteOrigin? Origin) n) => new JsonObject
    {
        ["at"] = n.At,
        ["len"] = n.Len,
        ["pitch"] = n.Pitch,
        ["source"] = n.Origin?.Source,
        ["index"] = n.Origin?.Index,
        ["lap"] = n.Origin?.Lap,
    };

    // one check of a visitor: counted, read, and worked out in its turn with a fixed allowance. The answer is written while the turn is held (it can hold a query
    // that runs when it is read) and sent after it, so a slow connection keeps nobody waiting.
    private static async Task<IResult> Check(
        HttpContext context, LiteLimits lim, LiteGovernor? governor, LiteChecks checks, Func<Func<string, string?>, JsonElement, CancellationToken, object> work)
    {
        IReadOnlyList<string> keys = LiteClient.Keys(context);
        if (CountedResult(governor, lim, context, keys) is { } refused) return refused;
        (Func<string, string?> read, JsonElement body) = await Files(context, lim).ConfigureAwait(false);
        try
        {
            using IDisposable turn = await checks.EnterRequestAsync(keys, context.RequestAborted).ConfigureAwait(false);
            using IDisposable allowance = checks.Allowance().Use();
            return Results.Text(JsonSerializer.Serialize(work(read, body, context.RequestAborted), Json), "application/json");
        }
        catch (LiteRejectedException rejected)
        {
            return Refused(context, rejected);
        }
        catch (ReadingStoppedException stopped)
        {
            // only reading the text took this long (the parser says it in its diagnostics; other readers of a text end here)
            return Refused(context, new LiteRejectedException("AMPL950", 413, stopped.Message + "."));
        }
    }

    // the text of the request keeps to the size of a text file, like every file that comes with it
    private static string Text(JsonElement body, LiteLimits limits)
    {
        JsonElement value = body.GetProperty("text");
        string text = value.ValueKind == JsonValueKind.String ? value.GetString() ?? string.Empty : string.Empty;
        return text.Length <= limits.MaxTextBytes
            ? text
            : throw new LiteRejectedException("AMPL905", 413, $"The text is {text.Length / 1024} KB; the most for this kind of file is {limits.MaxTextBytes / 1024} KB.");
    }

    private static IResult Refused(HttpContext context, LiteRejectedException rejected)
    {
        if (rejected.RetryAfterSeconds > 0) context.Response.Headers.RetryAfter = rejected.RetryAfterSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture);
        object error = new { code = rejected.Code, message = rejected.Message, retryAfter = rejected.RetryAfterSeconds };
        return Results.Json(new { error }, Json, statusCode: rejected.Status);
    }

    private static IResult? CountedResult(LiteGovernor? governor, LiteLimits lim, HttpContext context, IReadOnlyList<string> keys)
    {
        if (governor is null) return null;
        try
        {
            governor.Spend("check", keys, lim.ChecksPerMinute, lim.ChecksPerMinute * 30);
            return null;
        }
        catch (LiteRejectedException rejected)
        {
            return Refused(context, rejected);
        }
    }

    private static async Task<(Func<string, string?> Read, JsonElement Body)> Files(HttpContext context, LiteLimits limits)
    {
        // refuse a long body while it is read, not after it is all in memory (the server default is 30 MB per request)
        IHttpMaxRequestBodySizeFeature? bodyLimit = context.Features.Get<IHttpMaxRequestBodySizeFeature>();
        if (bodyLimit is { IsReadOnly: false }) bodyLimit.MaxRequestBodySize = limits.BytesAccepted + (1L * 1024 * 1024);
        using MemoryStream copy = new();
        await context.Request.Body.CopyToAsync(copy, context.RequestAborted).ConfigureAwait(false);
        if (copy.Length > limits.BytesAccepted) throw new BadHttpRequestException("The request is too large.", 413);
        JsonElement body = JsonDocument.Parse(copy.ToArray()).RootElement.Clone();
        Dictionary<string, string> files = new(StringComparer.Ordinal);
        if (body.TryGetProperty("files", out JsonElement list) && list.ValueKind == JsonValueKind.Array) Apply(files, list.EnumerateArray().Select(f => (f.GetProperty("path").GetString() ?? string.Empty, f.GetProperty("text").GetString() ?? string.Empty)), limits);
        return (Reader(files), body);
    }

    /// <summary>Puts text files into a dictionary the way the language tooling accepts them: a valid path, a text size within the limit, no more files than allowed. The rest is left out without a word (the build says what is wrong).</summary>
    /// <param name="files">The files.</param>
    /// <param name="incoming">What comes in.</param>
    /// <param name="limits">The limits.</param>
    /// <param name="share">The memory of a connection that keeps the files; null for a request, whose body is limited as a whole.</param>
    internal static void Apply(IDictionary<string, string> files, IEnumerable<(string Path, string Text)> incoming, LiteLimits limits, LiteTextMemory.Share? share = null)
    {
        foreach ((string path, string text) in incoming)
        {
            if (text.Length > limits.MaxTextBytes || (!files.ContainsKey(path) && files.Count >= limits.FilesAccepted)) continue;
            try
            {
                _ = LitePolicy.CleanPath(path, limits);
            }
            catch (LiteRejectedException)
            {
                continue;
            }

            if (share?.Put(path, text) != false) files[path] = text;
        }
    }

    /// <summary>Sits between the socket and the language server and takes the two Lite notifications out of the stream: <c>ample/lite/files</c> (the whole snapshot of the text files) and <c>ample/lite/file</c> (one file).</summary>
    private sealed class LiteChannel(ILspChannel inner, ConcurrentDictionary<string, string> files, LiteTextMemory.Share share, LiteLimits limits) : ILspChannel
    {
        public async ValueTask<string?> ReadAsync(CancellationToken cancellationToken)
        {
            for (; ; )
            {
                string? message = await inner.ReadAsync(cancellationToken).ConfigureAwait(false);
                if (message is null) return null;
                if (!message.Contains("\"ample/lite/", StringComparison.Ordinal))
                {
                    // a message of an editor holds one text at most (a character can take six in JSON); a longer one ends the connection, as in the socket itself
                    return message.Length <= (limits.MaxTextBytes * 8) + (64 * 1024) ? message : null;
                }

                try
                {
                    JsonNode? node = JsonNode.Parse(message);
                    string? method = (string?)node?["method"];
                    JsonNode? parameters = node?["params"];
                    if (method == "ample/lite/files" && parameters?["files"] is JsonArray all)
                    {
                        files.Clear();
                        share.Clear();
                        Apply(files, all.Select(f => ((string?)f?["path"] ?? string.Empty, (string?)f?["text"] ?? string.Empty)), limits, share);
                    }
                    else if (method == "ample/lite/file" && parameters is not null)
                    {
                        string path = (string?)parameters["path"] ?? string.Empty;
                        if (parameters["deleted"]?.GetValue<bool>() == true)
                        {
                            files.TryRemove(path, out _);
                            share.Remove(path);
                        }
                        else
                        {
                            Apply(files, [(path, (string?)parameters["text"] ?? string.Empty)], limits, share);
                        }
                    }
                }
                catch (JsonException)
                {
                    // a message that is not valid JSON is not ours: the language server would not make sense of it either
                }
            }
        }

        public ValueTask WriteAsync(string json, CancellationToken cancellationToken) => inner.WriteAsync(json, cancellationToken);
    }
}
