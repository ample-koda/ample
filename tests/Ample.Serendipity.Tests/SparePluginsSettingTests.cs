namespace Ample.Serendipity.Tests;

/// <summary>The setting for the plugins that are started twice (Settings, Plugins).</summary>
public sealed class SparePluginsSettingTests
{
    [Theory]
    [InlineData(0, 0)]
    [InlineData(7, 7)]
    [InlineData(-3, 0)]
    [InlineData(1000, 32)]
    public void The_setting_is_in_the_catalogue_has_a_limit_and_survives_a_save(double asked, int expected)
    {
        SettingItem entry = SettingsCatalog.Items.Single(d => d.Title == "Plugins started twice");
        StudioSettings settings = new();
        Assert.Equal(PlaybackSettings.DefaultSparePlugins, settings.Playback.SparePlugins);
        entry.Set(settings, asked);
        string json = System.Text.Json.JsonSerializer.Serialize(settings);
        Assert.Equal(expected, System.Text.Json.JsonSerializer.Deserialize<StudioSettings>(json)!.Playback.SparePlugins);
    }
}
