namespace Ample.Serendipity.Tests;

/// <summary>Free regions of the player strip: made from two moments, snapped to beats unless Alt is held, recognised as whole bars, and their edges found under the mouse.</summary>
public sealed class PlayRegionTests
{
    [Fact]
    public void A_region_is_made_in_any_order_and_held_inside_the_audio()
    {
        Assert.Equal(new PlayRegion(2, 5), PlayRegion.Of(5, 2, 10));
        Assert.Equal(new PlayRegion(0, 10), PlayRegion.Of(-3, 14, 10));
        Assert.Null(PlayRegion.Of(3, 3.01, 10));   // shorter than the least region: a click
        Assert.Null(PlayRegion.Of(double.NaN, 3, 10));
    }

    [Theory]
    [InlineData(1.24, 120, false, 1.0)]    // a beat is 0.5 s at 120 bpm
    [InlineData(1.26, 120, false, 1.5)]
    [InlineData(1.26, 120, true, 1.26)]    // Alt: free
    [InlineData(1.26, 0, false, 1.26)]     // no tempo: nothing to snap to
    public void A_moment_snaps_to_the_nearest_beat_unless_free(double seconds, double tempo, bool free, double expected) =>
        Assert.Equal(expected, WaveGeometry.Snap(seconds, tempo, free), 6);

    [Fact]
    public void A_region_on_bar_lines_is_a_range_of_whole_bars_and_one_off_them_is_free()
    {
        // 120 bpm, 4 beats: a bar is 2 s
        Assert.Equal(new LoopRange(2, 3), new PlayRegion(2, 6).AsBars(120, 4));
        Assert.Null(new PlayRegion(2, 5).AsBars(120, 4));
        Assert.Null(new PlayRegion(2.5, 6).AsBars(120, 4));
        Assert.Equal(new LoopRange(1, 1), new PlayRegion(0, 2.0004).AsBars(120, 4));   // within a millisecond counts as the bar line
        Assert.Null(new PlayRegion(0, 2).AsBars(0, 4));
    }

    [Fact]
    public void A_range_of_bars_and_its_region_go_back_and_forth()
    {
        LoopRange bars = new(3, 4);
        Assert.Equal(bars, PlayRegion.FromBars(bars, 97, 3).AsBars(97, 3));
    }

    [Fact]
    public void The_region_wraps_at_its_end()
    {
        PlayRegion region = new(1.25, 3.75);
        Assert.False(region.ShouldWrap(TimeSpan.FromSeconds(3.7)));
        Assert.True(region.ShouldWrap(TimeSpan.FromSeconds(3.75)));
        Assert.Equal(TimeSpan.FromSeconds(1.25), region.Start);
    }

    [Theory]
    [InlineData(100, 100, 300, -1)]
    [InlineData(104, 100, 300, -1)]
    [InlineData(297, 100, 300, 1)]
    [InlineData(200, 100, 300, 0)]
    [InlineData(94, 100, 300, 0)]
    [InlineData(102, 100, 104, -1)]   // a narrow region: the nearer edge
    [InlineData(103.5, 100, 104, 1)]
    public void The_edge_under_the_mouse_is_found_within_reach(double x, double start, double end, int expected) =>
        Assert.Equal(expected, WaveGeometry.EdgeAt(x, start, end));
}
