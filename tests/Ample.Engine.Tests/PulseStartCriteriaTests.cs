using Xunit.Abstractions;

namespace Ample.Core.Tests;

// The approximate producer of pulse.mode quick says when it stops at its lead, so a reserve the lead cannot hold is not waited for. A bar is 100 frames.
public sealed class PulseStartCriteriaTests(ITestOutputHelper output)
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

    [Fact]
    public async Task A_key_that_waits_for_the_exact_start_ends_with_a_seek_and_with_a_close()
    {
        SegmentStore store = new(1 << 24, Bar, maxSegmentBars: 1);
        using SegmentScheduler scheduler = new(1);
        SegmentJobs jobs = new(scheduler, store, new Planner(400 * Bar), (_, _, _, _) => "key", workers: 1) { ExactStart = new TaskCompletionSource().Task };
        bool moved = false;
        Task<string> old = Task.Run(() => jobs.KeyOf(Block, 0, Bar, () => Volatile.Read(ref moved)));
        Task<string> open = Task.Run(() => jobs.KeyOf(Block, 0, Bar, null));
        using IDisposable attached = jobs.Attach(Block, new SegmentInput(store, (a, b, obsolete) => jobs.KeyOf(Block, a, b, obsolete), 400 * Bar, windowBars: 4), [Block], SegmentClass.Interactive, 0);
        Assert.False(old.IsCompleted || open.IsCompleted);

        Volatile.Write(ref moved, true);   // a seek
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => old.WaitAsync(Patience));
        Assert.False(open.IsCompleted);    // the other place still waits
        await Task.Run(jobs.Dispose).WaitAsync(Patience);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => open.WaitAsync(Patience));
    }

    [Fact]
    public void Quick_says_when_its_lead_is_reached_so_a_larger_reserve_is_not_waited_for()
    {
        SegmentStore store = new(1 << 24, Bar, maxSegmentBars: 1);
        using SegmentScheduler scheduler = new(1);
        Planner planner = new(400 * Bar);
        using SegmentJobs jobs = new(scheduler, store, planner, Refuse, workers: 1);
        jobs.AdaptiveLive = new AdaptiveLiveOptions { Grace = TimeSpan.Zero, FirstUnitBars = 1, CrossfadeFrames = 0, StayApproximate = true, Check = false, LeadBars = 4 };
        SegmentInput input = new(store, (a, b, obsolete) => Refuse(Block, a, b, obsolete), 400 * Bar, windowBars: 4);
        using IDisposable attached = jobs.Attach(Block, input, [Block], SegmentClass.Interactive, 0);
        input.Seek(0);
        Await(() => input.Saturated, "the lead is reached");
        string state = $"seek {input.SeekGeneration}, ahead {input.BufferedFrames}, written {input.ApproximateWritten}, primed {input.Primed}, {jobs.AdaptiveCounters}";
        output.WriteLine(state);
        Assert.True(input.BufferedFrames >= 4 * Bar && input.BufferedFrames <= 8 * Bar, state);   // the lead and one unit, far less than a reserve of many bars
        short[] l = new short[Bar], r = new short[Bar];
        Assert.Equal((int)Bar, input.Pull(l, r));
        Await(() => !input.Saturated || input.BufferedFrames >= 4 * Bar, "the producer writes again once frames are played");
    }

    [Fact]
    public void Quick_leads_as_far_as_the_reserve_the_input_is_made_for()
    {
        SegmentStore store = new(1 << 24, Bar, maxSegmentBars: 1);
        using SegmentScheduler scheduler = new(1);
        Planner planner = new(400 * Bar);
        using SegmentJobs jobs = new(scheduler, store, planner, Refuse, workers: 1);
        jobs.AdaptiveLive = new AdaptiveLiveOptions { Grace = TimeSpan.Zero, FirstUnitBars = 1, CrossfadeFrames = 0, StayApproximate = true, Check = false, LeadBars = 4 };
        SegmentInput input = new(store, (a, b, obsolete) => Refuse(Block, a, b, obsolete), 400 * Bar, windowBars: 4, reserveFrames: 20 * Bar);   // pulse.buffer of 20 bars
        using IDisposable attached = jobs.Attach(Block, input, [Block], SegmentClass.Interactive, 0);
        input.Seek(0);
        Await(() => input.Saturated, "the lead is reached");
        Assert.True(input.BufferedFrames >= 20 * Bar, $"{input.BufferedFrames} frames ahead");
    }

    // the reserve is a start rule: once the place plays, the lead is LeadBars again (the exact sound takes over sooner, less work after a seek)
    [Fact]
    public void Quick_leads_to_the_reserve_only_until_the_place_plays_and_again_after_a_gap_or_a_seek()
    {
        SegmentStore store = new(1 << 24, Bar, maxSegmentBars: 1);
        using SegmentScheduler scheduler = new(1);
        Planner planner = new(400 * Bar);
        using SegmentJobs jobs = new(scheduler, store, planner, Refuse, workers: 1);
        jobs.AdaptiveLive = new AdaptiveLiveOptions { Grace = TimeSpan.Zero, FirstUnitBars = 1, CrossfadeFrames = 0, StayApproximate = true, Check = false, LeadBars = 4 };
        SegmentInput input = new(store, (a, b, obsolete) => Refuse(Block, a, b, obsolete), 400 * Bar, windowBars: 4, reserveFrames: 20 * Bar);
        using IDisposable attached = jobs.Attach(Block, input, [Block], SegmentClass.Interactive, 0);
        input.Seek(0);
        Await(() => input.Saturated, "the reserve is reached");
        Assert.True(input.BufferedFrames >= 20 * Bar, $"start: {input.BufferedFrames} frames ahead");
        short[] l = new short[Bar], r = new short[Bar];
        // play, with the producer held, until less than the lead is ahead: it has to write again, so a stale ceiling from the start cannot pass the check below
        planner.Go.Reset();
        while (input.BufferedFrames >= 3 * Bar) Assert.Equal((int)Bar, input.Pull(l, r));
        Assert.True(input.Playing);
        long before = input.ApproximateWritten;
        planner.Go.Set();
        Await(() => input.ApproximateWritten > before && input.Saturated, "the lead is reached while it plays");
        output.WriteLine($"playing: {input.BufferedFrames} frames ahead");
        Assert.True(input.BufferedFrames <= 8 * Bar, $"playing: {input.BufferedFrames} frames ahead, the lead of 4 bars and one unit at most");
        short[] big = new short[10 * Bar], big2 = new short[10 * Bar];
        Assert.True(input.Pull(big, big2) < 10 * Bar);   // a gap
        Assert.False(input.Playing);
        Await(() => input.BufferedFrames >= 20 * Bar, "the reserve is built again after a gap");
        input.Seek(100 * Bar);
        Await(() => input.Saturated && input.BufferedFrames >= 20 * Bar, "the reserve is built again after a seek");
    }
}
