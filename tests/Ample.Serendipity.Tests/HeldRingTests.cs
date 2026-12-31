using Ample.Audio.Streaming;
using Ample.Serendipity.Playback;

namespace Ample.Serendipity.Tests;

/// <summary>
/// What a cut gives when the worker of a ring gets no core at the moment a branch comes in: silence from its first frame on, counted, and in time again
/// afterwards. The worker is held by the test and not by the load of the machine, and no pool runs beside it.
/// </summary>
public sealed class HeldRingTests
{
    private const int StandIn = 5, Skip = 30_000, Line = 60_000, Frames = 60_000;

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_branch_whose_ring_is_held_begins_with_silence_that_is_counted(bool hold)
    {
        using FuseWorkers none = new(0);
        using ManualResetEventSlim entered = new(false), letGo = new(!hold);
        FuseChainVoice standIn = new(new Places { Always = StandIn }, []);
        SwapInput swap = new(standIn);
        CutSource source = new(new FuseChainVoice(swap, [Nothing()]), Skip, 100_000, long.MaxValue, warm: 5000, none);
        Places lowest = new()
        {
            FirstPull = () =>
            {
                entered.Set();
                letGo.Wait(TimeSpan.FromSeconds(30));
            },
        };
        AheadInput last = Ring(lowest, none), middle = Ring(last, none), top = Ring(middle, none);
        FuseBranch[] rings = [top.Rings[0]!, middle.Rings[0]!, last.Rings[0]!];
        Assert.True(swap.ComeIn(new FuseChainVoice(top, []), Line, 0));

        // the place first, each ring moves the one under it; then the worker is in the first pull of the lowest one and stays there
        Thread worker = new(() =>
        {
            foreach (FuseBranch ring in rings) ring.TryFill();
        });
        worker.Start();
        Assert.True(entered.Wait(TimeSpan.FromSeconds(30)));
        if (!hold) worker.Join();
        Assert.All(rings, r => Assert.False(r.Seeking));   // all at their place: this is not a ring that is still being moved

        List<int> heard = [];
        bool waiting = FuseWorkers.BeginWait(patienceMs: 250);
        try
        {
            int[] got = new int[2 * 512];
            while (heard.Count < Frames)
            {
                int n = source.Pull(got, 512);
                for (int f = 0; f < n; f++) heard.Add(got[2 * f]);
                if (rings[2].Underruns > 0) letGo.Set();
            }
        }
        finally
        {
            letGo.Set();
            FuseWorkers.EndWait(waiting);
            worker.Join();
            source.RetireAll();
        }

        int first = heard.FindIndex(v => v != StandIn);
        int silent = heard.Skip(first).TakeWhile(v => v == 0).Count();
        Assert.Equal(Line - Skip, first);
        Assert.Equal(hold, silent > 0);
        Assert.Equal(hold, rings[2].Underruns > 0);
        Assert.All(rings, r => Assert.Equal((0L, 0L), (r.SeekGaps, r.Faults)));
        for (int f = first + silent; f < Frames; f++)
        {
            Assert.True(heard[f] == Places.ValueAt(Skip + f), $"frame {f} is {heard[f]}, not {Places.ValueAt(Skip + f)}, after {silent} silent ones");
        }
    }

    // The warm-up after a jump fills every ring, and the worker of the ring above reads the ring under it at that moment. Both dropped the chunk of before the jump, and the second one
    // took the first chunk of the new place with it: a filtered sound 512 frames too early until the next jump.
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void A_ring_under_another_one_loses_nothing_when_it_is_filled_while_the_one_above_reads_it(bool shared, bool twoAtOnce)
    {
        using FuseWorkers none = new(0);
        Places sound = new();
        FuseChainVoice read;
        FuseBranch under;
        Action jump;
        if (shared)
        {
            AheadInput once = Ring(sound, none);
            read = new SharedBranch(new FuseChainVoice(once, [])).Tap("lead");   // a branch that several places read
            (under, jump) = (once.Rings[0]!, () => read.SeekTo(Skip));
        }
        else
        {
            CutSource cut = new(new FuseChainVoice(sound, [Nothing()]), Skip, 100_000, long.MaxValue, warm: 0, none);
            read = new FuseChainVoice(cut, [Nothing()]);
            (under, jump) = (cut.Rings[0]!, () => cut.SeekTo(0));
        }

        AheadInput above = new(read, none);
        FuseChainVoice chain = new(above, []);
        FuseBranch top = above.Rings[0]!;
        Assert.True(under.TryFill());
        sound.During = jump;   // the jump while a worker makes a chunk of the old place, which comes after it
        Assert.True(under.TryFill());
        sound.During = null;
        int met = 0;
        under.BeforeDrop = () =>
        {
            under.BeforeDrop = null;
            met++;
            if (!twoAtOnce) return;
            Thread worker = new(() => top.TryFill());   // the worker of the ring above, which reads this one
            worker.Start();
            worker.Join();
        };
        List<int> heard = [];
        System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
        Assert.True(chain.FillAhead(20_000), "the rings did not get full");
        Assert.InRange(clock.ElapsedMilliseconds, 0, 15_000);   // test-pattern-ok: it did not wait for its limit
        Assert.Equal(1, met);   // the chunk of before the jump was there
        bool waiting = FuseWorkers.BeginWait();
        try
        {
            int[] got = new int[2 * 512];
            while (heard.Count < Frames)
            {
                int n = chain.Pull(got, 512);
                for (int f = 0; f < n; f++) heard.Add(got[2 * f]);
            }
        }
        finally
        {
            FuseWorkers.EndWait(waiting);
            chain.RetireAll();
        }

        for (int f = 0; f < Frames; f++) Assert.True(heard[f] == Places.ValueAt(Skip + f), $"frame {f} is {heard[f]}, not {Places.ValueAt(Skip + f)}");
    }

    private static AheadInput Ring(IFuseInput under, FuseWorkers pool) => new(new FuseChainVoice(under, [Nothing()]), pool);

    private static (string, IStreamingEffect, BlockMeter) Nothing() => ("nothing", new Passes(), new BlockMeter());

    // every frame has a value of its own, never silence
    private sealed class Places : IFuseInput
    {
        private long frame;
        private int pulls;

        public static int ValueAt(long frame) => 10 + (int)(frame % 30_011);

        public int? Always { get; init; }

        public Action? FirstPull { get; init; }

        public Action? During { get; set; }

        public int Channels => 2;

        public TakeStream? FirstTake => null;

        public int SampleRate => 44100;

        public int Contiguous() => 4096;

        public long NextFrame() => frame;

        public int Pull(Span<int> into, int frames)
        {
            if (Interlocked.Increment(ref pulls) == 1) FirstPull?.Invoke();
            During?.Invoke();
            for (int f = 0; f < frames; f++) into[2 * f] = into[(2 * f) + 1] = Always ?? ValueAt(frame + f);
            frame += frames;
            return frames;
        }

        public void ReadyNow()
        {
        }

        public void RetireAll()
        {
        }

        public void SeekTo(long to) => frame = to;
    }

    private sealed class Passes : IStreamingEffect
    {
        public string BlockType => "passes";

        public bool Exact => true;

        public int LatencyFrames => 0;

        public void Process(Span<int> interleaved, int frames)
        {
        }

        public void Reset()
        {
        }
    }
}
