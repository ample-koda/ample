using Ample.Core.Abstractions;
using Ample.Storage.Backup;
using Ample.Storage.History;
using Microsoft.Data.Sqlite;

namespace Ample.Core.Tests;

/// <summary>
/// A restore of a backup into the project replaces the files of the project, the database of the history among them. It waits for whoever writes the history, as every
/// other writer does, or a checkpoint that is half way lands in a database that is being replaced.
/// </summary>
[Trait("Category", "Backup")]
public sealed class BackupRestoreHistoryLockTests : IDisposable
{
    private readonly string target = Directory.CreateTempSubdirectory("ample-backup-lock-").FullName;

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try
        {
            Directory.Delete(target, true);
        }
        catch (IOException)
        {
            // A locked file on Windows must not fail the run.
        }
    }

    // Pins: BackupStore.RestoreInPlace replaced the files, history.db among them, without the lock of the history.
    [Fact]
    public async Task A_restore_into_the_project_waits_for_whoever_writes_the_history_and_then_puts_the_backup_in_place()
    {
        using HistoryRig r = await HistoryRig.CreateAsync(("song.amplet", "first"));
        r.Write("song.amplet", "as in the backup");
        await r.History.CheckpointAsync("start");
        int checkpoints = r.History.AllNodes().Count;
        BackupStore store = new(target, r.Clock);
        string backup = store.Create(r.Root, Guid.NewGuid(), "p").Id;
        r.Write("song.amplet", "made after the backup");
        RestoreInPlaceAct act = new(store, backup, r.Root);

        Task restore;
        using (HistoryLock.TryTake(r.Root, 5000) ?? throw new InvalidOperationException("no lock"))
        {
            // not a child of the flow that has the lock: it is another AMPLE
            using (ExecutionContext.SuppressFlow()) restore = Task.Run(async () => await act.RunAsync(r.Journal, r.Context, "user", act.Acceptance, "the song was ruined"));
            // test-pattern-ok: the time in which the old code had replaced the files; with the repair the restore waits at the lock whatever this is
            await Task.WhenAny(restore, Task.Delay(1000));
            Assert.False(restore.IsCompleted, "the restore did not wait for the lock of the history");
            Assert.Equal("made after the backup", r.Read("song.amplet"));
            await r.History.CheckpointAsync("made while the restore waits");   // the writer that has the lock finishes its checkpoint whole
        }

        await restore;
        Assert.Equal("as in the backup", r.Read("song.amplet"));
        SqliteConnection.ClearAllPools();
        HistoryService after = await r.ReopenAsync();
        Assert.DoesNotContain(after.AllNodes(), n => n.Message == "made while the restore waits");   // the history is the one of the backup, whole
        Assert.Contains(after.AllNodes(), n => n.Message == "start");
        Assert.Equal(checkpoints, after.AllNodes().Count);
    }

    // Pins: a restore that cannot get the lock changed the project all the same.
    [Fact]
    public async Task A_restore_into_the_project_that_cannot_get_the_lock_of_the_history_changes_nothing()
    {
        using HistoryRig r = await HistoryRig.CreateAsync(("song.amplet", "as in the backup"));
        await r.History.CheckpointAsync("start");
        BackupStore store = new(target, r.Clock) { HistoryWaitMs = 200 };
        string backup = store.Create(r.Root, Guid.NewGuid(), "p").Id;
        r.Write("song.amplet", "made after the backup");
        r.Write("extra.txt", "not in the backup");
        RestoreInPlaceAct act = new(store, backup, r.Root);

        using (HistoryLock.TryTake(r.Root, 5000) ?? throw new InvalidOperationException("no lock"))
        {
            Task restore;
            using (ExecutionContext.SuppressFlow()) restore = Task.Run(async () => await act.RunAsync(r.Journal, r.Context, "user", act.Acceptance, "the song was ruined"));
            AmpleException e = await Assert.ThrowsAsync<AmpleException>(async () => await restore);
            Assert.Equal("AMP5204", e.DiagnosticCode);
        }

        Assert.Equal("made after the backup", r.Read("song.amplet"));
        Assert.Equal("not in the backup", r.Read("extra.txt"));   // nothing was moved to the trash folder either
    }

    // Pins: the journals of a database (-wal, -shm) are never in a backup, and a restore left the ones of the OLD database beside the database it put in place. SQLite
    // then reads the old journal against the new file: checkpoints that the backup never had, or a history that cannot be read.
    [Fact]
    public async Task A_restore_does_not_leave_the_journal_of_the_old_history_beside_the_one_of_the_backup()
    {
        using HistoryRig r = await HistoryRig.CreateAsync(("song.amplet", "as in the backup"));
        await r.History.CheckpointAsync("start");
        int checkpoints = r.History.AllNodes().Count;
        SqliteConnection.ClearAllPools();   // the journal is folded into the file: the backup holds all of it
        BackupStore store = new(target, r.Clock);
        string backup = store.Create(r.Root, Guid.NewGuid(), "p").Id;

        string db = Path.Combine(r.Root, ".ample", "history.db"), aside = Path.Combine(target, "aside");
        Directory.CreateDirectory(aside);
        using (SqliteConnection open = new($"Data Source={db};Pooling=False"))
        {
            open.Open();   // while a connection is open the journal stays: as after a program that ended without closing
            using (SqliteCommand touch = open.CreateCommand())
            {
                touch.CommandText = "SELECT count(*) FROM h_nodes";   // a connection reads the file only at its first statement
                touch.ExecuteScalar();
            }

            for (int i = 0; i < 4; i++)
            {
                r.Write("song.amplet", "later " + i);
                await r.History.CheckpointAsync("later " + i);
            }

            Assert.True(new FileInfo(db + "-wal").Length > 0, "the test needs a journal with content");
            File.Copy(db + "-wal", Path.Combine(aside, "wal"));
            File.Copy(db + "-shm", Path.Combine(aside, "shm"));
        }

        SqliteConnection.ClearAllPools();
        File.Copy(Path.Combine(aside, "wal"), db + "-wal", true);
        File.Copy(Path.Combine(aside, "shm"), db + "-shm", true);

        RestoreInPlaceAct act = new(store, backup, r.Root);
        await act.RunAsync(r.Journal, r.Context, "user", act.Acceptance, "the song was ruined");

        bool left = File.Exists(db + "-wal") && new FileInfo(db + "-wal").Length > 0;
        using (SqliteConnection check = new($"Data Source={db};Pooling=False"))
        {
            check.Open();
            using SqliteCommand whole = check.CreateCommand();
            whole.CommandText = "PRAGMA integrity_check";
            Assert.Equal("ok", (string?)whole.ExecuteScalar());
        }

        HistoryService after = await r.ReopenAsync();
        Assert.DoesNotContain(after.AllNodes(), n => n.Message.StartsWith("later", StringComparison.Ordinal));
        Assert.Equal(checkpoints, after.AllNodes().Count);
        Assert.False(left, "the journal of the old history was still beside the new one");
    }
}
