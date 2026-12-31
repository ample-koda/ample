using System.IO;
using Ample.Language;
using Ample.Serendipity.Playback;

namespace Ample.Serendipity.Tests;

/// <summary>
/// The branches that come in later (PulseProject.TryLaters, HandOver): a waiting branch is claimed once however many landings ask at the same time (E1,
/// issue 2550), a Cancel stops the remakes it started, and a hand-over never retires the branch that is still heard, however long the song is paused (E2,
/// issue 2551).
/// </summary>
public sealed class PulseLatersTests
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(30);   // a hang fails the test; no test waits for it

    [Fact]
    public async Task Two_landings_at_once_claim_every_waiting_branch_once()
    {
        // two background builds (or a build and the pass) land at the same moment and both try the waiting branches (PULSE2 had 172 of them)
        for (int round = 0; round < 5; round++)
        {
            PulseProject pulse = PulseProject.ForClips(new NoProject(), 44100, 44100 * 10);
            pulse.Turns = new SemaphoreSlim(4);   // its own turns: the shared ones belong to every project of the process
            TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
            const int Branches = 200;
            int made = 0;
            for (int i = 0; i < Branches; i++)
            {
                string block = "b" + i;
                pulse.MarkRendering(block);
                pulse.Later(block, Constant(1), async () =>
                {
                    Interlocked.Increment(ref made);
                    await release.Task;
                    return null;   // still waits: nothing comes in
                });
            }

            using Barrier start = new(2);
            Thread[] landings = [.. Enumerable.Range(0, 2).Select(_ => new Thread(() =>
            {
                start.SignalAndWait();
                pulse.TryLaters(_ => true);
            }))];
            foreach (Thread t in landings) t.Start();
            foreach (Thread t in landings) t.Join();

            Assert.Equal(Branches, pulse.Retried);   // claimed: once each (it was 400 of 200 before the claim moved into the lock)
            release.SetResult();
            await pulse.RemakesDone().WaitAsync(Limit);
            Assert.Equal(Branches, made);
            Assert.Null(pulse.LastError);
        }
    }

    [Fact]
    public async Task A_branch_waits_even_when_another_branch_of_its_source_starts_between_its_state_and_its_wait()
    {
        // #2748: the inputs of a mixer are made at the same time; the second branch of "lead" forgot what the first had said before the first asked for it, so the
        // first played as a branch that was there and was never made again (the coldstart test counted 3 waiting branches, not 4)
        PulseProject pulse = PulseProject.ForClips(new NoProject(), 44100, 44100 * 10);
        pulse.Turns = new SemaphoreSlim(4);
        TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using IDisposable first = pulse.Unmark("lead");
        pulse.MarkRendering("lead");   // the first branch says its source is being built
        using IDisposable second = pulse.Unmark("lead");   // the second starts: it must not take back what the first said
        pulse.Later("lead", Constant(1), async () =>
        {
            await release.Task;
            return null;
        });
        Assert.Equal(1, pulse.Late);
        pulse.MarkRendering("lead");   // the second says it too, and waits as well
        pulse.Later("lead", Constant(1), async () =>
        {
            await release.Task;
            return null;
        });
        Assert.Equal(2, pulse.Late);
        release.SetResult();
        await pulse.RemakesDone().WaitAsync(Limit);
    }

    [Fact]
    public void A_source_is_forgotten_again_once_its_branches_are_made()
    {
        PulseProject pulse = PulseProject.ForClips(new NoProject(), 44100, 44100 * 10);
        pulse.MarkRendering("lead");
        using (pulse.Unmark("lead")) pulse.MarkRendering("lead");
        pulse.Unmark("lead").Dispose();   // nothing is being made now: what was said before is forgotten
        FuseChainVoice branch = Constant(1);
        Assert.Same(branch, pulse.Later("lead", branch, () => Task.FromResult<FuseChainVoice?>(null)));   // no state: the branch is there, not waiting
        Assert.Equal(0, pulse.Late);
    }

    [Fact]
    public void A_branch_that_waited_to_come_in_and_is_handed_over_again_is_retired()
    {
        // the second of two hand-overs on one swap used to overwrite the first: that branch was never heard and never retired (its takes stayed open)
        PulseProject pulse = PulseProject.ForClips(new NoProject(), 44100, 44100 * 10, nextLine: () => 1000);
        Level standIn = new(1), first = new(2), second = new(3);
        SwapInput swap = new(new FuseChainVoice(standIn, []));
        pulse.HandOver("b", swap, new FuseChainVoice(first, []));
        pulse.HandOver("b", swap, new FuseChainVoice(second, []));
        Assert.True(first.Retired);
        Assert.False(second.Retired);
        Assert.False(standIn.Retired);   // still heard until the line
        int[] got = PastTheFade(swap, 3);
        Assert.Equal(2, got[(Line + (Fade / 2)) * 2]);   // halfway: the middle of 1 and 3
    }

    [Fact]
    public void A_branch_handed_over_after_its_tree_went_is_retired()
    {
        PulseProject pulse = PulseProject.ForClips(new NoProject(), 44100, 44100 * 10, nextLine: () => 1000);
        Level standIn = new(1), late = new(2);
        SwapInput swap = new(new FuseChainVoice(standIn, []));
        swap.RetireAll();   // Stop, another tree
        pulse.HandOver("b", swap, new FuseChainVoice(late, []));
        Assert.True(swap.Retired);
        Assert.True(late.Retired);
        Assert.False(swap.Waiting);
    }

    [Fact]
    public async Task A_cancel_stops_the_remakes_that_are_being_made_and_nothing_comes_in()
    {
        // Stop or another song while remakes run: they used to hand over to the old tree and raise CameIn for a song that was gone
        PulseProject pulse = PulseProject.ForClips(new NoProject(), 44100, 44100 * 10, nextLine: () => 1000);
        const int Turns = 2, Branches = 5;
        SemaphoreSlim turns = new(Turns);
        pulse.Turns = turns;
        TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource bothIn = new(TaskCreationOptions.RunContinuationsAsynchronously);
        List<Level> madeLevels = [];
        int entered = 0, cameIn = 0;
        pulse.CameIn += _ => Interlocked.Increment(ref cameIn);
        for (int i = 0; i < Branches; i++)
        {
            string block = "b" + i;
            pulse.MarkRendering(block);
            pulse.Later(block, Constant(1), async () =>
            {
                if (Interlocked.Increment(ref entered) == Turns) bothIn.TrySetResult();   // the hook: a remake that is being made
                await release.Task;
                Level level = new(2);
                lock (madeLevels) madeLevels.Add(level);
                return new FuseChainVoice(level, []);
            });
            pulse.Unmark(block);   // its source is there: a remake would come in
        }

        pulse.TryLaters(_ => true);
        Assert.Equal(Branches, pulse.Retried);
        await bothIn.Task.WaitAsync(Limit);   // two are made now, three wait for a turn
        pulse.Cancel();
        release.SetResult();
        await pulse.RemakesDone().WaitAsync(Limit);

        Assert.Equal(Turns, Volatile.Read(ref entered));   // the three that waited for a turn were never made
        Assert.Equal(Turns, madeLevels.Count);
        Assert.All(madeLevels, l => Assert.True(l.Retired));   // what the two made never came in and is retired
        Assert.Equal(0, cameIn);
        Assert.Equal(Turns, turns.CurrentCount);   // every turn taken was given back, none twice
        Assert.Null(pulse.LastError);
    }

    [Fact]
    public async Task A_remake_that_waits_for_a_turn_leaves_on_a_cancel()
    {
        // no turn comes (another project's branches hold them all): a cancel must end the wait itself, not leave the remakes waiting for good
        PulseProject pulse = PulseProject.ForClips(new NoProject(), 44100, 44100 * 10, nextLine: () => 1000);
        SemaphoreSlim turns = new(0, 1);
        pulse.Turns = turns;
        int entered = 0;
        for (int i = 0; i < 3; i++)
        {
            string block = "b" + i;
            pulse.MarkRendering(block);
            pulse.Later(block, Constant(1), () =>
            {
                Interlocked.Increment(ref entered);
                return Task.FromResult<FuseChainVoice?>(null);
            });
        }

        pulse.TryLaters(_ => true);
        Assert.Equal(3, pulse.Retried);
        pulse.Cancel();
        await pulse.RemakesDone().WaitAsync(Limit);   // no turn was ever given: only the cancel ends them

        Assert.Equal(0, Volatile.Read(ref entered));
        Assert.Equal(0, turns.CurrentCount);   // a remake that left the wait gives back no turn it never had
        Assert.Null(pulse.LastError);
    }

    [Fact]
    public async Task A_hand_over_during_a_pause_of_more_than_a_minute_keeps_the_branch_that_is_heard()
    {
        // the wait used to end after 60 s of the wall clock and retire the old branch while it was still the one heard; a fake clock stands in for the pause
        PulseProject pulse = PulseProject.ForClips(new NoProject(), 44100, 44100 * 10, nextLine: () => 1000);
        TaskCompletionSource longPause = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource resume = new(TaskCreationOptions.RunContinuationsAsynchronously);
        int ticks = 0;
        pulse.HandOverTick = () =>
        {
            if (Interlocked.Increment(ref ticks) < 1300) return Task.CompletedTask;   // 65 s of 50 ms steps: the song stands still
            longPause.TrySetResult();
            return resume.Task;
        };
        Level old = new(1), fresh = new(2);
        SwapInput swap = new(new FuseChainVoice(old, []));
        TaskCompletionSource heard = new(TaskCreationOptions.RunContinuationsAsynchronously);
        FuseChainVoice made = new(fresh, []) { Heard = () => heard.TrySetResult() };
        pulse.HandOver("b", swap, made);

        try
        {
            await longPause.Task.WaitAsync(Limit);
            Assert.False(old.Retired);   // paused: still the branch that plays on resume
            Assert.False(heard.Task.IsCompleted);

            PastTheFade(swap, 2);   // resumed: the line goes by
            Assert.Same(made, swap.Current);
            resume.SetResult();
            await heard.Task.WaitAsync(Limit);
            await old.RetiredOnce.Task.WaitAsync(Limit);
            Assert.False(fresh.Retired);
        }
        finally
        {
            // a step of the wait takes no time here: without an end it would keep a core busy for the rest of the run
            swap.RetireAll();
            resume.TrySetResult();
        }
    }

    // paused in the middle of the fade: both are heard on resume, so neither is retired
    [Fact]
    public async Task A_branch_that_still_fades_is_not_retired()
    {
        PulseProject pulse = PulseProject.ForClips(new NoProject(), 44100, 44100 * 10, nextLine: () => Line);
        using SemaphoreSlim steps = new(0), asked = new(0);
        pulse.HandOverTick = () =>
        {
            asked.Release();
            return steps.WaitAsync();
        };
        Level old = new(1), fresh = new(2);
        SwapInput swap = new(new FuseChainVoice(old, []));
        pulse.HandOver("b", swap, new FuseChainVoice(fresh, []));
        try
        {
            Assert.True(await asked.WaitAsync(Limit));
            int[] got = new int[Line * 2];
            Assert.Equal(Line, swap.Pull(got, Line));
            Assert.Equal(200, swap.Pull(got, 200));   // the line went by, the fade did not end
            steps.Release();
            Assert.True(await asked.WaitAsync(Limit), "the wait ended within the fade");
            Assert.False(old.Retired);
            Assert.Equal(Fade, swap.Pull(got, Fade));
            steps.Release();
            await old.RetiredOnce.Task.WaitAsync(Limit);
            Assert.False(fresh.Retired);
        }
        finally
        {
            swap.RetireAll();
            steps.Release();
        }
    }

    [Fact]
    public async Task A_hand_over_that_waits_for_its_line_stops_waiting_when_the_tree_goes()
    {
        // the wait ends on what it waits for (the line, or the tree going: Stop, another song), not on a clock: after RetireAll no further step of it is taken
        PulseProject pulse = PulseProject.ForClips(new NoProject(), 44100, 44100 * 10, nextLine: () => 1000);
        TaskCompletionSource first = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource step = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource again = new(TaskCreationOptions.RunContinuationsAsynchronously);
        int ticks = 0;
        pulse.HandOverTick = () =>
        {
            if (Interlocked.Increment(ref ticks) == 1)
            {
                first.TrySetResult();
                return step.Task;
            }

            again.TrySetResult();   // a second step is a wait that did not end with the tree
            return Task.Delay(Timeout.Infinite);
        };
        SwapInput swap = new(new FuseChainVoice(new Level(1), []));
        pulse.HandOver("b", swap, new FuseChainVoice(new Level(2), []));
        await first.Task.WaitAsync(Limit);
        swap.RetireAll();
        step.SetResult();
        await Assert.ThrowsAsync<TimeoutException>(() => again.Task.WaitAsync(TimeSpan.FromMilliseconds(400)));
        Assert.Equal(1, Volatile.Read(ref ticks));
    }

    [Fact]
    public async Task A_cancel_during_a_hand_over_retires_the_old_branch_only_after_the_line()
    {
        // a Cancel (Fuse play while Pulse plays: the old tree plays on until the new one takes over) does not end the wait: the old branch is still heard
        PulseProject pulse = PulseProject.ForClips(new NoProject(), 44100, 44100 * 10, nextLine: () => 1000);
        TaskCompletionSource ticking = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource step = new(TaskCreationOptions.RunContinuationsAsynchronously);
        pulse.HandOverTick = () =>
        {
            ticking.TrySetResult();
            return step.Task;
        };
        Level old = new(1), fresh = new(2);
        SwapInput swap = new(new FuseChainVoice(old, []));
        pulse.HandOver("b", swap, new FuseChainVoice(fresh, []));
        try
        {
            await ticking.Task.WaitAsync(Limit);
            pulse.Cancel();
            Assert.False(old.Retired);

            PastTheFade(swap, 2);
            step.SetResult();
            await old.RetiredOnce.Task.WaitAsync(Limit);
            Assert.False(fresh.Retired);
        }
        finally
        {
            swap.RetireAll();   // or the wait takes a core
            step.TrySetResult();
        }
    }

    [Fact]
    public async Task A_tree_that_goes_after_the_line_leaves_no_branch_unretired()
    {
        // the line went by and the tree went before the wait saw it: the swap retires what it plays, the hand-over the branch it replaced
        PulseProject pulse = PulseProject.ForClips(new NoProject(), 44100, 44100 * 10, nextLine: () => 1000);
        TaskCompletionSource ticking = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource step = new(TaskCreationOptions.RunContinuationsAsynchronously);
        pulse.HandOverTick = () =>
        {
            ticking.TrySetResult();
            return step.Task;
        };
        Level old = new(1), fresh = new(2);
        SwapInput swap = new(new FuseChainVoice(old, []));
        TaskCompletionSource heard = new(TaskCreationOptions.RunContinuationsAsynchronously);
        pulse.HandOver("b", swap, new FuseChainVoice(fresh, []) { Heard = () => heard.TrySetResult() });
        await ticking.Task.WaitAsync(Limit);
        PastTheFade(swap, 2);   // the new branch played after the line
        swap.RetireAll();   // Stop: the tree goes
        step.SetResult();

        await old.RetiredOnce.Task.WaitAsync(Limit);
        Assert.True(fresh.Retired);
        Assert.False(heard.Task.IsCompleted);   // a tree that went is not "heard"
    }

    [Fact]
    public async Task A_branch_made_late_for_a_run_that_was_cancelled_never_reaches_the_next_run()
    {
        // a branch of the first tree lands after Stop: it used to write Ready into the next run's states and keep its streams there
        PulseProject pulse = PulseProject.ForClips(new NoProject(), 44100, 44100 * 10, nextLine: () => 1000);
        FuseChainHost.PulseStart start = new(Task.CompletedTask, pulse);
        TaskCompletionSource<(string, FuseChainVoice?, List<Stream>, Dictionary<string, string>)> job = new(TaskCreationOptions.RunContinuationsAsynchronously);
        int cameIn = 0;
        pulse.CameIn += _ => Interlocked.Increment(ref cameIn);
        start.Late("b", job.Task, 44100, 2);
        pulse.Cancel();   // Stop, or another song
        pulse.MarkRendering("b");   // the next run's own b waits for its take

        Level made = new(2);
        Closing opened = new();
        job.SetResult(("audio", new FuseChainVoice(made, []), [opened], []));
        await made.RetiredOnce.Task.WaitAsync(Limit);
        await opened.Closed.Task.WaitAsync(Limit);

        Assert.Equal(PulseTake.Rendering, pulse.States()["b"]);
        Assert.Equal(0, cameIn);
        Assert.Null(pulse.LastError);
    }

    [Fact]
    public async Task A_branch_made_late_in_a_run_that_goes_on_comes_in()
    {
        // the control of the test above: the same landing without a Cancel comes in, says so and keeps its streams
        PulseProject pulse = PulseProject.ForClips(new NoProject(), 44100, 44100 * 10, nextLine: () => 1000);
        FuseChainHost.PulseStart start = new(Task.CompletedTask, pulse);
        TaskCompletionSource<(string, FuseChainVoice?, List<Stream>, Dictionary<string, string>)> job = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource cameIn = new(TaskCreationOptions.RunContinuationsAsynchronously);
        pulse.CameIn += _ => cameIn.TrySetResult();
        start.Late("b", job.Task, 44100, 2);

        Level made = new(2);
        Closing opened = new();
        job.SetResult(("audio", new FuseChainVoice(made, []), [opened], []));
        await cameIn.Task.WaitAsync(Limit);

        Assert.Equal(PulseTake.Ready, pulse.States()["b"]);
        Assert.False(made.Retired);
        Assert.False(opened.Closed.Task.IsCompleted);
        Assert.Null(pulse.LastError);
    }

    // a stream that says when it is closed
    private sealed class Closing : MemoryStream
    {
        public TaskCompletionSource Closed { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        protected override void Dispose(bool disposing)
        {
            Closed.TrySetResult();
            base.Dispose(disposing);
        }
    }

    private const int Line = 1000, Fade = 441;   // the line of these tests, and the 10 ms two branches go over in

    // reads over the line and past the fade, from a branch of 1: the first frame is still the old one, every next one is nearer to the new one, and then it is the new one
    private static int[] PastTheFade(SwapInput swap, int level)
    {
        int[] got = new int[2 * Line * 2];
        Assert.Equal(Line, swap.Pull(got, Line));   // a pull stops at the line
        Assert.Equal(Line, swap.Pull(got.AsSpan(Line * 2), Line));
        Assert.Equal(1, got[(Line - 1) * 2]);
        Assert.Equal(1, got[Line * 2]);
        for (int f = Line; f < 2 * Line; f++) Assert.InRange(got[f * 2], got[(f - 1) * 2], level);
        Assert.All(Enumerable.Range(Line + Fade, Line - Fade), f => Assert.Equal(level, got[f * 2]));
        return got;
    }

    private static FuseChainVoice Constant(int value) => new(new Level(value), []);

    // a constant level that knows whether it was retired
    private sealed class Level(int value) : IFuseInput
    {
        private long frame;
        private int retired;

        public bool Retired => Volatile.Read(ref retired) == 1;

        public TaskCompletionSource RetiredOnce { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public int Channels => 2;

        public TakeStream? FirstTake => null;

        public int SampleRate => 44100;

        public int Contiguous() => 4096;

        public long NextFrame() => frame;

        public int Pull(Span<int> into, int frames)
        {
            into[..(frames * 2)].Fill(value);
            frame += frames;
            return frames;
        }

        public void ReadyNow()
        {
        }

        public void RetireAll()
        {
            Volatile.Write(ref retired, 1);
            RetiredOnce.TrySetResult();
        }

        public void SeekTo(long to) => frame = to;
    }

    // a project that has nothing (the branches here are made by the test)
    private sealed class NoProject : IFuseProject
    {
        public string ProjectRoot => string.Empty;

        public SpecData Spec => throw new NotSupportedException();

        public IReadOnlySet<string> StaleBlocks => new HashSet<string>();

        public AmpleDocument Parse(string text) => throw new NotSupportedException();

        public Task<(WaveSource? Sound, string Message)> BuildBlockAsync(
            string songPath, string text, string block, string? port = null, CancellationToken cancellationToken = default, BuildRun? run = null) =>
            Task.FromResult<(WaveSource?, string)>((null, "none"));

        public Task<WaveSource?> CachedBlockAsync(string songPath, string text, string block, string? port = null, CancellationToken cancellationToken = default) =>
            Task.FromResult<WaveSource?>(null);

        public Task<(byte[]? Data, int Bars, string Message)> BuildBlockDataAsync(
            string songPath, string text, string block, string output, CancellationToken cancellationToken = default) =>
            Task.FromResult<(byte[]?, int, string)>((null, 0, "none"));

        public Stream OpenBlockSound(WaveSource source, CancellationToken cancellationToken) => throw new NotSupportedException();
    }
}
