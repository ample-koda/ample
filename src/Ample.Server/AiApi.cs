using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using Ample.Core.Abstractions;
using Ample.Engine.Hum;
using Ample.Storage.Projects;
using Microsoft.AspNetCore.Http;
using static Ample.Server.Routes;

namespace Ample.Server;

/// <summary>
/// The AI routes (#2544, step 9): the context tools of an AI task, attachments and hums, the AI settings and logins, and the tasks with their
/// proposals. Routes.Declare keeps their registrations (the catalogue and openapi.json are made from those) and calls these handlers.
/// </summary>
internal static class AiApi
{
    /// <summary>
    /// Read-only context for an AI task: independent project Faer routes, aggregate capability readiness and installed ACE model filenames,
    /// roles and sizes, without credentials or job content. (GET /api/ai/context/faer)
    /// </summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> Faer(ProjectSession s, HttpContext c)
    {
        ProjectManifest m = await ProjectFile.LoadAsync(Path.Combine(s.Root, ProjectLayout.AmpleFolder, ProjectLayout.ProjectFile), c.RequestAborted);
        Ample.Plugins.FaerProfile? profile = Ample.Plugins.FaerProfile.LoadLocal();
        if (profile is null) return Ok(new { routes = m.Settings.Faer, configured = false, connected = false });
        try
        {
            using Ample.Plugins.FaerClient client = profile.CreateClient();
            JsonElement status = await client.StatusAsync(c.RequestAborted);
            return Ok(new { routes = m.Settings.Faer, configured = true, connected = true, status });
        }
        catch (Exception ex) when (ex is HttpRequestException or CryptographicException)
        {
            return Ok(new { routes = m.Settings.Faer, configured = true, connected = false });
        }
    }

    /// <summary>
    /// For an AI task: adds a dated note to (mode=append, the default) or rewrites (mode=replace) the memory of the project or of the song;
    /// it is kept in the .ample folder, never in the song. (POST /api/ai/context/memory)
    /// </summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> AddMemory(ProjectSession s, HttpContext c)
    {
        JsonElement b = await Body(c);
        return Ok(s.Ai.MemoryWrite(c.Request.Headers["X-Ample-Context"].ToString(), Opt(b, "scope") ?? string.Empty, Opt(b, "text") ?? string.Empty, Opt(b, "mode")));
    }

    /// <summary>
    /// For an AI task: AMPLE's own pass-through write to a place outside the project; it only works inside a permission the person gave
    /// (see access). (POST /api/ai/context/write-outside)
    /// </summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> WriteOutside(ProjectSession s, HttpContext c)
    {
        JsonElement b = await Body(c);
        return Ok(s.Ai.WriteOutside(c.Request.Headers["X-Ample-Context"].ToString(), Str(b, "path"), Str(b, "text")));
    }

    /// <summary>
    /// For an AI task: writes the model's remarks (what is missing, what could be better) to notes/ai-findings/ inside the project; no
    /// permission is needed. (POST /api/ai/context/findings)
    /// </summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> Findings(ProjectSession s, HttpContext c)
    {
        JsonElement b = await Body(c);
        return Ok(s.Ai.Findings(c.Request.Headers["X-Ample-Context"].ToString(), Opt(b, "name") ?? string.Empty, Str(b, "text")));
    }

    /// <summary>Takes back a permission that lasts for the project. (POST /api/ai/grants/revoke)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> RevokeGrant(ProjectSession s, HttpContext c)
    {
        JsonElement b = await Body(c);
        if (b.TryGetProperty("browserAccess", out JsonElement browserAccess) && browserAccess.ValueKind == JsonValueKind.True) s.Ai.RevokeBrowserAccessForProject();
        else s.Ai.RevokeGrant(Str(b, "path"));
        return Ok(new { revoked = true });
    }

    /// <summary>
    /// Keeps a hummed recording (WAV bytes) so that it can be attached to an AI task or message (hums: [id]); the answer holds its id and
    /// the melody found in it (tempo, grid, key and bar as for /api/hum/transcribe). (POST /api/ai/hum)
    /// </summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> KeepHum(ProjectSession s, HttpContext c)
    {
        byte[] wav = await ReadBodyAsync(c, 40_000_000);
        string id = s.Ai.SaveHum(wav);
        JsonObject found = HumTranscriber.ToJson(HumTranscriber.Transcribe(wav, HumOptionsOf(c)));
        found["id"] = id;
        return Ok(found);
    }

    /// <summary>
    /// Keeps an audio file the user offers to Codex (WAV bytes in the body, or mp3/ogg/flac with ?extension=; name= is the file name).
    /// (POST /api/ai/attachment)
    /// </summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> KeepAttachment(ProjectSession s, HttpContext c)
    {
        byte[] data = await ReadBodyAsync(c, 60_000_000);
        string extension = c.Request.Query["extension"].ToString().ToLowerInvariant();
        if (CompressedAudioExtensions.Contains(extension))
        {
            data = await DecodeToWavAsync(data, extension, c.RequestAborted);
        }

        return Ok(s.Ai.SaveAttachment(data, c.Request.Query["name"].ToString()));
    }

    /// <summary>
    /// For an AI task: like GET listen, with a trial: edits (the format of the edit tool) that are applied only in the temporary project of
    /// this call, to hear a variant without changing the proposal. (POST /api/ai/context/listen)
    /// </summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> ListenTrial(ProjectSession s, HttpContext c)
    {
        JsonElement b = await Body(c);
        JsonArray? trial = b.TryGetProperty("edits", out JsonElement e) && e.ValueKind == JsonValueKind.Array ? JsonNode.Parse(e.GetRawText())!.AsArray() : null;
        return Ok(await s.Ai.ListenAsync(
            c.Request.Headers["X-Ample-Context"].ToString(),
            Opt(b, "block") ?? string.Empty,
            Opt(b, "with") ?? string.Empty,
            Opt(b, "path"),
            trial,
            b.TryGetProperty("forceRender", out JsonElement forceRender) && forceRender.ValueKind == JsonValueKind.True,
            c.RequestAborted));
    }

