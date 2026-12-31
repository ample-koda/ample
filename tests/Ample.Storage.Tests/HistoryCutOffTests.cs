using Ample.Core.Abstractions;
using Ample.Language;
using Ample.Storage.BlackBox;
using Ample.Storage.History;

namespace Ample.Core.Tests;

/// <summary>What is named as "cut off" is only a change that an earlier run stopped in the middle of: not one that runs, and not one whose checkpoint is there.</summary>
public sealed class HistoryCutOffTests
{
    // Pins: the end record was written with the token of the request, so a request given up right after the change left a change that is done without its end
    [Fact]
    public async Task A_change_that_ended_keeps_its_end_when_the_request_was_given_up_after_it()
    {
        using HistoryRig r = await HistoryRig.CreateAsync(("song.amplet", "one"));
        using CancellationTokenSource gone = new();
        CommandBus bus = new(r.Journal, r.Context, "test");
        JournalRecord end = await bus.RunWithStartRecordAsync(
            "history.merge", "{\"from\":\"idea\",\"to\":\"garage\"}", _ => { gone.Cancel(); return ValueTask.CompletedTask; }, gone.Token);
        Assert.Equal("ok", end.Phase);
        Assert.Empty(await r.Journal.FindInterruptedAsync());

        // the same for a single command (a file that is written)
        using CancellationTokenSource goneToo = new();
        await bus.ExecuteAsync(new GivesUpAtTheEnd(goneToo), goneToo.Token);
        Assert.Empty(await r.Journal.FindInterruptedAsync());
    }

    private sealed class GivesUpAtTheEnd(CancellationTokenSource gone) : ICommand
    {
        public string Kind => "test.command";

        public string PayloadJson => "{}";

        public ValueTask<string?> PreImageAsync(CommandContext context, CancellationToken cancellationToken) => ValueTask.FromResult<string?>(null);

        public ValueTask ExecuteAsync(CommandContext context, CancellationToken cancellationToken)
        {
            gone.Cancel();
            return ValueTask.CompletedTask;
        }
    }

    // Pins: every start without an end was named, also the merge that this run of the program had just begun
    [Fact]
    public async Task A_change_that_started_after_the_open_runs_and_is_not_one_that_was_cut_off()
    {
        using HistoryRig r = await HistoryRig.CreateAsync(("song.amplet", "one"));
        JournalRecord old = await r.Journal.AppendAsync("ui", "history.promote", "start", "c1", "{\"from\":\"garage\",\"to\":\"studio\"}");
        long atOpen = r.Journal.LastSequence;
        Assert.Equal(old.Seq, atOpen);
        await r.Journal.AppendAsync("ui", "history.merge", "start", "c2", "{\"from\":\"idea\",\"to\":\"garage\"}");

        CutOffChange cut = Assert.Single(await HistoryCutOff.ReadAsync(r.Journal, atOpen, _ => false));
        Assert.Equal((old.Seq, "promote"), (cut.Seq, cut.Kind));
    }

    // the line that keeps the history routes alive: a read that stops for any reason names nothing and says why
    [Fact]
    public async Task A_read_that_fails_names_nothing_and_says_why()
    {
        using HistoryRig r = await HistoryRig.CreateAsync(("song.amplet", "one"));
        await r.Journal.AppendAsync("ui", "history.merge", "start", "c1", "{\"from\":\"idea\",\"to\":\"garage\"}");
        List<string> said = [];
        IReadOnlyList<CutOffChange> none = await HistoryCutOff.ReadOrNoneAsync(
            r.Journal, r.Journal.LastSequence, _ => throw new AmpleException("AMP5230", "the history cannot be asked"), ex => said.Add(ex.Message));
        Assert.Empty(none);
        Assert.Equal(["the history cannot be asked"], said);
        Assert.Single(await HistoryCutOff.ReadOrNoneAsync(r.Journal, r.Journal.LastSequence, _ => false, ex => said.Add(ex.Message)));
    }

