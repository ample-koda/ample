using System.Text.Json;
using Microsoft.AspNetCore.Http;
using static Ample.Server.Routes;

namespace Ample.Server;

/// <summary>
/// The document routes (#2544, step 1): open, parse, the saved text, the file on disk, a conflict answer and the expanded graph. Routes.Declare keeps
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
}