    /// <summary>
    /// Presents a clip with optional temporary structured trial edits; reports rendered settings and identical audio. (POST
    /// /api/ai/context/present)
    /// </summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> PresentTrial(ProjectSession s, HttpContext c)
    {
        JsonElement b = await Body(c).ConfigureAwait(false);
        JsonArray? trial = b.TryGetProperty("edits", out JsonElement edits) && edits.ValueKind == JsonValueKind.Array ? JsonNode.Parse(edits.GetRawText())!.AsArray() : null;
        if (b.TryGetProperty("edits", out edits) && edits.ValueKind != JsonValueKind.Null && trial is null) throw new AmpleException("AMP5458", "edits must be an array.");
        double Number(string name) => b.TryGetProperty(name, out JsonElement number)
            && double.TryParse(number.ToString(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double value)
            && double.IsFinite(value) ? value : 0;
        return Ok(await s.Ai.PresentAsync(
            c.Request.Headers["X-Ample-Context"].ToString(),
            Opt(b, "block") ?? string.Empty,
            Number("from"),
            Number("to"),
            Opt(b, "unit") ?? string.Empty,
            Opt(b, "label") ?? string.Empty,
            Opt(b, "why") ?? string.Empty,
            Opt(b, "source") ?? string.Empty,
            Opt(b, "path"),
            trial,
            b.TryGetProperty("rebuildCurrent", out JsonElement rebuild) && rebuild.GetBoolean(),
            c.RequestAborted).ConfigureAwait(false));
    }

    /// <summary>
    /// A clip of sound that Codex presented to the user, to listen to; ?format=wav or ?format=mp3 (encoded by ffmpeg) downloads it as a
    /// file. (GET /api/ai/tasks/{id}/clip/{clip})
    /// </summary>
    /// <param name="s">The project.</param>
    /// <param name="id">The id of the route.</param>
    /// <param name="clip">The clip of the route.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> Clip(ProjectSession s, string id, string clip, HttpContext c)
    {
        string path = s.Ai.ClipFile(id, clip);
        string mediaType = s.Ai.ClipMediaType(id, clip);
        if (c.Request.Query.ContainsKey("peaks")) return Ok(Peaks(File.OpenRead(path), Math.Clamp((int)Num(c, "peaks"), 1, 2000)));
        string format = c.Request.Query["format"].ToString().ToLowerInvariant();
        if (format.Length == 0 && mediaType == "audio/mpeg") return Results.File(path, mediaType, enableRangeProcessing: true);
        if (format == "mp3" && mediaType == "audio/mpeg") return Results.File(path, mediaType, clip + ".mp3", enableRangeProcessing: true);
        if (format == "mp3")
        {
            await using FileStream wav = File.OpenRead(path);
            (byte[] mp3, string encoder) = await EncodeMp3Async(wav, c.RequestAborted).ConfigureAwait(false);
            c.Response.Headers["X-Ample-Mp3-Encoder"] = encoder;
            return Results.File(mp3, "audio/mpeg", clip + ".mp3");
        }

        if (format is "wav") return Results.File(path, "audio/wav", clip + ".wav", enableRangeProcessing: true);
        if (format.Length > 0) throw new AmpleException("AMP5285", "Download format must be wav or mp3.");
        return Results.File(path, "audio/wav", enableRangeProcessing: true);
    }

    /// <summary>
    /// Keeps a file that the user attaches to a message to Koda or the assistant (the raw body of the request, ?name=file.png; at most 40
    /// MB, no programs): the answer has the id that the message carries as one of its attachments. (POST /api/ai/attachments)
    /// </summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> KeepMessageAttachment(ProjectSession s, HttpContext c)
    {
        if (c.Features.Get<Microsoft.AspNetCore.Http.Features.IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } limit)
        {
            limit.MaxRequestBodySize = AiAttachments.MaxBytes + 4096;
        }

        using MemoryStream body = new();
        await c.Request.Body.CopyToAsync(body, c.RequestAborted);
        AiAttachment kept = s.Ai.SaveAttachment(c.Request.Query["name"].ToString(), body.ToArray());
        return Ok(new { id = kept.Id, name = kept.Name, size = kept.Size, kind = kept.IsImage ? "image" : "file" });
    }

