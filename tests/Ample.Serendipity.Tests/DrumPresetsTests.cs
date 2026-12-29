using System.Windows;
using System.Windows.Controls;

namespace Ample.Serendipity.Tests;

/// <summary>The presets of a drum pattern: what they hold, how they are found and the menu they are in.</summary>
public sealed class DrumPresetsTests
{
    [Fact]
    public void Every_preset_can_be_read_and_has_a_name_of_its_own()
    {
        Assert.True(DrumPresets.All.Count >= 130, DrumPresets.All.Count + " presets");
        Assert.True(DrumPresets.All.Count(d => d.Voices >= 5) >= 25, "whole kits");
        Assert.Equal(DrumPresets.All.Count, DrumPresets.All.Select(d => d.Name).Distinct(StringComparer.Ordinal).Count());
        Assert.InRange(DrumPresets.All.Select(d => d.Group).Distinct().Count(), 8, 14);
        Assert.All(DrumPresets.All, d =>
        {
            (IReadOnlyList<DrumVoice> voices, _, string? error) = StepPatterns.ParseDrums(d.Grid, 16);
            Assert.True(error is null, d.Name + ": " + error);
            Assert.Equal(voices.Count, voices.Select(v => v.Name).Distinct(StringComparer.Ordinal).Count());
            Assert.Contains(voices, v => v.Steps.Any(s => s != '.'));
            if (d.Voices >= 5) Assert.All(voices, v => Assert.Contains(v.Name, StepPatterns.BuiltInVoices));   // the kits of AMPLE have them all
        });
    }

    [Fact]
    public void A_preset_is_found_by_its_name_its_genre_and_its_voices()
    {
        Assert.Equal("House, full kit", DrumPresets.Find("house full")[0].Name);
        Assert.Contains(DrumPresets.Find("JUNGLE"), d => d.Name.Contains("jungle", StringComparison.OrdinalIgnoreCase));
        Assert.All(DrumPresets.Find("lowtom techno"), d => Assert.Contains("lowtom", d.Grid, StringComparison.Ordinal));
        Assert.NotEmpty(DrumPresets.Find("lowtom techno"));
        Assert.Empty(DrumPresets.Find("gjpqy"));
        Assert.Equal(DrumPresets.All.Count, DrumPresets.Find(" ").Count);
    }

    [Fact]
    public void A_kit_of_files_gets_only_the_voices_it_has()
    {
        DrumPreset preset = new("t", "g", "kick:x... clap:..x. openhat:.x.. lowtom:...x crash:x...");
        Assert.Equal(preset.Grid, DrumPresets.GridFor(preset, new DrumKit([], true, false)));
        Assert.Equal("kick:x... snare:..x. hat-open:.x..", DrumPresets.GridFor(preset, new DrumKit(["hat-open", "kick", "snare"], false, true)));
        Assert.Null(DrumPresets.GridFor(preset, new DrumKit(["voice"], false, true)));
    }

    [Fact]
    public void The_menu_has_the_groups_and_shows_what_is_found_while_typing() => WpfThread.Run(() =>
    {
        string? chosen = null;
        ContextMenu menu = DrumPresetMenu.Make(new Button(), new DrumKit(StepPatterns.BuiltInVoices, true, false), grid => chosen = grid);
        TextBox search = Assert.IsAssignableFrom<TextBox>(((Grid)menu.Items[0]!).Children[0]);
        string[] Heads() => [.. menu.Items.OfType<MenuItem>().Select(i => (string)i.Header)];
        Assert.Contains("House and disco", Heads());
        Assert.All(menu.Items.OfType<MenuItem>(), g => Assert.NotEmpty(g.Items));
        search.Text = "house full";
        Assert.Equal("House, full kit", Heads()[0]);
        Assert.Equal("House and disco", menu.Items.OfType<MenuItem>().First().InputGestureText);
        menu.Items.OfType<MenuItem>().First().RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Assert.StartsWith("kick:x...x...x...x... clap:", chosen, StringComparison.Ordinal);
        search.Text = "gjpqy";
        Assert.Equal(["No presets found"], Heads());
        search.Text = string.Empty;
        Assert.Contains("Techno", Heads());
    });
}
