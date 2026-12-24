using Xunit.Abstractions;
using Corpus = Ample.Core.Tests.PulseParallelCorpus;
using P = Ample.Core.Tests.PulseSegmentPlannerTests;

namespace Ample.Core.Tests;

/// <summary>
/// T11 step S2 (plan/pulse/parallel-planner.md sections 6 and 8): the parallel warm-up of a cold key on the <see cref="PlanPool"/>, <c>SegmentJobs</c> with a pool and no gate, and the
/// whole determinism corpus with 2, 4 and 8 workers and seeded jitter against the serial run (and so Build).
/// </summary>
public sealed class PulseParallelWarmTests(ITestOutputHelper output)
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(60);

    public static TheoryData<string> CaseNames() => [.. Corpus.Cases.Select(c => c.Name)];

    [Theory]
    [MemberData(nameof(CaseNames))]
    [Trait("Speed", "Slow")]
    public async Task The_corpus_with_2_4_and_8_workers_and_jitter_equals_the_serial_run_and_Build(string name)
    {
        CorpusCase corpus = Corpus.Cases.Single(c => c.Name == name);
        using Corpus.Built built = await Corpus.Built.CreateAsync(corpus);
        CorpusRun serial = Corpus.Run(built);
        Assert.Empty(Corpus.Problems(serial));
        int warmed = 0, runs = 0;
        foreach (int workers in new[] { 2, 4, 8 })
        {
            foreach (int seed in new[] { 0, 3, 7 })
            {
                CorpusRun run = Corpus.Run(built, new CorpusOptions(workers, seed));
                string label = $"{name}, {workers} workers, jitter {seed}";
                Assert.Empty(Corpus.Problems(run).Select(p => label + ": " + p));   // Build's bytes, nothing made or advanced twice, every asked bar held
                Assert.Empty(Corpus.Compare(serial, run).Select(p => label + ": " + p));   // keys, bytes, results, and the work: the same transitions and bars, once each
                warmed += run.WarmedBranches;
                runs++;
            }
        }

        // a song that keeps a ledger is warmed on the pool; one that has none (the vocoder) has no chain to bring forward and runs its requests together only
        if (corpus.Ledger) Assert.True(warmed > 0, name + ": the warm-up never handed a branch to the pool");
        else Assert.Equal(0, warmed);
        output.WriteLine($"{name}: {runs} runs equal the serial run ({serial.Advanced} bars advanced, {serial.MadeSegments.Count} made); {warmed} branches warmed in all");
    }

    private static (Planner Planner, SegmentStore Store, StateLedger Ledger) Fresh(Corpus.Built built, int jitter = 0)
    {
        SegmentStore store = new(1L << 30, P.Bar, maxSegmentBars: 1);
        StateLedger ledger = new();
        Planner planner = new(EngineRig.Spec, built.Doc, built.Notes, built.Case.Bars, P.FromStart, Start.Checkpoint, new Checkpoints(), store, ledger)
        {
            ProjectRoot = built.ProjectRoot,
            Controls = built.Controls.Count > 0 ? built.Controls : null,
        };
        return (planner, store, ledger);
    }

    [Fact]
    public async Task The_plan_lists_inputs_first_asks_a_reverse_input_for_the_end_and_leaves_out_mixers_and_reverses()
    {
        using Corpus.Built built = await Corpus.Built.CreateAsync(Corpus.Cases.Single(c => c.Name == "reverse-chain"));
        (Planner planner, _, _) = Fresh(built);
        List<Planner.WarmBranch> plan = planner.WarmPlan("master", 0, P.Bar);
        output.WriteLine(string.Join("\n", plan));
        Assert.DoesNotContain(plan, b => b.Block == "back");   // the reverse is keyed through its input
        Planner.WarmBranch echo = plan.Single(b => b.Block == "echo");
        Planner.WarmBranch lead = plan.Single(b => b.Block == "lead");
        Assert.True(echo.Bar >= 6, "the delay under the reverse is read mirrored: from the end of the take, not from bar 0");
        Assert.True(lead.Level < echo.Level && echo.Level < plan.Single(b => b.Block == "room").Level, "inputs come before what reads them");
        Assert.Equal(plan, [.. plan.OrderBy(b => b.Level).ThenByDescending(b => b.Missing).ThenBy(b => b.Block, StringComparer.Ordinal)]);

        using PlanPool pool = new(3);
        Assert.True(planner.WarmTo("master", 0, P.Bar, pool, PlanPriority.Foreground, null, 1, CancellationToken.None) > 0);
        Assert.Empty(planner.WarmPlan("master", 0, P.Bar));   // everything the key reads is worked out: a second seek to the same place has nothing to warm
        Assert.Equal(0, planner.WarmTo("master", 0, P.Bar, pool, PlanPriority.Foreground, null, 1, CancellationToken.None));
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task A_key_that_is_near_what_is_held_is_not_warmed_and_a_cold_one_is()
    {
        using Corpus.Built built = await Corpus.Built.CreateAsync(Corpus.Cases.Single(c => c.Name == "stateful-filters"));
        (Planner planner, _, _) = Fresh(built);
        using PlanPool pool = new(2);
        long bar = P.Bar;
        Assert.Equal(0, planner.WarmTo("master", 5 * bar, 6 * bar, pool, PlanPriority.Foreground, null, 1000, CancellationToken.None));   // below the threshold of missing bars
        int cold = planner.WarmTo("master", 5 * bar, 6 * bar, pool, PlanPriority.Foreground, null, 8, CancellationToken.None);
        Assert.True(cold >= 2, "a cold key at bar 5 has branches");
        Assert.Equal(0, planner.WarmTo("master", 5 * bar, 6 * bar, pool, PlanPriority.Foreground, null, 1, CancellationToken.None));
        Assert.Equal(cold, planner.WarmTasks);
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task Two_branches_of_a_cold_key_run_at_the_same_moment_and_the_key_is_the_serial_one()
    {
        using Corpus.Built built = await Corpus.Built.CreateAsync(Corpus.Cases.Single(c => c.Name == "mixer-many-inputs"));
        (Planner serialPlanner, _, _) = Fresh(built);
        string want = serialPlanner.SegKey("master", 3L * P.Bar, 4L * P.Bar);
        (Planner planner, _, _) = Fresh(built);
        int arrived = 0, met = 0;
        planner.Probe = point =>
        {
            if (point != "warm") return;
            // the first two branches wait for each other: they are on two threads at once, or this times out
            if (Interlocked.Increment(ref arrived) <= 2 && SpinWait.SpinUntil(() => Volatile.Read(ref arrived) >= 2, Patience)) Interlocked.Increment(ref met);
        };
        using PlanPool pool = new(3);
        Assert.True(planner.WarmTo("master", 3L * P.Bar, 4L * P.Bar, pool, PlanPriority.Foreground, null, 1, CancellationToken.None) >= 12);
        Assert.Equal(2, met);
        Assert.Equal(want, planner.SegKey("master", 3L * P.Bar, 4L * P.Bar));
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task A_warm_up_whose_request_became_obsolete_stops_and_keeps_the_bars_it_made()
    {
        using Corpus.Built built = await Corpus.Built.CreateAsync(Corpus.Cases.Single(c => c.Name == "stateful-filters"));
        (Planner planner, _, StateLedger ledger) = Fresh(built);
        bool gone = false;
        int started = 0;
        planner.Probe = point =>
        {
            if (point == "warm" && Interlocked.Increment(ref started) == 2) Volatile.Write(ref gone, true);
        };
        using PlanPool pool = new(1);
        Assert.Throws<OperationCanceledException>(() => planner.WarmTo("master", 7L * P.Bar, 8L * P.Bar, pool, PlanPriority.Foreground, () => Volatile.Read(ref gone), 1, CancellationToken.None));
        // what finished stays, and a key asked afterwards is still the serial one
        (Planner again, _, _) = Fresh(built);
        Assert.Equal(again.SegKey("master", 7L * P.Bar, 8L * P.Bar), planner.SegKey("master", 7L * P.Bar, 8L * P.Bar));
        Assert.True(ledger.Advanced > 0, "the bars made before the stop are kept in the ledger");   // #2531: was Advanced >= 0, true for any count
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task SegmentJobs_with_workers_has_no_gate_uses_a_front_per_call_and_gives_the_serial_key()
    {
        using Corpus.Built built = await Corpus.Built.CreateAsync(Corpus.Cases.Single(c => c.Name == "stateful-filters"));
        (Planner serialPlanner, _, _) = Fresh(built);
        (Planner planner, SegmentStore store, _) = Fresh(built);
        using SegmentScheduler scheduler = new(2);
        using SegmentJobs jobs = new(scheduler, store, planner, (b, a, z, o) => planner.SegKey(b, a, z, o), workers: 4) { MinWarmBars = 1 };
        Assert.Equal(4, jobs.Workers);
        Assert.Equal(3, jobs.Pool!.Threads);
        // four callers at once, no gate between them: all get the serial key
        string[] keys = new string[4];
        Task[] callers = [.. Enumerable.Range(0, 4).Select(i => Task.Factory.StartNew(
            () => keys[i] = jobs.KeyOf("master", (long)(i + 2) * P.Bar, (long)(i + 3) * P.Bar), TaskCreationOptions.LongRunning))];
        await Task.WhenAll(callers).WaitAsync(Patience);
        for (int i = 0; i < 4; i++) Assert.Equal(serialPlanner.SegKey("master", (long)(i + 2) * P.Bar, (long)(i + 3) * P.Bar), keys[i]);
        Assert.True(planner.WarmTasks > 0);
        Assert.True(jobs.Pool.TasksRun > 0);
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task SegmentJobs_with_workers_feeds_an_input_Builds_bytes_after_a_cold_seek()
    {
        using Corpus.Built built = await Corpus.Built.CreateAsync(Corpus.Cases.Single(c => c.Name == "stateful-filters"));
        (Planner planner, SegmentStore store, _) = Fresh(built);
        using SegmentScheduler scheduler = new(2);
        using SegmentJobs jobs = new(scheduler, store, planner, (b, a, z, o) => planner.SegKey(b, a, z, o), workers: 4) { MinWarmBars = 1 };
        long length = planner.Length("master");
        SegmentInput input = new(store, (from, to, obsolete) => jobs.KeyOf("master", from, to, obsolete), length, windowBars: 4);
        using IDisposable attachment = jobs.Attach("master", input, ["master"], SegmentClass.Interactive, 0);
        long at = 3L * P.Bar;
        input.Seek(at);
        int frames = (int)P.Bar;
        short[] l = new short[frames], r = new short[frames];
        int got = 0;
        DateTime end = DateTime.UtcNow + Patience;
        while (got < frames)
        {
            got += input.Pull(l.AsSpan(got), r.AsSpan(got));
            Assert.True(DateTime.UtcNow < end, "the input never got its frames");
            Thread.Sleep(2);
        }

        short[][] take = built.Wanted["master"];
        for (int i = 0; i < frames; i++)
        {
            Assert.Equal(take[0][at + i], l[i]);
            Assert.Equal(take[1][at + i], r[i]);
        }

        Assert.True(planner.WarmTasks > 0, "the cold seek was not warmed");
    }

    [Fact]
    public void A_planner_that_is_not_concurrent_is_refused_when_workers_are_asked_for_and_ignored_for_the_environment_default()
    {
        SegmentStore store = new(1 << 20, 100);
        using SegmentScheduler scheduler = new(1);
        Assert.Throws<NotSupportedException>(() => new SegmentJobs(scheduler, store, new NotConcurrent(), (_, _, _, _) => "k", workers: 4));
        using SegmentJobs serial = new(scheduler, store, new NotConcurrent(), (_, _, _, _) => "k");
        Assert.Equal(1, serial.Workers);
        Assert.Null(serial.Pool);
    }

    private sealed class NotConcurrent : ISegmentPlanner
    {
        public long Length(string block) => 100;

        public SegmentResult Range(SegmentRequest request, CancellationToken token) => throw new NotSupportedException();
    }

    // two vocoders in one song, several planners over ONE cache and several threads: the cache's tables and tracks must not be corrupted and every result is Build's
    private static readonly CorpusCase TwoVocoders = new("two-vocoders", "S1 open item: VocoderCache between planners at the same time",
        P.Header() + "midi-clip chords at 1 for 4 {\n  chords Am F C G\n}\nsynth lead at 1 for 4 {\n  from chords.notes -> notes\n}\n"
        + "bass low at 1 for 4 {\n  from chords.notes -> notes\n}\npiano talk at 1 for 4 {\n  from chords.notes -> notes\n}\n"
        + "vocoder v1 {\n  from lead.audio -> carrier\n  from talk.audio -> modulator\n}\nvocoder v2 {\n  from low.audio -> carrier\n  from talk.audio -> modulator\n}\n"
        + "mixer mix {\n  from v1.audio -> audio1\n  from v2.audio -> audio2\n}\nmaster master {\n  from mix.audio -> audio\n}\n",
        4, [new CorpusRequest("v1", 0, 4), new CorpusRequest("v2", 0, 4)], Ledger: false);

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task Two_vocoders_prepared_by_planners_that_share_one_cache_at_the_same_time_stay_Builds_bytes()
    {
        using Corpus.Built built = await Corpus.Built.CreateAsync(TwoVocoders);
        for (int round = 0; round < 6; round++)
        {
            VocoderCache cache = new();
            Planner[] planners = [.. Enumerable.Range(0, 4).Select(_ =>
                new Planner(EngineRig.Spec, built.Doc, built.Notes, built.Case.Bars, P.FromStart) { ProjectRoot = built.ProjectRoot, VocoderStore = cache })];
            long total = 4L * P.Bar;
            int[] differ = new int[8];
            Task[] threads = [.. Enumerable.Range(0, 8).Select(t => Task.Factory.StartNew(() =>
            {
                string block = t % 2 == 0 ? "v1" : "v2";
                short[][] got = planners[t / 2].Fork().Range(block, 0, total);
                differ[t] = P.Differ(got, built.Wanted[block], 0, total);
            }, TaskCreationOptions.LongRunning))];
            await Task.WhenAll(threads).WaitAsync(Patience);
            Assert.All(differ, d => Assert.Equal(0, d));
            Assert.Equal(2, cache.ByBlock.Count);
        }
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task A_vocoder_track_that_another_planner_is_using_is_waited_for_not_shared()
    {
        using Corpus.Built built = await Corpus.Built.CreateAsync(TwoVocoders);
        VocoderCache cache = new();
        VocoderCache.Track track = cache.ByBlock.GetOrAdd("v1", static _ => new VocoderCache.Track());
        Planner planner = new(EngineRig.Spec, built.Doc, built.Notes, built.Case.Bars, P.FromStart) { ProjectRoot = built.ProjectRoot, VocoderStore = cache };
        long total = 4L * P.Bar;
        using ManualResetEventSlim held = new(false), release = new(false);
        // another planner holds the track (it is growing the lists): this one must not touch them until it lets go
        Task holder = Task.Factory.StartNew(() =>
        {
            lock (track.Gate)
            {
                held.Set();
                release.Wait(Patience);
            }
        }, TaskCreationOptions.LongRunning);
        Assert.True(held.Wait(Patience));
        Task<short[][]> made = Task.Factory.StartNew(() => planner.Fork().Range("v1", 0, total), TaskCreationOptions.LongRunning);
        await Task.Delay(TimeSpan.FromSeconds(4));
        Assert.False(made.IsCompleted, "the vocoder was prepared while another planner held its track");
        release.Set();
        await holder;

        short[][] got = await made.WaitAsync(Patience);
        Assert.Equal(0, P.Differ(got, built.Wanted["v1"], 0, total));
    }
}
