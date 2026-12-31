using System.Text.Json;
using Ample.Audio.IO;
using Ample.Core.Abstractions;
using Ample.Engine.Control;
using Ample.Language;
using Ample.Storage.BlackBox;
using Microsoft.AspNetCore.Http;
using static Ample.Server.Routes;

namespace Ample.Server;

/// <summary>
/// The document routes (#2544): open, parse, the saved text, the file on disk, a conflict answer, the expanded graph (step 1); new text, graph edits,
/// layouts, save, revert and save as (step 2); the working copy of other text files, the tab row state, bake clock as and the inputs
/// (step 3). Routes.Declare keeps
/// their registrations (the catalogue and openapi.json are made from those) and calls these handlers.
/// </summary>
internal static class DocumentsApi
{
    /// <summary>Parses text that is not open (an older state read with peek) as a document view, without opening or changing anything. (POST /api/doc/parse)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> Parse(ProjectSession s, HttpContext c)
    {
        JsonElement b = await Body(c);
        string text = Str(b, "text");
        DocSession temp = new(Opt(b, "path") ?? "peek", text);
        // a state of the history is read with the files of that state: its own dependencies, and nothing of the project as it is now (issue 150)
        if (Opt(b, "ref") is { Length: > 0 } reference)
        {
            IReadOnlyDictionary<string, string> files = await s.History.PeekAsync(reference, c.RequestAborted);
            return Ok(DocView(temp, s.ParseSnapshot(temp, files), s));
        }

        return Ok(DocView(temp, s.Parse(temp, c.RequestAborted), s));
    }

    /// <summary>Opens a song: text, version, diagnostics and blocks (a file changed on disk is reloaded or merged first). (GET /api/doc)</summary>
    /// <param name="s">The project.</param>
    /// <param name="events">The event bus of the studio.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> Open(ProjectSession s, EventBus events, HttpContext c)
    {
        DocSession d = await s.DocAsync(c.Request.Query["path"].ToString(), c.RequestAborted);
        ProjectSession.DiskSync sync = await s.SyncDiskAsync(d, c.RequestAborted);
        if (sync.State is "reloaded" or "merged")
        {
            events.Publish("doc.changed", new { d.Path, d.Version });
        }

        return Ok(DocView(d, s.Parse(d, c.RequestAborted), s));
    }

    /// <summary>The saved text of a song next to its working copy. (GET /api/doc/saved)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> Saved(ProjectSession s, HttpContext c)
    {
        DocSession d = await s.DocAsync(WorkingPath(c.Request.Query["path"].ToString()), c.RequestAborted);
        return Ok(new { path = d.Path, saved = d.Saved, dirty = d.Text != d.Saved });
    }

    /// <summary>Compares the working copy of a song with its file on disk; a conflict lists its regions. (GET /api/doc/disk)</summary>
    /// <param name="s">The project.</param>
    /// <param name="events">The event bus of the studio.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> Disk(ProjectSession s, EventBus events, HttpContext c)
    {
        DocSession d = await s.DocAsync(c.Request.Query["path"].ToString(), c.RequestAborted);
        ProjectSession.DiskSync sync = await s.SyncDiskAsync(d, c.RequestAborted);
        if (sync.State is "reloaded" or "merged")
        {
            events.Publish("doc.changed", new { d.Path, d.Version });
        }

        object[] regions = sync.State != "conflict"
            ? []
            : [.. AiDiff.Regions(d.Saved, d.Text, sync.DiskText!)
                .Select(r => r.Conflict ? (object)new { conflict = true, @base = r.Base, mine = r.Mine, theirs = r.Theirs } : new { conflict = false, common = r.Common })];
        return Ok(new { state = sync.State, version = d.Version, diskSha = sync.DiskText is null ? null : ProjectSession.DiskSha(sync.DiskText), regions });
    }

    /// <summary>Answers a conflict between the working copy and the file on disk with the composed text. (POST /api/doc/resolve)</summary>
    /// <param name="s">The project.</param>
    /// <param name="events">The event bus of the studio.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> Resolve(ProjectSession s, EventBus events, HttpContext c)
    {
        JsonElement b = await Body(c);
        DocSession d = await s.DocAsync(Str(b, "path"), c.RequestAborted);
        Check(d, b);
        await s.ResolveDiskAsync(d, Str(b, "text"), Str(b, "diskSha"), b.GetProperty("baseVersion").GetInt32(), c.RequestAborted);   // Check above has seen that it is there
        events.Publish("doc.changed", new { d.Path, d.Version });
        return Ok(DocView(d, s.Parse(d, c.RequestAborted), s));
    }