    /// <summary>
    /// Read-only context for an AI task: a text file of the project (a PDF: its text), in a window; an offset reads on past a truncated
    /// one. (GET /api/ai/context/file)
    /// </summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> ContextFile(ProjectSession s, HttpContext c)
    {
        string path = c.Request.Query["path"].ToString();
        int offset = int.TryParse(c.Request.Query["offset"].ToString(), out int o) ? o : 0;
        string location = c.Request.Query["location"].ToString() is { Length: > 0 } value ? value : "project";
        if (path.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase)) return Ok(s.Ai.PdfText(c.Request.Headers["X-Ample-Context"].ToString(), path, location));
        return Ok(await AiService.CachedAsync(
            c.Request.Headers["X-Ample-Context"].ToString(),
            $"file|{location}|{path}|{offset}",
            () => Task.FromResult(AiContext.File_(
                s,
                path,
                AiService.ContextText(c.Request.Headers["X-Ample-Context"].ToString(), path, location),
                offset,
                location == "work" ? "task work folder (read-only)" : "project proposal"))));
    }

    /// <summary>
    /// Changes what this server allows projects to use of Codex (capabilities only: they say what a project MAY choose). (POST
    /// /api/ai/policy)
    /// </summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> SetPolicy(ProjectSession s, HttpContext c)
    {
        AiPolicy next = AiPolicy.Update(await Body(c));
        return Ok(next.ToJson());
    }

    /// <summary>
    /// Asks Codex for a proposal: it works in a temporary copy of the files in scope; the project is not changed. (POST /api/ai/tasks)
    /// </summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> StartTask(ProjectSession s, HttpContext c)
    {
        JsonElement b = await Body(c);
        string path = Str(b, "path");
        string? sessionId = Opt(b, "sessionId");
        if (sessionId is null)
        {
            string[] titleWords = Str(b, "prompt").Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(6).ToArray();
            sessionId = s.Ai.CreateAssistantSession(titleWords.Length == 0 ? "Assistant session" : string.Join(' ', titleWords), archiveConversation: false).Id;
        }
        AiTaskRequest request = new(
            Opt(b, "kind") ?? "custom",
            Opt(b, "scope") ?? "file",
            Str(b, "prompt"),
            path,
            Opt(b, "song") ?? path,
            b.TryGetProperty("fromLine", out JsonElement fl) && fl.ValueKind == JsonValueKind.Number ? fl.GetInt32() : null,
            b.TryGetProperty("toLine", out JsonElement tl) && tl.ValueKind == JsonValueKind.Number ? tl.GetInt32() : null,
            Opt(b, "block"),
            Opt(b, "model"),
            b.TryGetProperty("hums", out JsonElement hm) && hm.ValueKind == JsonValueKind.Array ? [.. hm.EnumerateArray().Select(x => x.GetString() ?? string.Empty)] : null,
            b.TryGetProperty("offered", out JsonElement of) && of.ValueKind == JsonValueKind.Array ? [.. of.EnumerateArray().Select(x => x.GetString() ?? string.Empty)] : null,
            Opt(b, "continueFrom"),
            Opt(b, "effort"),
            b.TryGetProperty("blocks", out JsonElement bl) && bl.ValueKind == JsonValueKind.Array ? [.. bl.EnumerateArray().Select(x => x.GetString() ?? string.Empty)] : null,
            b.TryGetProperty("attachments", out JsonElement attc) && attc.ValueKind == JsonValueKind.Array
                ? [.. attc.EnumerateArray().Select(x => x.GetString() ?? string.Empty)]
                : null)
        {
            Strict = b.TryGetProperty("strict", out JsonElement strict) && strict.ValueKind == JsonValueKind.True,
            Context = Opt(b, "context") == "saved" ? "saved" : "unsaved",
            NoteNames = Ample.Language.SpokenNoteNames.Known(Opt(b, "noteNames")),
        };
        AiTask task = await s.Ai.StartTaskAsync(request, AssistantBase(c), sessionId, c.RequestAborted);
        return Ok(AiService.TaskJson(task, false));
    }

    /// <summary>
    /// Resumes an interrupted or ended assistant conversation; with fresh=true a new Codex session starts in the same working copy and is
    /// told what was asked and what is already changed. (POST /api/ai/tasks/{id}/resume)
    /// </summary>
    /// <param name="s">The project.</param>
    /// <param name="id">The id of the route.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> ResumeTask(ProjectSession s, string id, HttpContext c)
    {
        JsonElement body = await Body(c);
        bool fresh = body.ValueKind == JsonValueKind.Object && body.TryGetProperty("fresh", out JsonElement f) && f.ValueKind == JsonValueKind.True;
        return Ok(AiService.TaskJson(await s.Ai.ResumeTaskAsync(id, AssistantBase(c), fresh, c.RequestAborted), false));
    }

    /// <summary>
    /// One AI task: the log (since=N: only the entries after number N; details=1 adds the input and output of every tool call, which is
    /// large), the approvals Codex waits for, and the proposal with its diff, diagnostics and build status. (GET /api/ai/tasks/{id})
    /// </summary>
    /// <param name="s">The project.</param>
    /// <param name="id">The id of the route.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> GetTask(ProjectSession s, string id, HttpContext c)
    {
        AiTask task = s.Ai.GetTask(id);
        if (task.Status == "ready")
        {
            await s.Ai.CheckStaleAsync(task);
        }

        long? since = long.TryParse(c.Request.Query["since"], out long sinceNumber) ? sinceNumber : null;
        return Ok(AiService.TaskJson(task, c.Request.Query["diffs"] != "0", since, c.Request.Query["details"] == "1"));
    }

    /// <summary>
    /// Answers an approval request of Codex: accept, acceptForSession, accept30, acceptForProject, decline or cancel. (POST
    /// /api/ai/tasks/{id}/answer)
    /// </summary>
    /// <param name="s">The project.</param>
    /// <param name="id">The id of the route.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> AnswerTask(ProjectSession s, string id, HttpContext c)
    {
        JsonElement b = await Body(c);
        s.Ai.Answer(id, Str(b, "approval"), Str(b, "decision"));
        return Ok(AiService.TaskJson(s.Ai.GetTask(id), false));
    }

    /// <summary>
    /// The input and output of one tool call in the log of a task (the log itself leaves them out because they are large). (GET
    /// /api/ai/tasks/{id}/log/{seq})
    /// </summary>
    /// <param name="s">The project.</param>
    /// <param name="id">The id of the route.</param>
    /// <param name="seq">The seq of the route.</param>
    /// <returns>The answer.</returns>
    internal static IResult LogEntry(ProjectSession s, string id, long seq)
    {
        AiLog entry = s.Ai.GetTask(id).Log.FirstOrDefault(l => l.Seq == seq) ?? throw new AmpleException("AMP5458", "This log entry is no longer kept.");
        return Ok(new JsonObject { ["seq"] = seq, ["details"] = entry.Details?.DeepClone() });
    }

    /// <summary>
    /// Changes the model and/or the reasoning effort of a running task (as Codex itself can); the next turn uses them and Codex is told.
    /// (POST /api/ai/tasks/{id}/assistant)
    /// </summary>
    /// <param name="s">The project.</param>
    /// <param name="id">The id of the route.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> ChangeAssistant(ProjectSession s, string id, HttpContext c)
    {
        JsonElement b = await Body(c);
        return Ok(AiService.TaskJson(s.Ai.ChangeAssistant(id, Opt(b, "model"), Opt(b, "effort")), false));
    }

    /// <summary>
    /// Accepts selected proposal files after checking them, then continues the same Codex conversation with the remaining proposal. (POST
    /// /api/ai/tasks/{id}/accept-selected-continue)
    /// </summary>
    /// <param name="s">The project.</param>
    /// <param name="id">The id of the route.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> AcceptSelectedContinue(ProjectSession s, string id, HttpContext c)
    {
        JsonElement b = await Body(c);
        string[] paths = b.TryGetProperty("paths", out JsonElement selected) && selected.ValueKind == JsonValueKind.Array
            ? [.. selected.EnumerateArray().Select(item => item.GetString() ?? string.Empty)]
            : [];
        string[] include = b.TryGetProperty("include", out JsonElement offered) && offered.ValueKind == JsonValueKind.Array
            ? [.. offered.EnumerateArray().Select(item => item.GetString() ?? string.Empty)]
            : [];
        string[] moves = b.TryGetProperty("moves", out JsonElement ticked) && ticked.ValueKind == JsonValueKind.Array
            ? [.. ticked.EnumerateArray().Select(item => item.GetString() ?? string.Empty)]
            : [];
        string? activeSong = Opt(b, "activeSong");
        string message = Str(b, "message");
        return Ok(await s.Ai.AcceptSelectedAndContinueAsync(id, paths, message, include, c.RequestAborted, moves, activeSong));
    }

    /// <summary>Accepts selected proposal files without starting another Codex turn. (POST /api/ai/tasks/{id}/accept-selected)</summary>
    /// <param name="s">The project.</param>
    /// <param name="id">The id of the route.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> AcceptSelected(ProjectSession s, string id, HttpContext c)
    {
        JsonElement b = await Body(c);
        string[] paths = b.TryGetProperty("paths", out JsonElement selected) && selected.ValueKind == JsonValueKind.Array
            ? [.. selected.EnumerateArray().Select(item => item.GetString() ?? string.Empty)]
            : [];
        string[] include = b.TryGetProperty("include", out JsonElement offered) && offered.ValueKind == JsonValueKind.Array
            ? [.. offered.EnumerateArray().Select(item => item.GetString() ?? string.Empty)]
            : [];
        string[] moves = b.TryGetProperty("moves", out JsonElement ticked) && ticked.ValueKind == JsonValueKind.Array
            ? [.. ticked.EnumerateArray().Select(item => item.GetString() ?? string.Empty)]
            : [];
        string? activeSong = Opt(b, "activeSong");
        return Ok(await s.Ai.AcceptSelectedAsync(
            id, paths, string.Empty, include, false, c.RequestAborted, moves, activeSong).ConfigureAwait(false));
    }

    /// <summary>
    /// Proposal audio with byte ranges; peaks=N returns a bounded waveform summary instead of audio. (GET /api/ai/tasks/{id}/audio)
    /// </summary>
    /// <param name="s">The project.</param>
    /// <param name="id">The id of the route.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static IResult TaskAudio(ProjectSession s, string id, HttpContext c)
    {
        Stream? stream = c.Request.Query["block"].ToString() is { Length: > 0 } block ? s.Ai.BlockAudio(id, block) : s.Ai.AudioOf(id) is { } file ? File.OpenRead(file) : null;
        if (stream is null) throw new AmpleException("AMP5458", "The proposal has no audio (yet).");
        return c.Request.Query.ContainsKey("peaks") ? Ok(Peaks(stream, Math.Clamp((int)Num(c, "peaks"), 1, 2000))) : Results.File(stream, "audio/wav", enableRangeProcessing: true);
    }

    /// <summary>The route /api/ai/context/project. (GET /api/ai/context/project)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static IResult ContextProject(ProjectSession s, HttpContext c)
    {
        IQueryCollection q = c.Request.Query;
        int? filesLimit = string.IsNullOrEmpty(q["filesLimit"].ToString()) ? null : (int)Num(c, "filesLimit");
        var project = AiContext.Project(s, q["filesQuery"].ToString(), q["filesKind"].ToString(), q["filesExt"].ToString(), (int)Num(c, "filesOffset"), filesLimit);
        return Ok(AiService.WithAssistantInfo(c.Request.Headers["X-Ample-Context"].ToString(), project));
    }

    /// <summary>The route /api/ai/context/move. (POST /api/ai/context/move)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> ContextMove(ProjectSession s, HttpContext c)
    {
        return Ok(await s.Ai.ProposeMoveAsync(c.Request.Headers["X-Ample-Context"].ToString(), await Body(c), c.RequestAborted));
    }

    /// <summary>The route /api/ai/context/memory. (GET /api/ai/context/memory)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static IResult ContextMemory(ProjectSession s, HttpContext c)
    {
        return Ok(s.Ai.MemoryRead(c.Request.Headers["X-Ample-Context"].ToString(), c.Request.Query["scope"].ToString()));
    }

    /// <summary>The route /api/ai/context/move-file. (POST /api/ai/context/move-file)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> ContextMoveFile(ProjectSession s, HttpContext c)
    {
        return Ok(AiService.MoveFile(c.Request.Headers["X-Ample-Context"].ToString(), await Body(c)));
    }

    /// <summary>The route /api/ai/context/sample-set-add. (POST /api/ai/context/sample-set-add)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> ContextSampleSetAdd(ProjectSession s, HttpContext c)
    {
        return Ok(AiService.SampleSetAdd(c.Request.Headers["X-Ample-Context"].ToString(), await Body(c), s.Root));
    }

    /// <summary>The route /api/ai/context/copy-file. (POST /api/ai/context/copy-file)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> ContextCopyFile(ProjectSession s, HttpContext c)
    {
        return Ok(AiService.CopyFile(c.Request.Headers["X-Ample-Context"].ToString(), await Body(c), s.Root));
    }

    /// <summary>The route /api/ai/context/docs. (GET /api/ai/context/docs)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static IResult ContextDocs(ProjectSession s, HttpContext c)
    {
        return Ok(AiContext.Docs(s, c.Request.Query["name"].ToString(), c.Request.Query["query"].ToString()));
    }

    /// <summary>The route /api/ai/context/blocktypes. (GET /api/ai/context/blocktypes)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static IResult ContextBlocktypes(ProjectSession s, HttpContext c)
    {
        return Ok(AiContext.BlockTypes(s, c.Request.Query["type"].ToString()));
    }

    /// <summary>The route /api/ai/context/song. (GET /api/ai/context/song)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> ContextSong(ProjectSession s, HttpContext c)
    {
        IQueryCollection q = c.Request.Query;
        string context = c.Request.Headers["X-Ample-Context"].ToString();
        string requested = q["location"].ToString();
        string location = requested.Length > 0 ? requested : "project";
        string? contextText = AiService.ContextText(context, q["path"].ToString(), location);
        return Ok(await AiService.CachedAsync(context, "song|" + q["location"] + "|" + q["path"], () => AiContext.SongAsync(s, q["path"].ToString(), c.RequestAborted, contextText)));
    }

    /// <summary>The route /api/ai/context/block. (GET /api/ai/context/block)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> ContextBlock(ProjectSession s, HttpContext c)
    {
        IQueryCollection q = c.Request.Query;
        string context = c.Request.Headers["X-Ample-Context"].ToString();
        string requested = q["location"].ToString();
        string location = requested.Length > 0 ? requested : "project";
        string? contextText = AiService.ContextText(context, q["path"].ToString(), location);
        string key = "block|" + q["location"] + "|" + q["path"] + "|" + q["name"];
        return Ok(await AiService.CachedAsync(context, key, () => AiContext.BlockAsync(s, q["path"].ToString(), q["name"].ToString(), c.RequestAborted, contextText)));
    }

    /// <summary>The route /api/ai/context/analyze. (GET /api/ai/context/analyze)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> ContextAnalyze(ProjectSession s, HttpContext c)
    {
        return Ok(await AiContext.AnalyzeAsync(s, c.Request.Query["path"].ToString(), c.Request.Query["block"].ToString(), c.Request.Query["with"].ToString(), c.RequestAborted));
    }

    /// <summary>The route /api/ai/context/access. (GET /api/ai/context/access)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> ContextAccess(ProjectSession s, HttpContext c)
    {
        IQueryCollection q = c.Request.Query;
        string context = c.Request.Headers["X-Ample-Context"].ToString();
        return Ok(await s.Ai.RequestAccessAsync(context, q["path"].ToString(), q["why"].ToString(), q["minutes"].ToString(), q["kind"].ToString(), c.RequestAborted));
    }

    /// <summary>The route /api/ai/context/import-score. (POST /api/ai/context/import-score)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> ContextImportScore(ProjectSession s, HttpContext c)
    {
        return Ok(s.Ai.ImportScore(c.Request.Headers["X-Ample-Context"].ToString(), await Body(c)));
    }

    /// <summary>The route /api/ai/context/tracker. (GET /api/ai/context/tracker)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static IResult ContextTracker(ProjectSession s, HttpContext c)
    {
        IQueryCollection q = c.Request.Query;
        return Ok(s.Ai.Tracker(c.Request.Headers["X-Ample-Context"].ToString(), name => q[name].ToString(), c.RequestAborted));
    }

    /// <summary>The route /api/ai/context/import-tracker. (POST /api/ai/context/import-tracker)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> ContextImportTracker(ProjectSession s, HttpContext c)
    {
        return Ok(s.Ai.ImportTracker(c.Request.Headers["X-Ample-Context"].ToString(), await Body(c), c.RequestAborted));
    }

    /// <summary>The route /api/ai/context/project-log. (GET /api/ai/context/project-log)</summary>
    /// <param name="s">The project.</param>
    /// <returns>The answer.</returns>
    internal static IResult ContextProjectLog(ProjectSession s)
    {
        return Ok(s.Ai.ProjectLogRead());
    }

    /// <summary>The route /api/ai/grants. (GET /api/ai/grants)</summary>
    /// <param name="s">The project.</param>
    /// <returns>The answer.</returns>
    internal static IResult Grants(ProjectSession s)
    {
        return Ok(new
        {
            grants = s.Ai.ProjectGrants().Select(g => new { path = g.Path, kind = g.Kind }),
            browserAccess = s.Ai.BrowserAccessForProject(),
            log = Ample.Storage.Projects.ProjectLog.List(s.Root, 100).Select(e => new { at = e.At, kind = e.Kind, what = e.What, hint = e.Hint }),
        });
    }

    /// <summary>The route /api/ai/context/request-asset. (GET /api/ai/context/request-asset)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> ContextRequestAsset(ProjectSession s, HttpContext c)
    {
        return Ok(await s.Ai.RequestAssetAsync(c.Request.Headers["X-Ample-Context"].ToString(), c.Request.Query["path"].ToString(), c.Request.Query["reason"].ToString(), c.RequestAborted));
    }

    /// <summary>The route /api/ai/context/fetch. (GET /api/ai/context/fetch)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> ContextFetch(ProjectSession s, HttpContext c)
    {
        return Ok(await AiService.FetchUrlAsync(c.Request.Headers["X-Ample-Context"].ToString(), c.Request.Query["url"].ToString(), c.Request.Query["reason"].ToString(), c.RequestAborted));
    }

    /// <summary>The route /api/ai/context/install-pack. (GET /api/ai/context/install-pack)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> ContextInstallPack(ProjectSession s, HttpContext c)
    {
        return Ok(await s.Ai.InstallPackAsync(c.Request.Headers["X-Ample-Context"].ToString(), c.Request.Query["url"].ToString(), c.Request.Query["reason"].ToString(), c.RequestAborted));
    }

    /// <summary>The route /api/ai/context/browser-open. (GET /api/ai/context/browser-open)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> ContextBrowserOpen(ProjectSession s, HttpContext c)
    {
        return Ok(await s.Ai.BrowserOpenAsync(c.Request.Headers["X-Ample-Context"].ToString(), c.Request.Query["url"].ToString(), c.Request.Query["reason"].ToString(), c.RequestAborted));
    }

    /// <summary>The route /api/ai/context/browser-show. (GET /api/ai/context/browser-show)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> ContextBrowserShow(ProjectSession s, HttpContext c)
    {
        return Ok(await s.Ai.BrowserShowAsync(c.Request.Headers["X-Ample-Context"].ToString(), c.Request.Query["reason"].ToString(), c.RequestAborted));
    }

    /// <summary>The route /api/ai/browser/view. (GET /api/ai/browser/view)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> BrowserView(ProjectSession s, HttpContext c)
    {
        return Ok(await s.Ai.BrowserViewAsync(c.RequestAborted));
    }

    /// <summary>The route /api/ai/browser/input. (POST /api/ai/browser/input)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> BrowserInput(ProjectSession s, HttpContext c)
    {
        return Ok(await s.Ai.BrowserInputAsync(await Body(c), c.RequestAborted));
    }

    /// <summary>The route /api/ai/context/browser-read. (GET /api/ai/context/browser-read)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> ContextBrowserRead(ProjectSession s, HttpContext c)
    {
        return Ok(await s.Ai.BrowserReadAsync(c.Request.Headers["X-Ample-Context"].ToString(), c.RequestAborted));
    }

    /// <summary>The route /api/ai/context/browser-click. (GET /api/ai/context/browser-click)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> ContextBrowserClick(ProjectSession s, HttpContext c)
    {
        return Ok(await s.Ai.BrowserClickAsync(c.Request.Headers["X-Ample-Context"].ToString(), (int)Num(c, "index"), c.RequestAborted));
    }

    /// <summary>The route /api/ai/context/web-search. (GET /api/ai/context/web-search)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> ContextWebSearch(ProjectSession s, HttpContext c)
    {
        IQueryCollection q = c.Request.Query;
        string context = c.Request.Headers["X-Ample-Context"].ToString();
        var secret = AiProjectSecretStore.Read(s.Library.Home, s.Manifest.Id);
        return Ok(await AiService.WebSearchAsync(
            context, s.Library.Home, q["query"].ToString(), q["limit"].ToString(), q["offset"].ToString(), q["provider"].ToString(), secret, c.RequestAborted));
    }

    /// <summary>The route /api/ai/context/web-read. (GET /api/ai/context/web-read)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> ContextWebRead(ProjectSession s, HttpContext c)
    {
        return Ok(await AiService.WebReadAsync(c.Request.Headers["X-Ample-Context"].ToString(), c.Request.Query["url"].ToString(), c.Request.Query["mode"].ToString(), c.RequestAborted));
    }

    /// <summary>The route /api/ai/context/browser-type. (GET /api/ai/context/browser-type)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> ContextBrowserType(ProjectSession s, HttpContext c)
    {
        return Ok(await s.Ai.BrowserTypeAsync(c.Request.Headers["X-Ample-Context"].ToString(), (int)Num(c, "index"), c.Request.Query["text"].ToString(), c.RequestAborted));
    }

    /// <summary>The route /api/ai/context/browser-mouse-move. (GET /api/ai/context/browser-mouse-move)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> ContextBrowserMouseMove(ProjectSession s, HttpContext c)
    {
        return Ok(await s.Ai.BrowserMouseMoveAsync(c.Request.Headers["X-Ample-Context"].ToString(), (int)Num(c, "x"), (int)Num(c, "y"), c.RequestAborted));
    }

    /// <summary>The route /api/ai/context/browser-media-mute. (GET /api/ai/context/browser-media-mute)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> ContextBrowserMediaMute(ProjectSession s, HttpContext c)
    {
        return Ok(await s.Ai.BrowserMediaMuteAsync(c.Request.Headers["X-Ample-Context"].ToString(), c.Request.Query["muted"].ToString() == "true", c.RequestAborted));
    }

    /// <summary>The route /api/ai/context/browser-screenshot. (GET /api/ai/context/browser-screenshot)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> ContextBrowserScreenshot(ProjectSession s, HttpContext c)
    {
        return Ok(await s.Ai.BrowserScreenshotAsync(c.Request.Headers["X-Ample-Context"].ToString(), c.RequestAborted));
    }

    /// <summary>The route /api/ai/context/browser-network-stats. (GET /api/ai/context/browser-network-stats)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> ContextBrowserNetworkStats(ProjectSession s, HttpContext c)
    {
        return Ok(await s.Ai.BrowserNetworkStatsAsync(c.Request.Headers["X-Ample-Context"].ToString(), c.RequestAborted));
    }

    /// <summary>The route /api/ai/context/browser-js. (POST /api/ai/context/browser-js)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> ContextBrowserJs(ProjectSession s, HttpContext c)
    {
        JsonElement b = await Body(c);
        return Ok(await s.Ai.BrowserRunJavaScriptAsync(c.Request.Headers["X-Ample-Context"].ToString(), Str(b, "script"), c.RequestAborted));
    }

    /// <summary>The route /api/ai/context/edit. (POST /api/ai/context/edit)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> ContextEdit(ProjectSession s, HttpContext c)
    {
        return Ok(s.Ai.Edit(c.Request.Headers["X-Ample-Context"].ToString(), await Body(c)));
    }

    /// <summary>The route /api/ai/context/listen. (GET /api/ai/context/listen)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> ContextListen(ProjectSession s, HttpContext c)
    {
        IQueryCollection q = c.Request.Query;
        string context = c.Request.Headers["X-Ample-Context"].ToString();
        return Ok(await s.Ai.ListenAsync(context, q["block"].ToString(), q["with"].ToString(), q["path"].ToString(), null, q["forceRender"] == "true", c.RequestAborted));
    }

    /// <summary>The route /api/ai/context/lookup. (GET /api/ai/context/lookup)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static IResult ContextLookup(ProjectSession s, HttpContext c)
    {
        return Ok(s.Ai.Lookup(c.Request.Headers["X-Ample-Context"].ToString(), c.Request.Query["topic"].ToString(), c.Request.Query["name"].ToString(), c.Request.Query["query"].ToString()));
    }

    /// <summary>The route /api/ai/context/arrangement. (GET /api/ai/context/arrangement)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> ContextArrangement(ProjectSession s, HttpContext c)
    {
        return Ok(await s.Ai.ArrangementAsync(c.Request.Headers["X-Ample-Context"].ToString(), c.Request.Query["measure"].ToString() == "true", c.RequestAborted, c.Request.Query["path"].ToString()));
    }

    /// <summary>The route /api/ai/context/hum. (GET /api/ai/context/hum)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static IResult ContextHum(ProjectSession s, HttpContext c)
    {
        return Ok(s.Ai.Hum(c.Request.Headers["X-Ample-Context"].ToString(), c.Request.Query["id"].ToString(), Num(c, "tempo"), Num(c, "grid"), c.Request.Query["key"].ToString(), (int)Num(c, "bar")));
    }

    /// <summary>The route /api/ai/hum/{id}/audio. (GET /api/ai/hum/{id}/audio)</summary>
    /// <param name="s">The project.</param>
    /// <param name="id">The id.</param>
    /// <returns>The answer.</returns>
    internal static IResult HumAudio(ProjectSession s, string id)
    {
        return Results.File(s.Ai.HumFile(id), "audio/wav", enableRangeProcessing: true);
    }

    /// <summary>The route /api/ai/context/offered. (GET /api/ai/context/offered)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static IResult ContextOffered(ProjectSession s, HttpContext c)
    {
        return Ok(AiService.Offered(c.Request.Headers["X-Ample-Context"].ToString()));
    }

    /// <summary>The route /api/ai/attachment/{id}/audio. (GET /api/ai/attachment/{id}/audio)</summary>
    /// <param name="s">The project.</param>
    /// <param name="id">The id.</param>
    /// <returns>The answer.</returns>
    internal static IResult AttachmentAudio(ProjectSession s, string id)
    {
        return Results.File(s.Ai.AttachmentFile(id), "audio/wav", enableRangeProcessing: true);
    }

    /// <summary>The route /api/ai/context/answer. (POST /api/ai/context/answer)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> ContextAnswer(ProjectSession s, HttpContext c)
    {
        JsonElement b = await Body(c);
        return Ok(AiService.DeliverAnswer(c.Request.Headers["X-Ample-Context"].ToString(), b));
    }

    /// <summary>The route /api/ai/context/variants. (POST /api/ai/context/variants)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> ContextVariants(ProjectSession s, HttpContext c)
    {
        JsonElement b = await Body(c);
        return Ok(s.Ai.OfferVariants(c.Request.Headers["X-Ample-Context"].ToString(), b));
    }

    /// <summary>The route /api/ai/context/skip-build. (POST /api/ai/context/skip-build)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> ContextSkipBuild(ProjectSession s, HttpContext c)
    {
        JsonElement b = await Body(c);
        return Ok(s.Ai.SkipBuild(c.Request.Headers["X-Ample-Context"].ToString(), Str(b, "reason")));
    }

    /// <summary>The route /api/ai/context/history. (GET /api/ai/context/history)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static IResult ContextHistory(ProjectSession s, HttpContext c)
    {
        return Ok(s.Ai.HistoryTool(c.Request.Query["id"].ToString(), c.Request.Query["song"].ToString(), c.Request.Query["query"].ToString(), (int)Num(c, "limit")));
    }

    /// <summary>The route /api/ai/history. (GET /api/ai/history)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static IResult History(ProjectSession s, HttpContext c)
    {
        return Ok(new JsonObject { ["requests"] = s.Ai.History(Num(c, "limit") > 0 ? (int)Num(c, "limit") : 12, c.Request.Query["song"].ToString(), c.Request.Query["query"].ToString()) });
    }

    /// <summary>The route /api/ai/context/obsolete. (POST /api/ai/context/obsolete)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> ContextObsolete(ProjectSession s, HttpContext c)
    {
        JsonElement b = await Body(c);
        return Ok(s.Ai.MarkClipObsoleteByToken(c.Request.Headers["X-Ample-Context"].ToString(), Str(b, "clipId"), Str(b, "reason")));
    }

    /// <summary>The route /api/ai/context/present. (GET /api/ai/context/present)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> ContextPresent(ProjectSession s, HttpContext c)
    {
        IQueryCollection q = c.Request.Query;
        string context = c.Request.Headers["X-Ample-Context"].ToString();
        return Ok(await s.Ai.PresentAsync(
            context, q["block"].ToString(), Num(c, "from"), Num(c, "to"), q["unit"].ToString(), q["label"].ToString(), q["why"].ToString(), q["source"].ToString(), c.RequestAborted));
    }

    /// <summary>The route /api/ai/context/beats. (GET /api/ai/context/beats)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static IResult ContextBeats(ProjectSession s, HttpContext c)
    {
        return Ok(AiService.Beats(c.Request.Query.ToDictionary(q => q.Key, q => q.Value.ToString())));
    }

    /// <summary>The route /api/ai/context/sample-sources. (GET /api/ai/context/sample-sources)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static IResult ContextSampleSources(ProjectSession s, HttpContext c)
    {
        return Ok(Ample.Audio.Engine.SampleSources.Run(new JsonObject { ["text"] = c.Request.Query["text"].ToString() }));
    }

    /// <summary>The route /api/ai/context/find-samples. (GET /api/ai/context/find-samples)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> ContextFindSamples(ProjectSession s, HttpContext c)
    {
        IQueryCollection q = c.Request.Query;
        string context = c.Request.Headers["X-Ample-Context"].ToString();
        int limit = int.TryParse(q["limit"].ToString(), out int found) ? found : 5;
        return Ok(await AiService.FindSamplesAsync(context, q["text"].ToString(), q["source"].ToString(), limit, c.RequestAborted));
    }

    /// <summary>The route /api/ai/context/fetch-sample. (GET /api/ai/context/fetch-sample)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> ContextFetchSample(ProjectSession s, HttpContext c)
    {
        IQueryCollection q = c.Request.Query;
        string context = c.Request.Headers["X-Ample-Context"].ToString();
        string page = q["page"].ToString(), file = q["file"].ToString(), title = q["title"].ToString();
        return Ok(q["browser"].ToString() is "1" or "true"
            ? await s.Ai.FetchSampleViaBrowserAsync(context, page, file, title, c.RequestAborted)
            : await AiService.FetchSampleAsync(context, page, file, title, c.RequestAborted));
    }

    /// <summary>The route /api/ai/context/analyze-audio. (GET /api/ai/context/analyze-audio)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static IResult ContextAnalyzeAudio(ProjectSession s, HttpContext c)
    {
        return Ok(AiService.AnalyzeAudio(c.Request.Headers["X-Ample-Context"].ToString(), c.Request.Query["source"].ToString(), s.Root));
    }

    /// <summary>The route /api/ai/context/generate. (GET /api/ai/context/generate)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static IResult ContextGenerate(ProjectSession s, HttpContext c)
    {
        return Ok(AiService.Generate(c.Request.Query.ToDictionary(q => q.Key, q => q.Value.ToString())));
    }

    /// <summary>The route /api/ai/context/mix-hints. (GET /api/ai/context/mix-hints)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static IResult ContextMixHints(ProjectSession s, HttpContext c)
    {
        return Ok(AiService.MixHint(c.Request.Query.ToDictionary(q => q.Key, q => q.Value.ToString())));
    }

    /// <summary>The route /api/ai/context/resolve-notes. (POST /api/ai/context/resolve-notes)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> ContextResolveNotes(ProjectSession s, HttpContext c)
    {
        return Ok(s.Ai.ResolveNotes(c.Request.Headers["X-Ample-Context"].ToString(), await Body(c)));
    }

    /// <summary>The route /api/ai/context/find-patterns. (POST /api/ai/context/find-patterns)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> ContextFindPatterns(ProjectSession s, HttpContext c)
    {
        return Ok(s.Ai.FindPatterns(c.Request.Headers["X-Ample-Context"].ToString(), await Body(c)));
    }

    /// <summary>The route /api/ai/context/component-library. (GET /api/ai/context/component-library)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static IResult ContextComponentLibrary(ProjectSession s, HttpContext c)
    {
        IQueryCollection q = c.Request.Query;
        string context = c.Request.Headers["X-Ample-Context"].ToString();
        return Ok(s.Ai.ComponentLibraryTool(context, q["path"].ToString(), q["query"].ToString(), q["tag"].ToString(), q["imported"].ToString()));
    }

    /// <summary>The route /api/ai/context/components. (GET /api/ai/context/components)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static IResult ContextComponents(ProjectSession s, HttpContext c)
    {
        return Ok(s.Ai.ComponentsTool(c.Request.Headers["X-Ample-Context"].ToString(), c.Request.Query["path"].ToString()));
    }

    /// <summary>The route /api/ai/context/arrangement-lint. (GET /api/ai/context/arrangement-lint)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static IResult ContextArrangementLint(ProjectSession s, HttpContext c)
    {
        return Ok(s.Ai.LintArrangement(c.Request.Headers["X-Ample-Context"].ToString(), c.Request.Query["path"].ToString()));
    }

    /// <summary>The route /api/ai/context/check. (GET /api/ai/context/check)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static IResult ContextCheck(ProjectSession s, HttpContext c)
    {
        return Ok(s.Ai.Check(c.Request.Headers["X-Ample-Context"].ToString(), c.Request.Query["path"].ToString()));
    }

    /// <summary>The route /api/ai/tasks/{id}/message. (POST /api/ai/tasks/{id}/message)</summary>
    /// <param name="s">The project.</param>
    /// <param name="id">The id.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> TasksMessage(ProjectSession s, string id, HttpContext c)
    {
        JsonElement b = await Body(c);
        static string[]? Strings(JsonElement b, string name) =>
            b.TryGetProperty(name, out JsonElement list) && list.ValueKind == JsonValueKind.Array
                ? [.. list.EnumerateArray().Select(x => x.GetString() ?? string.Empty)]
                : null;
        return Ok(AiService.TaskJson(s.Ai.SendMessage(id, Str(b, "text"), Strings(b, "hums"), Strings(b, "offered"), Strings(b, "attachments"), Opt(b, "noteNames")), false));
    }

    /// <summary>The route /api/ai/context/thought. (GET /api/ai/context/thought)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static IResult ContextThought(ProjectSession s, HttpContext c)
    {
        return Ok(AiService.SetThought(c.Request.Headers["X-Ample-Context"].ToString(), c.Request.Query["text"].ToString()));
    }

    /// <summary>The route /api/ai/context/revision. (GET /api/ai/context/revision)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> ContextRevision(ProjectSession s, HttpContext c)
    {
        return Ok(await s.Ai.RevisionToolAsync(c.Request.Query["id"].ToString(), c.Request.Query["path"].ToString(), c.RequestAborted));
    }

    /// <summary>The route /api/ai/context/changes-since. (GET /api/ai/context/changes-since)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> ContextChangesSince(ProjectSession s, HttpContext c)
    {
        return Ok(await s.Ai.ChangesSinceAsync(c.Request.Headers["X-Ample-Context"].ToString(), c.Request.Query["path"].ToString(), c.Request.Query["import"].ToString() == "true"));
    }

    /// <summary>The route /api/ai/status. (GET /api/ai/status)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> Status(ProjectSession s, HttpContext c)
    {
        return Ok(await s.Ai.StatusAsync(c.Request.Query["auth"].ToString() == "true", c.RequestAborted));
    }

    /// <summary>The route /api/ai/models. (GET /api/ai/models)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> Models(ProjectSession s, HttpContext c)
    {
        return Ok(await s.Ai.ModelsAsync(c.RequestAborted, c.Request.Query["koda"] == "1"));
    }

    /// <summary>The route /api/ai/policy. (GET /api/ai/policy)</summary>
    /// <param name="s">The project.</param>
    /// <returns>The answer.</returns>
    internal static IResult Policy(ProjectSession s)
    {
        AiPolicy policy = AiPolicy.Read();
        JsonObject json = policy.ToJson();
        if (policy.Error is not null)
        {
            json["error"] = policy.Error;
        }

        return Ok(json);
    }

    /// <summary>The route /api/ai/settings. (POST /api/ai/settings)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> Settings(ProjectSession s, HttpContext c)
    {
        return Ok(await s.Ai.SaveSettingsAsync(await Body(c), c.RequestAborted));
    }

    /// <summary>The route /api/ai/device/start. (POST /api/ai/device/start)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> DeviceStart(ProjectSession s, HttpContext c)
    {
        return Ok(await s.Ai.StartDeviceLoginAsync(c.RequestAborted));
    }

    /// <summary>The route /api/ai/device/status. (GET /api/ai/device/status)</summary>
    /// <param name="s">The project.</param>
    /// <returns>The answer.</returns>
    internal static IResult DeviceStatus(ProjectSession s)
    {
        return Ok(s.Ai.DeviceStatus());
    }

    /// <summary>The route /api/ai/device/cancel. (POST /api/ai/device/cancel)</summary>
    /// <param name="s">The project.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> DeviceCancel(ProjectSession s)
    {
        await s.Ai.CancelDeviceLoginAsync();
        return Ok(s.Ai.DeviceStatus());
    }

    /// <summary>The route /api/ai/unlink. (POST /api/ai/unlink)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> Unlink(ProjectSession s, HttpContext c)
    {
        await s.Ai.UnlinkAsync(c.RequestAborted);
        return Ok(await s.Ai.StatusAsync(false, c.RequestAborted));
    }

    /// <summary>The route /api/ai/sessions. (GET /api/ai/sessions)</summary>
    /// <param name="s">The project.</param>
    /// <returns>The answer.</returns>
    internal static IResult Sessions(ProjectSession s)
    {
        return Ok(s.Ai.AssistantSessions());
    }

    /// <summary>The route /api/ai/sessions. (POST /api/ai/sessions)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> PostSessions(ProjectSession s, HttpContext c)
    {
        JsonElement b = await Body(c);
        bool archiveConversation = b.TryGetProperty("archiveConversation", out JsonElement archive) && archive.GetBoolean();
        return Ok(s.Ai.CreateAssistantSession(Str(b, "title"), archiveConversation));
    }

    /// <summary>The route /api/ai/sessions/{id}. (PATCH /api/ai/sessions/{id})</summary>
    /// <param name="s">The project.</param>
    /// <param name="id">The id.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> PatchSessions(ProjectSession s, string id, HttpContext c)
    {
        JsonElement b = await Body(c);
        if (b.TryGetProperty("archiveConversation", out JsonElement archive))
        {
            bool includeEarlier = b.TryGetProperty("includeEarlier", out JsonElement earlier) && earlier.GetBoolean();
            return Ok(s.Ai.SetConversationArchive(id, archive.GetBoolean(), includeEarlier));
        }

        return Ok(s.Ai.RenameAssistantSession(id, Str(b, "title")));
    }

    /// <summary>The route /api/ai/sessions/{id}. (DELETE /api/ai/sessions/{id})</summary>
    /// <param name="s">The project.</param>
    /// <param name="id">The id.</param>
    /// <returns>The answer.</returns>
    internal static IResult DeleteSessions(ProjectSession s, string id)
    {
        s.Ai.DeleteAssistantSession(id);
        return Ok(new { deleted = true });
    }

    /// <summary>The route /api/koda/status. (GET /api/koda/status)</summary>
    /// <param name="s">The project.</param>
    /// <returns>The answer.</returns>
    internal static IResult KodaStatus(ProjectSession s)
    {
        return Ok(s.Ai.KodaStatus());
    }

    /// <summary>The route /api/koda/login/start. (POST /api/koda/login/start)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> KodaLoginStart(ProjectSession s, HttpContext c)
    {
        return Ok(await s.Ai.StartKodaLoginAsync(c.RequestAborted));
    }

    /// <summary>The route /api/koda/login/cancel. (POST /api/koda/login/cancel)</summary>
    /// <param name="s">The project.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> KodaLoginCancel(ProjectSession s)
    {
        return Ok(await s.Ai.CancelKodaLoginAsync());
    }

    /// <summary>The route /api/koda/unlink. (POST /api/koda/unlink)</summary>
    /// <param name="s">The project.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> KodaUnlink(ProjectSession s)
    {
        return Ok(await s.Ai.UnlinkKodaAsync());
    }

    /// <summary>The route /api/ai/tasks. (GET /api/ai/tasks)</summary>
    /// <param name="s">The project.</param>
    /// <returns>The answer.</returns>
    internal static IResult Tasks(ProjectSession s)
    {
        return Ok(s.Ai.Tasks().Select(t => new { t.Id, t.SessionId, t.Status, prompt = t.Request.Prompt, t.Created }));
    }

    /// <summary>The route /api/ai/tasks/{id}/compact. (POST /api/ai/tasks/{id}/compact)</summary>
    /// <param name="s">The project.</param>
    /// <param name="id">The id.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> TasksCompact(ProjectSession s, string id)
    {
        return Ok(AiService.TaskJson(await s.Ai.CompactAsync(id), false));
    }

    /// <summary>The route /api/ai/tasks/{id}/cancel. (POST /api/ai/tasks/{id}/cancel)</summary>
    /// <param name="s">The project.</param>
    /// <param name="id">The id.</param>
    /// <returns>The answer.</returns>
    internal static IResult TasksCancel(ProjectSession s, string id)
    {
        s.Ai.CancelTask(id);
        return Ok(AiService.TaskJson(s.Ai.GetTask(id), false));
    }

    /// <summary>The route /api/ai/tasks/{id}/archive. (POST /api/ai/tasks/{id}/archive)</summary>
    /// <param name="s">The project.</param>
    /// <param name="id">The id.</param>
    /// <returns>The answer.</returns>
    internal static IResult TasksArchive(ProjectSession s, string id)
    {
        return Ok(AiService.TaskJson(s.Ai.ArchiveTask(id), false));
    }

    /// <summary>The route /api/ai/tasks/{id}/interrupt. (POST /api/ai/tasks/{id}/interrupt)</summary>
    /// <param name="s">The project.</param>
    /// <param name="id">The id.</param>
    /// <returns>The answer.</returns>
    internal static IResult TasksInterrupt(ProjectSession s, string id)
    {
        return Ok(AiService.TaskJson(s.Ai.InterruptTask(id), false));
    }

    /// <summary>The route /api/ai/tasks/{id}/accept. (POST /api/ai/tasks/{id}/accept)</summary>
    /// <param name="s">The project.</param>
    /// <param name="id">The id.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> TasksAccept(ProjectSession s, string id, HttpContext c)
    {
        return Ok(await AcceptWith(s, id, await Body(c), c.RequestAborted));
    }

    /// <summary>The route /api/ai/tasks/{id}/continue. (POST /api/ai/tasks/{id}/continue)</summary>
    /// <param name="s">The project.</param>
    /// <param name="id">The id.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> TasksContinue(ProjectSession s, string id, HttpContext c)
    {
        return Ok(await s.Ai.ContinueRemainingAsync(id, Opt(await Body(c), "message") ?? string.Empty, c.RequestAborted).ConfigureAwait(false));
    }

    /// <summary>The route /api/ai/tasks/{id}/rebase. (POST /api/ai/tasks/{id}/rebase)</summary>
    /// <param name="s">The project.</param>
    /// <param name="id">The id.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> TasksRebase(ProjectSession s, string id)
    {
        return Ok(await s.Ai.RebaseAsync(id));
    }

    /// <summary>The route /api/ai/tasks/{id}/reject. (POST /api/ai/tasks/{id}/reject)</summary>
    /// <param name="s">The project.</param>
    /// <param name="id">The id.</param>
    /// <returns>The answer.</returns>
    internal static IResult TasksReject(ProjectSession s, string id)
    {
        s.Ai.Reject(id);
        return Ok(AiService.TaskJson(s.Ai.GetTask(id), false));
    }

    /// <summary>The route /api/ai/tasks/{id}/undo. (POST /api/ai/tasks/{id}/undo)</summary>
    /// <param name="s">The project.</param>
    /// <param name="id">The id.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> TasksUndo(ProjectSession s, string id, HttpContext c)
    {
        return Ok(await s.Ai.UndoAsync(id, c.RequestAborted));
    }

    /// <summary>The route /api/ai/tasks/{id}/build. (POST /api/ai/tasks/{id}/build)</summary>
    /// <param name="s">The project.</param>
    /// <param name="id">The id.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> TasksBuild(ProjectSession s, string id, HttpContext c)
    {
        JsonElement b = await Body(c);
        return Ok(AiService.TaskJson(s.Ai.RebuildTask(id, Opt(b, "block")), false));
    }

    /// <summary>The route /api/ai/tasks/{id}/text. (GET /api/ai/tasks/{id}/text)</summary>
    /// <param name="s">The project.</param>
    /// <param name="id">The id.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static IResult TasksText(ProjectSession s, string id, HttpContext c)
    {
        return Ok(new { path = c.Request.Query["path"].ToString(), text = s.Ai.ProposedFile(id, c.Request.Query["path"].ToString()) });
    }

    /// <summary>The route /api/ai/tasks/{id}/clips/{clipId}/obsolete. (POST /api/ai/tasks/{id}/clips/{clipId}/obsolete)</summary>
    /// <param name="s">The project.</param>
    /// <param name="id">The id.</param>
    /// <param name="clipId">The clipId.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> TasksClipsObsolete(ProjectSession s, string id, string clipId, HttpContext c)
    {
        return Ok(s.Ai.MarkClipObsolete(id, clipId, Str(await Body(c), "reason")));
    }

    /// <summary>Accepts an AI task with what the body ticked (anyway, included files, moves, the active song).</summary>
    /// <param name="s">The project.</param>
    /// <param name="id">The task id.</param>
    /// <param name="body">The request body.</param>
    /// <param name="ct">The cancel token.</param>
    /// <returns>The accepted task.</returns>
    internal static Task<JsonObject> AcceptWith(ProjectSession s, string id, JsonElement body, CancellationToken ct)
    {
        bool anyway = body.TryGetProperty("anyway", out JsonElement an) && an.ValueKind == JsonValueKind.True;
        string[]? include = body.TryGetProperty("include", out JsonElement inc) && inc.ValueKind == JsonValueKind.Array
            ? [.. inc.EnumerateArray().Select(x => x.GetString() ?? string.Empty)]
            : null;
        string[]? moves = body.TryGetProperty("moves", out JsonElement ticked) && ticked.ValueKind == JsonValueKind.Array
            ? [.. ticked.EnumerateArray().Select(x => x.GetString() ?? string.Empty)]
            : null;
        return s.Ai.AcceptAsync(id, anyway, include, ct, moves, Opt(body, "activeSong"));
    }
}
