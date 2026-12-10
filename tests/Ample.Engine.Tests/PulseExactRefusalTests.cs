using Ample.Language;
using Xunit.Abstractions;
using P = Ample.Core.Tests.PulseSegmentPlannerTests;

namespace Ample.Core.Tests;

// Two producers of one input (the exact feeder and Adaptive Live): a refusal of the exact one must not silence the other. A bar is 100 frames.
public sealed class PulseExactRefusalTests(ITestOutputHelper output)
{
    private const long Bar = 100;
    private const string Block = "blk";
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(15);

    private static short Value(long frame, int channel) => unchecked((short)((frame * 31) + (channel * 7) + 5));

    // exact frames are refused by the key (as the planner refuses a block it has not audited); approximate frames are the pattern
    private sealed class Planner(long length) : IApproximatePlanner
    {
        public ManualResetEventSlim Go { get; } = new(true);

        public int QuickTailBars { get; set; }

        public long Length(string block) => length;

        public SegmentResult Range(SegmentRequest request, CancellationToken token) => throw new NotSupportedException("exact frames are not asked in this test");

        public ApproximateResult ApproxRange(string block, long start, long limit, int preRollBars, int parallelism, Func<bool>? isObsolete, CancellationToken token) =>
            ApproxRange(block, start, limit, preRollBars, parallelism, false, isObsolete, token);

        public ApproximateResult ApproxRange(
            string block, long start, long limit, int preRollBars, int parallelism, bool keepBlocks, Func<bool>? isObsolete, CancellationToken token)
        {
            Go.Wait(token);
            long n = limit - start;
            short[][] frames = [new short[n], new short[n]];
            for (long f = 0; f < n; f++)
            {
                frames[0][f] = Value(start + f, 0);
                frames[1][f] = Value(start + f, 1);
            }

            return new ApproximateResult(frames, start, n, 1, 0, new Dictionary<string, string>());
        }

        public IReadOnlyList<QuickDeviation> CheckApproximate(string top, ApproximateResult made, long start, long limit, CancellationToken token) => [];

        public bool IsWarm(string block, long start, long limit) => false;
    }

    private static string Refuse(string block, long start, long end, Func<bool>? obsolete) =>
        throw new NotSupportedException($"{block}: the segment key of a test-type is not audited; it is refused, not guessed");

    private static void Await(Func<bool> done, string what)
    {
        DateTime end = DateTime.UtcNow + Patience;
        while (!done())
        {
            Assert.True(DateTime.UtcNow < end, "timed out: " + what);
            Thread.Sleep(2);
        }
    }

    private static void AssertPlays(SegmentInput input, long from, int frames)
    {
        short[] l = new short[frames], r = new short[frames];
        int got = 0;
        Await(() => (got += input.Pull(l.AsSpan(got), r.AsSpan(got))) == frames, $"{frames} frames from {from}; {got} came");
        for (int i = 0; i < frames; i++)
        {
            Assert.Equal(Value(from + i, 0), l[i]);
            Assert.Equal(Value(from + i, 1), r[i]);
        }
    }

    [Fact]
    public void An_exact_refusal_leaves_the_approximate_sound_playing_also_after_a_seek()
    {
        SegmentStore store = new(1 << 24, Bar, maxSegmentBars: 1);
        using SegmentScheduler scheduler = new(1);
        Planner planner = new(64 * Bar);
        using SegmentJobs jobs = new(scheduler, store, planner, Refuse, workers: 1);
        jobs.AdaptiveLive = new AdaptiveLiveOptions { Grace = TimeSpan.Zero, FirstUnitBars = 1, CrossfadeFrames = 0, Check = false };
        int told = 0;
        jobs.FeederFailed += (_, _) => Interlocked.Increment(ref told);
        planner.Go.Reset();   // no approximate unit before the exact side has failed
        SegmentInput input = new(store, (a, b, obsolete) => Refuse(Block, a, b, obsolete), 64 * Bar, windowBars: 2, priming: SegmentPriming.Off);
        using IDisposable attached = jobs.Attach(Block, input, [Block], SegmentClass.Interactive, 0);
        input.Seek(0);
        Await(() => Volatile.Read(ref told) == 1, "the exact side refuses");
        input.Seek(8 * Bar);   // a place asked after the refusal: the unit under way (for the old place) is stale
        planner.Go.Set();
        AssertPlays(input, 8 * Bar, (int)(3 * Bar));
        input.Seek(20 * Bar);   // and at the next seek
        AssertPlays(input, 20 * Bar, (int)(3 * Bar));
        Assert.Equal(1, Volatile.Read(ref told));
        Assert.True(jobs.Refused.ContainsKey(Block));
    }

    [Fact]
    public void In_exact_mode_a_refusal_still_stops_the_input_and_is_told_once()
    {
        SegmentStore store = new(1 << 24, Bar, maxSegmentBars: 1);
        using SegmentScheduler scheduler = new(1);
        Planner planner = new(64 * Bar);
        using SegmentJobs jobs = new(scheduler, store, planner, Refuse, workers: 1);
        int told = 0;
        jobs.FeederFailed += (_, _) => Interlocked.Increment(ref told);
        SegmentInput input = new(store, (a, b, obsolete) => Refuse(Block, a, b, obsolete), 64 * Bar, windowBars: 2, priming: SegmentPriming.Off);
        using IDisposable attached = jobs.Attach(Block, input, [Block], SegmentClass.Interactive, 0);
        input.Seek(0);
        Await(() => Volatile.Read(ref told) == 1, "the exact side refuses");
        input.Seek(8 * Bar);
        Assert.False(SpinWait.SpinUntil(() => input.BufferedFrames > 0 || Volatile.Read(ref told) > 1, 300));
    }

    // a song with a block whose exact key the planner refuses (a click: its segment key is not audited) and a twin the approximate side plays
    [Fact]
    public async Task Dynamic_plays_a_song_whose_exact_sound_is_refused()
    {
        string song = P.Header() + "click beat at 1 for 16 {\n  per_beat 1\n}\nmaster master {\n  from beat.audio -> audio\n}\n";
        using EngineRig fresh = await EngineRig.CreateAsync();
        List<string> told = [];
        using PulseSession session = await PulseSession.OpenAsync(
            fresh.Engine, fresh.Bank, EngineRig.Spec, EngineRig.Parse(song), fresh.ProjectRoot, PulseOptions.Default with { Mode = PulseMode.Dynamic },
            line => { lock (told) told.Add(line); });
        session.Input.Seek(3 * P.Bar);
        short[] left = new short[512], right = new short[512];
        long got = 0;
        System.Diagnostics.Stopwatch watch = System.Diagnostics.Stopwatch.StartNew();
        while (got < P.Bar && watch.Elapsed < TimeSpan.FromSeconds(20))
        {
            int n = session.Input.Pull(left, right);
            if (n == 0) Thread.Sleep(2);
            got += n;
        }

        lock (told)
        {
            foreach (string line in told.Where(l => !l.StartsWith("adaptive:", StringComparison.Ordinal))) output.WriteLine(line);
        }

        output.WriteLine($"{got} frames in {watch.Elapsed.TotalSeconds:0.00} s");
        Assert.True(got >= P.Bar, "Dynamic is silent");
    }
}