    /// <summary>The module-expanded graph of a song, without changing it. (GET /api/doc/expanded)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> Expanded(ProjectSession s, HttpContext c)
    {
        DocSession d = await s.DocAsync(c.Request.Query["path"].ToString(), c.RequestAborted);
        return Ok(DocView(d, s.ParseExpanded(d, c.RequestAborted), s));
    }

    /// <summary>Applies new text to the working copy (not saved), with optimistic concurrency by version. (PUT /api/doc)</summary>
    /// <param name="s">The project.</param>
    /// <param name="events">The event bus of the studio (null in the catalogue run).</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> Change(ProjectSession s, EventBus? events, HttpContext c)
    {
        JsonElement b = await Body(c);
        DocSession d = await s.DocAsync(Str(b, "path"), c.RequestAborted);
        string text = Str(b, "text");
        ChangeDoc(d, b, versionRequired: true, basis: null, _ =>
        {
            // the last thing that can refuse: after it the text is put into the document and the version is counted, and neither can fail
            s.PasteFiles.Write(Opt(b, "paste"), new(PasteMadeFor.Name(false, d.Path), d.Version, text), s.Root, s.Clock.UtcNow, c.RequestAborted);
            return text;
        }, events);
        return Ok(DocView(d, s.Parse(d, c.RequestAborted), s));
    }

    /// <summary>Applies one graph edit as a text edit. (POST /api/doc/edit)</summary>
    /// <param name="s">The project.</param>
    /// <param name="events">The event bus of the studio (null in the catalogue run).</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> Edit(ProjectSession s, EventBus? events, HttpContext c)
    {
        JsonElement b = await Body(c);
        DocSession d = await s.DocAsync(Str(b, "path"), c.RequestAborted);
        Check(d, b);
        AmpleDocument parsed = s.Parse(d, c.RequestAborted);
        JsonElement op = b.GetProperty("op");
        EditResult result = RunDocEdit(s, parsed, b, op);
        if (!result.Ok)
        {
            throw new AmpleException("AMP5286", result.Error!);
        }

        ChangeDoc(d, b, versionRequired: true, basis: parsed.Text, text => AfterBake(s, op, Edits.Apply(text, result.Edits)), events);
        return Ok(DocView(d, s.Parse(d, c.RequestAborted), s));
    }

    /// <summary>Applies a list of graph edits to one version of the text, all of them or none. (POST /api/doc/edits)</summary>
    /// <param name="s">The project.</param>
    /// <param name="events">The event bus of the studio (null in the catalogue run).</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> EditAll(ProjectSession s, EventBus? events, HttpContext c)
    {
        JsonElement b = await Body(c);
        DocSession d = await s.DocAsync(Str(b, "path"), c.RequestAborted);
        Check(d, b);
        string text = d.Text;
        int index = 0;
        foreach (JsonElement op in b.GetProperty("ops").EnumerateArray())
        {
            index++;
            AmpleDocument step = Parser.Parse(text, s.Spec);
            EditResult result = RunDocEdit(s, step, b, op);
            if (!result.Ok)
            {
                throw new AmpleException("AMP5286", $"Edit {index} of the list was refused, so nothing changed: {result.Error}");
            }

            text = AfterBake(s, op, Edits.Apply(text, result.Edits));
        }

        lock (d)
        {
            Check(d, b);
            if (!string.Equals(d.Text, text, StringComparison.Ordinal))
            {
                d.Text = text;
                d.Version++;
            }
        }

        events!.Publish("doc.changed", new { d.Path, d.Version });
        return Ok(DocView(d, s.Parse(d, c.RequestAborted), s));
    }

    /// <summary>Sets the place of many blocks in one request. (POST /api/doc/layouts)</summary>
    /// <param name="s">The project.</param>
    /// <param name="events">The event bus of the studio (null in the catalogue run).</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> Layouts(ProjectSession s, EventBus? events, HttpContext c)
    {
        JsonElement b = await Body(c);
        DocSession d = await s.DocAsync(Str(b, "path"), c.RequestAborted);
        Check(d, b);
        AmpleDocument parsed = s.Parse(d, c.RequestAborted);
        List<(string, int, int)> places = [.. b.GetProperty("items").EnumerateArray().Select(i => (Str(i, "block"), i.GetProperty("x").GetInt32(), i.GetProperty("y").GetInt32()))];
        EditResult result = Edits.SetLayouts(parsed, places);
        if (!result.Ok)
        {
            throw new AmpleException("AMP5286", result.Error!);
        }

        ChangeDoc(d, b, versionRequired: true, basis: parsed.Text, text => Edits.Apply(text, result.Edits), events);
        return Ok(DocView(d, s.Parse(d, c.RequestAborted), s));
    }

