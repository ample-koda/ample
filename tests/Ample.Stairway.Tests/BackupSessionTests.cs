using System.IO;

namespace Ample.Stairway.Tests;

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
}
