using System.Diagnostics;
using System.Globalization;
using Xunit.Abstractions;
using Corpus = Ample.Core.Tests.PulseParallelCorpus;
using P = Ample.Core.Tests.PulseSegmentPlannerTests;

namespace Ample.Core.Tests;

/// <summary>
/// T11 S5: the background checkpoint walk runs ready block-bars on lanes of the pool and works first on the blocks a seek needs. What it must keep: the states, their hashes and
/// the transitions are the serial walk's whatever the number of workers and the timing (and a seek afterwards is Build's bytes); a seek's blocks get their checkpoints before the
/// others; a newer seek re-targets and keeps the bars that were finished; a request the walk serves does not make it stand aside.
/// </summary>
public sealed class PulseWalkTargetedTests(ITestOutputHelper output)
{
    private const int Bars = 16;
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(120);

    // two independent chains (a and b: a synth, a filter, a delay each) under one mixer: a seek that needs only the b chain leaves the a chain alone
    private static readonly CorpusCase Chains = new(
        "two-chains",
        "T11 S5: two independent chains of stateful blocks",
        P.Header() + $"midi-clip chords at 1 for {Bars} {{\n  chords Am F C G Am F C G Am F C G Am F C G\n}}\n"
        + Chain("a") + Chain("b")
        + "mixer mix {\n  gains -3 -6\n  pan l r\n  from da.audio -> audio1\n  from db.audio -> audio2\n}\n"
        + "master master {\n  from mix.audio -> audio\n}\n",
        Bars,
        [new CorpusRequest("master", 0), new CorpusRequest("master", 9), new CorpusRequest("master", Bars - 1)]);

    private static string Chain(string x) =>
        // chain b has another cutoff: a synth builds with seed 0 (BuildEngine.RenderSeed), so two equal chains would be one chain with shared keys
        $"synth s{x} at 1 for {Bars} {{\n{(x == "b" ? "  cutoff 6000 Hz\n" : string.Empty)}  from chords.notes -> notes\n}}\n"
        + $"filter f{x} {{\n  type lowpass\n  cutoff 900 Hz\n  from s{x}.audio -> audio\n}}\n"
        + $"delay d{x} {{\n  time 250 ms\n  feedback 35 %\n  from f{x}.audio -> audio\n}}\n";

    private static (Planner Planner, SegmentStore Store, StateLedger Ledger) Fresh(Corpus.Built built, long maxStateBytes = 0)
    {
        SegmentStore store = new(1L << 30, P.Bar, maxSegmentBars: 1);
        StateLedger ledger = maxStateBytes > 0 ? new StateLedger { MaxStateBytes = maxStateBytes } : new StateLedger();
        Planner planner = new(EngineRig.Spec, built.Doc, built.Notes, built.Case.Bars, P.FromStart, Start.Checkpoint, new Checkpoints(), store, ledger)
        {
            ProjectRoot = built.ProjectRoot,
            Controls = built.Controls.Count > 0 ? built.Controls : null,
        };
        return (planner, store, ledger);
    }

    // everything a finished walk leaves: the hash of every walked block's state at every bar, and the ledger's transitions
    private static List<string> Snapshot(Planner planner, StateLedger ledger)
    {
        List<string> lines = [];
        foreach (string block in planner.WalkedBlocks.Order(StringComparer.Ordinal))
        {
            int last = (int)((planner.Length(block) + P.Bar - 1) / P.Bar) - 1;
            for (int bar = 0; bar <= last; bar++) lines.Add(string.Create(CultureInfo.InvariantCulture, $"state {block}@{bar}={planner.BarState(block, bar)}"));
        }

        lines.AddRange(ledger.Transitions.Select(t => $"transition {t.Key}={t.Value}").Order(StringComparer.Ordinal));
        return lines;
    }

