using System.Text.Json;
using Ample.Engine.Control;
using Ample.Engine.Projects;
using Ample.Storage.BlackBox;
using Ample.Storage.History;
using Microsoft.AspNetCore.Http;
using static Ample.Server.Routes;

namespace Ample.Server;

/// <summary>
/// The dangerous acts (#2544, step 16): the dry runs (master seed, drop a line, cleanup, retag, replace a take, prune backups,
/// restore in place, unlink a mount) with their shared DryRun, and the confirmation. Routes.Declare keeps their registrations
/// (the catalogue and openapi.json are made from those) and calls these handlers.
/// </summary>
internal static class ActsApi
{
    /// <summary>Dry run of changing the master seed. (POST /api/acts/master-seed)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> MasterSeed(ProjectSession s, HttpContext c)
    {
        ChangeMasterSeedAct act = new(ParseUlong(Str(await Body(c), "seed"), System.Globalization.CultureInfo.InvariantCulture));
        return await DryRun(s, c, act.Title, act.Acceptance, act.DryRunAsync, (typed, why) => act.RunAsync(s.Journal, s.Context, "ui", typed, why).AsTask());
    }

    /// <summary>Dry run of dropping a line. (POST /api/acts/drop-line)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> DropLine(ProjectSession s, HttpContext c)
    {
        DropLineAct act = new(s.History, Str(await Body(c), "line"));
        return await DryRun(s, c, act.Title, act.Acceptance, act.DryRunAsync, (typed, why) => act.RunAsync(s.Journal, s.Context, "ui", typed, why).AsTask());
    }

    /// <summary>Dry run of the history cleanup. (POST /api/acts/cleanup)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> Cleanup(ProjectSession s, HttpContext c)
    {
        CleanupAct act = new(s.History);
        return await DryRun(s, c, act.Title, act.Acceptance, act.DryRunAsync, (typed, why) => act.RunAsync(s.Journal, s.Context, "ui", typed, why).AsTask());
    }

    /// <summary>Dry run of moving or removing a tag. (POST /api/acts/retag)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> Retag(ProjectSession s, HttpContext c)
    {
        JsonElement b = await Body(c);
        RetagAct act = new(s.History, Str(b, "tag"), Opt(b, "to"));
        return await DryRun(s, c, act.Title, act.Acceptance, act.DryRunAsync, (typed, why) => act.RunAsync(s.Journal, s.Context, "ui", typed, why).AsTask());
    }

    /// <summary>Dry run of replacing the selected take with a regenerated one. (POST /api/acts/replace-take)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> ReplaceTake(ProjectSession s, HttpContext c)
    {
        JsonElement b = await Body(c);   // read once: a second read finds an empty stream (#2534)
        ControlService k = await ControlFor(s, c, Opt(b, "path"));
        ReplaceTakeAct act = new(k, Str(b, "id"));
        return await DryRun(s, c, act.Title, act.Acceptance, act.DryRunAsync, (typed, why) => act.ExecuteAsync(s.Journal, s.Context, "ui", typed, why).AsTask());
    }

    /// <summary>Dry run of pruning old backups. (POST /api/acts/prune-backups)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> PruneBackups(ProjectSession s, HttpContext c)
    {
        JsonElement b = await Body(c);
        Ample.Storage.Backup.BackupStore store = new(ServerPaths.Folder(Str(b, "target"), "backup target"), s.Clock);
        int keepLast = b.TryGetProperty("keepLast", out JsonElement k) ? k.GetInt32() : 5, keepDaily = b.TryGetProperty("keepDaily", out JsonElement d) ? d.GetInt32() : 0;
        Ample.Storage.Backup.PruneBackupsAct act = new(store, new Ample.Storage.Backup.PruneRules(keepLast, keepDaily));
        return await DryRun(s, c, act.Title, act.Acceptance, act.DryRunAsync, (typed, why) => act.RunAsync(s.Journal, s.Context, "ui", typed, why).AsTask());
    }

    /// <summary>Dry run of restoring a backup into this project. (POST /api/acts/restore-in-place)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> RestoreInPlace(ProjectSession s, HttpContext c)
    {
        JsonElement b = await Body(c);
        Ample.Storage.Backup.RestoreInPlaceAct act = new(new Ample.Storage.Backup.BackupStore(ServerPaths.Folder(Str(b, "target"), "backup target"), s.Clock), Str(b, "id"), s.Root);
        return await DryRun(s, c, act.Title, act.Acceptance, act.DryRunAsync, (typed, why) => act.RunAsync(s.Journal, s.Context, "ui", typed, why).AsTask());
    }

    /// <summary>Dry run of unlinking a folder from the library. (POST /api/acts/unlink-mount)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> UnlinkMount(ProjectSession s, HttpContext c)
    {
        Ample.Storage.Library.UnlinkMountAct act = new(s.Library, Str(await Body(c), "mount"));
        return await DryRun(s, c, act.Title, act.Acceptance, act.DryRunAsync, (typed, why) => act.ExecuteAsync(s.Journal, s.Context, "ui", typed, why).AsTask());
    }

    /// <summary>Second step: confirms a dry run with the token, the typed acceptance and a reason. (POST /api/acts/confirm)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <param name="events">The event bus.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> Confirm(ProjectSession s, HttpContext c, EventBus events)
    {
        JsonElement b = await Body(c);
        await s.ConfirmActAsync(Str(b, "token"), Str(b, "typed"), Opt(b, "reason") ?? string.Empty);
        events.Publish("history.changed", new { kind = "act" });
        return Ok(new { done = true });
    }

    private static async Task<IResult> DryRun(ProjectSession s, HttpContext c, string title, string acceptance,
        Func<CommandContext, CancellationToken, ValueTask<DryRunResult>> dry, Func<string, string, Task> run)
    {
        DryRunResult result = await dry(s.Context, c.RequestAborted);
        string token = s.AddAct(title, acceptance, run);
        return Ok(new { token, title, acceptance, impact = result.Impact, backupSuggestion = result.BackupSuggestion, note = "Confirm with POST /api/acts/confirm {token, typed, reason}." });
    }
}
