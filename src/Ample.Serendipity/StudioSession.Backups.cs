using System.Globalization;
using Ample.Audio.IO;
using Ample.Storage.Backup;
using Ample.Storage.Projects;

namespace Ample.Serendipity;

/// <summary>
/// M6: the backups of the open project, the same acts as <c>ample backup</c>. The folder of the backups is always the one the person chose now: what the project
/// remembers (a file inside the project) is only shown, never used as a folder to write to.
/// </summary>
public sealed partial class StudioSession
{
    /// <summary>Gets what the project remembers of its last backup, or null.</summary>
    /// <returns>The status.</returns>
    public BackupStatus? LastBackup() => BackupPolicy.Read(ProjectRoot, Clock);

    /// <summary>Makes a backup of the project into a folder.</summary>
    /// <param name="target">The folder that holds the backups.</param>
    /// <param name="includeTakes">Whether the takes go along.</param>
    /// <param name="cancellationToken">Stops the backup.</param>
    /// <returns>What was stored.</returns>
    public async Task<string> CreateBackupAsync(string target, bool includeTakes, CancellationToken cancellationToken = default)
    {
        CheckBackupTarget(target);
        using IDisposable slot = await LockProjectAsync(cancellationToken).ConfigureAwait(false);
        using OpenProject open = await ProjectStore.OpenAsync(Fs, Clock, ProjectRoot, readOnly: true, cancellationToken).ConfigureAwait(false);
        // the note of the last backup is written inside the project: refuse a link that leads that file out of it before anything is made
        ProjectPath.Resolve(Fs, ProjectRoot, ".ample/backups/last.json");
        BackupReport report = await Task.Run(
            () => new BackupStore(target, Clock).Create(ProjectRoot, open.Manifest.Id, open.Manifest.Name, includeTakes, cancellationToken),
            cancellationToken).ConfigureAwait(false);
        BackupPolicy.Remember(ProjectRoot, System.IO.Path.GetFullPath(target), report.Id, Clock.UtcNow);
        return string.Create(
            CultureInfo.InvariantCulture,
            $"Backup {report.Id}: {report.Files} files, {ReduxCleanup.Size(report.TotalBytes)}, {report.NewObjects} new stored file(s).")
            + (report.LinksLeftOut.Count == 0 ? string.Empty : " Not in the backup, links that lead out of the project: " + string.Join(", ", report.LinksLeftOut));
    }

    /// <summary>Lists the backups of a folder, newest first, one line each with its id.</summary>
    /// <param name="target">The folder that holds the backups.</param>
    /// <returns>Id and text of each.</returns>
    public IReadOnlyList<(string Id, string Text)> ListBackups(string target)
    {
        CheckBackupTarget(target);
        BackupStore store = new(target, Clock);
        string? good = store.LastGood()?.Id;
        return
        [
            .. store.List().Select(m => (m.Id, string.Create(
                CultureInfo.InvariantCulture,
                $"{m.Created.ToLocalTime():yyyy-MM-dd HH:mm}  {m.ProjectName}  {m.Entries.Count} files  {ReduxCleanup.Size(m.Entries.Sum(e => e.Size))}")
                + (m.IncludesTakes ? string.Empty : "  (no takes)") + (m.Id == good ? "  last good" : string.Empty))),
        ];
    }

    /// <summary>Rehashes every stored file of a backup.</summary>
    /// <param name="target">The folder that holds the backups.</param>
    /// <param name="id">The backup.</param>
    /// <param name="cancellationToken">Stops the check.</param>
    /// <returns>What was found.</returns>
    public async Task<string> VerifyBackupAsync(string target, string id, CancellationToken cancellationToken = default)
    {
        CheckBackupTarget(target);
        BackupVerifyReport r = await Task.Run(() => new BackupStore(target, Clock).Verify(id, cancellationToken), cancellationToken).ConfigureAwait(false);
        return r.Ok
            ? $"Backup {r.Id} is intact ({r.Checked} stored file(s) checked); it is now the last good backup."
            : $"Backup {r.Id} has problems: {r.Missing.Count} missing, {r.Corrupt.Count} damaged.";
    }

    /// <summary>Restores a backup into a new or empty folder; the open project is not changed.</summary>
    /// <param name="target">The folder that holds the backups.</param>
    /// <param name="id">The backup.</param>
    /// <param name="folder">The new folder.</param>
    /// <param name="cancellationToken">Stops the restore.</param>
    /// <returns>What was done.</returns>
    public async Task<string> RestoreBackupAsync(string target, string id, string folder, CancellationToken cancellationToken = default)
    {
        CheckBackupTarget(target);
        await Task.Run(() => new BackupStore(target, Clock).RestoreToFolder(id, folder, cancellationToken), cancellationToken).ConfigureAwait(false);
        return $"Restored {id} into {folder}.";
    }

    /// <summary>The dry run of removing old backups (M6): what goes, what stays, and the words that accept it. Nothing is changed.</summary>
    /// <param name="target">The folder that holds the backups.</param>
    /// <param name="rules">What to keep.</param>
    /// <param name="cancellationToken">Stops the reading.</param>
    /// <returns>The plan.</returns>
    public Task<BackupDanger> PlanPruneAsync(string target, PruneRules rules, CancellationToken cancellationToken = default)
    {
        CheckBackupTarget(target);
        return Task.Run(() => DangerAsync(new PruneBackupsAct(new BackupStore(target, Clock), rules), cancellationToken), cancellationToken);
    }

