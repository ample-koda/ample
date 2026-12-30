using Ample.Audio.IO;
using Ample.Testing;
using Microsoft.Data.Sqlite;

namespace Ample.Core.Tests;

/// <summary>A switch of branches that stops half way leaves the branch, its files and its modules as they were.</summary>
public sealed class HistoryGoFailureTests
{
    private static readonly Dictionary<string, string?> Left = new() { ["song.amplet"] = "one", ["part.module"] = "module" };
    private static readonly Dictionary<string, string?> Target = new() { ["song.amplet"] = "two", ["part.module"] = null };

    // each case waits about 30 s: the command timeout of the SQLite library outlasts the busy_timeout of 5 s
    [Theory]
    [Trait("Speed", "Slow")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_history_that_cannot_be_written_gives_the_files_and_modules_back(bool changed)
    {
        FaultyFileSystem files = new(new PhysicalFileSystem(), 0);
        using HistoryRig r = await PartedAsync(files);
        if (changed) r.Write("song.amplet", "not in a checkpoint");   // the go makes a checkpoint of it first
        int checkpoints = r.History.Log("garage").Count;
        using (SqliteConnection other = new($"Data Source={Path.Combine(r.Root, ".ample", "history.db")};Pooling=False"))
        {
            other.Open();
            bool locked = false;
            files.Before = _ =>
            {
                if (!locked) Execute(other, "BEGIN IMMEDIATE");   // from the first file on, another program writes: the history can be read and not written
                locked = true;
            };
            await Assert.ThrowsAnyAsync<Exception>(() => r.History.GoAsync("sketch").AsTask());   // after the wait of SQLite for the other writer
            files.Before = null;
            Assert.True(locked);
        }

        Assert.Equal(changed ? new(Left) { ["song.amplet"] = "not in a checkpoint" } : Left, State(r));
        Assert.Equal("garage", r.History.CurrentLine);
        Assert.False(await r.History.IsDirtyAsync());
        Assert.Equal(checkpoints + (changed ? 1 : 0), r.History.Log("garage").Count);
        if (changed) Assert.Equal("auto", r.History.Log("garage")[0].Kind);
        await r.History.GoAsync("sketch");
        Assert.Equal(Target, State(r));
    }

    // guards the older rule (RestoreAsync puts back what it wrote itself): it passes with and without the rollback around the history
    [Fact]
    public async Task A_switch_that_stops_at_any_file_stays_on_the_branch_and_the_next_go_works()
    {
        int stopped = 0;
        for (int step = 1; ; step++)
        {
            FaultyFileSystem files = new(new PhysicalFileSystem(), 0);
            using HistoryRig r = await PartedAsync(files);
            files.FailAt = files.Operations + step;
            Exception? failed = await Record.ExceptionAsync(() => r.History.GoAsync("sketch").AsTask());
            files.FailAt = 0;
            if (failed is null) break;   // every place where it can stop was tried

            stopped++;
            if (r.History.CurrentLine == "garage")
            {
                Assert.Equal(Left, State(r));
                Assert.False(await r.History.IsDirtyAsync());
                await r.History.GoAsync("sketch");
            }

            Assert.Equal(Target, State(r));
        }

        Assert.True(stopped >= 1, "It never stopped.");
    }

    private static Dictionary<string, string?> State(HistoryRig r) => Left.Keys.ToDictionary(p => p, r.Read);

    // sketch changed the song and removed the module; garage is open
    private static async Task<HistoryRig> PartedAsync(Ample.Core.Abstractions.IFileSystem files)
    {
        HistoryRig r = await HistoryRig.CreateAsync(files, ("song.amplet", "one"), ("part.module", "module"));
        await r.History.ForkAsync("sketch");
        await r.History.GoAsync("sketch");
        r.Write("song.amplet", "two");
        File.Delete(Path.Combine(r.Root, "part.module"));
        await r.History.CheckpointAsync("theirs");
        await r.History.GoAsync("garage");
        return r;
    }

    private static void Execute(SqliteConnection c, string sql)
    {
        using SqliteCommand command = c.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }
}
