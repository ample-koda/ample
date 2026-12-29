using System.IO;

namespace Ample.Serendipity.Tests;

/// <summary>M6: a backup of an open project is made, listed, verified and restored into a new folder.</summary>
public sealed class BackupSessionTests
{
    private static string RepoRoot()
    {
        return global::Ample.Testing.RepoRoot.Folder;
    }

    [Fact]
    public async Task A_backup_round_trip()
    {
        string folder = Directory.CreateTempSubdirectory("ample-backup-").FullName;
        try
        {
            using StudioSession session = await StudioSession.OpenAsync(Path.Combine(folder, "project"), RepoRoot());
            session.LibraryHome = Path.Combine(folder, "library");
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
            session.LibraryHome = Path.Combine(folder, "library");
            string target = Path.Combine(folder, "backups");
            await session.CreateBackupAsync(target, includeTakes: false);
            string song = Directory.GetFiles(project, "*.amplet", SearchOption.AllDirectories)[0];
            string original = File.ReadAllText(song);
            File.WriteAllText(song, original + "\n// changed after the backup\n");
            await Task.Delay(1100);   // backup ids carry the second
            await session.CreateBackupAsync(target, includeTakes: false);
            Assert.Equal(2, session.ListBackups(target).Count);

            string oldest = session.ListBackups(target)[^1].Id;
            session.WithSourceControl(Path.Combine(folder, "home"));   // after the oldest backup
            DangerPlan restore = await session.PlanRestoreInPlaceAsync(target, oldest);
            Assert.Contains(restore.Impact, l => l.Contains("replaced", StringComparison.Ordinal));
            Assert.Contains("changed after", File.ReadAllText(song));   // a dry run changes nothing
            await Assert.ThrowsAnyAsync<Exception>(() => session.RestoreInPlaceAsync(target, oldest, restore, "restore something-else", "a test"));
            await session.RestoreInPlaceAsync(target, oldest, restore, restore.Acceptance, "a test");
            Assert.Equal(original, File.ReadAllText(song));
            Assert.False(session.SourceControl.IsOn);   // on or off comes back with the project

            Ample.Storage.Backup.PruneRules rules = BackupRules.Prune("1", "0").Rules!;
            DangerPlan prune = await session.PlanPruneAsync(target, rules);
            Assert.Equal("prune 1 backups", prune.Acceptance);
            Assert.Equal(2, session.ListBackups(target).Count);
            await session.PruneBackupsAsync(target, rules, prune, prune.Acceptance, "a test");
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
            session.LibraryHome = Path.Combine(folder, "library");
            string chosen = Path.Combine(folder, "chosen"), other = Path.Combine(folder, "other");
            await session.CreateBackupAsync(chosen, includeTakes: false);
            await session.CreateBackupAsync(other, includeTakes: false);
            session.SetAutoBackup(chosen, true);
            await Task.Delay(1100);
            Ample.Storage.Backup.PruneRules rules = new(1, 0);
            DangerPlan prune = await session.PlanPruneAsync(other, rules);
            await session.PruneBackupsAsync(other, rules, prune, prune.Acceptance, "a test");
            Assert.Single(session.ListBackups(chosen));   // the note names chosen, the window used other: no automatic backup
            DangerPlan again = await session.PlanPruneAsync(chosen, new Ample.Storage.Backup.PruneRules(5, 0));
            await session.PruneBackupsAsync(chosen, new Ample.Storage.Backup.PruneRules(5, 0), again, again.Acceptance, "a test");
            Assert.Equal(2, session.ListBackups(chosen).Count);   // the same folder: a backup first
        }
        finally
        {
            try { Directory.Delete(folder, true); }
            catch (IOException) { /* a file of the temporary project is still held */ }
        }
    }
}
