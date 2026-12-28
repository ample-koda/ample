namespace Ample.Serendipity.Tests;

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