    /// <summary>Writes the working copy to the file through the command bus. (POST /api/doc/save)</summary>
    /// <param name="s">The project.</param>
    /// <param name="events">The event bus of the studio (null in the catalogue run).</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> Save(ProjectSession s, EventBus? events, HttpContext c)
    {
        JsonElement b = Obj(await Body(c));
        DocSession d = await s.DocAsync(Str(b, "path"), c.RequestAborted);
        ProjectSession.DiskSync sync = await s.SyncDiskAsync(d, c.RequestAborted);
        if (sync.State == "conflict")
        {
            throw new AmpleException(
                "AMP5307",
                "The file changed on disk and your working copy changed the same place: nothing was saved. "
                + "Choose per difference (GET /api/doc/disk, then POST /api/doc/resolve), then save again.");
        }

        if (sync.State is "reloaded" or "merged")
        {
            events!.Publish("doc.changed", new { d.Path, d.Version });
        }

        bool quiet = b.TryGetProperty("suppressCheckpoint", out JsonElement suppress) && suppress.ValueKind == JsonValueKind.True;
        await s.AutoCheckpoint!.SaveAsync(d, "Saved", quiet, c.RequestAborted);
        object view = DocView(d, s.Parse(d, c.RequestAborted), s);
        // saved, with something to say beside it for as long as it holds: the page shows it at its save line, whoever asked for the save
        return Ok(s.AutoCheckpoint.WithWarning(view, quiet));
    }

    /// <summary>Throws the changes of the working copy away: the song goes back to the saved text. (POST /api/doc/revert)</summary>
    /// <param name="s">The project.</param>
    /// <param name="events">The event bus of the studio (null in the catalogue run).</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> Revert(ProjectSession s, EventBus? events, HttpContext c)
    {
        JsonElement b = await Body(c);
        DocSession d = await s.DocAsync(Str(b, "path"), c.RequestAborted);
        // a new version, so a tab that still holds the thrown-away text cannot write it back (#2533)
        ChangeDoc(d, b, versionRequired: false, basis: null, _ => d.Saved, events);
        return Ok(DocView(d, s.Parse(d, c.RequestAborted), s));
    }

    /// <summary>Writes the working copy of a song to a new song file of the project. (POST /api/doc/save-as)</summary>
    /// <param name="s">The project.</param>
    /// <param name="events">The event bus of the studio (null in the catalogue run).</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> SaveAs(ProjectSession s, EventBus? events, HttpContext c)
    {
        JsonElement b = await Body(c);
        DocSession d = await s.DocAsync(Str(b, "path"), c.RequestAborted);
        string name = Str(b, "name").Trim();
        if (name.Length == 0 || name.Any(ch => !(char.IsAsciiLetterOrDigit(ch) || ch is '_' or '-')))
        {
            throw new AmpleException("AMP5285", "A song name is letters, digits, _ and - only.");
        }

        // a folder the person chose (the first save of a new song), or the folder of the song
        string folder = Opt(b, "folder") is { Length: > 0 } chosen
            ? WorkingPath(chosen)
            : System.IO.Path.GetDirectoryName(d.Path)?.Replace('\\', '/') ?? string.Empty;
        string rel = (folder.Length == 0 ? name : folder + "/" + name) + ".amplet";
        if (File.Exists(ProjectPath.Resolve(s.Fs, s.Root, rel))) throw new AmpleException("AMP5285", $"There is already a song called {rel}.");
        await s.Bus.ExecuteAsync(new WriteFileCommand(rel, d.Text), c.RequestAborted);
        events!.Publish("files.changed", new { paths = new[] { rel } });
        return Ok(new { path = rel });
    }

