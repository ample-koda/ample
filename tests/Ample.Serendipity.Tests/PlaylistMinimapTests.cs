namespace Ample.Serendipity.Tests;

/// <summary>The minimap of the Playlist (L1.4): when it shows, where its window stands and where a click scrolls to.</summary>
public sealed class PlaylistMinimapTests
{
    [Fact]
    public void It_shows_only_when_there_is_somewhere_to_move_to()
    {
        Assert.False(MinimapMath.Shown(480, 24, 20, 0));   // 20 bars are exactly the view
        Assert.True(MinimapMath.Shown(480, 24, 21, 0));
        Assert.True(MinimapMath.Shown(480, 24, 8, 3));   // scrolled past the start: a way back
        Assert.False(MinimapMath.Shown(480, 24, 0, 0));
    }

    [Fact]
    public void The_window_stays_inside_and_a_click_centres_the_view()
    {
        Assert.Equal((100, 100), MinimapMath.Window(400, 4, 400, 100));   // 100 of 400 bars shown, from bar 101
        Assert.Equal((300, 100), MinimapMath.Window(400, 4, 400, 900));   // never past the right edge
        Assert.Equal(150, MinimapMath.ScrollFor(200, 400, 4, 400));
        Assert.Equal(0, MinimapMath.ScrollFor(-30, 400, 4, 400));
        Assert.Equal(300, MinimapMath.ScrollFor(999, 400, 4, 400));
    }
}
