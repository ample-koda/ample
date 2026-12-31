using System.Text.Json;
using Ample.Storage.BlackBox;
using Ample.Storage.History;
using Microsoft.AspNetCore.Http;
using static Ample.Server.Routes;

namespace Ample.Server;

/// <summary>
/// The history routes (#2544, step 21): the lines, tags and snapshots, checkpoint, fork, go, graph, diff, peek, tag, promote and its preview, and
/// bringing back a dropped line. Routes.Declare keeps their registrations (the catalogue and openapi.json are made from those) and calls these handlers.
/// </summary>
internal static class HistoryApi
{
    /// <summary>The route /api/history/restore-line. (POST /api/history/restore-line)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <param name="events">The event bus.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> RestoreLine(ProjectSession s, HttpContext c, EventBus events)
    {
        JsonElement b = await Body(c);
        await s.History.RestoreLineAsync(Str(b, "line"), Opt(b, "reason") ?? "restored in the UI", c.RequestAborted);
        events.Publish("history.changed", new { kind = "restore-line" });
        return Ok(new { restored = Str(b, "line") });
    }

    /// <summary>The route /api/history. (GET /api/history)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> GetHistory(ProjectSession s, HttpContext c)
    {
        return Ok(new
        {
            current = s.History.CurrentLine,
            dirty = await s.History.IsDirtyAsync(c.RequestAborted),
            lines = s.History.Lines(),
            tags = s.History.Tags().Select(t => new { t.Name, t.NodeId, t.Reason }),
            cutOff = (await s.CutOffAsync()).Select(x => new { x.Seq, x.Kind, x.From, x.To, x.At }),
            log = s.History.Log(s.History.CurrentLine, 30).Select(n => new { n.NodeId, n.Kind, n.Message, n.At, files = n.Files.Count }),
        });
    }

    /// <summary>The route /api/history/checkpoint. (POST /api/history/checkpoint)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <param name="events">The event bus.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> Checkpoint(ProjectSession s, HttpContext c, EventBus events)
    {
        JsonElement b = Obj(await Body(c));
        NodeInfo? n = await s.History.CheckpointAsync(Opt(b, "message") ?? "checkpoint", c.RequestAborted);
        events.Publish("history.changed", new { kind = "checkpoint" });
        return Ok(new { created = n is not null, node = n?.NodeId });
    }

    /// <summary>The route /api/history/fork. (POST /api/history/fork)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <param name="events">The event bus.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> Fork(ProjectSession s, HttpContext c, EventBus events)
    {
        JsonElement b = await Body(c);
        LineInfo l = await s.History.ForkAsync(Str(b, "name"), Opt(b, "from"), c.RequestAborted);
        events.Publish("history.changed", new { kind = "fork" });
        return Ok(l);
    }

    /// <summary>The route /api/history/go. (POST /api/history/go)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <param name="events">The event bus.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> Go(ProjectSession s, HttpContext c, EventBus events)
    {
        JsonElement b = await Body(c);
        await s.History.GoAsync(Str(b, "line"), c.RequestAborted);
        s.ForgetDocs();
        events.Publish("history.changed", new { kind = "go" });
        return Ok(new { current = s.History.CurrentLine });
    }

    /// <summary>The route /api/history/graph. (GET /api/history/graph)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> Graph(ProjectSession s, HttpContext c)
    {
        return Ok(new
        {
            current = s.History.CurrentLine,
            dirty = await s.History.IsDirtyAsync(c.RequestAborted),
            lines = s.History.Lines(),
            tags = s.History.Tags().Select(t => new { t.Name, t.NodeId, t.Reason }),
            cutOff = (await s.CutOffAsync()).Select(x => new { x.Seq, x.Kind, x.From, x.To, x.At }),
            nodes = s.History.AllNodes().Select(n => new
            {
                n.NodeId,
                n.ParentId,
                n.OtherId,
                n.Undone,
                n.HeldBy,
                n.Kind,
                n.Message,
                n.At,
                files = n.Files.Count,
                reduxRef = n.ReduxSequence is long sequence ? ReduxRecordReference.Compact(sequence) : null,
            }),
        });
    }

    /// <summary>The route /api/history/diff. (GET /api/history/diff)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static IResult Diff(ProjectSession s, HttpContext c)
    {
        return Ok(s.History.Diff(c.Request.Query["from"].ToString(), c.Request.Query["to"].ToString()));
    }

    /// <summary>The route /api/history/peek. (GET /api/history/peek)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> Peek(ProjectSession s, HttpContext c)
    {
        return Ok(await s.History.PeekAsync(c.Request.Query["ref"].ToString(), c.RequestAborted));
    }

    /// <summary>The route /api/history/tag. (POST /api/history/tag)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <param name="events">The event bus.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> Tag(ProjectSession s, HttpContext c, EventBus events)
    {
        JsonElement b = await Body(c);
        await s.History.TagAsync(Str(b, "name"), Opt(b, "ref") ?? s.History.CurrentLine, Opt(b, "reason") ?? string.Empty, c.RequestAborted);
        events.Publish("history.changed", new { kind = "tag" });
        return Ok(new { tagged = Str(b, "name") });
    }

    /// <summary>The route /api/history/promote-preview. (GET /api/history/promote-preview)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request: <c>from</c> is the branch, garage when it is left out.</param>
    /// <returns>The answer.</returns>
    internal static IResult PromotePreview(ProjectSession s, HttpContext c)
    {
        return Ok(s.History.PreviewPromote(BranchOf(c)));
    }

    /// <summary>The route /api/history/promote-lost. (GET /api/history/promote-lost)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request: <c>from</c> is the branch, garage when it is left out.</param>
    /// <returns>The answer.</returns>
    internal static IResult PromoteLost(ProjectSession s, HttpContext c)
    {
        return Ok(s.History.OnlyOnPromoted(BranchOf(c)).Select(n => new { n.NodeId, n.Message }));
    }

    private static string BranchOf(HttpContext c) => c.Request.Query["from"].ToString() is { Length: > 0 } from ? from : "garage";

    /// <summary>The route /api/history/promote. (POST /api/history/promote)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <param name="events">The event bus.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> Promote(ProjectSession s, HttpContext c, EventBus events)
    {
        JsonElement promoteBody = Obj(await Body(c));
        NodeInfo n = await s.History.PromoteAsync(Opt(promoteBody, "from") ?? "garage", cancellationToken: c.RequestAborted, expectedHead: Opt(promoteBody, "expect"));
        s.ForgetDocs();
        events.Publish("history.changed", new { kind = "promote" });
        return Ok(new { node = n.NodeId });
    }
}
