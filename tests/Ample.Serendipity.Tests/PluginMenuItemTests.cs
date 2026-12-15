namespace Ample.Serendipity.Tests;

/// <summary>The Plugins item of the AMPLE menu goes right after Audio output.</summary>
public sealed class PluginMenuItemTests
{
    [Fact]
    public void The_item_goes_after_Audio_output()
    {
        Assert.Equal(3, MainWindow.PluginMenuItemIndex(["_New", null, "Audio _output…", "_Exit"]));
        Assert.Equal(1, MainWindow.PluginMenuItemIndex(["Audio _output…", "_Exit"]));
    }

    [Fact]
    public void Without_Audio_output_the_item_goes_last()
    {
        Assert.Equal(3, MainWindow.PluginMenuItemIndex(["_New", null, "_Exit"]));
        Assert.Equal(0, MainWindow.PluginMenuItemIndex([]));
    }
}

/// <summary>A name in a settings line gets the control of its ui line and counts as written.</summary>
public sealed class SettingsControlTests
{
    [Fact]
    public void The_names_of_a_settings_line_are_found()
    {
        Assert.Equal(["cutoff", "mix"], Ample.Serendipity.Plugins.PluginControls.SettingsNames(n => n == "settings" ? "cutoff=800 mix=0.4 broken" : string.Empty).Order());
        Assert.Empty(Ample.Serendipity.Plugins.PluginControls.SettingsNames(_ => string.Empty));
    }
}
