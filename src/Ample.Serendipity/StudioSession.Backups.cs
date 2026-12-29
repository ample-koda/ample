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
    private BackupFolders? backupFolders;

    private BackupFolders ChosenBackups => backupFolders ??= new BackupFolders(System.IO.Path.GetDirectoryName(StudioSettings.DefaultPath)!, ProjectRoot);

    private static Ample.Storage.BlackBox.CommandContext ActContext => new(Fs, string.Empty, Clock);   // the backup acts know their folders themselves

    /// <summary>Gets the backup folder the person chose for this project on this computer, or null (the project's own note never names one).</summary>
    public string? BackupFolder => ChosenBackups.Read();

    /// <summary>Remembers the backup folder the person chose for this project.</summary>
    /// <param name="target">The folder.</param>
    public void ChooseBackupFolder(string target)
    {
        CheckBackupTarget(target);
        ChosenBackups.Write(target);
    }

    /// <summary>What the window of a dangerous act says about backups.</summary>
    /// <param name="chosen">The folder the backups window uses, or null for the one the person chose for this project.</param>
    /// <returns>The folder and whether a backup is made by itself.</returns>
    public DangerBackup AboutBackups(string? chosen = null)
    {
        string? folder = chosen ?? BackupFolder;
        BackupStatus? last = LastBackup();
        bool auto = BackupRules.AutoTarget(last, folder) is not null;
        return new DangerBackup(BackupRules.Age(last).Detail, folder, auto, last is { Auto: true } && !auto);
    }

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
        BackupPolicy.Choose(LibraryHome, target);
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
    public Task<DangerPlan> PlanPruneAsync(string target, PruneRules rules, CancellationToken cancellationToken = default)
    {
        CheckBackupTarget(target);
        PruneBackupsAct act = new(new BackupStore(target, Clock), rules);
        return Task.Run(() => ProjectHistory.DryRunAsync(act, ActContext, cancellationToken), cancellationToken);
    }

    /// <summary>The dry run of restoring a backup into this project (M6): which files are replaced, added and moved aside. Nothing is changed.</summary>
    /// <param name="target">The folder that holds the backups.</param>
    /// <param name="id">The backup.</param>
    /// <param name="cancellationToken">Stops the reading.</param>
    /// <returns>The plan.</returns>
    public Task<DangerPlan> PlanRestoreInPlaceAsync(string target, string id, CancellationToken cancellationToken = default)
    {
        CheckBackupTarget(target);
        RestoreInPlaceAct act = new(new BackupStore(target, Clock), id, ProjectRoot);
        return Task.Run(() => ProjectHistory.DryRunAsync(act, ActContext, cancellationToken), cancellationToken);
    }

    /// <summary>Removes old backups (a dangerous act, written to the black box). The last good backup always stays.</summary>
    /// <param name="target">The folder that holds the backups.</param>
    /// <param name="rules">What to keep.</param>
    /// <param name="shown">The plan the person saw; one that changed since is refused (AMP5245).</param>
    /// <param name="typed">What the person typed to accept it.</param>
    /// <param name="reason">Why, in the person's words.</param>
    /// <param name="cancellationToken">Stops it.</param>
    /// <returns>What was done.</returns>
    public async Task<string> PruneBackupsAsync(
        string target, PruneRules rules, DangerPlan shown, string typed, string reason, CancellationToken cancellationToken = default)
    {
        CheckBackupTarget(target);
        PruneBackupsAct act = new(new BackupStore(target, Clock), rules);
        await LocalHistory.RunActAsync(act, true, shown, typed, reason, target, cancellationToken).ConfigureAwait(false);
        return "Old backups removed.";
    }

    /// <summary>Restores a backup into this project (a dangerous act): files are replaced or added, files not in the backup go to .ample/tmp/restore-trash-*.</summary>
    /// <param name="target">The folder that holds the backups.</param>
    /// <param name="id">The backup.</param>
    /// <param name="shown">The plan the person saw.</param>
    /// <param name="typed">What the person typed to accept it.</param>
    /// <param name="reason">Why, in the person's words.</param>
    /// <param name="cancellationToken">Stops it.</param>
    /// <returns>What was done.</returns>
    public async Task<string> RestoreInPlaceAsync(
        string target, string id, DangerPlan shown, string typed, string reason, CancellationToken cancellationToken = default)
    {
        CheckBackupTarget(target);
        RestoreInPlaceAct act = new(new BackupStore(target, Clock), id, ProjectRoot);
        await FlushReduxAsync().ConfigureAwait(false);
        await LocalHistory.RunActAsync(act, false, shown, typed, reason, target, cancellationToken).ConfigureAwait(false);
        RefreshSourceControl();   // on or off is a file of the project, so it is as it was in the backup
        return $"Restored {id} into this project. Files that were not in the backup are in .ample/tmp/restore-trash-*.";
    }

    /// <summary>Turns the automatic backup into this folder before every dangerous act on or off.</summary>
    /// <param name="target">The folder the window uses.</param>
    /// <param name="on">On or off.</param>
    public void SetAutoBackup(string target, bool on)
    {
        CheckBackupTarget(target);
        ProjectPath.Resolve(Fs, ProjectRoot, ".ample/backups/last.json");   // the note is written inside the project: no link may lead it out
        BackupPolicy.Choose(LibraryHome, target);
        BackupPolicy.SetAuto(ProjectRoot, System.IO.Path.GetFullPath(target), on);
    }

    private void CheckBackupTarget(string target)
    {
        if (BackupRules.TargetError(ProjectRoot, target) is { } error) throw new InvalidOperationException(error);
    }
}