    private static SegmentWalk WalkAll(Planner planner, SegmentStore store, int workers, CorpusJitter? jitter = null)
    {
        SegmentScheduler scheduler = new(1);
        SegmentJobs jobs = new(scheduler, store, planner, (b, f, t, o) => planner.SegKey(b, f, t, o), workers) { WalkLanes = workers };
        try
        {
            if (jitter is { Seed: not 0 })
            {
                planner.Probe = point => jitter.Point(point);
                if (jobs.Pool is { } pool) pool.Probe = point => jitter.Point("pool-" + point);
            }

            SegmentWalk walk = jobs.StartCheckpointWalk(TimeSpan.Zero);
            Assert.True(walk.Ticket.Wait(Patience), "the walk did not end");
            Assert.Equal(SegmentJobEnd.Done, walk.Ticket.End);
            return walk;
        }
        finally
        {
            jobs.Dispose();
            scheduler.Dispose();
        }
    }

    public static TheoryData<string> CaseNames() => [.. new[] { "reverse-chain", "keyed-compressor", "stateful-filters", "placed-bus-crossfade", "mixer-many-inputs" }];

    [Theory]
    [MemberData(nameof(CaseNames))]
    [Trait("Speed", "Slow")]
    public async Task The_walk_on_1_2_and_4_workers_with_jitter_leaves_the_same_states_and_a_seek_is_Builds_take(string name)
    {
        CorpusCase corpus = Corpus.Cases.Single(c => c.Name == name);
        using Corpus.Built built = await Corpus.Built.CreateAsync(corpus);
        List<string>? reference = null;
        foreach (int workers in new[] { 1, 2, 4 })
        {
            foreach (int seed in workers == 1 ? new[] { 0 } : new[] { 0, 5 })
            {
                (Planner planner, SegmentStore store, StateLedger ledger) = Fresh(built);
                SegmentWalk walk = WalkAll(planner, store, workers, new CorpusJitter(seed));
                string label = $"{name}, {workers} workers, jitter {seed}";
                Assert.Empty(planner.WalkFailed);
                Assert.True(walk.Units > 0, label + ": the walk took no bar");
                List<string> snapshot = Snapshot(planner, ledger);
                reference ??= snapshot;
                Assert.True(reference.SequenceEqual(snapshot), label + ": the states or the transitions differ from the serial walk");

                // a seek after the walk is Build's take, from the checkpoints the lanes made
                foreach (int bar in new[] { 3, corpus.Bars - 1 })
                {
                    long a = (long)bar * P.Bar, b = a + P.Bar;
                    Assert.Equal(0, P.Differ(planner.Fork().Range("master", a, b), built.Wanted["master"], a, b));
                }

                output.WriteLine($"{label}: {walk.Units} block-bars, {walk.Aborted} aborted, {walk.Deferred} deferred, {snapshot.Count} lines equal");
            }
        }
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task The_memory_bound_holds_when_lanes_make_the_checkpoints_and_a_dropped_state_is_made_again_exactly()
    {
        using Corpus.Built built = await Corpus.Built.CreateAsync(Chains);
        (Planner reference, SegmentStore refStore, StateLedger refLedger) = Fresh(built);
        WalkAll(reference, refStore, 1);
        long one = refLedger.LargestStateBytes;
        long bound = 6 * one;   // far below the states of two chains of 16 bars: the farthest checkpoints go and come back by advancing
        (Planner planner, SegmentStore store, StateLedger ledger) = Fresh(built, bound);
        WalkAll(planner, store, 4);
        Assert.True(ledger.Evicted > 0, "the bound was never reached");
        Assert.True(ledger.PeakStateBytes <= bound + ledger.LargestStateBytes, $"peak {ledger.PeakStateBytes} against the bound {bound}");
        Assert.True(Snapshot(reference, refLedger).SequenceEqual(Snapshot(planner, ledger)));
        long a = (long)(Bars - 2) * P.Bar, b = a + P.Bar;
        Assert.Equal(0, P.Differ(planner.Fork().Range("master", a, b), built.Wanted["master"], a, b));
        output.WriteLine($"bound {bound / 1024} KiB, peak {ledger.PeakStateBytes / 1024} KiB, {ledger.Evicted} dropped, {ledger.RecomputedBars} bars made again");
    }

    // ---------------------------------------------------------------- the target

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task A_seek_gets_the_checkpoints_of_the_blocks_it_needs_before_the_others()
    {
        using Corpus.Built built = await Corpus.Built.CreateAsync(Chains);
        (Planner planner, _, StateLedger ledger) = Fresh(built);
        Assert.True(planner.Retarget("db", 9L * P.Bar, 10L * P.Bar) > 0);
        Assert.Equal(9, planner.CurrentTarget.Bar);
        Assert.Equal(["db", "fb", "sb"], planner.CurrentTarget.Needed.Keys.Order(StringComparer.Ordinal));
        int calls = 0;
        while (planner.WalkFrontier("db") < 9)
        {
            Assert.True(planner.WalkOne(null, CancellationToken.None));
            Assert.True(++calls < 200, "the b chain never reached the seek");
        }

        string[] advanced = [.. planner.AdvancedBars.Select(x => x.Block).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];
        Assert.Equal(["db", "fb", "sb"], advanced);   // not one bar of the a chain yet
        Assert.Equal(0, planner.WalkFrontier("da") + planner.WalkFrontier("fa") + planner.WalkFrontier("sa"));
        Assert.True(ledger.Holds("db", 9), "the delay has its state at the seek's bar");

        // and then the rest is walked, as before
        while (planner.WalkOne(null, CancellationToken.None))
        {
        }

        Assert.Equal(Bars - 1, planner.WalkFrontier("da"));
        output.WriteLine($"the b chain reached bar 9 in {calls} steps; the a chain was left alone until then");
    }

    [Fact]
    public async Task A_block_is_taken_only_when_what_it_reads_has_come_far_enough()
    {
        using Corpus.Built built = await Corpus.Built.CreateAsync(Chains);
        (Planner planner, _, _) = Fresh(built);
        Assert.True(planner.WalkOne(null, CancellationToken.None));
        // without the rule the first block by name (the delay da) is taken and drags the synth and the filter before it inline
        Assert.Equal(1, planner.WalkFrontier("sa") + planner.WalkFrontier("sb"));
        Assert.Equal(0, planner.WalkFrontier("da") + planner.WalkFrontier("db") + planner.WalkFrontier("fa") + planner.WalkFrontier("fb"));
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task A_bar_nobody_waits_for_is_dropped_at_once_in_instruments_and_effects_and_leaves_no_partial_state()
    {
        using Corpus.Built built = await Corpus.Built.CreateAsync(Chains);
        (Planner clean, SegmentStore cleanStore, StateLedger cleanLedger) = Fresh(built);
        WalkAll(clean, cleanStore, 1);
        List<string> want = Snapshot(clean, cleanLedger);
        foreach (int limit in new[] { 3, 40, 150, 400 })
        {
            (Planner planner, _, StateLedger ledger) = Fresh(built);
            int calls = 0, over = 0, dropped = 0;
            bool Obsolete()
            {
                if (++calls <= limit) return false;
                over++;
                return true;
            }

            // a bar is stopped after `limit` checks of its own, then taken whole: each place of a bar's work is hit by some limit
            while (true)
            {
                calls = 0;
                over = 0;
                try
                {
                    if (!planner.WalkOne(Obsolete, CancellationToken.None)) break;
                }
                catch (OperationCanceledException)
                {
                    dropped++;
                    Assert.InRange(over, 1, 3);   // it stopped at the first check after the answer turned true, not a chunk later
                    planner.WalkOne(null, CancellationToken.None);
                }
            }

            while (planner.WalkOne(null, CancellationToken.None))
            {
            }

            Assert.True(want.SequenceEqual(Snapshot(planner, ledger)), $"limit {limit}: a dropped bar left something behind");
            output.WriteLine($"limit {limit}: {dropped} bars dropped, states equal the clean walk");
        }
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task A_newer_seek_to_a_warm_place_ends_the_wait_of_an_older_cold_one()
    {
        using Corpus.Built built = await Corpus.Built.CreateAsync(Chains);
        (Planner planner, _, _) = Fresh(built);
        planner.Retarget("db", 12L * P.Bar, 13L * P.Bar);
        Assert.True(planner.TargetPending);
        while (planner.WalkFrontier("db") < 3) Assert.True(planner.WalkOne(null, CancellationToken.None));
        Assert.True(planner.Retarget("db", 2L * P.Bar, 3L * P.Bar) > 0);   // nothing is missing there
        Assert.Empty(planner.CurrentTarget.Needed);
        Assert.False(planner.TargetPending, "the old seek went on being waited for: the walk would take the cores from the playback of the new one");
    }

    [Fact]
    public async Task An_older_seek_that_finishes_its_plan_last_does_not_overwrite_the_newer_target()
    {
        using Corpus.Built built = await Corpus.Built.CreateAsync(Chains);
        (Planner planner, _, _) = Fresh(built);
        using ManualResetEventSlim atPublish = new(false), release = new(false);
        int first = 0;
        planner.Probe = point =>
        {
            if (point != "target" || Interlocked.Exchange(ref first, 1) != 0) return;
            atPublish.Set();   // the older request: held just before it publishes
            Assert.True(release.Wait(TimeSpan.FromSeconds(30)));
        };
        Task<int> older = Task.Run(() => planner.Retarget("da", 6L * P.Bar, 7L * P.Bar));
        Assert.True(atPublish.Wait(TimeSpan.FromSeconds(30)));
        int newer = planner.Retarget("db", 9L * P.Bar, 10L * P.Bar);   // began later, publishes first
        Assert.True(newer > 0);
        release.Set();
        Assert.Equal(0, await older);   // it learns that it is not the target
        Assert.Equal(9, planner.CurrentTarget.Bar);
        Assert.Equal(newer, planner.CurrentTarget.Epoch);
        Assert.Contains("db", planner.CurrentTarget.Needed.Keys);
        Assert.DoesNotContain("da", planner.CurrentTarget.Needed.Keys);
    }

    // ---------------------------------------------------------------- playback goes first

    [Fact]
    public void Playback_is_behind_while_the_ring_holds_less_than_a_window_and_not_when_it_holds_more()
    {
        const int bars = 16;
        SegmentStore store = new(1L << 30, P.Bar, maxSegmentBars: 1);
        for (int bar = 0; bar < bars; bar++)
        {
            long a = (long)bar * P.Bar;
            store.Publish($"k{a}", a, a + P.Bar, [new short[P.Bar], new short[P.Bar]], P.Bar);
        }

        SegmentInput input = new(store, (a, b) => $"k{a}", (long)bars * P.Bar, windowBars: 4);
        input.Seek(0);
        Assert.True(SegmentJobs.Behind(input), "after a seek nothing is held yet");
        while (input.Feed() == SegmentFeed.Filled)
        {
        }

        Assert.True(input.BufferedFrames >= input.WindowFrames);
        Assert.False(SegmentJobs.Behind(input), "a window and more is held: the walk may use the slack");
        short[] left = new short[(int)(input.BufferedFrames - (input.WindowFrames / 2))], right = new short[left.Length];
        Assert.Equal(left.Length, input.Pull(left, right));
        Assert.True(SegmentJobs.Behind(input), "the audio thread has drunk the ring below a window");
        input.Seek(5L * P.Bar);
        Assert.True(SegmentJobs.Behind(input), "a seek empties the ring");
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task The_walk_makes_its_input_segments_in_a_store_of_its_own_and_leaves_the_playing_store_alone()
    {
        using Corpus.Built built = await Corpus.Built.CreateAsync(Chains);
        (Planner planner, SegmentStore store, _) = Fresh(built);
        SegmentWalk walk = WalkAll(planner, store, 3);
        Assert.True(walk.Units > 0);
        // the walk rendered every input bar of the chains, and none of those segments went into the store a person plays from (a full store would evict what is played)
        Assert.Equal(0, store.Stats().FramesPublished);
        long a = 4L * P.Bar, b = a + P.Bar;
        Assert.Equal(0, P.Differ(planner.Fork().Range("master", a, b), built.Wanted["master"], a, b));
        Assert.True(store.Stats().FramesPublished > 0);
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task The_lanes_take_no_new_bar_while_playback_is_behind_and_go_on_when_it_is_not()
    {
        using Corpus.Built built = await Corpus.Built.CreateAsync(Chains);
        (Planner planner, SegmentStore store, _) = Fresh(built);
        using SegmentScheduler scheduler = new(1);
        using SegmentJobs jobs = new(scheduler, store, planner, (b, f, t, o) => planner.SegKey(b, f, t, o), 3) { WalkLanes = 3, PlaybackOverride = true };
        using SegmentWalk walk = jobs.StartCheckpointWalk(TimeSpan.Zero);
        Thread.Sleep(500);
        Assert.Equal(0, walk.Units);
        Assert.True(walk.Deferred > 0);
        jobs.PlaybackOverride = false;
        Stopwatch clock = Stopwatch.StartNew();
        while (walk.Units < 5 && clock.Elapsed < Patience) Thread.Sleep(2);
        Assert.True(walk.Units >= 5, "the walk did not use the slack");
        jobs.PlaybackOverride = true;   // playback is behind again: the bar in hand is dropped and no new one is taken
        Thread.Sleep(300);
        long settled = walk.Units;
        Thread.Sleep(500);
        Assert.Equal(settled, walk.Units);
        output.WriteLine($"{settled} block-bars in the slack, none while playback was behind, {walk.Aborted} bars dropped for it");
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task A_newer_seek_retargets_and_the_bars_that_were_finished_stay()
    {
        using Corpus.Built built = await Corpus.Built.CreateAsync(Chains);
        (Planner planner, _, StateLedger ledger) = Fresh(built);
        int first = planner.Retarget("db", 12L * P.Bar, 13L * P.Bar);
        for (int i = 0; i < 12; i++) Assert.True(planner.WalkOne(null, CancellationToken.None));
        int reached = planner.WalkFrontier("sb");
        Assert.InRange(reached, 1, 11);
        int walked = planner.AdvancedBars.Count;
        int second = planner.Retarget("da", 6L * P.Bar, 7L * P.Bar);
        Assert.True(second > first);
        while (planner.WalkFrontier("da") < 6) Assert.True(planner.WalkOne(null, CancellationToken.None));
        string[] after = [.. planner.AdvancedBars.Skip(walked).Select(x => x.Block).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];
        Assert.Equal(["da", "fa", "sa"], after);   // the walk went to the new place at once
        Assert.True(planner.WalkFrontier("sb") >= reached, "what the old target had finished stays");
        Assert.True(ledger.Holds("sb", reached), "and its checkpoint stays");
        output.WriteLine($"b chain at bar {reached} when the seek moved; the a chain reached bar 6 with {planner.AdvancedBars.Count - walked} bars");
    }

    [Theory]
    [InlineData(1)]   // no lane is ever idle: with a wrong order this one stands still
    [InlineData(3)]   // an idle lane may take the other chain, and does not hold up the seek's
    [Trait("Speed", "Slow")]
    public async Task Lanes_on_the_pool_work_on_the_needed_chain_first_and_leave_the_other_alone(int lanes)
    {
        using Corpus.Built built = await Corpus.Built.CreateAsync(Chains);
        (Planner planner, SegmentStore store, StateLedger ledger) = Fresh(built);
        planner.Retarget("db", 12L * P.Bar, 13L * P.Bar);
        // a lane that takes a bar of the a chain is held there until the b chain is where the seek needs it. Only an idle lane may take one, and how many it would make depends
        // on the computer, so they are not counted. The last lane that is free always has a bar of the b chain to take
        using ManualResetEventSlim there = new(false);
        int held = 0;
        planner.Probe = point =>
        {
            if (there.IsSet || point is not ("walk:sa" or "walk:fa" or "walk:da")) return;
            Interlocked.Increment(ref held);
            there.Wait(Patience);
        };
        using SegmentScheduler scheduler = new(1);
        // one batch of lanes lasts until the b chain is there: the next batch waits for the lanes that are held
        using SegmentJobs jobs = new(scheduler, store, planner, (b, f, t, o) => planner.SegKey(b, f, t, o), 3) { WalkLanes = lanes, WalkSlice = Patience };
        using SegmentWalk walk = jobs.StartCheckpointWalk(TimeSpan.Zero);
        bool reached = SpinWait.SpinUntil(() => planner.WalkFrontier("db") >= 12, TimeSpan.FromSeconds(60));
        int a = planner.WalkFrontier("da") + planner.WalkFrontier("fa") + planner.WalkFrontier("sa");
        int b = planner.WalkFrontier("db") + planner.WalkFrontier("fb") + planner.WalkFrontier("sb");
        there.Set();
        output.WriteLine($"when the delay of the b chain reached bar 12: b chain {b} bars, a chain {a} bars, {held} lanes held at the a chain");
        Assert.True(reached, $"{held} lanes took a bar of the a chain while the seek's chain, at {b} bars, had bars to take");
        Assert.Equal(0, a);
        Assert.True(walk.Ticket.Wait(Patience));
        Assert.Equal(SegmentJobEnd.Done, walk.Ticket.End);
        Assert.Equal(Bars - 1, planner.WalkFrontier("da"));
        Assert.Empty(planner.WalkFailed);
        Assert.True(ledger.Holds("db", 12) || ledger.Checkpoints > 0);
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task A_seek_key_does_not_make_the_walk_stand_aside_and_its_place_becomes_the_target()
    {
        using Corpus.Built built = await Corpus.Built.CreateAsync(Chains);
        (Planner planner, SegmentStore store, _) = Fresh(built);
        (Planner other, _, _) = Fresh(built);
        using SegmentScheduler scheduler = new(1);
        using SegmentJobs jobs = new(scheduler, store, planner, (b, f, t, o) => planner.SegKey(b, f, t, o), 3) { WalkLanes = 3, MinWarmBars = 1 };
        SegmentWalk? walk = null;
        long baseline = -1;
        int progressed = 0, timedOut = 0;
        // the foreground warm-up is held until the walk has taken three more bars: only a walk that works while a seek's key is made gets that far (it is released by a timeout otherwise)
        planner.Probe = point =>
        {
            if (point != "warm") return;
            Interlocked.CompareExchange(ref baseline, walk!.Units, -1);
            Stopwatch wait = Stopwatch.StartNew();
            while (walk.Units < Interlocked.Read(ref baseline) + 3 && wait.Elapsed < TimeSpan.FromSeconds(15)) Thread.Sleep(2);
            if (wait.Elapsed < TimeSpan.FromSeconds(15)) Interlocked.Increment(ref progressed);
            else Interlocked.Increment(ref timedOut);
        };
        walk = jobs.StartCheckpointWalk(TimeSpan.Zero);
        long a = 14L * P.Bar, b = a + P.Bar;
        string key = jobs.KeyOf("master", a, b);
        Assert.Equal(other.SegKey("master", a, b), key);
        Assert.Equal(14, planner.CurrentTarget.Bar);
        Assert.True(planner.WalkFrontier("db") >= 14 && planner.WalkFrontier("da") >= 14);
        output.WriteLine($"walk units at the first warm-up task {baseline}, at the end {walk.Units}; deferred {walk.Deferred}, aborted {walk.Aborted}");
        output.WriteLine($"{progressed} warm-up tasks saw the walk work, {timedOut} timed out");
        Assert.Equal(0, timedOut);
        Assert.True(progressed > 0, "no warm-up task ran");
        Assert.True(walk.Ticket.Wait(Patience));
        walk.Dispose();
    }
}
