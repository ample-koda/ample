using System.IO;

namespace Ample.Serendipity.Tests;

/// <summary>M6: a backup of an open project is made, listed, verified and restored into a new folder.</summary>
public sealed class BackupSessionTests
{
    private static string RepoRoot()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !Directory.Exists(Path.Combine(dir, "spec"))) dir = Path.GetDirectoryName(dir);
        return dir ?? throw new DirectoryNotFoundException("spec");
    }

    [Fact]
    public async Task A_backup_round_trip()
    {
        string folder = Directory.CreateTempSubdirectory("ample-backup-").FullName;
        try
        {
            using StudioSession session = await StudioSession.OpenAsync(Path.Combine(folder, "project"), RepoRoot());
            string target = Path.Combine(folder, "backups");
            Assert.Null(session.LastBackup());
            await session.CreateBackupAsync(target, includeTakes: false);
            (string id, string text) = Assert.Single(session.ListBackups(target));
            Assert.Contains("(no takes)", text);
            Assert.Equal(id, session.LastBackup()!.Id);
            Assert.Contains("is intact", await session.VerifyBackupAsync(target, id));
            string restored = Path.Combine(folder, "restored");
            await session.RestoreBackupAsync(target, id, restored);
            Assert.NotEmpty(Directory.GetFiles(restored, "*.amplet", SearchOption.AllDirectories));
            await Assert.ThrowsAsync<InvalidOperationException>(() => session.CreateBackupAsync(Path.Combine(folder, "project", "b"), false));
        }
        finally
        {
            try { Directory.Delete(folder, true); }
            catch (IOException) { /* a file of the temporary project is still held */ }
        }
    }

    [Fact]
    public async Task Prune_and_restore_in_place_show_a_dry_run_and_run_only_the_plan_that_was_accepted()
    {
        string folder = Directory.CreateTempSubdirectory("ample-backup-").FullName;
        try
        {
            string project = Path.Combine(folder, "project");
            using StudioSession session = await StudioSession.OpenAsync(project, RepoRoot());
            string target = Path.Combine(folder, "backups");
            await session.CreateBackupAsync(target, includeTakes: false);
            string song = Directory.GetFiles(project, "*.amplet", SearchOption.AllDirectories)[0];
            string original = File.ReadAllText(song);
            File.WriteAllText(song, original + "\n// changed after the backup\n");
            await Task.Delay(1100);   // backup ids carry the second
            await session.CreateBackupAsync(target, includeTakes: false);
            Assert.Equal(2, session.ListBackups(target).Count);

            string oldest = session.ListBackups(target)[^1].Id;
            BackupDanger restore = await session.PlanRestoreInPlaceAsync(target, oldest);
            Assert.Contains(restore.Lines, l => l.Contains("replaced", StringComparison.Ordinal));
            Assert.Contains("changed after", File.ReadAllText(song));   // a dry run changes nothing
            await Assert.ThrowsAnyAsync<Exception>(() => session.RestoreInPlaceAsync(target, oldest, "restore something-else"));
            await session.RestoreInPlaceAsync(target, oldest, restore.Acceptance);
            Assert.Equal(original, File.ReadAllText(song));

            Ample.Storage.Backup.PruneRules rules = BackupRules.Prune("1", "0").Rules!;
            BackupDanger prune = await session.PlanPruneAsync(target, rules);
            Assert.Equal("prune 1 backups", prune.Acceptance);
            Assert.Equal(2, session.ListBackups(target).Count);
            await session.PruneBackupsAsync(target, rules, prune.Acceptance);
            Assert.Single(session.ListBackups(target));
        }
        finally
        {
            try { Directory.Delete(folder, true); }
            catch (IOException) { /* a file of the temporary project is still held */ }
        }
    }

    [Fact]
    public async Task The_automatic_backup_goes_only_into_the_folder_the_window_uses()
    {
        string folder = Directory.CreateTempSubdirectory("ample-backup-").FullName;
        try
        {
            using StudioSession session = await StudioSession.OpenAsync(Path.Combine(folder, "project"), RepoRoot());
            string chosen = Path.Combine(folder, "chosen"), other = Path.Combine(folder, "other");
            await session.CreateBackupAsync(chosen, includeTakes: false);
            await session.CreateBackupAsync(other, includeTakes: false);
            session.SetAutoBackup(chosen, true);
            await Task.Delay(1100);
            Ample.Storage.Backup.PruneRules rules = new(1, 0);
            BackupDanger prune = await session.PlanPruneAsync(other, rules);
            await session.PruneBackupsAsync(other, rules, prune.Acceptance);
            Assert.Single(session.ListBackups(chosen));   // the note names chosen, the window used other: no automatic backup
            BackupDanger again = await session.PlanPruneAsync(chosen, new Ample.Storage.Backup.PruneRules(5, 0));
            await session.PruneBackupsAsync(chosen, new Ample.Storage.Backup.PruneRules(5, 0), again.Acceptance);
            Assert.Equal(2, session.ListBackups(chosen).Count);   // the same folder: a backup first
        }
        finally
        {
            try { Directory.Delete(folder, true); }
            catch (IOException) { /* a file of the temporary project is still held */ }
        }
    }
}
