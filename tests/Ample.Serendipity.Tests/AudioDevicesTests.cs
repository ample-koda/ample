namespace Ample.Serendipity.Tests;

/// <summary>A saved audio device is only an id: it has to resolve against what exists now, and the settings for it and for indentation stay inside their limits.</summary>
public sealed class AudioDevicesTests
{
    private static readonly (string Id, string Name)[] Present = [("{a}", "Speakers"), ("{b}", "Headphones")];

    [Theory]
    [InlineData("{a}", "{a}")]
    [InlineData("{b}", "{b}")]
    [InlineData("{gone}", "")]   // unplugged since the choice was made: the default plays
    [InlineData("", "")]
    [InlineData(null, "")]
    [InlineData("{A}", "")]      // ids are compared exactly
    public void A_saved_device_is_used_only_when_it_exists_now(string? wanted, string expected) => Assert.Equal(expected, AudioDevices.Resolve(wanted, Present));

    [Fact]
    public void With_no_devices_listed_everything_resolves_to_the_default()
    {
        Assert.Equal(AudioDevices.Default, AudioDevices.Resolve("{a}", []));
    }

    [Fact]
    public void The_output_device_is_a_choice_that_starts_with_the_default_and_is_saved_as_an_id()
    {
        SettingItem item = SettingsCatalog.Items.Single(i => i.Title == "Output device");
        Assert.Equal(SettingKind.Choice, item.Kind);
        IReadOnlyList<(string Value, string Label)> choices = item.Choices!();
        Assert.Equal(AudioDevices.Default, choices[0].Value);
        StudioSettings s = new();
        Assert.Equal(AudioDevices.Default, (string)item.Get(s));
        item.Set(s, "{b}");
        Assert.Equal("{b}", s.Playback.OutputDeviceId);
        Assert.Contains(SettingsCatalog.Search("device"), i => i.Title == "Output device");
    }

    [Fact]
    public void The_indentation_is_held_inside_its_limits_and_tabs_write_spaces_by_default()
    {
        SettingItem size = SettingsCatalog.Items.Single(i => i.Title == "Indentation size");
        StudioSettings s = new();
        Assert.Equal(2.0, (double)size.Get(s));
        size.Set(s, 99.0);
        Assert.Equal(EditorSettings.MaxIndent, s.Editor.IndentSize);
        size.Set(s, 0.2);
        Assert.Equal(EditorSettings.MinIndent, s.Editor.IndentSize);
        size.Set(s, 3.6);
        Assert.Equal(4, s.Editor.IndentSize);
        Assert.True(s.Editor.TabsToSpaces);
    }
}
