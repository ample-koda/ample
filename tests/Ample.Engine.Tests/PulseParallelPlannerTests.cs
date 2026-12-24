using System.Collections.Concurrent;
using System.Globalization;
using Ample.Engine.Engine;
using Ample.Language;
using Xunit.Abstractions;
using Corpus = Ample.Core.Tests.PulseParallelCorpus;
using P = Ample.Core.Tests.PulseSegmentPlannerTests;

namespace Ample.Core.Tests;

/// <summary>
/// T11 step S1 (plan/pulse/parallel-planner.md): the planner's shared tables and chains are safe for several callers at once, and what a request decides by (exact or not,
/// what it cost) is its own. The tests BYPASS <c>SegmentJobs.plannerGate</c> on purpose: they call <c>SegKey</c> and <c>Range</c> of one planner from four threads (one front,
/// and forks of it), with pauses at the points where a thread takes a chain gate, a claim or a step, and compare everything that is published with a serial run and with Build.
/// </summary>
public sealed class PulseParallelPlannerTests(ITestOutputHelper output)
{
    private const int Threads = 4;

    // two blocks that are the same chain over the same input (the same transitions: a claim is what makes one of them wait for the other)
    private static readonly CorpusCase Twins = new("twin-delays", "D2: two identical effects over one source share every transition",
        P.Header() + "midi-clip chords at 1 for 6 {\n  chords Am F C G Am F\n}\nsynth lead at 1 for 6 {\n  release 900 ms\n  from chords.notes -> notes\n}\n"
        + "delay d1 {\n  time 250 ms\n  feedback 35 %\n  from lead.audio -> audio\n}\ndelay d2 {\n  time 250 ms\n  feedback 35 %\n  from lead.audio -> audio\n}\n"
        + "mixer mix {\n  gains -3 -6\n  pan l r\n  from d1.audio -> audio1\n  from d2.audio -> audio2\n}\nmaster master {\n  from mix.audio -> audio\n}\n",
        6, [new CorpusRequest("d1", 5), new CorpusRequest("d2", 5), new CorpusRequest("master", 4, 2), new CorpusRequest("d2", 0, 6), new CorpusRequest("d1", 2, 3)]);

    private static readonly string[] CorpusNames = ["stateful-filters", "keyed-compressor", "mixer-many-inputs", "fan-out-limiter", "placed-bus-crossfade", "reverse-chain"];

    private static IEnumerable<CorpusCase> Cases() => [.. CorpusNames.Select(n => Corpus.Cases.Single(c => c.Name == n)), Twins];

    public static TheoryData<string> CaseNames() => [.. Cases().Select(c => c.Name)];

    /// <summary>Makes a planner like the corpus's own, with a probe that pauses (seeded, 0 to 2 ms) at the points where threads meet.</summary>
    private static CorpusRun Run(Corpus.Built built, int threads, int seed, bool forks)
    {
        SegmentStore store = new(1L << 30, P.Bar, maxSegmentBars: 1);
        StateLedger ledger = new();
        Planner planner = new(EngineRig.Spec, built.Doc, built.Notes, built.Case.Bars, P.FromStart, Start.Checkpoint, new Checkpoints(), store, ledger)
        {
            ProjectRoot = built.ProjectRoot,
            Controls = built.Controls.Count > 0 ? built.Controls : null,
        };
        CorpusJitter jitter = new(seed);
        planner.Probe = point => jitter.Point(point);
        ConcurrentDictionary<string, string> results = new(StringComparer.Ordinal);
        ConcurrentDictionary<string, int> differ = new(StringComparer.Ordinal);
        Planner[] fronts = [.. Enumerable.Range(0, threads).Select(i => forks && i > 0 ? planner.Fork() : planner)];
        CorpusRequest[] requests = built.Case.Requests;
        Task[] tasks = [.. Enumerable.Range(0, threads).Select(t => Task.Factory.StartNew(() =>
        {
            // every thread asks for every request, from a different place in the list: they meet on the same blocks and bars
            for (int i = 0; i < requests.Length; i++)
            {
                CorpusRequest r = requests[(i + (t * 2)) % requests.Length];
                long a = (long)r.FromBar * planner.Bar, b = a + ((long)r.Bars * planner.Bar);
                jitter.Point("request");
                short[][] got = fronts[t].Range(r.Block, a, b);
                results[r.ToString()] = Corpus.Hash(got);
                differ[r.ToString()] = P.Differ(got, built.Wanted[r.Block], a, b);
            }
        }, TaskCreationOptions.LongRunning))];
        Task.WaitAll(tasks);

        SortedDictionary<string, string> keys = new(StringComparer.Ordinal), hashes = new(StringComparer.Ordinal);
        foreach (CorpusRequest r in requests)
        {
            for (int bar = r.FromBar; bar < r.FromBar + r.Bars; bar++)
            {
                long a = (long)bar * planner.Bar, b = a + planner.Bar;
                string id = string.Create(CultureInfo.InvariantCulture, $"{r.Block}@{bar}");
                keys[id] = planner.SegKey(r.Block, a, b);
                hashes[id] = store.TryGet(keys[id], a, b, out short[][] held) && held.Length == 2 ? Corpus.Hash(held) : "absent";
            }
        }

        SegmentStoreStats stats = store.Stats();
        static string Id((string Block, int Bar) x) => string.Create(CultureInfo.InvariantCulture, $"{x.Block}@{x.Bar}");
        return new CorpusRun(built.Case.Name, new CorpusOptions(threads, seed), [.. keys.Select(k => $"{k.Key}={k.Value}")], hashes,
            new SortedDictionary<string, string>(results, StringComparer.Ordinal), new SortedDictionary<string, int>(differ, StringComparer.Ordinal),
            [.. ledger.Transitions.Select(t => $"{t.Key}={t.Value}").Order(StringComparer.Ordinal)],
            [.. planner.MadeSegments.Select(Id).Order(StringComparer.Ordinal)], [.. planner.AdvancedBars.Select(Id).Order(StringComparer.Ordinal)],
            ledger.Advanced, ledger.Reused, stats.Duplicates, stats.SharedWaits);
    }

