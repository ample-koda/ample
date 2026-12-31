using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Threading.Channels;
using Ample.Language;

namespace Ample.Lsp;

/// <summary>
/// The AMPLE language server (Language Server Protocol 3.17). It holds no language logic: every answer comes from
/// <c>Ample.Language</c> (parser, queries, formatter, edits), so the editor, the CLI and the UI never disagree.
/// Requests are handled one after another, which also keeps results in order; a cancelled request that has not started is dropped.
/// </summary>
/// <param name="spec">The language data.</param>
/// <param name="helpBase">Where the codes link to.</param>
/// <param name="settingHints">The settings the completion knows, or null.</param>
/// <param name="noteOptions">Gives the options of the host that work out the notes of a pipeline, for a song edit a code action makes
/// (<see cref="Ample.Language.SongEditContext.NoteOptions"/>).</param>
/// <param name="parseOptions">Gives the options of a parse of a text, from the factory of the host (its project's limits, capabilities, files, components ...);
/// asked for every parse, so a change of the project settings counts at the next one. Null: a text without a project.</param>
/// <param name="projectFiles">Lists the files of the project for the completion of a path, or null.</param>
/// <param name="trackers">What the server may ask about the tracker files of the project, or null without one.</param>
/// <param name="hostLimits">What a host that serves strangers allows, or null.</param>
public sealed partial class LspServer(SpecData spec, Func<ParseOptions> noteOptions, string helpBase = "/help",
    IReadOnlyList<Ample.Language.SettingHint>? settingHints = null, Func<string, ParseOptions>? parseOptions = null,
    Func<IReadOnlyList<string>>? projectFiles = null, TrackerHost? trackers = null, LspHostLimits? hostLimits = null)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };
    // with host limits: the documents of one connection, and the length of their names
    private const int MaxHostDocuments = 256;
    private const int MaxHostUri = 2048;

    private readonly Dictionary<string, Doc> docs = [];
    private readonly HashSet<string> cancelled = [];
    // the checks: how many changes of a document are on their way, and the check that runs now
    private readonly Lock checking = new();
    private readonly Dictionary<string, int> changes = [];
    private string? checkedNow;
    private CancellationTokenSource? checkStop;
    private ILspChannel channel = null!;
    private string help = helpBase;
    private bool shutdownRequested;
    private bool exiting;

    /// <summary>Runs until the editor sends <c>exit</c> or the channel closes. Returns the process exit code (0 after a clean shutdown).</summary>
    public async Task<int> RunAsync(ILspChannel connection, CancellationToken cancellationToken)
    {
        channel = connection;
        // a bounded queue leaves the rest in the connection, so an editor that sends faster than it is served fills its own side
        Channel<JsonObject> queue = hostLimits is null ? Channel.CreateUnbounded<JsonObject>() : Channel.CreateBounded<JsonObject>(hostLimits.MaxQueued);
        Task reader = Task.Run(async () =>
        {
            try
            {
                for (; ; )
                {
                    string? text = await connection.ReadAsync(cancellationToken).ConfigureAwait(false);
                    if (text is null)
                    {
                        break;
                    }

                    JsonObject? msg;
                    try
                    {
                        msg = JsonNode.Parse(text) as JsonObject;
                    }
                    catch (JsonException)
                    {
                        // JSON-RPC requires "id": null here; the serializer would leave a null out, so the envelope is written by hand
                        await channel.WriteAsync("{\"jsonrpc\":\"2.0\",\"id\":null,\"error\":{\"code\":-32700,\"message\":\"Parse error\"}}", cancellationToken)
                            .ConfigureAwait(false);
                        continue;
                    }

                    if (msg is null)
                    {
                        continue;
                    }

                    if ((string?)msg["method"] == "$/cancelRequest" && msg["params"]?["id"] is JsonNode cid)
                    {
                        lock (cancelled)
                        {
                            if (hostLimits is not null && cancelled.Count >= MaxHostDocuments) cancelled.Clear();   // ids that never came
                            cancelled.Add(cid.ToJsonString());
                        }

                        continue;
                    }

                    if (Overtaken(msg) is { } changed) Overtake(changed);
                    await queue.Writer.WriteAsync(msg, cancellationToken).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException)
            {
                // Shutting down.
            }
            finally
            {
                queue.Writer.TryComplete();
            }
        }, cancellationToken);

        try
        {
            await foreach (JsonObject msg in queue.Reader.ReadAllAsync(cancellationToken).ConfigureAwait(false))
            {
                await HandleAsync(msg, cancellationToken).ConfigureAwait(false);
                if (exiting)
                {
                    break;
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Shutting down.
        }

        await Task.WhenAny(reader, Task.Delay(50, CancellationToken.None)).ConfigureAwait(false);
        return shutdownRequested ? 0 : 1;
    }

    // the document whose problems another message makes old: they need not be worked out any more
    private static string? Overtaken(JsonObject msg) =>
        (msg["method"] as JsonValue)?.TryGetValue(out string? method) == true && method is "textDocument/didChange" or "textDocument/didClose"
        && msg["params"] is JsonObject p && p["textDocument"] is JsonObject document && document["uri"] is JsonValue uri && uri.TryGetValue(out string? name) ? name : null;

    private void Overtake(string uri)
    {
        lock (checking)
        {
            changes[uri] = changes.GetValueOrDefault(uri) + 1;
            if (checkedNow == uri) checkStop?.Cancel();
        }
    }

    private async Task HandleAsync(JsonObject msg, CancellationToken ct)
    {
        if (Overtaken(msg) is { } arrived)
        {
            lock (checking)
            {
                if (--changes[arrived] == 0) changes.Remove(arrived);
            }
        }

        string? method = (string?)msg["method"];
        JsonNode? id = msg["id"];
        JsonNode? p = msg["params"];
        if (method is null)
        {
            return; // an answer from the editor to a request of ours (there are none yet)
        }

        try
        {
            if (id is null)
            {
                await NotificationAsync(method, p, ct).ConfigureAwait(false);
                return;
            }

            bool wasCancelled;
            lock (cancelled)
            {
                wasCancelled = cancelled.Remove(id.ToJsonString());
            }

            if (wasCancelled)
            {
                await ErrorAsync(id, -32800, "Request cancelled", ct).ConfigureAwait(false);
                return;
            }

            if (shutdownRequested && method != "shutdown")
            {
                await ErrorAsync(id, -32600, "The server is shutting down.", ct).ConfigureAwait(false);
                return;
            }

            string? answer = await ComputeAsync(
                () =>
                {
                    (bool known, object? result) = Request(method, p);
                    return known ? Response(id, result) : null;   // written here: an answer can still be a query that runs when it is read
                },
                ct).ConfigureAwait(false);
            if (answer is null)
            {
                await ErrorAsync(id, -32601, $"Method not found: {method}", ct).ConfigureAwait(false);
                return;
            }

            await channel.WriteAsync(answer, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            if (id is not null)
            {
                await ErrorAsync(id, -32603, "Internal error: " + ex.Message, ct).ConfigureAwait(false);
            }
        }
    }

    // the work of one message, in the turn of the host and with what the host gives it; nothing is sent while the turn is held
    private async Task<T> ComputeAsync<T>(Func<T> work, CancellationToken ct)
    {
        if (hostLimits is null) return work();
        using IDisposable turn = await hostLimits.Turn(ct).ConfigureAwait(false);
        using IDisposable? allowance = hostLimits.Allowance?.Invoke().Use();
        return work();
    }

    private ValueTask ErrorAsync(JsonNode id, int code, string message, CancellationToken ct) => SendAsync(new { jsonrpc = "2.0", id = id.DeepClone(), error = new { code, message } }, ct);

    private ValueTask SendAsync(object message, CancellationToken ct) => channel.WriteAsync(JsonSerializer.Serialize(message, Json), ct);

    /// <summary>
    /// A success response. JSON-RPC requires the "result" member, also when it is null (a hover with nothing to show); the serializer leaves
    /// nulls out, so the envelope is written here and only the result goes through it. Visual Studio closes the connection on a response
    /// without "result" (and restarts the server); VS Code tolerated it.
    /// </summary>
    internal static string Response(JsonNode id, object? result) =>
        "{\"jsonrpc\":\"2.0\",\"id\":" + id.ToJsonString() + ",\"result\":" + (result is null ? "null" : JsonSerializer.Serialize(result, Json)) + "}";

    private ValueTask NotifyAsync(string method, object parameters, CancellationToken ct) => SendAsync(new { jsonrpc = "2.0", method, @params = parameters }, ct);

    /* ---------- notifications ---------- */
    private async Task NotificationAsync(string method, JsonNode? p, CancellationToken ct)
    {
        switch (method)
        {
            case "exit":
                exiting = true;
                break;
            case "textDocument/didOpen":
                {
                    string uri = Uri(p);
                    JsonNode item = p!["textDocument"]!;
                    docs.Remove(uri);
                    if (hostLimits is not null && (docs.Count >= MaxHostDocuments || uri.Length > MaxHostUri)) break;
                    docs[uri] = Fitting(new Doc((string?)item["text"] ?? string.Empty, (int?)item["version"] ?? 0, parseOptions)
                    {
                        IsTracker = IsTrackerText(uri, (string?)item["languageId"]),
                    });
                    await PublishAsync(uri, ct).ConfigureAwait(false);
                    break;
                }

            case "textDocument/didChange":
                {
                    string uri = Uri(p);
                    if (!docs.TryGetValue(uri, out Doc? d))
                    {
                        break;
                    }

                    string text = d.Text;
                    JsonArray changes = p!["contentChanges"]!.AsArray();
                    if (d.TooLong && changes.All(c => c!["range"] is not null)) break;   // a piece of a text that is not here
                    foreach (JsonNode? change in changes)
                    {
                        JsonNode? range = change!["range"];
                        text = range is null
                            ? (string?)change["text"] ?? string.Empty
                            : Positions.Apply(text, (int?)range["start"]!["line"], (int)range["start"]!["character"]!, (int)range["end"]!["line"]!, (int)range["end"]!["character"]!, (string?)change["text"] ?? string.Empty);
                    }

                    int version = (int?)p["textDocument"]!["version"] ?? d.Version + 1;
                    if (hostLimits is null)
                    {
                        d.Set(text, version);
                    }
                    else
                    {
                        docs.Remove(uri);
                        docs[uri] = Fitting(new Doc(text, version, parseOptions) { IsTracker = d.IsTracker });
                    }

                    await PublishAsync(uri, ct).ConfigureAwait(false);
                    break;
                }

            case "textDocument/didSave":
                {
                    string uri = Uri(p);
                    if (docs.ContainsKey(uri))
                    {
                        await PublishAsync(uri, ct).ConfigureAwait(false);
                    }

                    break;
                }

            case "textDocument/didClose":
                {
                    string uri = Uri(p);
                    docs.Remove(uri);
                    await NotifyAsync("textDocument/publishDiagnostics", new { uri, diagnostics = Array.Empty<object>() }, ct).ConfigureAwait(false);
                    break;
                }

            default:
                break; // initialized, workspace/didChangeConfiguration, didChangeWatchedFiles, $/setTrace and the rest need no action yet
        }
    }

    private async Task PublishAsync(string uri, CancellationToken ct)
    {
        Doc d = docs[uri];
        using CancellationTokenSource stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        string? problems;
        try
        {
            problems = await ComputeAsync(() => ProblemsMessage(uri, d, stop), stop.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return;
        }

        if (problems is not null) await channel.WriteAsync(problems, ct).ConfigureAwait(false);
    }

    // in the turn of the check: a text that changed while the turn was waited for is not checked any more
    private string? ProblemsMessage(string uri, Doc d, CancellationTokenSource stop)
    {
        lock (checking)
        {
            if (changes.ContainsKey(uri)) return null;   // a newer text is waiting: its problems are the ones to show
            (checkedNow, checkStop) = (uri, stop);
        }

        try
        {
            object[] diagnostics = DiagnosticsOf(uri, d, stop.Token);
            return JsonSerializer.Serialize(
                new { jsonrpc = "2.0", method = "textDocument/publishDiagnostics", @params = new { uri, version = d.Version, diagnostics } }, Json);
        }
        finally
        {
            lock (checking) (checkedNow, checkStop) = (null, null);
        }
    }

    // a document the host does not check: its text is not kept, and it stays that way until the editor sends the whole text again
    private Doc Fitting(Doc d)
    {
        if (hostLimits is null) return d;
        bool fits = d.Text.Length <= hostLimits.MaxTextLength && docs.Values.Sum(x => (long)x.Text.Length) + d.Text.Length <= hostLimits.MaxOpenText;
        return fits ? d : new Doc(string.Empty, d.Version, parseOptions) { TooLong = true, IsTracker = d.IsTracker };
    }

    private object[] DiagnosticsOf(string uri, Doc d, CancellationToken token)
    {
        if (d.TooLong)
        {
            string message = $"This text is not checked: a file may have at most {hostLimits!.MaxTextLength} characters here, and all open files together {hostLimits.MaxOpenText}.";
            return [new { range = Positions.RangeOf(0, 0, 0, 1), severity = 1, code = hostLimits.TooLongCode, source = "ample", message }];
        }

        IReadOnlyList<Ample.Language.Diagnostic> found = d.IsTracker ? TrackerProblems(uri, d) : d.Parse(spec, token).Diagnostics;
        string[] lines = Positions.Lines(d.Text);
        return
        [
            .. found.Select(x =>
            {
                string lt = LineText(lines, x.Line);
                return (object)new
                {
                    range = Positions.RangeOf(x.Line - 1, Positions.CodePointsToUtf16(lt, x.Col - 1), x.Line - 1, Positions.CodePointsToUtf16(lt, x.EndCol - 1)),
                    severity = x.Severity switch { Severity.Error => 1, Severity.Warning => 2, _ => 3 },
                    code = x.Code,
                    codeDescription = new { href = $"{help}#{x.Code}" },
                    source = "ample",
                    message = x.Hint.Length > 0 ? x.Message + "\n" + x.Hint : x.Message,
                    relatedInformation = x.Related is null ? null : new[] { new { location = new { uri, range = Positions.RangeOf(x.Related.Line - 1, 0, x.Related.Line - 1, 0) }, message = x.Related.Message } },
                };
            }),
        ];
    }

    /// <summary>Whether an address may stand behind the code of a problem. The editor opens it on a click, and its settings can come from the folder that is open, so only
    /// a page or a file of this computer: never a scheme that does something (<c>command:</c>).</summary>
    /// <param name="address">The address.</param>
    /// <returns>True for http, https, a file of this computer and a path of the site.</returns>
    internal static bool IsHelpAddress(string address)
    {
        if (string.IsNullOrWhiteSpace(address) || address.Any(char.IsControl)) return false;
        // security-ok: the start of a web address, not a path of a file
        if (address.StartsWith('/')) return !address.StartsWith("//", StringComparison.Ordinal) && !address.StartsWith("/\\", StringComparison.Ordinal);
        return System.Uri.TryCreate(address, UriKind.Absolute, out System.Uri? uri)
            && (uri.Scheme == System.Uri.UriSchemeHttps || uri.Scheme == System.Uri.UriSchemeHttp || (uri.Scheme == System.Uri.UriSchemeFile && !uri.IsUnc && uri.Host.Length == 0));
    }

    /* ---------- requests ---------- */
    private (bool Known, object? Result) Request(string method, JsonNode? p)
    {
        if (DocOf(p) is { IsTracker: true } tracker && TrackerRequest(method, tracker, p) is { Known: true } answer) return answer;
        switch (method)
        {
            case "initialize":
                if ((string?)p?["initializationOptions"]?["helpBase"] is string hb && IsHelpAddress(hb))
                {
                    help = hb;
                }

                createsFiles = p?["capabilities"]?["workspace"]?["workspaceEdit"] is JsonObject edits && (bool?)edits["documentChanges"] == true
                    && edits["resourceOperations"] is JsonArray operations && operations.Any(o => (string?)o == "create");
                return (true, Capabilities());
            case "shutdown":
                shutdownRequested = true;
                return (true, null);
            case "textDocument/hover":
                return (true, Hover(p));
            case "textDocument/definition":
                return (true, Definition(p));
            case "textDocument/references":
                return (true, References(p));
            case "textDocument/documentSymbol":
                return (true, DocumentSymbols(p));
            case "workspace/symbol":
                return (true, WorkspaceSymbols((string?)p?["query"] ?? string.Empty));
            case "textDocument/foldingRange":
                return (true, Folding(p));
            case "textDocument/completion":
                return (true, Completion(p));
            case "textDocument/signatureHelp":
                return (true, SignatureHelp(p));
            case "textDocument/formatting":
            case "textDocument/rangeFormatting":
                return (true, Formatting(p));
            case "textDocument/prepareRename":
                return (true, PrepareRename(p));
            case "textDocument/rename":
                return (true, Rename(p));
            case "textDocument/codeAction":
                return (true, CodeActions(p));
            case "textDocument/semanticTokens/full":
                return (true, new { data = SemanticData(p, null) });
            case "textDocument/semanticTokens/range":
                return (true, new { data = SemanticData(p, p?["range"]) });
            case "textDocument/inlayHint":
                return (true, InlayHints(p));
            case "textDocument/selectionRange":
                return (true, SelectionRanges(p));
            case "textDocument/diagnostic":
                return (true, new { kind = "full", items = DocOf(p) is Doc d ? DiagnosticsOf(Uri(p), d, CancellationToken.None) : [] });
            default:
                return (false, null);
        }
    }

    private object Capabilities() => new
    {
        capabilities = new
        {
            positionEncoding = "utf-16",
            textDocumentSync = new { openClose = true, change = 2, save = new { includeText = false } },
            hoverProvider = true,
            definitionProvider = true,
            referencesProvider = true,
            documentSymbolProvider = true,
            workspaceSymbolProvider = true,
            foldingRangeProvider = true,
            selectionRangeProvider = true,
            completionProvider = new { triggerCharacters = new[] { " ", ".", ">", "@" }, resolveProvider = false },
            signatureHelpProvider = new { triggerCharacters = new[] { " " } },
            documentFormattingProvider = true,
            documentRangeFormattingProvider = true,
            renameProvider = new { prepareProvider = true },
            codeActionProvider = new { codeActionKinds = new[] { "quickfix", "refactor", "source.fixAll" } },
            semanticTokensProvider = new { legend = new { tokenTypes = SemanticTokens.Types, tokenModifiers = SemanticTokens.Modifiers }, full = true, range = true },
            inlayHintProvider = true,
            diagnosticProvider = new { interFileDependencies = false, workspaceDiagnostics = false },
        },
        serverInfo = new { name = "ample-lsp", version = spec.Version },
    };

    private static string LineText(string[] lines, int oneBasedLine) => oneBasedLine >= 1 && oneBasedLine <= lines.Length ? lines[oneBasedLine - 1] : string.Empty;

    private static string Uri(JsonNode? p) => (string?)p?["textDocument"]?["uri"] ?? string.Empty;

    private Doc? DocOf(JsonNode? p) => docs.TryGetValue(Uri(p), out Doc? d) && !d.TooLong ? d : null;

    private static (int Line, int Col) Pos(JsonNode? p) => ((int)p!["position"]!["line"]! + 1, (int)p["position"]!["character"]! + 1);

    private object? Hover(JsonNode? p)
    {
        if (DocOf(p) is not Doc d)
        {
            return null;
        }

        (int line, int col) = Pos(p);
        AmpleDocument parsed = d.Parse(spec);
        string? text = Queries.HoverAt(parsed, spec, line, col, settingHints);
        if (text is null) return null;
        // the details of a value for the editors of AMPLE (web, Remix): an extra field that other clients ignore
        ValueDetail? detail = Queries.ValueDetailAt(parsed, spec, line, col);
        object? ample = detail is null || detail.Text != text ? null : new { title = detail.Title, rows = detail.Rows.Select(r => new[] { r.Label, r.Value }), play = detail.Play };
        // a block type as fields, so an editor of AMPLE can draw it as a card (Remix); other clients ignore it
        BlockCard? card = Queries.BlockCardAt(parsed, spec, line, col);
        object? ampleBlock = card is null ? null : new
        {
            id = card.Id,
            title = card.Title,
            version = card.Version,
            category = card.Category,
            description = card.Description,
            inputs = card.Inputs,
            outputs = card.Outputs,
            parameters = card.Parameters,
            set = card.Set,
        };
        return new { contents = new { kind = "markdown", value = text }, ample, ampleBlock };
    }

    private object? Definition(JsonNode? p)
    {
        if (DocOf(p) is not Doc d)
        {
            return null;
        }

        (int line, int col) = Pos(p);
        AmpleDocument parsed = d.Parse(spec);
        Location? loc = Queries.FindDefinition(parsed, line, col);
        if (loc is not null) return new { uri = Uri(p), range = Positions.Range(loc) };
        if (TrackerLanguage.DefinitionAt(parsed, line, col) is { File: { } trackerFile } there) return InTrackerFile(p, trackerFile, there.At);
        // the type of a component instance: the declaration in this song, or in the imported file (file is its path in the project)
        if (Queries.ComponentTypeAt(parsed, line, col) is { } component)
        {
            Location at = new(component.HeaderLine + 1, 1, 1 + component.DeclaredName.Length);
            string? file = parsed.ImportedComponents.Contains(component) ? component.Origin : null;
            return new { uri = Uri(p), range = Positions.Range(at), file };
        }

        return null;
    }

    private object[] References(JsonNode? p)
    {
        if (DocOf(p) is not Doc d)
        {
            return [];
        }

        (int line, int col) = Pos(p);
        bool declaration = (bool?)p!["context"]?["includeDeclaration"] ?? true;
        return [.. Queries.FindReferences(d.Parse(spec), line, col).Skip(declaration ? 0 : 1).Select(l => (object)new { uri = Uri(p), range = Positions.Range(l) })];
    }

    private object[] DocumentSymbols(JsonNode? p)
    {
        if (DocOf(p) is not Doc d)
        {
            return [];
        }

        string[] lines = Positions.Lines(d.Text);
        return
        [
            .. Queries.DocumentSymbols(d.Parse(spec)).Select(s => (object)new
            {
                name = s.Name,
                detail = s.Type,
                kind = 19,
                range = Positions.RangeOf(s.Header.Line - 1, 0, s.LastLine - 1, lines[Math.Min(s.LastLine - 1, lines.Length - 1)].Length),
                selectionRange = Positions.Range(s.Header),
            }),
        ];
    }

    private object[] WorkspaceSymbols(string query) =>
    [
        .. docs.Where(kv => !kv.Value.IsTracker).SelectMany(kv => Queries.DocumentSymbols(kv.Value.Parse(spec))
            .Where(s => query.Length == 0 || s.Name.Contains(query, StringComparison.OrdinalIgnoreCase))
            .Select(s => (object)new { name = s.Name, kind = 19, containerName = s.Type, location = new { uri = kv.Key, range = Positions.Range(s.Header) } })),
    ];

    // the blocks, and the expanded pattern { } of a drums block (its body up to the line before its })
    private object[] Folding(JsonNode? p)
    {
        if (DocOf(p) is not Doc d) return [];
        AmpleDocument doc = d.Parse(spec);
        IEnumerable<object> blocks = Queries.DocumentSymbols(doc).Where(s => s.LastLine - 2 >= s.Header.Line - 1)
            .Select(s => (object)new { startLine = s.Header.Line - 1, endLine = s.LastLine - 2, kind = "region" });
        IEnumerable<object> patterns = doc.Blocks.Where(b => b.Type == "drums")
            .SelectMany(b => b.Parameters.Where(x => x.Name == "pattern" && x.EndLine > x.Line + 1))
            .Select(x => (object)new { startLine = x.Line, endLine = x.EndLine - 1, kind = "region" });
        return [.. blocks, .. patterns];
    }

    private object Completion(JsonNode? p)
    {
        if (DocOf(p) is not Doc d)
        {
            return new { isIncomplete = false, items = Array.Empty<object>() };
        }

        (int line, int col) = Pos(p);
        IReadOnlyList<Ample.Language.CompletionItem> items = Queries.CompletionAt(d.Parse(spec), spec, line, col, settingHints, projectFiles?.Invoke());
        return new { isIncomplete = false, items = items.Select(i => i.Replace is null ? Item(i) : Replacing(i, line)).ToArray() };
    }

    private object Item(Ample.Language.CompletionItem c)
    {
        int kind = c.Kind switch { "block-type" => 7, "parameter" => 10, "block" => 6, "output" or "input" or "lane" => 5, "keyword" => 14, "class" => 20, _ => 1 };
        if (c.Kind == "block-type" && spec.Templates.TryGetValue(c.Label, out TemplateSpec? t))
        {
            StringBuilder sb = new();
            sb.Append(c.Label).Append(" ${1:").Append(c.Label).Append("} {\n");
            int n = 2;
            foreach (KeyValuePair<string, string> prm in t.NewLines)
            {
                sb.Append("  ").Append(prm.Key).Append(" ${").Append(n++).Append(':').Append(prm.Value.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("$", "\\$", StringComparison.Ordinal).Replace("}", "\\}", StringComparison.Ordinal)).Append("}\n");
            }

            sb.Append("}$0");
            return new { label = c.Label, kind, detail = c.Detail, insertText = sb.ToString(), insertTextFormat = 2 };
        }

        return c.Insert is null ? (object)new { label = c.Label, kind, detail = c.Detail } : new { label = c.Label, kind, detail = c.Detail, insertText = c.Insert, insertTextFormat = 1 };
    }

    private object? SignatureHelp(JsonNode? p)
    {
        if (DocOf(p) is not Doc d)
        {
            return null;
        }

        (int line, int column) = Pos(p);
        AmpleDocument parsed = d.Parse(spec);
        string[] textLines = Positions.Lines(d.Text);
        string before = string.Join('\n', textLines.Take(Math.Max(0, line - 1))) + (line > 1 ? "\n" : string.Empty) + (line - 1 < textLines.Length ? textLines[line - 1][..Math.Min(Math.Max(0, column - 1), textLines[line - 1].Length)] : string.Empty);
        if (Queries.SignatureAt(parsed, before) is { } call)
        {
            return new
            {
                signatures = new[] { new { label = call.Label, documentation = call.Documentation, parameters = call.Parameters.Select(x => new { label = x }).ToArray() } },
                activeSignature = 0,
                activeParameter = call.Active,
            };
        }

        string written = line - 1 < textLines.Length ? textLines[line - 1] : string.Empty;
        (string Type, string Setting)? at = null;
        if (parsed.Blocks.FirstOrDefault(b => b.Line < line - 1 && (b.CloseLine < 0 || b.CloseLine >= line - 1)) is { } owner)
        {
            at = (owner.Type, written.TrimStart().Split(' ', 2)[0]);
        }
        else if (OneLineBlock.SettingAt(written, column - 1) is { } here)
        {
            at = (spec.TypeOf(here.Word), here.Setting);
        }

        if (at is not { } place || !spec.Templates.TryGetValue(place.Type, out TemplateSpec? t) || t.Parameters.Count == 0)
        {
            return null;
        }

        string[] names = [.. t.Parameters.Keys];
        int active = Math.Max(0, Array.IndexOf(names, place.Setting));
        string label = $"{place.Type}({string.Join(", ", names)})";
        var parameters = names.Select(n => new { label = n, documentation = $"default {t.Parameters[n]}" }).ToArray();
        return new
        {
            signatures = new[] { new { label, documentation = t.Description, parameters, activeParameter = active } },
            activeSignature = 0,
            activeParameter = active,
        };
    }

    private object[] Formatting(JsonNode? p)
    {
        if (DocOf(p) is not Doc d)
        {
            return [];
        }

        // The formatter works on whole songs, so a range request formats the whole document too.
        string formatted = Formatter.Format(d.Text, spec);
        return formatted == d.Text ? [] : [new { range = Positions.Whole(d.Text), newText = formatted }];
    }

    private (string Name, Location Header)? SymbolAt(Doc d, int line, int col)
    {
        AmpleDocument parsed = d.Parse(spec);
        IReadOnlyList<Location> refs = Queries.FindReferences(parsed, line, col);
        if (refs.Count == 0 || !refs.Any(r => r.Line == line && col >= r.Col && col <= r.EndCol))
        {
            return null;
        }

        Location? def = Queries.FindDefinition(parsed, line, col);
        DocumentSymbol? sym = def is null ? null : Queries.DocumentSymbols(parsed).FirstOrDefault(s => s.Header == def);
        return sym is null ? null : (sym.Name, refs.First(r => r.Line == line && col >= r.Col && col <= r.EndCol));
    }

    private object? PrepareRename(JsonNode? p)
    {
        if (DocOf(p) is not Doc d)
        {
            return null;
        }

        (int line, int col) = Pos(p);
        if (Queries.HelperAt(d.Parse(spec), line, col) is { } helper)
        {
            Location word = Queries.HelperOccurrences(d.Parse(spec), helper).FirstOrDefault(l => l.Line == line && col >= l.Col && col <= l.EndCol) ?? Queries.HelperDeclaration(d.Parse(spec), helper);
            return new { range = Positions.Range(word), placeholder = helper.Name };
        }

        if (TrackerLanguage.NameAt(d.Parse(spec), line, col) is { } inTracker) return new { range = Positions.Range(inTracker.At), placeholder = inTracker.Name };
        (string Name, Location Header)? at = SymbolAt(d, line, col);
        return at is null ? null : new { range = Positions.Range(at.Value.Header), placeholder = at.Value.Name };
    }

    private object? Rename(JsonNode? p)
    {
        if (DocOf(p) is not Doc d)
        {
            return null;
        }

        (int line, int col) = Pos(p);
        if (Queries.HelperAt(d.Parse(spec), line, col) is { } helper)
        {
            EditResult renamed = Edits.RenameHelper(d.Parse(spec), helper.Name, (string?)p!["newName"] ?? string.Empty);
            return renamed.Ok ? new { changes = new Dictionary<string, object[]> { [Uri(p)] = [.. renamed.Edits.Select(Positions.Edit)] } } : throw new InvalidOperationException(renamed.Error);
        }

        if (TrackerLanguage.Rename(d.Parse(spec), line, col, (string?)p!["newName"] ?? string.Empty) is { } inTracker) return Renamed(p, inTracker);
        (string Name, Location Header)? at = SymbolAt(d, line, col);
        if (at is null)
        {
            throw new InvalidOperationException("There is no block name at this position.");
        }

        EditResult r = Edits.RenameBlock(d.Parse(spec), at.Value.Name, (string?)p!["newName"] ?? string.Empty, spec);
        return r.Ok ? new { changes = new Dictionary<string, object[]> { [Uri(p)] = [.. r.Edits.Select(Positions.Edit)] } } : throw new InvalidOperationException(r.Error);
    }

    private object[] CodeActions(JsonNode? p)
    {
        if (DocOf(p) is not Doc d)
        {
            return [];
        }

        string uri = Uri(p);
        AmpleDocument parsed = d.Parse(spec);
        int startLine = (int)p!["range"]!["start"]!["line"]! + 1, endLine = (int)p["range"]!["end"]!["line"]! + 1;
        List<object> actions = [];
        List<Ample.Language.Diagnostic> fixable = [.. parsed.Diagnostics.Where(x => x.Fix is not null)];
        string[] lines = Positions.Lines(d.Text);
        object FixEdit(Fix f)
        {
            string lt = LineText(lines, f.Line);
            int endLine = f.EndLine > f.Line ? f.EndLine : f.Line;
            string endText = endLine == f.Line ? lt : LineText(lines, endLine);
            return new { range = Positions.RangeOf(f.Line - 1, Positions.CodePointsToUtf16(lt, f.Col - 1), endLine - 1, Positions.CodePointsToUtf16(endText, f.EndCol - 1)), newText = f.Text };
        }

        foreach (Ample.Language.Diagnostic x in fixable.Where(x => x.Line >= startLine && x.Line <= endLine))
        {
            // each fix of the problem is its own action with its own edit; data.autofix marks a safe fix (the editors list more than one under
            // "Auto fixes available (N)"), a risky one is a suggestion
            var about = new[] { new { code = x.Code, message = x.Message, range = Positions.RangeOf(x.Line - 1, 0, x.Line - 1, 0) } };
            var first = new { changes = new Dictionary<string, object[]> { [uri] = [FixEdit(x.Fix!)] } };
            actions.Add(new { title = x.Fix!.Label, kind = "quickfix", isPreferred = !x.Fix.Risky, diagnostics = about, edit = first, data = new { autofix = !x.Fix.Risky } });
            foreach (Fix other in x.Alternatives ?? [])
            {
                var edit = new { changes = new Dictionary<string, object[]> { [uri] = [FixEdit(other)] } };
                actions.Add(new { title = other.Label, kind = "quickfix", isPreferred = false, diagnostics = about, edit, data = new { autofix = !other.Risky } });
            }
        }

        // the line actions of the caret's line (expand or collapse notes, split a line): the same list as the native Studio (LineActions)
        foreach (LineAction a in LineActions.At(d.Text, startLine - 1))
        {
            int lastLength = a.LastLine < lines.Length ? lines[a.LastLine].TrimEnd('\r').Length : 0;
            var replace = new { range = Positions.RangeOf(a.FirstLine, 0, a.LastLine, lastLength), newText = string.Join('\n', a.NewLines) };
            var data = new { id = a.Id, items = a.Items, question = a.Question };
            actions.Add(new { title = a.Title, kind = "refactor.rewrite", data, edit = new { changes = new Dictionary<string, object[]> { [uri] = [replace] } } });
        }

        List<Fix> safe = [.. fixable.Where(x => !x.Fix!.Risky).Select(x => x.Fix!).OrderBy(f => f.Line).ThenBy(f => f.Col)];
        List<Fix> chosen = [];
        foreach (Fix f in safe.Where(f => !chosen.Any(c => c.Line == f.Line && f.Col < c.EndCol && c.Col < f.EndCol)))
        {
            chosen.Add(f);
        }

        if (chosen.Count > 0)
        {
            actions.Add(new { title = $"Fix all ({chosen.Count})", kind = "source.fixAll", edit = new { changes = new Dictionary<string, object[]> { [uri] = [.. chosen.Select(FixEdit)] } } });
        }

        int startCol = (int)p["range"]!["start"]!["character"]! + 1;
        EditResult callBake = Edits.BakeCallSite(parsed, startLine, startCol, parsed.ParsedAt);
        if (callBake.Ok && callBake.Edits.Count > 0)
        {
            actions.Add(new { title = "Bake this call (" + callBake.Edits[0].NewText + ")", kind = "refactor", edit = new { changes = new Dictionary<string, object[]> { [uri] = [.. callBake.Edits.Select(Positions.Edit)] } } });
        }

        BlockNode? block = parsed.Blocks.FirstOrDefault(b => b.Line + 1 >= startLine && b.Line + 1 <= endLine && !b.Skipped);
        if (block is not null)
        {
            foreach ((string flag, string title, bool dynamicOnly) in new[] { ("bake", $"Bake \"{block.Name}\" (freeze the result into the project)", true), ("lock", $"Lock \"{block.Name}\" (freeze its parameters)", false) })
            {
                bool dyn = spec.Templates.TryGetValue(block.Type, out TemplateSpec? t) && t.Dynamic;
                EditResult r = Edits.AddFlag(parsed, block.Name, flag);
                if (r.Ok && r.Edits.Count > 0 && (!dynamicOnly || dyn))
                {
                    actions.Add(new { title, kind = "refactor", edit = new { changes = new Dictionary<string, object[]> { [uri] = [.. r.Edits.Select(Positions.Edit)] } } });
                }
            }
        }

        // the synth on this line can become one with sections; the editor asks first. Lite has the button of the window only here
        if (block is not null && SynthSectionEdits.Action(d.Text, new SongEditContext(spec, t => new Doc(t, 0, parseOptions).Parse(spec), noteOptions), parsed, block) is { } sections)
        {
            var replace = new
            {
                range = Positions.RangeOf(sections.FirstLine, 0, sections.LastLine, sections.LastLine < lines.Length
                ? lines[sections.LastLine].TrimEnd('\r').Length : 0),
                newText = string.Join('\n', sections.NewLines)
            };
            actions.Add(new
            {
                title = sections.Title,
                kind = "refactor.rewrite",
                data = new { id = sections.Id, items = sections.Items, question = sections.Question, go = "Make it" },
                edit = new { changes = new Dictionary<string, object[]> { [uri] = [replace] } }
            });
        }

        actions.AddRange(TrackerActions(uri, d, parsed, startLine, endLine));
        return [.. actions];
    }

    private int[] SemanticData(JsonNode? p, JsonNode? range)
    {
        if (DocOf(p) is not Doc d)
        {
            return [];
        }

        IEnumerable<(int Line, int Start, int Length, int Type, int Mods)> tokens = SemanticTokens.Compute(d.Parse(spec));
        if (range is not null)
        {
            int a = (int)range["start"]!["line"]!, b = (int)range["end"]!["line"]!;
            tokens = tokens.Where(t => t.Line >= a && t.Line <= b);
        }

        return SemanticTokens.Encode(tokens);
    }

    private object[] InlayHints(JsonNode? p)
    {
        if (DocOf(p) is not Doc d)
        {
            return [];
        }

        AmpleDocument parsed = d.Parse(spec);
        string[] lines = Positions.Lines(d.Text);
        int a = (int?)p!["range"]?["start"]?["line"] ?? 0, b = (int?)p["range"]?["end"]?["line"] ?? int.MaxValue;
        List<object> hints = [];
        foreach (BlockNode block in parsed.Blocks.Where(x => !x.Skipped))
        {
            foreach (FromLine f in block.Froms.Where(x => x.Line >= a && x.Line <= b && x.Line < lines.Length))
            {
                BlockNode? src = parsed.Blocks.FirstOrDefault(x => x.Name == f.Block);
                string? type = src is not null && spec.Templates.TryGetValue(src.Type, out TemplateSpec? t) ? t.Outputs.FirstOrDefault(o => o.Name == f.Output)?.Type : null;
                if (type is null)
                {
                    continue;
                }

                string line = lines[f.Line];
                int hash = line.IndexOf('#', StringComparison.Ordinal);
                int end = (hash < 0 ? line : line[..hash]).TrimEnd().Length;
                hints.Add(new { position = new { line = f.Line, character = end }, label = $" : {type}", kind = 1, paddingLeft = true });
            }
        }

        return [.. hints];
    }

    private object[] SelectionRanges(JsonNode? p)
    {
        if (DocOf(p) is not Doc d)
        {
            return [];
        }

        string[] lines = Positions.Lines(d.Text);
        AmpleDocument parsed = d.Parse(spec);
        List<object> result = [];
        foreach (JsonNode? pos in p!["positions"]!.AsArray())
        {
            int line = (int)pos!["line"]!, ch = (int)pos["character"]!;
            string lt = line < lines.Length ? lines[line] : string.Empty;
            ch = Math.Clamp(ch, 0, lt.Length);
            int s = ch, e = ch;
            while (s > 0 && (char.IsLetterOrDigit(lt[s - 1]) || lt[s - 1] is '_' or '-'))
            {
                s--;
            }

            while (e < lt.Length && (char.IsLetterOrDigit(lt[e]) || lt[e] is '_' or '-'))
            {
                e++;
            }

            object node = new { range = Positions.RangeOf(0, 0, lines.Length - 1, lines[^1].Length) };
            BlockNode? b = parsed.Blocks.FirstOrDefault(x => x.Line <= line && (x.CloseLine < 0 ? x.Line == line : x.CloseLine >= line));
            if (b is not null)
            {
                int close = b.CloseLine < 0 ? b.Line : b.CloseLine;
                node = new { range = Positions.RangeOf(b.Line, 0, close, lines[Math.Min(close, lines.Length - 1)].Length), parent = node };
            }

            int indent = lt.Length - lt.TrimStart().Length;
            node = new { range = Positions.RangeOf(line, indent, line, lt.TrimEnd().Length), parent = node };
            if (e > s)
            {
                node = new { range = Positions.RangeOf(line, s, line, e), parent = node };
            }

            result.Add(node);
        }

        return [.. result];
    }

    private sealed class Doc(string text, int version, Func<string, ParseOptions>? parseOptions)
    {
        private AmpleDocument? parsed;

        public string Text { get; private set; } = text;

        /// <summary>Gets whether the host does not check this document (<see cref="LspHostLimits"/>); its text is empty then.</summary>
        public bool TooLong { get; init; }

        public int Version { get; private set; } = version;

        /// <summary>Gets a value indicating whether the document is a tracker text and not a song.</summary>
        public bool IsTracker { get; init; }

        public AmpleDocument Parse(SpecData spec) => Parse(spec, CancellationToken.None);

        // a parse that was stopped leaves nothing behind: the next one starts again
        public AmpleDocument Parse(SpecData spec, CancellationToken token)
        {
            if (parsed is { } made) return made;
            ParseOptions options = parseOptions?.Invoke(Text) ?? ParseOptions.Editor;
            options.Cancel = token;
            return parsed = Parser.Parse(Text, spec, options);
        }

        public void Set(string text, int version)
        {
            Text = text;
            Version = version;
            parsed = null;
        }
    }
}
