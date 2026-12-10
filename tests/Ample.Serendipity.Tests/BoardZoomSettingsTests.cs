namespace Ample.Serendipity.Tests;

/// <summary>How far the board zooms (owner, 2026-11-29): 20 % to 200 % by default, each limit settable from 1 % to 200 %, the smallest never above the largest.</summary>
public sealed class BoardZoomSettingsTests
{
    [Fact]
    public void The_default_is_twenty_to_two_hundred_percent_and_the_board_starts_with_it()
    {
        AppearanceSettings settings = new();
        Assert.Equal((0.2, 2.0), settings.BoardZoomLimits());
        Assert.Equal(settings.BoardZoomLimits(), BlockGraphView.ZoomLimits);
    }

    [Theory]
    [InlineData(0, 500, 0.01, 2.0)]      // below 1 % and above 200 % are held at the edges
    [InlineData(1, 200, 0.01, 2.0)]
    [InlineData(150, 50, 0.5, 1.5)]      // swapped limits are put in order
    [InlineData(35, 35, 0.35, 0.35)]
    public void A_limit_stays_within_one_to_two_hundred_percent(int zoomOut, int zoomIn, double min, double max)
    {
        AppearanceSettings settings = new() { BoardZoomOutPercent = zoomOut, BoardZoomInPercent = zoomIn };
        Assert.Equal((min, max), settings.BoardZoomLimits());
    }

    [Fact]
    public void Both_limits_are_in_the_settings_window_from_one_to_two_hundred()
    {
        foreach (string name in new[] { "Board zoom out to (%)", "Board zoom in to (%)" })
        {
            SettingItem row = Assert.Single(SettingsCatalog.Items, s => s.Title == name);
            Assert.Equal(SettingKind.Number, row.Kind);
            Assert.Equal(1, row.Min);
            Assert.Equal(200, row.Max);
        }
    }
}
