namespace Ample.Serendipity.Tests;

/// <summary>Zoom and scroll of the player strip, and the levels of peaks that keep its drawing as wide as the strip.</summary>
public sealed class WaveZoomTests
{
    [Fact]
    public void Zooming_keeps_the_moment_under_the_mouse_in_its_place()
    {
        WaveZoom all = WaveZoom.All(100);
        WaveZoom zoomed = all.ZoomAround(4, 30, 100);
        Assert.Equal(25, zoomed.Span, 6);
        Assert.Equal(all.XOf(30, 1000), zoomed.XOf(30, 1000), 6);   // 30 s stays at 300 px
        WaveZoom back = zoomed.ZoomAround(0.25, 30, 100);
        Assert.Equal(all, back);
    }

    [Fact]
    public void A_view_stays_inside_the_song_and_never_spans_less_than_a_second()
    {
        WaveZoom view = WaveZoom.All(100).ZoomAround(1000, 99.9, 100);
        Assert.Equal(WaveZoom.MinSpan, view.Span, 6);
        Assert.Equal(98.901, view.Start, 6);   // 99.9 s stays at 99.9 % of the width
        Assert.Equal(100 - WaveZoom.MinSpan, WaveZoom.All(100).ZoomAround(1000, 100, 100).Start, 6);
        Assert.Equal(new WaveZoom(0, 100), new WaveZoom(-50, 400).Clamp(100));
        Assert.Equal(new WaveZoom(0, 0.5), new WaveZoom(0.2, 0.1).Clamp(0.5));   // a song shorter than a second shows whole
        Assert.Equal(WaveZoom.All(100), new WaveZoom(double.NaN, 3).Clamp(100));
    }

    [Fact]
    public void Scrolling_moves_the_view_and_stops_at_the_ends()
    {
        WaveZoom view = new(10, 20);
        Assert.Equal(new WaveZoom(15, 20), view.ScrollBy(5, 100));
        Assert.Equal(new WaveZoom(0, 20), view.ScrollBy(-50, 100));
        Assert.Equal(new WaveZoom(80, 20), view.ScrollBy(500, 100));
    }

    [Fact]
    public void The_view_turns_the_page_when_the_play_position_leaves_it()
    {
        WaveZoom view = new(10, 20);
        Assert.Equal(view, view.Follow(25, 100));
        Assert.Equal(new WaveZoom(29, 20), view.Follow(31, 100));
        Assert.Equal(new WaveZoom(80, 20), view.Follow(99, 100));
        Assert.Equal(new WaveZoom(0, 20), view.Follow(1, 100) with { Start = 0 });
    }

    [Fact]
    public void A_position_and_its_moment_go_back_and_forth_in_a_view()
    {
        WaveZoom view = new(12, 8);
        Assert.Equal(16, view.SecondsAt(view.XOf(16, 640), 640), 6);
        Assert.Equal(-80, view.XOf(11, 640), 6);   // before the view: left of the strip
        Assert.Equal(12, view.SecondsAt(-10, 640), 6);
    }

    [Fact]
    public void The_pyramid_halves_each_level_and_keeps_the_loudest_samples()
    {
        float[] min = [.. Enumerable.Range(0, 1000).Select(i => -(i % 10) / 10f)];
        float[] max = [.. Enumerable.Range(0, 1000).Select(i => (i % 7) / 7f)];
        WavePyramid pyramid = new(new WavePeaks(min, max, 10));
        Assert.Equal(1000, pyramid.Level(0).Min.Length);
        Assert.Equal(500, pyramid.Level(1).Min.Length);
        Assert.True(pyramid.Level(pyramid.Levels - 1).Min.Length <= 64);
        for (int level = 1; level < pyramid.Levels; level++)
        {
            Assert.Equal(min.Min(), pyramid.Level(level).Min.Min());
            Assert.Equal(max.Max(), pyramid.Level(level).Max.Max());
        }
    }

    [Fact]
    public void The_level_for_a_view_has_a_column_per_pixel_and_no_more_than_needed()
    {
        WavePyramid pyramid = new(new WavePeaks(new float[65_536], new float[65_536], 300));
        int whole = pyramid.LevelFor(300, 1000);   // the whole song on 1000 px: about 1000 columns
        Assert.InRange(pyramid.Level(whole).Min.Length, 1000, 2047);
        int close = pyramid.LevelFor(3, 1000);     // 3 s on 1000 px needs 100,000 columns: the finest there is
        Assert.Equal(0, close);
        Assert.True(pyramid.LevelFor(30, 1000) < whole);
    }
}