    // Pins: another AMPLE that was in the middle of a merge on the project was named as cut off until it ended (review by Bob, point 1a)
    [Fact]
    public async Task A_merge_that_another_AMPLE_is_in_the_middle_of_is_not_named_as_cut_off()
    {
        using HistoryRig r = await HistoryRig.CreateAsync(("song.amplet", "one"));
        await r.Journal.AppendAsync("ui", "history.merge", "start", "c1", "{\"from\":\"idea\",\"to\":\"garage\"}");
        List<string> said = [];
        Task<IReadOnlyList<CutOffChange>> Read() =>
            HistoryCutOff.ReadOrNoneAsync(r.Journal, r.Journal.LastSequence, _ => false, ex => said.Add(ex.Message), () => r.History.TryHoldStill(150));

        // the other one has the lock of the history, as a merge has from before its start record to after its end (taken on a thread of its own: another flow)
        IDisposable other = await Task.Run(() => Assert.IsAssignableFrom<IDisposable>(r.History.TryHoldStill()));
        Assert.Empty(await Read());
        other.Dispose();
        Assert.Single(await Read());   // nobody is at work: the start without an end was cut off
        Assert.Empty(said);
    }

    // Pins: with no wait at all, a short write of this same program at the open (a first checkpoint, an autosave) hid a real cut-off for the whole session
    [Fact]
    public async Task A_short_write_of_this_program_at_the_open_does_not_hide_what_was_cut_off()
    {
        using HistoryRig r = await HistoryRig.CreateAsync(("song.amplet", "one"));
        await r.Journal.AppendAsync("ui", "history.merge", "start", "c1", "{\"from\":\"idea\",\"to\":\"garage\"}");
        IDisposable busy = await Task.Run(() => Assert.IsAssignableFrom<IDisposable>(r.History.TryHoldStill(0)));
        TaskCompletionSource asked = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<IReadOnlyList<CutOffChange>> read = Task.Run(() => HistoryCutOff.ReadOrNoneAsync(
            r.Journal,
            r.Journal.LastSequence,
            _ => false,
            ex => Assert.Fail(ex.Message),
            () =>
            {
                asked.SetResult();
                return r.History.TryHoldStill();   // it waits here for the short write
            }));
        await asked.Task;
        busy.Dispose();
        Assert.Single(await read);
    }

    // Pins: "No checkpoint was made" was said of a merge that was done: the program was killed between the checkpoint and the end record
    [Fact]
    public async Task A_change_whose_checkpoint_is_there_ended_and_is_not_named()
    {
        using HistoryRig r = await HistoryRig.CreateAsync(("song.amplet", "one"));
        await r.History.ForkAsync("idea");
        await r.History.GoAsync("idea");
        r.Write("notes.txt", "of idea");
        await r.History.CheckpointAsync("notes");
        await r.History.GoAsync("garage");
        ProjectMerge merge = ProjectMerge.Of(await r.History.ReadMergeAsync("idea"), (text, _) => throw new InvalidOperationException(text));
        NodeInfo made = await r.History.MergeAsync(merge.Sides, merge.Files(new HashSet<MergeChoice>()));
        long seq = Assert.NotNull(r.History.Node(made.NodeId).ReduxSequence);
        Assert.True(r.History.HasCheckpointOf(seq));
        Assert.False(r.History.HasCheckpointOf(seq + 1000));

        // the same records without the end: what a kill right after the checkpoint leaves
        JournalRecord start = (await r.Journal.ReadAllAsync()).Single(x => x.Seq == seq);
        Assert.Equal(("history.merge", "start"), (start.Kind, start.Phase));
        Assert.Empty(HistoryCutOff.Of([new InterruptedCommand(start)], r.History.HasCheckpointOf));
        Assert.Single(HistoryCutOff.Of([new InterruptedCommand(start)], _ => false));
    }
}
