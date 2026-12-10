namespace Ample.Serendipity.Tests;

/// <summary>The playhead of the Playlist preview (L1.6): the bar at a time of the preview.</summary>
public sealed class PlaylistPreviewPlayheadTests
{
    [Fact]
    public void The_preview_starts_at_bar_1_and_moves_with_the_tempo()
    {
        Assert.Equal(1, PlaylistPreview.BarAt(0, 120, 4));
        Assert.Equal(2, PlaylistPreview.BarAt(2, 120, 4));
        Assert.Equal(2.5, PlaylistPreview.BarAt(2.25, 120, 3));
    }
}
