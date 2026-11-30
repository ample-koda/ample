using System.Globalization;
using Ample.Audio.IO;
using Ample.Storage.Backup;
using Ample.Storage.Projects;

namespace Ample.Stairway;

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

    private void CheckBackupTarget(string target)
    {
        if (BackupRules.TargetError(ProjectRoot, target) is { } error) throw new InvalidOperationException(error);
    }
}