    // which of two identical blocks renders a shared transition or segment is whoever takes the claim first, so the twins are one name here: what must not change is how often each bar is rendered
    private static List<string> Alike(IReadOnlyList<string> bars)
    {
        static bool IsTwin(string b) => b.StartsWith("d1@", StringComparison.Ordinal) || b.StartsWith("d2@", StringComparison.Ordinal);
        return [.. bars.Select(b => IsTwin(b) ? "d" + b[2..] : b).Order(StringComparer.Ordinal)];
    }

    [Theory]
    [MemberData(nameof(CaseNames))]
    [Trait("Speed", "Slow")]
    public async Task Four_threads_on_one_planner_publish_what_the_serial_run_does_and_Builds_bytes(string name)
    {
        CorpusCase corpus = Cases().Single(c => c.Name == name);
        using Corpus.Built built = await Corpus.Built.CreateAsync(corpus);
        CorpusRun serial = Corpus.Run(built);
        Assert.Empty(Corpus.Problems(serial));
        foreach (bool forks in new[] { false, true })
        {
            foreach (int seed in new[] { 0, 3, 7, 11 })
            {
                CorpusRun parallel = Run(built, Threads, seed, forks);
                string label = $"{name}, {(forks ? "four forks" : "one front")}, jitter {seed}";
                Assert.Empty(Corpus.Problems(parallel).Select(p => label + ": " + p));   // nothing made or advanced twice, nothing differs from Build
                Assert.Empty(Corpus.Compare(serial, parallel, compareWork: false).Select(p => label + ": " + p));   // keys, segment bytes, results
                // the work: the same transitions and the same bars rendered, once each (a second thread finds what the first made)
                Assert.Equal(serial.Transitions, parallel.Transitions);
                Assert.Equal(Alike(serial.AdvancedBars), Alike(parallel.AdvancedBars));
                Assert.Equal(Alike(serial.MadeSegments), Alike(parallel.MadeSegments));
                Assert.True(serial.Advanced == parallel.Advanced, $"{label}: {parallel.Advanced} bars rendered, the serial run {serial.Advanced}");
            }
        }

        output.WriteLine($"{name}: {serial.Advanced} bars advanced, {serial.MadeSegments.Count} segments made; 4 threads x 4 jitters x 2 shapes equal");
    }

    private const string TwoBranches = "midi-clip chords at 1 for 4 {\n  chords Am F C G\n}\nsynth lead at 1 for 4 {\n  from chords.notes -> notes\n}\n"
        + "bass low at 1 for 4 {\n  from chords.notes -> notes\n}\ndelay echo {\n  time 250 ms\n  feedback 35 %\n  from lead.audio -> audio\n}\n"
        + "reverb room {\n  from low.audio -> audio\n}\nmixer mix {\n  from echo.audio -> audio1\n  from room.audio -> audio2\n}\nmaster master {\n  from mix.audio -> audio\n}\n";

