using System.Diagnostics;
using System.Text.Json;
using Ample.Core.Abstractions;
using Ample.Storage.BlackBox;
using Ample.Storage.Projects;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using static Ample.Server.Routes;

namespace Ample.Server;

/// <summary>
/// The health routes (#2544, step 32): liveness, about, project health, the black box status and recovering an interrupted command. Routes.Declare keeps
/// their registrations (the catalogue and openapi.json are made from those) and calls these handlers.
/// </summary>
internal static class HealthApi
{
    /// <summary>The route /api/ping. (GET /api/ping)</summary>
    /// <param name="s">The project.</param>
    /// <returns>The answer.</returns>
    internal static IResult Ping(ProjectSession s)
    {
        return Ok(new { ok = true, id = s.Manifest.Id.ToString("D") });
    }

    /// <summary>The route /api/about. (GET /api/about)</summary>
    /// <param name="s">The project.</param>
    /// <returns>The answer.</returns>
    internal static IResult About(ProjectSession s)
    {
        System.Reflection.Assembly assembly = typeof(Routes).Assembly;
        string version = assembly.GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), false)
            .OfType<System.Reflection.AssemblyInformationalVersionAttribute>().FirstOrDefault()?.InformationalVersion.Split('+')[0] ?? "0";
        string dll = Path.Combine(AppContext.BaseDirectory, assembly.GetName().Name + ".dll");
        return Ok(new
        {
            name = "AMPLE",
            version,
            builtAt = File.GetLastWriteTimeUtc(File.Exists(dll) ? dll : Environment.ProcessPath ?? string.Empty),
            runtime = System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription,
            os = System.Runtime.InteropServices.RuntimeInformation.OSDescription,
            spec = s.Spec.Version,
            startedAt = Process.GetCurrentProcess().StartTime.ToUniversalTime(),
            web = s.WebVersion?.Id,
        });
    }

    /// <summary>The route /api/health. (GET /api/health)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> GetHealth(ProjectSession s, HttpContext c)
    {
        IReadOnlyList<DoctorFinding> findings = await ProjectDoctor.CheckAsync(s.Fs, s.Clock, s.Root, c.RequestAborted);
        VerifyReport report = await s.Journal.VerifyAsync(c.RequestAborted);
        IReadOnlyList<InterruptedCommand> interrupted = await s.Journal.FindInterruptedAsync(c.RequestAborted);
        return Ok(new
        {
            backup = Ample.Storage.Backup.BackupPolicy.Read(s.Root, s.Clock),
            findings,
            blackBox = new { report.Records, report.BadSeq, report.TornTail },
            interrupted = interrupted.Select(i => new { i.Start.Seq, i.Start.Kind, i.Start.PayloadJson }),
            pendingRegens = s.Control.PendingRegens().Select(p => new { p.Id, p.Block, p.OldTake, p.NewTake, p.Differences }),
        });
    }

    /// <summary>The route /api/blackbox/status. (GET /api/blackbox/status)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> BlackBoxStatus(ProjectSession s, HttpContext c)
    {
        VerifyReport report = await s.Journal.VerifyAsync(c.RequestAborted);
        IReadOnlyList<JournalRecord> all = await s.Journal.ReadAllAsync(c.RequestAborted);
        return Ok(new { report.Records, report.BadSeq, report.TornTail, last = all.TakeLast(20).Select(r => new { r.Seq, r.ArId, r.CompactArId, r.At, r.Actor, r.Phase, r.Kind }) });
    }

    /// <summary>The route /api/health/recover. (POST /api/health/recover)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> Recover(ProjectSession s, HttpContext c)
    {
        JsonElement b = await Body(c);
        long seq = b.GetProperty("seq").GetInt64();
        string seqText = seq.ToString(System.Globalization.CultureInfo.InvariantCulture);
        InterruptedCommand? item = (await s.Journal.FindInterruptedAsync(c.RequestAborted)).FirstOrDefault(i => i.Start.Seq == seq);
        if (item is null)
        {
            s.CutOffSeen(seq);   // dealt with in another window or by another program: the history stops naming it too
            throw new AmpleException("AMP5231", $"There is no interrupted command with record {seqText}.");
        }

        if (Str(b, "action") == "restore")
        {
            await s.Bus.ExecuteAsync(new RestorePreImageCommand(item.Start), c.RequestAborted);
        }

        await s.Bus.ResolveAsync(item, Str(b, "action") == "restore" ? "restored from the pre-image in the UI" : "accepted as it is in the UI", c.RequestAborted);
        s.CutOffSeen(seq);
        return Ok(new { resolved = seq });
    }

    /// <summary>The route /api/shutdown. (POST /api/shutdown)</summary>
    /// <param name="app">The web application.</param>
    /// <returns>The answer.</returns>
    internal static IResult Shutdown(WebApplication app)
    {
        // the server was started with StartAsync (no Run loop): it must be stopped, StopApplication alone ends nothing
        // fire-and-forget-ok: the answer must go out before the server stops; the stop is the last act and there is nobody left to tell if it fails
        _ = Task.Run(async () =>
        {
            await Task.Delay(300).ConfigureAwait(false);
            await app.StopAsync().ConfigureAwait(false);
        });
        return Ok(new { ok = true, stopping = true });
    }

    /// <summary>The route /api/server/shutdown. (POST /api/server/shutdown)</summary>
    /// <param name="app">The web application.</param>
    /// <returns>The answer.</returns>
    internal static IResult ServerShutdown(WebApplication? app)
    {
        // fire-and-forget-ok: the answer must go out before the server stops; the stop is the last act and there is nobody left to tell if it fails
        _ = Task.Run(async () =>
        {
            await Task.Delay(100);
            await app!.StopAsync();
        });
        return Ok(new { stopping = true });
    }
}
