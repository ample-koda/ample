using Ample.Audio.IO;
using Ample.Testing;
using Microsoft.Data.Sqlite;

namespace Ample.Core.Tests;

/// <summary>A restore of an older revision that stops half way leaves the branch and its files as they were.</summary>
public sealed class HistoryRestoreFailureTests
{
    private static readonly Dictionary<string, string?> Now = new() { ["song.amplet"] = "two", ["old.amplet"] = null, ["new.amplet"] = "new" };
    private static readonly Dictionary<string, string?> Wanted = new() { ["song.amplet"] = "one", ["old.amplet"] = "old", ["new.amplet"] = null };

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_restore_that_stops_at_any_file_changes_nothing_and_the_next_try_works(bool cancelled)
    {
        int stopped = 0;
        for (int step = 1; ; step++)
        {
            FaultyFileSystem files = new(new PhysicalFileSystem(), 0);
            using HistoryRig r = await HistoryRig.CreateAsync(files, ("song.amplet", "one"), ("old.amplet", "old"));
            string first = r.History.LineOf("garage").Head;
            r.Write("song.amplet", "two");
            r.Write("new.amplet", "new");
            File.Delete(Path.Combine(r.Root, "old.amplet"));
            string head = (await r.History.CheckpointAsync("second"))!.NodeId;

            using CancellationTokenSource stop = new();
            int at = files.Operations + step;
            if (cancelled) files.Before = n => { if (n == at) stop.Cancel(); };
            else files.FailAt = at;
            Exception? failed = await Record.ExceptionAsync(() => r.History.RestoreRevisionAsync(first, stop.Token).AsTask());
            files.FailAt = 0;
            files.Before = null;
            if (failed is null)
            {
                Assert.Equal(Wanted, State(r));
                break;   // every place where it can stop was tried
            }

            stopped++;
            if (r.History.LineOf("garage").Head == head)
            {
                Assert.Equal(Now, State(r));
                Assert.False(await r.History.IsDirtyAsync());
                await r.History.RestoreRevisionAsync(first);
            }

            Assert.Equal(Wanted, State(r));   // also when it stopped after the last step: then the branch and the files went on together
            Assert.False(await r.History.IsDirtyAsync());
        }

        Assert.True(stopped >= 3, $"It stopped only {stopped} times.");
    }

    // about 30 s: the command timeout of the SQLite library outlasts the busy_timeout of 5 s
    [Fact]
    [Trait("Speed", "Slow")]
    public async Task A_history_that_cannot_be_written_gives_the_files_back()
    {
        FaultyFileSystem files = new(new PhysicalFileSystem(), 0);
        using HistoryRig r = await HistoryRig.CreateAsync(files, ("song.amplet", "one"), ("old.amplet", "old"));
        string first = r.History.LineOf("garage").Head;
        r.Write("song.amplet", "two");
        r.Write("new.amplet", "new");
        File.Delete(Path.Combine(r.Root, "old.amplet"));
        string head = (await r.History.CheckpointAsync("second"))!.NodeId;
        using (SqliteConnection other = new($"Data Source={Path.Combine(r.Root, ".ample", "history.db")};Pooling=False"))
        {
            other.Open();
            using SqliteCommand command = other.CreateCommand();
            command.CommandText = "BEGIN IMMEDIATE";
            bool locked = false;
            files.Before = _ =>
            {
                if (!locked) command.ExecuteNonQuery();   // from the first file on, another program writes: the history can be read and not written
                locked = true;
            };
            await Assert.ThrowsAnyAsync<Exception>(() => r.History.RestoreRevisionAsync(first).AsTask());
            files.Before = null;
            Assert.True(locked);
        }

        Assert.Equal(Now, State(r));
        Assert.Equal(head, r.History.LineOf("garage").Head);
        Assert.False(await r.History.IsDirtyAsync());
        await r.History.RestoreRevisionAsync(first);
        Assert.Equal(Wanted, State(r));
    }

    private static Dictionary<string, string?> State(HistoryRig r) => Now.Keys.ToDictionary(p => p, r.Read);
}
