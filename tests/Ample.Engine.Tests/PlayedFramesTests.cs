namespace Ample.Core.Tests;

/// <summary>The frames quick keeps of what it played (<see cref="PlayedFrames"/>).</summary>
public sealed class PlayedFramesTests
{
    private const int Bar = 100;

    private static short[][] Steps(long from, long to, int add = 0) =>
        [.. Enumerable.Range(0, 2).Select(c => Enumerable.Range((int)from, (int)(to - from)).Select(f => (short)(f + (1000 * c) + add)).ToArray())];

    private static float[][] Floats(long from, long to) => [.. Steps(from, to).Select(s => s.Select(v => v + 0.25f).ToArray())];

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void What_was_put_in_pieces_over_bar_lines_comes_back_whole(bool wide)
    {
        PlayedFrames kept = new(Bar, 1 << 20);
        kept.Put(130, Steps(130, 310), wide ? Floats(130, 310) : null);
        kept.Put(310, Steps(310, 450), wide ? Floats(310, 450) : null);
        (short[][] steps, float[][]? floats) = kept.Take(150, 440)!.Value;
        Assert.Equal(Steps(150, 440), steps);
        Assert.Equal(wide ? Floats(150, 440) : null, floats);
        steps[0][0] = -1;   // a copy: a blend into it does not change what is kept
        Assert.Equal(Steps(150, 440), kept.Take(150, 440)!.Value.Steps);
        Assert.Null(kept.Take(129, 140));
        Assert.Null(kept.Take(440, 451));
        Assert.Null(kept.Take(150, 150));
    }

    [Fact]
    public void A_hole_is_never_given_and_new_frames_replace_the_old_ones()
    {
        PlayedFrames kept = new(Bar, 1 << 20);
        kept.Put(0, Steps(0, 30), null);
        kept.Put(60, Steps(60, 100), null);   // [30, 60) was never there
        Assert.False(kept.Holds(0, 100));
        Assert.False(kept.Holds(20, 30));   // one stretch a bar: the newest
        Assert.True(kept.Holds(60, 100));
        kept.Put(20, Steps(20, 70, add: 5), null);
        Assert.Equal(Steps(20, 70, add: 5), kept.Take(20, 70)!.Value.Steps);
        Assert.Equal(Steps(70, 100), kept.Take(70, 100)!.Value.Steps);
    }

    [Fact]
    public void It_never_holds_more_than_its_bytes_and_lets_the_bar_go_that_was_used_the_longest_ago()
    {
        const int One = Bar * 2 * sizeof(short);
        PlayedFrames kept = new(Bar, 3 * One);
        for (int b = 0; b < 3; b++) kept.Put(b * Bar, Steps(b * Bar, (b + 1) * Bar), null);
        Assert.NotNull(kept.Take(0, Bar));   // bar 0 is used again, so bar 1 is now the oldest
        kept.Put(3 * Bar, Steps(3 * Bar, 4 * Bar), null);
        Assert.Equal(3 * One, kept.Bytes);
        Assert.Equal([true, false, true, true], Enumerable.Range(0, 4).Select(b => kept.Holds(b * Bar, (b + 1) * Bar)));

        PlayedFrames small = new(Bar, One - 1);
        small.Put(0, Steps(0, Bar), null);
        Assert.Equal((0, false), (small.Bytes, small.Holds(0, Bar)));
    }
}
