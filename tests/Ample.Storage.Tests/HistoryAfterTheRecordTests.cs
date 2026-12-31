using Ample.Core.Abstractions;
using Ample.Storage.BlackBox;
using Ample.Storage.History;

namespace Ample.Core.Tests;

/// <summary>
/// What comes after the history recorded a change: an error or a cancel there must not undo half of it. The files go back only when the history did not move, and the
/// journal says that a command went well when it did.
/// </summary>
public sealed class HistoryAfterTheRecordTests
{
    private static async Task<string> IdeaAsync(HistoryRig r)
    {
        await r.History.CheckpointAsync("start");
        await r.History.ForkAsync("idea");
        await r.History.GoAsync("idea");
        r.Write("song.amplet", "idea 1");
        string id = (await r.History.CheckpointAsync("idea 1"))!.NodeId;
        await r.History.GoAsync("garage");
        return id;
    }

    // Pins: RestoreAndAsync put the files back on any error of the record, also one that came after the history had moved: the branch then held files the folder did not.
    [Theory]
    [InlineData("go")]
    [InlineData("restore")]
    [InlineData("promote")]
    public async Task An_error_after_the_history_moved_leaves_the_files_that_belong_to_it(string command)
    {
        using HistoryRig r = await HistoryRig.CreateAsync(("song.amplet", "start"));
        string idea = await IdeaAsync(r);
        r.History.AfterRecord = () => throw new IOException("after the commit");
        await Assert.ThrowsAsync<IOException>(async () =>
        {
            if (command == "go") await r.History.GoAsync("idea");
            else if (command == "restore") await r.History.RestoreRevisionAsync(idea);
            else await r.History.PromoteAsync("idea", "garage");
        });
        r.History.AfterRecord = null;

        Assert.Equal("idea 1", r.Read("song.amplet"));
        Assert.Equal(command == "go" ? "idea" : "garage", r.History.CurrentLine);
        Assert.False(await r.History.IsDirtyAsync(), "the folder is not what the open branch holds");
    }

    // The other side stays: an error while the history did not move gives the files back.
    [Fact]
    public async Task An_error_before_the_history_moved_gives_the_files_back()
    {
        using HistoryRig r = await HistoryRig.CreateAsync(("song.amplet", "start"));
        await IdeaAsync(r);
        string head = r.History.LineOf("garage").Head;
        using (Microsoft.Data.Sqlite.SqliteConnection c = new($"Data Source={Path.Combine(r.Root, ".ample", "history.db")};Pooling=False"))
        {
            c.Open();
            using Microsoft.Data.Sqlite.SqliteCommand drop = c.CreateCommand();
            drop.CommandText = "DROP TABLE h_node_merges";
            drop.ExecuteNonQuery();
        }

        await Assert.ThrowsAnyAsync<Exception>(async () => await r.History.PromoteAsync("idea", "garage"));
        Assert.Equal("start", r.Read("song.amplet"));
        Assert.Equal(head, r.History.LineOf("garage").Head);
    }

    private sealed class Cancels(CancellationTokenSource source) : ICommand
    {
        public string Kind => "test.cancels";

        public string PayloadJson => "{}";

        public ValueTask<string?> PreImageAsync(CommandContext context, CancellationToken cancellationToken) => ValueTask.FromResult<string?>(null);

        public ValueTask ExecuteAsync(CommandContext context, CancellationToken cancellationToken)
        {
            source.Cancel();   // the work is done, and then the caller gives up
            return ValueTask.CompletedTask;
        }
    }

    // Pins: the "ok" record was written with the token of the caller, so a cancel right after the work reported a command that happened as cancelled, and the journal kept a
    // start without an end (shown as interrupted).
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_cancel_after_the_work_was_done_still_records_that_it_went_well(bool command)
    {
        using HistoryRig r = await HistoryRig.CreateAsync(("song.amplet", "start"));
        CommandBus bus = new(r.Journal, r.Context, "test");
        using CancellationTokenSource source = new();
        if (command)
        {
            await bus.ExecuteAsync(new Cancels(source), source.Token);
        }
        else
        {
            await bus.RunAsync("test.cancels", "{}", () =>
            {
                source.Cancel();
                return ValueTask.CompletedTask;
            }, source.Token);
        }

        Assert.Empty(await r.Journal.FindInterruptedAsync());
    }
}
