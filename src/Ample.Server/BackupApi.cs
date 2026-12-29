using System.Text.Json;
using Ample.Core.Abstractions;
using Microsoft.AspNetCore.Http;
using static Ample.Server.Routes;

namespace Ample.Server;

/// <summary>
/// The backup and export routes (#2544, step 14): the backup status, create, verify and policy, and the project export. Routes.Declare keeps their
/// registrations (the catalogue and openapi.json are made from those) and calls these handlers.
/// </summary>
internal static class BackupApi
{
    /// <summary>What the project remembers about its backups and the backups in that target. (GET /api/backup)</summary>
    /// <param name="s">The project.</param>
    /// <returns>The answer.</returns>
    internal static IResult Status(ProjectSession s)
    {
        Ample.Storage.Backup.BackupStatus? status = Ample.Storage.Backup.BackupPolicy.Read(s.Root, s.Clock);
        string? target = Ample.Storage.Backup.BackupPolicy.Chosen(s.Library.Home, status?.Target);
        IReadOnlyList<Ample.Storage.Backup.BackupManifest> list = target is not null && Directory.Exists(target) ? new Ample.Storage.Backup.BackupStore(target, s.Clock).List() : [];
        return Ok(new
        {
            status = Shown(status),
            chosen = target is not null,
            suggestion = Ample.Storage.Backup.BackupPolicy.Suggestion(s.Root, s.Clock),
            backups = list.Select(m => new { m.Id, m.Created, m.ProjectName, files = m.Entries.Count, bytes = m.Entries.Sum(e => e.Size), m.IncludesTakes }),
        });
    }

    // before the first backup there is no age: JSON has no number for it, and the answer was an error 500
    private static object? Shown(Ample.Storage.Backup.BackupStatus? s) =>
        s is null ? null : new { s.Target, s.Id, s.Created, ageDays = double.IsFinite(s.AgeDays) ? s.AgeDays : (double?)null, s.Auto };

    // the folder of the project's note, when the person chose it: the note comes with the project and names no folder by itself
    private static string? Remembered(ProjectSession s) =>
        Ample.Storage.Backup.BackupPolicy.Chosen(s.Library.Home, Ample.Storage.Backup.BackupPolicy.Read(s.Root, s.Clock)?.Target);

    /// <summary>Makes a backup (into the remembered target, or the target given). (POST /api/backup/create)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> Create(ProjectSession s, HttpContext c)
    {
        JsonElement b = Obj(await Body(c));
        string given = Opt(b, "target") ?? Remembered(s) ?? throw new AmpleException("AMP5285", "Say where the backups go (target).");
        string target = ServerPaths.Folder(given, "backup target");
        bool includeTakes = !(b.TryGetProperty("includeTakes", out JsonElement t) && t.ValueKind == JsonValueKind.False);
        Ample.Storage.Backup.BackupReport r = new Ample.Storage.Backup.BackupStore(target, s.Clock).Create(s.Root, s.Manifest.Id, s.Manifest.Name, includeTakes, c.RequestAborted);
        Ample.Storage.Backup.BackupPolicy.Choose(s.Library.Home, target);
        Ample.Storage.Backup.BackupPolicy.Remember(s.Root, Path.GetFullPath(target), r.Id, s.Clock.UtcNow);
        return Ok(r);
    }

    /// <summary>Rehashes a backup (default: the latest in the remembered target). (POST /api/backup/verify)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> Verify(ProjectSession s, HttpContext c)
    {
        JsonElement b = Obj(await Body(c));
        string given = Opt(b, "target") ?? Remembered(s) ?? throw new AmpleException("AMP5285", "Say where the backups are (target).");
        string target = ServerPaths.Folder(given, "backup target");
        return Ok(new Ample.Storage.Backup.BackupStore(target, s.Clock).Verify(Opt(b, "id") ?? "latest", c.RequestAborted));
    }

    /// <summary>Chooses the target and whether a backup is made before every dangerous act. (POST /api/backup/policy)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> Policy(ProjectSession s, HttpContext c)
    {
        JsonElement b = await Body(c);
        string policyTarget = ServerPaths.Folder(Str(b, "target"), "backup target");
        Ample.Storage.Backup.BackupPolicy.Choose(s.Library.Home, policyTarget);
        Ample.Storage.Backup.BackupPolicy.SetAuto(s.Root, policyTarget, !(b.TryGetProperty("auto", out JsonElement a) && a.ValueKind == JsonValueKind.False));
        return Ok(Shown(Ample.Storage.Backup.BackupPolicy.Read(s.Root, s.Clock))!);
    }

    /// <summary>Writes the project into an archive file. (POST /api/export)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> Export(ProjectSession s, HttpContext c)
    {
        JsonElement b = await Body(c);
        string file = ServerPaths.File(Str(b, "file"), "export file");   // finding 124: before anything is written
        try
        {
            Ample.Engine.Credits.CreditsService.Refresh(s.Root, s.Manifest.Name, s.Spec, s.Clock, s.Library);
        }
        catch (Exception ex) when (ex is IOException or AmpleException or Microsoft.Data.Sqlite.SqliteException)
        {
            // The export goes on without a fresh credit sheet.
        }

        bool includeTakes = !(b.TryGetProperty("includeTakes", out JsonElement t) && t.ValueKind == JsonValueKind.False);
        Ample.Storage.Backup.BackupManifest m = Ample.Storage.Backup.Archive.Export(s.Root, s.Manifest.Id, s.Manifest.Name, file, includeTakes, s.Clock);
        return Ok(new { file = Str(b, "file"), files = m.Entries.Count, bytes = m.Entries.Sum(e => e.Size) });
    }
}
