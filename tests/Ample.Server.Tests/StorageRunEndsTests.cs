using Ample.Core.Abstractions;
using Ample.Storage.Takes;
using Microsoft.Data.Sqlite;

namespace Ample.Server.Tests;

/// <summary>
/// The work behind the storage routes (clean-up, clean-up of a song, compression, move) always ends: the state leaves "running", the error is told, what the start
/// took is given back and "storage.done" is published once. A state left on "running" refused every next clean-up with AMP5602 and kept the page asking.
/// </summary>
public sealed class StorageRunEndsTests
{
    public static TheoryData<string, string, string?> Ends => new()
    {
        { "ok", "done", null },
        { "cancel", "cancelled", null },
        { "ample", "failed", "the take bank is in use" },
        { "io", "failed", "disk full" },
        // Pins: these two kinds were not in the list of the catch: the state stayed "running" and nothing was published
        { "database", "failed", "SqliteException: SQLite Error 5: 'database is locked'." },
        { "unexpected", "failed", "InvalidOperationException: a bug" },
        // a wait inside the work that gave up is no stop by the person
        { "timeout", "failed", "OperationCanceledException: the lock was not had in time" },
    };

    [Theory]
    [MemberData(nameof(Ends))]
    public async Task Every_way_the_work_can_stop_ends_the_run_and_says_so(string how, string state, string? error)
    {
        StorageApi.Runner runner = new() { State = "running" };
        List<(string Name, string Json)> told = [];
        bool givenBack = false;
        string? stateWhileGivingBack = null;
        using CancellationTokenSource stop = new();
        await StorageApi.RunToTheEndAsync(
            runner,
            (progress, _) =>
            {
                progress.Report(new StorageProgress(1, 3, 10, 30));   // the part that was done before it stopped
                return how switch
                {
                    "ok" => Task.FromResult(new StorageProgress(3, 3, 30, 30)),
                    "cancel" => throw Stopped(stop),
                    "timeout" => throw new OperationCanceledException("the lock was not had in time"),
                    "ample" => throw new AmpleException("AMP5602", "the take bank is in use"),
                    "io" => throw new IOException("disk full"),
                    "database" => throw new SqliteException("SQLite Error 5: 'database is locked'.", 5),
                    _ => throw new InvalidOperationException("a bug"),
                };
            },
            (name, data) => told.Add((name, System.Text.Json.JsonSerializer.Serialize(data))),
            stop.Token,
            () => (givenBack, stateWhileGivingBack) = (true, runner.State));

        Assert.Equal((state, error), (runner.State, runner.Error));
        Assert.True(givenBack);
        Assert.Equal("running", stateWhileGivingBack);   // no next run can begin before the gate is back
        Assert.Equal(how == "ok" ? new StorageProgress(3, 3, 30, 30) : new StorageProgress(1, 3, 10, 30), runner.Progress);   // what was done stays true
        Assert.Equal(["storage.progress", "storage.done"], told.Select(t => t.Name));
        Assert.Contains($"\"state\":\"{state}\"", told[^1].Json, StringComparison.Ordinal);
        Assert.Contains(how == "ok" ? "\"Bytes\":30" : "\"Bytes\":10", told[^1].Json, StringComparison.Ordinal);
    }

    private static OperationCanceledException Stopped(CancellationTokenSource stop)
    {
        stop.Cancel();
        return new OperationCanceledException(stop.Token);
    }

    [Fact]
    public async Task A_page_that_cannot_be_told_of_the_progress_does_not_stop_the_work()
    {
        StorageApi.Runner runner = new() { State = "running" };
        await StorageApi.RunToTheEndAsync(
            runner,
            (progress, _) =>
            {
                progress.Report(new StorageProgress(1, 2, 5, 10));
                return Task.FromResult(new StorageProgress(2, 2, 10, 10));
            },
            (name, _) => { if (name == "storage.progress") throw new InvalidOperationException("no page listens"); },
            CancellationToken.None);
        Assert.Equal(("done", null, new StorageProgress(2, 2, 10, 10)), (runner.State, runner.Error, runner.Progress));
    }

    [Fact]
    public async Task A_failure_while_giving_back_or_while_telling_still_ends_the_run()
    {
        StorageApi.Runner runner = new() { State = "running" };
        await StorageApi.RunToTheEndAsync(
            runner,
            (_, _) => Task.FromResult(new StorageProgress(1, 1, 5, 5)),
            (name, _) => { if (name == "storage.done") throw new InvalidOperationException("no page listens"); },
            CancellationToken.None,
            () => throw new IOException("the gate is gone"));
        Assert.Equal(("failed", "IOException: the gate is gone"), (runner.State, runner.Error));
    }
}
