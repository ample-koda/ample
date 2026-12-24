using System.Diagnostics;
using Ample.Engine.Engine;
using Ample.Language;
using Xunit.Abstractions;
using P = Ample.Core.Tests.PulseSegmentPlannerTests;

namespace Ample.Core.Tests;

/// <summary>
/// Plan 23 T1b: the background walk makes checkpoints of the state of every instrument and effect, a far seek starts from the nearest one, and the memory of the saved states is bounded.
/// </summary>
[Collection("Performance")]
public sealed class PulseCheckpointWalkTests(ITestOutputHelper output)
{
    private const int Bars = 16, Spacing = 4;
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(120);

    private static readonly string Song = P.Header()
        + $"midi-clip chords at 1 for {Bars} {{\n  chords Am F C G\n}}\n"
        + $"synth pad at 1 for {Bars} {{\n  from chords.notes -> notes\n}}\n"
        + "filter f0 {\n  from pad.audio -> audio\n}\n"
        + "delay d0 {\n  time 250 ms\n  feedback 35 %\n  from f0.audio -> audio\n}\n"
        + "reverb r0 {\n  from d0.audio -> audio\n}\n"
        + "master master {\n  limiter -3 dB\n  from r0.audio -> audio\n}\n";

    private sealed record Made(EngineRig Rig, AmpleDocument Doc, Dictionary<string, byte[]> Notes, short[][] Want) : IDisposable
    {
        public void Dispose() => Rig.Dispose();

        public Planner Planner(StateLedger ledger, SegmentStore? store = null) =>
            new(EngineRig.Spec, Doc, Notes, Bars, P.FromStart, Start.Checkpoint, new Checkpoints(), store ?? new SegmentStore(1L << 29, P.Bar, maxSegmentBars: 1), ledger);
    }

    private static async Task<Made> MakeAsync()
    {
        EngineRig rig = await EngineRig.CreateAsync();
        AmpleDocument doc = EngineRig.Parse(Song);
        BuildReport report = await rig.Engine.BuildAsync(doc);
        Dictionary<string, byte[]> notes = new(StringComparer.Ordinal) { ["chords"] = P.NotesOf(rig, report, "chords") };
        return new Made(rig, doc, notes, P.Take(rig, report, "master"));
    }