    /// <summary>The working copy of a text file that is not a song. (GET /api/wc)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> WorkingCopy(ProjectSession s, HttpContext c)
    {
        string path = c.Request.Query["path"].ToString();
        if (path.Length == 0) return Ok(new { dirty = s.Texts.Dirty().Concat(s.DirtyDocs()).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase) });
        (string text, string saved, long version, bool dirty) = s.Texts.Get(WorkingPath(path));
        return await Task.FromResult(Ok(new { path, text, saved, version, dirty }));
    }

    /// <summary>Sets the working copy of a text file that is not a song. (PUT /api/wc)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> SetWorkingCopy(ProjectSession s, HttpContext c)
    {
        JsonElement b = await Body(c);
        string path = WorkingPath(Str(b, "path"));
        // the version the text was made for is required, as for a song (#2729): a stale write is refused with AMP5280
        string? fileText = b.TryGetProperty("fileText", out JsonElement file) && file.ValueKind == JsonValueKind.String ? file.GetString() : null;
        (long version, bool dirty, string saved) = s.Texts.Set(path, Str(b, "text"), BaseVersion(b), fileText);
        return await Task.FromResult(Ok(new { path, version, dirty, saved }));
    }

    // -1, a version that no working copy has, when it is missing or no whole number
    private static long BaseVersion(JsonElement body) =>
        body.TryGetProperty("baseVersion", out JsonElement given) && given.ValueKind == JsonValueKind.Number && given.TryGetInt64(out long read) ? read : -1;

    /// <summary>Writes the working copy of a text file to the file. (POST /api/wc/save)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> SaveWorkingCopy(ProjectSession s, HttpContext c)
    {
        JsonElement body = await Body(c);
        string path = WorkingPath(Str(body, "path"));
        bool suppress = body.TryGetProperty("suppressCheckpoint", out JsonElement quiet) && quiet.ValueKind == JsonValueKind.True;
        await s.AutoCheckpoint!.SaveTextAsync(path, "Saved", suppress, c.RequestAborted);
        (string text, string saved, long version, bool dirty) = s.Texts.Get(path);
        return Ok(s.AutoCheckpoint.WithWarning(new { path, version, dirty, saved }, suppress));
    }

    /// <summary>Throws the unsaved changes of a text file away. (POST /api/wc/revert)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> RevertWorkingCopy(ProjectSession s, HttpContext c)
    {
        JsonElement b = await Body(c);
        string path = WorkingPath(Str(b, "path"));
        // without a version: a person throws away whatever is there. A program that tidies up says which version it looked at
        (string text, long version) = s.Texts.Revert(path, b.TryGetProperty("baseVersion", out _) ? BaseVersion(b) : null);
        return await Task.FromResult(Ok(new { path, text, version, dirty = false }));
    }

    /// <summary>The state of open files for the tab row. (GET /api/tabs/state)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> TabsState(ProjectSession s, HttpContext c)
    {
        List<object> items = [];
        foreach (string raw in c.Request.Query["paths"].Select(p => p ?? string.Empty).Where(p => p.Length > 0).Take(200))
        {
            string path = WorkingPath(raw);
            bool exists = File.Exists(ProjectPath.Resolve(s.Fs, s.Root, path));
            if (path.EndsWith(".amplet", StringComparison.OrdinalIgnoreCase) && exists)
            {
                DocSession d = await s.DocAsync(path, c.RequestAborted);
                AmpleDocument parsed = s.Parse(d, c.RequestAborted);
                items.Add(new
                {
                    path,
                    exists,
                    dirty = d.Text != d.Saved,
                    errors = parsed.Diagnostics.Count(x => x.Severity == Severity.Error),
                    warnings = parsed.Diagnostics.Count(x => x.Severity == Severity.Warning),
                    graphBroken = DiagnosticKinds.GraphBroken(parsed),
                });
            }
            else items.Add(new { path, exists, dirty = s.Texts.Read(path) is not null, errors = 0, warnings = 0, graphBroken = false });
        }

        return Ok(new { items });
    }

    /// <summary>Bakes the clock values of the last build into a new song file. (POST /api/doc/bake-clock-as)</summary>
    /// <param name="s">The project.</param>
    /// <param name="events">The event bus of the studio (null in the catalogue run).</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> BakeClockAs(ProjectSession s, EventBus? events, HttpContext c)
    {
        JsonElement b = await Body(c);
        DocSession d = await s.DocAsync(Str(b, "path"), c.RequestAborted);
        string name = Str(b, "name").Trim();
        if (name.Length == 0 || name.Any(ch => !(char.IsAsciiLetterOrDigit(ch) || ch is '_' or '-')))
        {
            throw new AmpleException("AMP5285", "A song name is letters, digits, _ and - only.");
        }

        string folder = System.IO.Path.GetDirectoryName(d.Path)?.Replace('\\', '/') ?? string.Empty;
        string rel = (folder.Length == 0 ? name : folder + "/" + name) + ".amplet";
        if (File.Exists(ProjectPath.Resolve(s.Fs, s.Root, rel))) throw new AmpleException("AMP5285", $"There is already a song called {rel}.");
        AmpleDocument parsed = s.Parse(d, c.RequestAborted);
        EditResult result = Edits.BakeDynamicHelpers(parsed, s.LastBuildAt.TryGetValue(Str(b, "path"), out DateTime builtAt) ? builtAt : parsed.ParsedAt, Opt(b, "block"));
        if (!result.Ok) throw new AmpleException("AMP5285", result.Error!);
        await s.Bus.ExecuteAsync(new WriteFileCommand(rel, Edits.Apply(d.Text, result.Edits)), c.RequestAborted);
        events!.Publish("files.changed", new { paths = new[] { rel } });
        return Ok(new { path = rel, summary = result.Summary });
    }

    /// <summary>The files each block reads while it builds. (GET /api/doc/inputs)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> Inputs(ProjectSession s, HttpContext c)
    {
        AmpleDocument doc = s.ParseExpanded(await s.DocAsync(c.Request.Query["path"].ToString(), c.RequestAborted), c.RequestAborted);
        Dictionary<string, string> blocks = new(StringComparer.Ordinal);
        foreach (BlockNode b in doc.Blocks.Where(b => !b.Skipped))
        {
            IReadOnlyList<string> files = Ample.Audio.Engine.BlockFiles.Of(s.Root, null, doc, b, null, s.Spec, c.RequestAborted);
            if (files.Count > 0)
            {
                byte[] stamp = System.Text.Encoding.UTF8.GetBytes(Ample.Audio.Engine.BlockFiles.Stamp(files));
                blocks[b.Name] = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(stamp));
            }
        }

        string all = string.Join('\n', blocks.OrderBy(x => x.Key, StringComparer.Ordinal).Select(x => x.Key + "=" + x.Value));
        ControlService control = s.NewControl(doc, await s.RenderersAsync(c.RequestAborted));
        string[] followsMaster = [.. doc.Blocks.Where(b => !b.Skipped && Ample.Engine.Engine.BuildEngine.FollowsMasterSeed(b, control.SeedFor(b.Name) is not null)).Select(b => b.Name)];
        return Ok(new { hash = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(all))), blocks, followsMaster });
    }

    /// <summary>The route /api/templates. (GET /api/templates)</summary>
    /// <param name="s">The project.</param>
    /// <returns>The answer.</returns>
    internal static IResult Templates(ProjectSession s)
    {
        Dictionary<string, string> categories = [];
        // the sections of a template as its file writes them: the web editors and the browser twins of synth 2.0, sampler 2.0 and the effects read them
        Dictionary<string, JsonElement> sections = [];
        string dir = Path.Combine(s.AmpleRoot, "spec", "templates");
        if (Directory.Exists(dir))
        {
            foreach (string file in Directory.GetFiles(dir, "*.json"))
            {
                using JsonDocument t = JsonDocument.Parse(File.ReadAllText(file));
                if (t.RootElement.TryGetProperty("id", out JsonElement id) && t.RootElement.TryGetProperty("category", out JsonElement cat))
                {
                    categories[id.GetString()!] = cat.GetString()!;
                }

                if (id.ValueKind == JsonValueKind.String && t.RootElement.TryGetProperty("sections", out JsonElement list) && list.ValueKind == JsonValueKind.Array)
                {
                    sections[id.GetString()!] = list.Clone();
                }
            }
        }

        return Ok(new
        {
            version = s.Spec.Version,
            templates = s.Spec.Templates.Values.OrderBy(t => t.Id, StringComparer.Ordinal).Select(t => new
            {
                t.Id,
                t.Title,
                category = categories.GetValueOrDefault(t.Id, "Other"),
                t.Class,
                t.Version,
                t.Dynamic,
                t.Plugin,
                t.Description,
                inputs = t.Inputs,
                controlInputs = t.ControlInputs,
                outputs = t.Outputs,
                parameters = t.ParameterSpecs.Values.OrderBy(p => p.Name, StringComparer.Ordinal).Select(p => (object)new
                {
                    p.Name,
                    p.Label,
                    p.Type,
                    @default = p.Default,
                    documentation = p.Documentation,
                    p.ModalEditor,
                    p.Multiline,
                    p.Kind,
                    p.Options,
                    p.Min,
                    p.Max,
                    p.Step,
                    p.Unit,
                    p.Units,
                    p.Placeholder,
                    p.Accept,
                    p.Count,
                    p.Automatable,
                    p.Follows,
                    p.Group,
                }).Concat(CurveCallsParameter(t, sections.ContainsKey(t.Id))),
                sections = sections.TryGetValue(t.Id, out JsonElement own) ? own : (JsonElement?)null,
            }),
        });
    }

    // curve-calls is no parameter of a template file: any block that can take a curve may say it (AMP2119 checks the word). The completion and the docs of the editors list it from here
    private static IEnumerable<object> CurveCallsParameter(TemplateSpec t, bool hasSections)
    {
        if (!hasSections && !t.ParameterSpecs.Values.Any(p => CurveParameters.IsParameter(t.Id, p.Name))) yield break;
        yield return new
        {
            Name = CurveCalls.Parameter,
            Label = "Curve calls",
            Type = "text",
            Default = (string?)null,
            Documentation = "Keeps the reading of ample 3 for a curve written with a space before its bracket (gain auto (1:-3, 5:-6)): ample 3 played it as no curve, ample 4 reads it as a curve. "
                + "The one word is " + CurveCalls.Legacy + "; remove the line to read the call as a curve.",
            Kind = "choice",
            Options = new[] { CurveCalls.Legacy },
        };
    }

    /// <summary>The route /api/docs. (GET /api/docs)</summary>
    /// <param name="s">The project.</param>
    /// <returns>The answer.</returns>
    internal static IResult SongList(ProjectSession s)
    {
        return Ok(SongFiles(s.Root).Select(f => Path.GetRelativePath(s.Root, f).Replace('\\', '/')).Where(IsOpenable).Order(StringComparer.Ordinal));
    }

    /// <summary>Whether a song of the list can be opened: a name with a character the project paths refuse (<c>Why?.amplet</c> on Linux) is left out, or the first such
    /// name of the list left the web Studio empty (security finding 252).</summary>
    /// <param name="relative">The path of the song, relative to the project.</param>
    internal static bool IsOpenable(string relative)
    {
        try
        {
            ProjectPath.Resolve(Path.GetTempPath(), relative);   // security-ok: only the name is judged here, no file is opened
            return true;
        }
        catch (AmpleException)
        {
            return false;
        }
    }

    /// <summary>The route /api/diagnostics/session. (GET /api/diagnostics/session)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> GetDiagnosticsSession(ProjectSession s, HttpContext c)
    {
        return await Task.FromResult(Ok(new { values = s.ObservationSession }));
    }

    /// <summary>The route /api/diagnostics/session. (PUT /api/diagnostics/session)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> PutDiagnosticsSession(ProjectSession s, HttpContext c)
    {
        JsonElement b = await Body(c);
        Dictionary<string, string> values = new(StringComparer.Ordinal);
        if (b.TryGetProperty("values", out JsonElement given) && given.ValueKind == JsonValueKind.Object)
        {
            foreach (JsonProperty p in given.EnumerateObject())
            {
                string value = p.Value.ValueKind == JsonValueKind.String ? p.Value.GetString()! : p.Value.GetRawText();
                if (!ObservationConfig.IsOption(p.Name)) throw new AmpleException("AMP5732", $"{p.Name} is not a logging or diagnostics option.");
                if (ObservationConfig.Validate(p.Name, value) is { } problem) throw new AmpleException("AMP5732", problem);
                values[p.Name] = value;
            }
        }

        s.ObservationSession = values;
        return Ok(new { values });
    }

    /// <summary>The route /api/doc/symbols. (GET /api/doc/symbols)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> Symbols(ProjectSession s, HttpContext c)
    {
        return Ok(Queries.DocumentSymbols(s.Parse(await s.DocAsync(c.Request.Query["path"].ToString(), c.RequestAborted))));
    }

    /// <summary>The route /api/doc/hover. (GET /api/doc/hover)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> Hover(ProjectSession s, HttpContext c)
    {
        return Ok(new { text = Queries.HoverAt(s.Parse(await s.DocAsync(c.Request.Query["path"].ToString(), c.RequestAborted)), s.Spec, Pos(c, "line"), Pos(c, "col"), s.SettingHints()) });
    }

    /// <summary>The route /api/doc/complete. (GET /api/doc/complete)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> Complete(ProjectSession s, HttpContext c)
    {
        var parsed = s.Parse(await s.DocAsync(c.Request.Query["path"].ToString(), c.RequestAborted));
        return Ok(Queries.CompletionAt(parsed, s.Spec, Pos(c, "line"), Pos(c, "col"), s.SettingHints(), Ample.Lsp.ProjectFiles.Cached(s.Root)));
    }
}
