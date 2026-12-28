using Ample.Audio.Engine;

namespace Ample.Core.Tests;

/// <summary>What is kept of a plugin that plays live: every range is right, whatever was asked before it, and long play asks for no new memory.</summary>
public sealed class PluginPlayTests
{
    private const int Rate = SegmentPlanner.Rate;
    private const long Length = 3600L * Rate;

    // gives the number of the frame as its sound (floats count whole numbers to 16 million, six minutes; the pieces repeat before that)
    private sealed class CountingRun(int latency) : IContinuousRun
    {
        private readonly float[] made = new float[2 * 2048];
        private long at;

        public int BlockFrames => 2048;

        public int LatencyFrames => latency;

        public void Begin(RenderRequest request, int length, long frame) => at = frame;

        public float[] Play(float[]? input, float[]? key)
        {
            for (int f = 0; f < BlockFrames; f++) (made[2 * f], made[(2 * f) + 1]) = (Sound(at + f - latency), -Sound(at + f - latency));
            at += BlockFrames;
            return made;
        }

        public void Dispose()
        {
        }
    }

    private static float Sound(long frame) => frame < 0 ? 0 : (frame % 1_000_003) + 1;

    private static float[][] Ask(PluginPlay play, double from, double to, double lead = 8, Action? check = null)
    {
        long a = (long)(from * Rate), b = (long)(to * Rate);
        float[][]? got = play.Range(() => null!, Length, a, b, (long)(lead * Rate), (_, _) => (null, null), check ?? (() => { }));
        Assert.NotNull(got);
        Assert.Equal(b - a, got[0].Length);
        for (int i = 0; i < got[0].Length; i++)
        {
            if (got[0][i] != Sound(a + i) || got[1][i] != -Sound(a + i)) Assert.Fail($"{from}-{to} s: frame {i} is {got[0][i]} and not {Sound(a + i)}");
        }

        return got;
    }

    [Theory]
    [InlineData(0)]
    [InlineData(300)]
    public void Ranges_that_overlap_go_back_and_are_longer_than_what_is_kept_are_right(int latency)
    {
        using ContinuousRuns owner = new();
        using PluginPlay play = new("tone", "key", new CountingRun(latency), owner);
        for (int bar = 0; bar < 50; bar++) Ask(play, Math.Max(0, (bar - 2) * 2), (bar + 1) * 2);   // a bar with a lead of two, well past the minute
        Assert.Equal(1, play.Begins);
        Ask(play, 45, 60);     // back in what is kept
        Assert.Equal(1, play.Begins);
        Ask(play, 95, 190);    // more than a minute in one range, that begins in what is kept
        Ask(play, 110, 200);
        Assert.Equal(1, play.Begins);
        Ask(play, 5, 7);       // back before what is kept: the run begins again
        Assert.Equal(2, play.Begins);
        Ask(play, 6, 90);
        Assert.Equal(2, play.Begins);
        Ask(play, 600, 700);   // a jump forward, longer than what is kept
        Assert.Equal(3, play.Begins);
        Ask(play, 650, 720);
        Assert.Equal(3, play.Begins);
    }

    [Fact]
    public void A_range_that_nobody_wants_any_more_leaves_what_is_kept_right()
    {
        using ContinuousRuns owner = new();
        using PluginPlay play = new("tone", "key", new CountingRun(300), owner);
        Ask(play, 0, 58);
        foreach (int pieces in new[] { 1, 7, 100, 900 })
        {
            int left = pieces;
            Assert.Throws<OperationCanceledException>(() => Ask(play, 50, 130, check: () =>
            {
                if (--left == 0) throw new OperationCanceledException();
            }));
            Ask(play, 50, 60);
            Ask(play, 55, 125);
            Ask(play, 0, 58);
        }
    }

    [Fact]
    public void Playing_on_past_the_minute_makes_no_new_arrays_for_what_is_kept()
    {
        using ContinuousRuns owner = new();
        using PluginPlay play = new("tone", "key", new CountingRun(0), owner);
        for (int bar = 0; bar < 40; bar++) Ask(play, bar * 2, (bar + 1) * 2);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int bar = 40; bar < 60; bar++) Ask(play, bar * 2, (bar + 1) * 2);
        long perBar = (GC.GetAllocatedBytesForCurrentThread() - before) / 20;
        Assert.InRange(perBar, 1, 1_000_000);   // the range itself is 0.7 MB; before, every bar made 21 MB
    }
}
