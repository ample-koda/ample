using System.Text.Json;
using Ample.Audio.IO;
using Ample.Core.Abstractions;
using Ample.Language;
using Ample.Storage.BlackBox;
using Microsoft.AspNetCore.Http;
using static Ample.Server.Routes;

namespace Ample.Server;

/// <summary>
/// The document routes (#2544): open, parse, the saved text, the file on disk, a conflict answer, the expanded graph (step 1); new text, graph edits,
/// layouts, save, revert and save as (step 2). Routes.Declare keeps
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

        return Ok(DocView(temp, s.Parse(temp), s));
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

        return Ok(DocView(d, s.Parse(d), s));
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
        await s.ResolveDiskAsync(d, Str(b, "text"), Str(b, "diskSha"), c.RequestAborted);
        events.Publish("doc.changed", new { d.Path, d.Version });
        return Ok(DocView(d, s.Parse(d), s));
    }

    /// <summary>The module-expanded graph of a song, without changing it. (GET /api/doc/expanded)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> Expanded(ProjectSession s, HttpContext c)
    {
        DocSession d = await s.DocAsync(c.Request.Query["path"].ToString(), c.RequestAborted);
        return Ok(DocView(d, s.ParseExpanded(d), s));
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
        ChangeDoc(d, b, versionRequired: true, basis: null, _ => text, events);
        return Ok(DocView(d, s.Parse(d), s));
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
        AmpleDocument parsed = s.Parse(d);
        JsonElement op = b.GetProperty("op");
        EditResult result = RunDocEdit(s, parsed, b, op);
        if (!result.Ok)
        {
            throw new AmpleException("AMP5286", result.Error!);
        }

        ChangeDoc(d, b, versionRequired: true, basis: parsed.Text, text => AfterBake(s, op, Edits.Apply(text, result.Edits)), events);
        return Ok(DocView(d, s.Parse(d), s));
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
        return Ok(DocView(d, s.Parse(d), s));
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
        AmpleDocument parsed = s.Parse(d);
        List<(string, int, int)> places = [.. b.GetProperty("items").EnumerateArray().Select(i => (Str(i, "block"), i.GetProperty("x").GetInt32(), i.GetProperty("y").GetInt32()))];
        EditResult result = Edits.SetLayouts(parsed, places);
        if (!result.Ok)
        {
            throw new AmpleException("AMP5286", result.Error!);
        }

        ChangeDoc(d, b, versionRequired: true, basis: parsed.Text, text => Edits.Apply(text, result.Edits), events);
        return Ok(DocView(d, s.Parse(d), s));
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

        await s.AutoCheckpoint!.SaveAsync(d, "Saved", b.TryGetProperty("suppressCheckpoint", out JsonElement suppress) && suppress.ValueKind == JsonValueKind.True, c.RequestAborted);
        return Ok(DocView(d, s.Parse(d), s));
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
        return Ok(DocView(d, s.Parse(d), s));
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
}