    // runs the whole background walk of a planner on a scheduler of its own and waits for it
    private static SegmentWalk WalkAll(Planner planner, SegmentStore store)
    {
        using SegmentScheduler scheduler = new(1);
        using SegmentJobs jobs = new(scheduler, store, planner, (b, f, t, o) => planner.SegKey(b, f, t, o));
        SegmentWalk walk = jobs.StartCheckpointWalk(TimeSpan.Zero);
        Assert.True(walk.Ticket.Wait(Patience), "the walk did not end");
        Assert.Equal(SegmentJobEnd.Done, walk.Ticket.End);
        return walk;
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task A_seek_after_the_walk_is_Builds_take_and_advances_at_most_the_spacing_from_a_checkpoint()
    {
        using Made m = await MakeAsync();
        StateLedger ledger = new() { Spacing = Spacing };
        SegmentStore walkStore = new(1L << 29, P.Bar, maxSegmentBars: 1);
        Planner walker = m.Planner(ledger, walkStore);
        SegmentWalk walk = WalkAll(walker, walkStore);
        int blocks = walker.AdvancedBars.Select(x => x.Block).Distinct().Count();
        Assert.True(blocks >= 4, "the pad and the three effects have a state");
        long a = (6L * P.Bar) + 4321, b = (7L * P.Bar) + 99;
        output.WriteLine($"walk: {walk.Units} bars, {walk.Deferred} deferred, {walk.Aborted} aborted; {ledger.Checkpoints} checkpoints, {ledger.StateBytes / 1024} KiB");

        // the ledger counts from its start: a lane of the walk that is more than two bars behind its input makes some of its bars again (0 to 6, as the lanes fall), and that is no part of the seek
        long inTheWalk = ledger.RecomputedBars;
        output.WriteLine($"in the walk: {inTheWalk} bars made again");
        // a planner of its own (no segment held) on the same ledger: the seek has to start from the checkpoints, as after an edit that moved nothing before it
        Planner seek = m.Planner(ledger);
        int advancedBefore = ledger.Advanced;
        int differ = P.Differ(seek.Range("master", a, b), m.Want, a, b);
        long again = ledger.RecomputedBars - inTheWalk;
        output.WriteLine($"seek to bar 7: {differ} differ, {again} bars made again from a checkpoint, "
            + $"{ledger.Advanced - advancedBefore} transitions rendered, {seek.EffectsRestored} restored");
        Assert.Equal(0, differ);
        Assert.Equal(0, seek.EffectsApproximate);
        Assert.Equal(advancedBefore, ledger.Advanced);   // every transition was known: nothing was rendered to find a state's hash
        Assert.True(seek.EffectsRestored >= 1);
        Assert.InRange(again, 1, (long)blocks * (Spacing - 1) * 2);

        // the same seek on a cold ledger renders every bar before it
        StateLedger cold = new() { Spacing = Spacing };
        Planner coldSeek = m.Planner(cold);
        Assert.Equal(0, P.Differ(coldSeek.Range("master", a, b), m.Want, a, b));
        output.WriteLine($"cold seek: {coldSeek.AdvancedBars.Count} bars rendered against {again} made again with the walk");
        Assert.True(coldSeek.AdvancedBars.Count >= blocks * 6, "a cold seek renders from bar 1");
        Assert.True(coldSeek.AdvancedBars.Count > 3 * again, "and the walk makes the seek several times shorter");
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task A_bar_stopped_in_the_walk_keeps_the_checkpoints_that_were_finished()
    {
        using Made m = await MakeAsync();
        StateLedger ledger = new() { Spacing = Spacing };
        Planner planner = m.Planner(ledger);
        for (int i = 0; i < 400 && !ledger.Holds("r0", 8); i++) Assert.True(planner.WalkOne(null, CancellationToken.None));
        Assert.True(ledger.Holds("r0", 8), "the reverb reached bar 8");
        Assert.True(ledger.Holds("r0", 4));
        int taken = planner.WalkedBars;
        long bytes = ledger.StateBytes;
        Assert.Throws<OperationCanceledException>(() => planner.WalkOne(() => true, CancellationToken.None));   // a caller asks: the bar in hand is dropped
        Assert.Equal(taken, planner.WalkedBars);
        Assert.True(ledger.Holds("r0", 4) && ledger.Holds("r0", 8), "the finished checkpoints stay");
        Assert.True(ledger.StateBytes >= bytes);
        int calls = 0;
        Assert.Throws<OperationCanceledException>(() => planner.WalkOne(() => ++calls > 50, CancellationToken.None));   // and one stopped in the middle of rendering
        Assert.Equal(taken, planner.WalkedBars);
        while (planner.WalkOne(null, CancellationToken.None))
        {
        }

        Assert.Equal(0, ledger.Reused);   // nothing that was finished before a stop was found again, it was never forgotten
        Assert.True(ledger.Holds("r0", 12), "the walk goes on from where it stopped");
        output.WriteLine($"{planner.WalkedBars} bars walked, {planner.WalkFailed.Count} blocks given up, {ledger.Checkpoints} checkpoints");
        Assert.Empty(planner.WalkFailed);
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task A_walk_that_is_stopped_leaves_its_checkpoints_and_a_later_seek_uses_them()
    {
        using Made m = await MakeAsync();
        StateLedger ledger = new() { Spacing = Spacing };
        SegmentStore store = new(1L << 29, P.Bar, maxSegmentBars: 1);
        Planner planner = m.Planner(ledger, store);
        using SegmentScheduler scheduler = new(1);
        using SegmentJobs jobs = new(scheduler, store, planner, (b, f, t, o) => planner.SegKey(b, f, t, o));
        SegmentWalk walk = jobs.StartCheckpointWalk(TimeSpan.Zero);
        DateTime end = DateTime.UtcNow + Patience;
        while (walk.Units < 30)
        {
            Assert.True(DateTime.UtcNow < end && walk.Ticket.End == SegmentJobEnd.Pending, "the walk ended or hung before 30 bars");
            Thread.Sleep(2);
        }

        walk.Dispose();
        Assert.True(walk.Ticket.Wait(Patience));
        int checkpoints = ledger.Checkpoints;
        output.WriteLine($"stopped after {walk.Units} bars with {checkpoints} checkpoints");
        Assert.True(checkpoints >= 8 && ledger.Holds("r0", 4), "what was finished is held");
        long a = (6L * P.Bar) + 4321, b = (7L * P.Bar) + 99;
        Planner seek = m.Planner(ledger);
        Assert.Equal(0, P.Differ(seek.Range("master", a, b), m.Want, a, b));
        Assert.True(ledger.Reused > 0, "the transitions the walk found are found again");
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task The_saved_states_stay_under_the_bound_and_a_seek_is_still_Builds_take()
    {
        using Made m = await MakeAsync();
        StateLedger full = new() { Spacing = Spacing };
        SegmentStore fullStore = new(1L << 29, P.Bar, maxSegmentBars: 1);
        WalkAll(m.Planner(full, fullStore), fullStore);
        long largest = full.LargestStateBytes;
        long bound = full.StateBytes * 2 / 5;
        Assert.True(bound > 2 * largest, $"the song is too small for the test: {full.StateBytes} bytes in all, the largest state {largest}");

        StateLedger ledger = new() { Spacing = Spacing, MaxStateBytes = bound };
        SegmentStore store = new(1L << 29, P.Bar, maxSegmentBars: 1);
        WalkAll(m.Planner(ledger, store), store);
        output.WriteLine($"unbounded {full.StateBytes / 1024} KiB; bound {bound / 1024} KiB: held {ledger.StateBytes / 1024} KiB, peak {ledger.PeakStateBytes / 1024} KiB, {ledger.Evicted} dropped");
        Assert.True(ledger.Evicted > 0);
        Assert.True(ledger.StateBytes <= bound, $"{ledger.StateBytes} held over the bound {bound}");
        Assert.True(ledger.PeakStateBytes <= bound + largest, "a state is held a moment before the bound is looked at, never more");

        long a = (6L * P.Bar) + 4321, b = (7L * P.Bar) + 99;
        Planner seek = m.Planner(ledger);
        Assert.Equal(0, P.Differ(seek.Range("master", a, b), m.Want, a, b));
        Assert.True(ledger.RecomputedBars > 0, "a dropped state was made again from an earlier one");
        Assert.True(ledger.StateBytes <= bound);
    }

    [Fact]
    public void The_ledger_keeps_the_far_checkpoints_longest_and_drops_the_far_ones_first_and_the_bars_behind_the_playhead()
    {
        long[] state = new long[128];   // 1 KiB
        StateLedger ledger = new() { Spacing = 4, Dense = 3, MaxStateBytes = 12 * 1024 };
        ledger.Playhead = 50;
        for (int bar = 0; bar < 100; bar++)
        {
            long[] s = [.. state];
            s[0] = bar;
            ledger.Retain("a", bar, StateLedger.HashOf(s), s);
        }

        Assert.True(ledger.StateBytes <= 12 * 1024);
        Assert.True(ledger.Holds("a", 0));
        Assert.True(ledger.Holds("a", 48) && ledger.Holds("a", 52), "near the playhead stays");
        Assert.False(ledger.Holds("a", 8), "far from the playhead goes first");

        StateLedger order = new() { Spacing = 4, Dense = 3, MaxStateBytes = 7 * 1024 };
        order.Playhead = 10;
        for (int bar = 0; bar <= 20; bar++)
        {
            long[] s = [.. state];
            s[0] = bar;
            order.Retain("a", bar, StateLedger.HashOf(s), s);
        }

        Assert.True(order.StateBytes <= 7 * 1024);
        Assert.True(order.Holds("a", 4) && order.Holds("a", 8) && order.Holds("a", 12) && order.Holds("a", 16), "the checkpoints stay");
        Assert.False(order.Holds("a", 18) || order.Holds("a", 17), "the bars that are not checkpoints go before them");

        StateLedger dense = new() { Spacing = 8, Dense = 3 };
        for (int bar = 20; bar <= 25; bar++)
        {
            long[] s = [.. state];
            s[0] = bar;
            dense.Retain("a", bar, StateLedger.HashOf(s), s);
        }

        Assert.True(dense.Holds("a", 25) && dense.Holds("a", 24) && dense.Holds("a", 23), "the bars just behind the place asked for stay");
        Assert.False(dense.Holds("a", 22) || dense.Holds("a", 21) || dense.Holds("a", 20), "older ones that are not checkpoints go");
        Assert.True(dense.StateBytes == 3 * 1024);
    }

    // a planner whose walk takes a while and notices a caller that waits, to see who goes first
    private sealed class Slow : ICheckpointPlanner
    {
        private readonly List<string> log = [];
        private readonly Stopwatch clock = Stopwatch.StartNew();

        public IReadOnlyList<string> WalkReads => ["x"];

        public long Length(string block) => 100;

        public SegmentResult Range(SegmentRequest request, CancellationToken token) => throw new NotSupportedException();

        public void Log(string what)
        {
            lock (log) log.Add($"{clock.ElapsedMilliseconds,5} {what}");
        }

        public string[] Events
        {
            get
            {
                lock (log) return [.. log];
            }
        }

        public bool WalkOne(Func<bool>? isObsolete, CancellationToken cancel)
        {
            Log("walk-start");
            for (int i = 0; i < 40; i++)   // a bar of about 200 ms, looked at every 5 ms
            {
                Thread.Sleep(5);
                if (isObsolete is not null && isObsolete())
                {
                    Log("walk-abort");
                    throw new OperationCanceledException("a caller waits");
                }
            }

            Log("walk-end");
            return true;
        }
    }

    [Fact]
    public void A_request_that_waits_is_served_before_the_walk_and_the_walk_does_not_slip_in_between_its_steps()
    {
        Slow slow = new();
        using SegmentScheduler scheduler = new(1);
        SegmentStore store = new(1L << 20, 100);
        using SegmentJobs jobs = new(scheduler, store, slow, (block, from, to, obsolete) =>
        {
            slow.Log("key-start");
            Thread.Sleep(40);
            slow.Log("key-end");
            return "k";
        });
        using SegmentWalk walk = jobs.StartCheckpointWalk(TimeSpan.FromMilliseconds(60));
        DateTime end = DateTime.UtcNow + Patience;
        while (walk.Units < 2)
        {
            Assert.True(DateTime.UtcNow < end, "the walk never started");
            Thread.Sleep(2);
        }

        // the next unit of the walk is running (or about to) when the request comes
        while (!slow.Events[^1].EndsWith("walk-start", StringComparison.Ordinal)) Thread.Sleep(1);
        Stopwatch waited = Stopwatch.StartNew();
        jobs.KeyOf("x", 0, 1);
        Thread.Sleep(15);   // the gap between the key and the segment of one request
        jobs.KeyOf("x", 0, 1);
        long millis = waited.ElapsedMilliseconds;
        Thread.Sleep(300);
        string[] events = slow.Events;
        output.WriteLine(string.Join('\n', events));
        int k1 = Array.FindIndex(events, e => e.EndsWith("key-start", StringComparison.Ordinal));
        int k2 = Array.FindLastIndex(events, e => e.EndsWith("key-start", StringComparison.Ordinal));
        int abort = Array.FindLastIndex(events, k1, e => e.EndsWith("walk-abort", StringComparison.Ordinal));
        Assert.True(k2 > k1);
        Assert.True(abort >= 0 && abort < k1, "the bar in hand was stopped before the request started, not finished");
        Assert.DoesNotContain(events.Skip(k1).Take(k2 - k1 + 1), e => e.EndsWith("walk-start", StringComparison.Ordinal));   // none between the two steps of the request
        Assert.True(millis < 40 + 15 + 40 + 120, $"the request took {millis} ms: it waited for a whole bar of the walk");
        Assert.Contains(events.Skip(k2), e => e.EndsWith("walk-start", StringComparison.Ordinal));   // and the walk goes on after it
        Assert.True(walk.Aborted >= 1);
    }
}
