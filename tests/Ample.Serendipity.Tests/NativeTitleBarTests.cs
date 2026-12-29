namespace Ample.Serendipity.Tests;

public sealed class NativeTitleBarTests
{
    [Fact]
    public void The_colours_are_windows_colorrefs_in_blue_green_red_order()
    {
        Assert.Equal(0x302D2D, NativeTitleBar.CaptionRef(StudioTheme.Dark));
        Assert.Equal(0x330B1A, NativeTitleBar.CaptionRef(StudioTheme.Neon));
    }

    [Fact]
    public void The_themes_have_different_captions_and_borders()
    {
        Assert.NotEqual(NativeTitleBar.CaptionRef(StudioTheme.Dark), NativeTitleBar.CaptionRef(StudioTheme.Neon));
        Assert.NotEqual(NativeTitleBar.BorderRef(StudioTheme.Dark), NativeTitleBar.BorderRef(StudioTheme.Neon));
        Assert.Equal(0x473B3F, NativeTitleBar.CaptionRef(StudioTheme.Metal));
        Assert.Equal(0x0C090A, NativeTitleBar.BorderRef(StudioTheme.Metal));
        Assert.NotEqual(NativeTitleBar.TextRef(StudioTheme.Dark), NativeTitleBar.CaptionRef(StudioTheme.Dark));
    }
}
