namespace Ample.Serendipity.Tests;

/// <summary>The positions on the player strip: moment and x, the bars of a dragged region, and the labels of the bars.</summary>
public sealed class WaveGeometryTests
{
    [Theory]
    [InlineData(0, 1000, 20, 0)]
    [InlineData(500, 1000, 20, 10)]
    [InlineData(1000, 1000, 20, 20)]
    [InlineData(1500, 1000, 20, 20)]    // beyond the end: the end
    [InlineData(-30, 1000, 20, 0)]      // before the start: the start
    [InlineData(100, 0, 20, 0)]         // no width, no moment
    [InlineData(100, 1000, 0, 0)]       // no audio
    [InlineData(double.NaN, 1000, 20, 0)]
    public void A_position_stands_for_a_moment_held_inside_the_audio(double x, double width, double seconds, double expected) =>
        Assert.Equal(expected, WaveGeometry.SecondsAt(x, width, seconds), 6);

    [Theory]
    [InlineData(0, 1000, 20, 0)]
    [InlineData(10, 1000, 20, 500)]
    [InlineData(25, 1000, 20, 1000)]
    [InlineData(-5, 1000, 20, 0)]
    [InlineData(5, 1000, 0, 0)]
    public void A_moment_stands_at_a_position_held_inside_the_strip(double seconds, double width, double total, double expected) =>
        Assert.Equal(expected, WaveGeometry.XOf(seconds, width, total), 6);

    [Fact]
    public void A_position_and_its_moment_go_back_and_forth()
    {
        double x = 337;
        Assert.Equal(x, WaveGeometry.XOf(WaveGeometry.SecondsAt(x, 800, 33), 800, 33), 6);
    }

    [Fact]
    public void A_dragged_region_covers_the_bars_of_both_ends_whichever_way_it_is_dragged()
    {
        // 120 bpm in 4/4: a bar is 2 seconds, 20 seconds is 10 bars, 1000 pixels is 100 pixels a bar
        Assert.Equal(new LoopRange(3, 5), WaveGeometry.RegionFromDrag(250, 430, 1000, 20, 120, 4));
        Assert.Equal(new LoopRange(3, 5), WaveGeometry.RegionFromDrag(430, 250, 1000, 20, 120, 4));
        Assert.Equal(new LoopRange(4, 4), WaveGeometry.RegionFromDrag(310, 390, 1000, 20, 120, 4));   // inside one bar: that bar
    }

    [Fact]
    public void A_region_never_leaves_the_song()
    {
        Assert.Equal(new LoopRange(8, 10), WaveGeometry.RegionFromDrag(750, 5000, 1000, 20, 120, 4));   // the end of the audio is the end of bar 10, not bar 11
        Assert.Equal(new LoopRange(1, 2), WaveGeometry.RegionFromDrag(-400, 150, 1000, 20, 120, 4));
    }

    [Theory]
    [InlineData(0, 1000, 20, 120, 4)]
    [InlineData(1000, 0, 20, 120, 4)]
    [InlineData(1000, 1000, 0, 120, 4)]
    [InlineData(1000, 1000, 20, 0, 4)]
    [InlineData(1000, 1000, 20, 120, 0)]
    public void A_region_is_refused_when_the_strip_the_audio_or_the_tempo_cannot_tell(double width, double w2, double seconds, double tempo, double bpb)
    {
        Assert.Null(WaveGeometry.RegionFromDrag(10, 200, Math.Min(width, w2), seconds, tempo, bpb));
    }

    [Theory]
    [InlineData(100, 30, 1)]
    [InlineData(29, 30, 2)]
    [InlineData(10, 30, 4)]
    [InlineData(3, 30, 16)]
    [InlineData(0, 30, 1024)]
    public void Labels_are_spaced_so_that_they_do_not_touch(double barPixels, double minPixels, int every) => Assert.Equal(every, WaveGeometry.LabelEvery(barPixels, minPixels));

    [Fact]
    public void A_clip_covers_the_columns_of_its_stretch_of_the_song()
    {
        // 1000 columns over 10 s: a column is 10 ms
        Assert.Equal((200, 399), WaveGeometry.ColumnRange(1000, 10, 2, 4));
        Assert.Equal((0, 99), WaveGeometry.ColumnRange(1000, 10, -3, 1));      // starts before the audio: from the first column
        Assert.Equal((900, 999), WaveGeometry.ColumnRange(1000, 10, 9, 14));   // runs past the end: to the last column
        Assert.Equal((500, 500), WaveGeometry.ColumnRange(1000, 10, 5, 5.001));
        Assert.Null(WaveGeometry.ColumnRange(1000, 10, 12, 14));               // after the audio: nothing to draw
        Assert.Null(WaveGeometry.ColumnRange(1000, 10, 4, 4));
        Assert.Null(WaveGeometry.ColumnRange(0, 10, 1, 2));
        Assert.Null(WaveGeometry.ColumnRange(1000, 10, double.NaN, 2));
    }
}