    private static async Task<(EngineRig Rig, AmpleDocument Doc, Dictionary<string, byte[]> Notes)> TwoBranchSong()
    {
        EngineRig rig = await EngineRig.CreateAsync();
        AmpleDocument doc = EngineRig.Parse(P.Header() + TwoBranches);
        BuildReport report = await rig.Engine.BuildAsync(doc);
        return (rig, doc, new Dictionary<string, byte[]>(StringComparer.Ordinal) { ["chords"] = P.NotesOf(rig, report, "chords") });
    }

    // runs the request on this thread; its obsolete function is called at every chunk, so the test can hold it there while another request runs on the same planner
    private static Task<SegmentResult> InBackground(Planner planner, SegmentRequest request) =>
        Task.Factory.StartNew(() => planner.Range(request, CancellationToken.None), TaskCreationOptions.LongRunning);

    [Fact]
    public async Task Two_requests_that_interleave_on_one_planner_each_know_whether_they_are_exact()
    {
        (EngineRig rig, AmpleDocument doc, Dictionary<string, byte[]> notes) = await TwoBranchSong();
        using EngineRig _ = rig;
        // no ledger and no store: an effect range that starts after bar 1 starts from a warm-up, so it is NOT exact; one that starts at the first frame is
        Planner planner = new(EngineRig.Spec, doc, notes, 4, P.Bar / 4, Start.Checkpoint, new Checkpoints());
        using ManualResetEventSlim held = new(false), release = new(false);
        int calls = 0;
        bool Hold()
        {
            if (Interlocked.Increment(ref calls) == 1)
            {
                held.Set();
                Assert.True(release.Wait(TimeSpan.FromSeconds(60)), "never released");
            }

            return false;
        }

        // B is exact (from the first frame) and is held at its first check; A (a late range of the other branch) is made, and is approximate, while B is held
        Task<SegmentResult> b = InBackground(planner, new SegmentRequest("echo", 0, P.Bar / 2, RequireExact: true, Obsolete: Hold));
        Assert.True(held.Wait(TimeSpan.FromSeconds(60)));
        SegmentResult a = planner.Range(new SegmentRequest("room", 2L * P.Bar, (2L * P.Bar) + 4410, RequireExact: false), CancellationToken.None);
        Assert.False(a.Exact, "the late range of an effect starts from a warm-up");
        release.Set();
        SegmentResult exact = await b;
        Assert.True(exact.Exact, "B never started from a warm-up: A's must not count against it");
        Assert.True(planner.EffectsApproximate >= 1, "the total still counts A");
    }

    [Fact]
    public async Task Two_segments_that_are_made_at_the_same_time_cost_what_each_of_them_computed()
    {
        (EngineRig rig, AmpleDocument doc, Dictionary<string, byte[]> notes) = await TwoBranchSong();
        using EngineRig _ = rig;
        Planner Make(SegmentStore store) => new(EngineRig.Spec, doc, notes, 4, P.FromStart, Start.Checkpoint, new Checkpoints(), store, new StateLedger());
        SegmentRequest B(Func<bool>? hold = null) => new("echo", P.Bar, 2L * P.Bar, Obsolete: hold);
        SegmentRequest A() => new("room", P.Bar, 2L * P.Bar);

        // the reference: the same two requests one after the other (the branches share nothing, so the order is of no matter), and how often B asks whether it is obsolete
        SegmentStore serialStore = new(1L << 30, P.Bar, maxSegmentBars: 1);
        Planner serial = Make(serialStore);
        int asked = 0;
        serial.Range(B(() =>
        {
            asked++;
            return false;
        }), CancellationToken.None);
        serial.Range(A(), CancellationToken.None);
        long want = serialStore.Stats().CostFramesPublished;
        Assert.True(asked > 8, "B has chunks of its own to be held in");

        // two fronts of one planner: B is held at its last check, inside its segment, while A makes its own and publishes; then B goes on
        SegmentStore store = new(1L << 30, P.Bar, maxSegmentBars: 1);
        Planner one = Make(store), other = one.Fork();
        using ManualResetEventSlim held = new(false), release = new(false);
        int calls = 0;
        int last = asked - 1;
        Task<SegmentResult> b = InBackground(one, B(() =>
        {
            if (Interlocked.Increment(ref calls) == last)
            {
                held.Set();
                Assert.True(release.Wait(TimeSpan.FromSeconds(60)), "never released");
            }

            return false;
        }));
        Assert.True(held.Wait(TimeSpan.FromSeconds(60)));
        other.Range(A(), CancellationToken.None);
        release.Set();
        await b;
        Assert.Equal(want, store.Stats().CostFramesPublished);
        Assert.Equal(serial.Frames, one.Frames);   // the totals are the same too
    }
}