    /// <summary>The dry run of restoring a backup into this project (M6): which files are replaced, added and moved aside. Nothing is changed.</summary>
    /// <param name="target">The folder that holds the backups.</param>
    /// <param name="id">The backup.</param>
    /// <param name="cancellationToken">Stops the reading.</param>
    /// <returns>The plan.</returns>
    public Task<BackupDanger> PlanRestoreInPlaceAsync(string target, string id, CancellationToken cancellationToken = default)
    {
        CheckBackupTarget(target);
        return Task.Run(() => DangerAsync(new RestoreInPlaceAct(new BackupStore(target, Clock), id, ProjectRoot), cancellationToken), cancellationToken);
    }

    /// <summary>Removes old backups (a dangerous act, written to the black box). The last good backup always stays.</summary>
    /// <param name="target">The folder that holds the backups.</param>
    /// <param name="rules">What to keep.</param>
    /// <param name="accepted">The acceptance of the plan the person saw; a plan that changed since is refused (AMP5232).</param>
    /// <param name="cancellationToken">Stops it.</param>
    /// <returns>What was done.</returns>
    public async Task<string> PruneBackupsAsync(string target, PruneRules rules, string accepted, CancellationToken cancellationToken = default)
    {
        CheckBackupTarget(target);
        await RunDangerAsync(new PruneBackupsAct(new BackupStore(target, Clock), rules), target, accepted, cancellationToken).ConfigureAwait(false);
        return "Old backups removed.";
    }

    /// <summary>Restores a backup into this project (a dangerous act): files are replaced or added, files not in the backup go to .ample/tmp/restore-trash-*.</summary>
    /// <param name="target">The folder that holds the backups.</param>
    /// <param name="id">The backup.</param>
    /// <param name="accepted">The acceptance of the plan the person saw.</param>
    /// <param name="cancellationToken">Stops it.</param>
    /// <returns>What was done.</returns>
    public async Task<string> RestoreInPlaceAsync(string target, string id, string accepted, CancellationToken cancellationToken = default)
    {
        CheckBackupTarget(target);
        await RunDangerAsync(new RestoreInPlaceAct(new BackupStore(target, Clock), id, ProjectRoot), target, accepted, cancellationToken).ConfigureAwait(false);
        return $"Restored {id} into this project. Files that were not in the backup are in .ample/tmp/restore-trash-*.";
    }

    /// <summary>Turns the automatic backup into this folder before every dangerous act on or off.</summary>
    /// <param name="target">The folder the window uses.</param>
    /// <param name="on">On or off.</param>
    public void SetAutoBackup(string target, bool on)
    {
        CheckBackupTarget(target);
        ProjectPath.Resolve(Fs, ProjectRoot, ".ample/backups/last.json");   // the note is written inside the project: no link may lead it out
        BackupPolicy.SetAuto(ProjectRoot, System.IO.Path.GetFullPath(target), on);
    }

    private static async Task<BackupDanger> DangerAsync(Ample.Storage.BlackBox.DangerousAct act, CancellationToken cancellationToken)
    {
        Ample.Storage.BlackBox.DryRunResult dry = await act.DryRunAsync(new Ample.Storage.BlackBox.CommandContext(Fs, string.Empty, Clock), cancellationToken).ConfigureAwait(false);
        return new BackupDanger(act.Title, [.. dry.Impact, dry.BackupSuggestion], act.Acceptance);
    }

    private async Task RunDangerAsync(Ample.Storage.BlackBox.DangerousAct act, string target, string accepted, CancellationToken cancellationToken)
    {
        using IDisposable slot = await LockProjectAsync(cancellationToken).ConfigureAwait(false);
        using OpenProject open = await ProjectStore.OpenAsync(Fs, Clock, ProjectRoot, readOnly: false, cancellationToken).ConfigureAwait(false);
        using Ample.Storage.BlackBox.Journal journal = await Ample.Storage.BlackBox.Journal.OpenAsync(
            Fs, Clock, ProjectRoot, open.Manifest.Id.ToString("D"), cancellationToken: cancellationToken).ConfigureAwait(false);
        Ample.Storage.BlackBox.CommandContext context = new(Fs, ProjectRoot, Clock);
        await Task.Run(
            async () =>
            {
                // the automatic policy: a backup into the folder the person chose, before the act (never into a folder the project names by itself)
                if (BackupRules.AutoTarget(BackupPolicy.Read(ProjectRoot, Clock), target) is { } auto)
                {
                    BackupReport before = new BackupStore(auto, Clock).Create(ProjectRoot, open.Manifest.Id, open.Manifest.Name, true, cancellationToken);
                    BackupPolicy.Remember(ProjectRoot, auto, before.Id, Clock.UtcNow);
                }

                await act.ExecuteAsync(journal, context, "studio", accepted, "Tools > Backups in the Studio", cancellationToken).ConfigureAwait(false);
            },
            cancellationToken).ConfigureAwait(false);
    }

    private void CheckBackupTarget(string target)
    {
        if (BackupRules.TargetError(ProjectRoot, target) is { } error) throw new InvalidOperationException(error);
    }
}

/// <summary>The dry run of a dangerous backup act, for the window to show before the person accepts it.</summary>
/// <param name="Title">What the act is.</param>
/// <param name="Lines">What it would change, and the backup advice.</param>
/// <param name="Acceptance">The words that accept exactly this plan.</param>
public sealed record BackupDanger(string Title, IReadOnlyList<string> Lines, string Acceptance);
