using System.IO;

namespace Ample.Stairway.Tests;

/// <summary>The searchable list of settings and the safe reading and writing of their values.</summary>
public sealed class SettingsCatalogTests
{
    [Fact]
    public void An_empty_search_lists_everything_and_every_category_once()
    {
        Assert.Equal(SettingsCatalog.Items.Count, SettingsCatalog.Search(null).Count);
        Assert.Equal(SettingsCatalog.Items.Count, SettingsCatalog.Search("   ").Count);
        Assert.Equal(SettingsCatalog.Categories.Count, SettingsCatalog.Categories.Distinct().Count());
    }

    [Fact]
    public void Every_category_is_listed_in_one_block()
    {
        List<string> order = [.. SettingsCatalog.Items.Select(i => i.Category)];
        string[] blocks = [.. order.Where((c, n) => n == 0 || order[n - 1] != c)];
        Assert.Equal(blocks.Length, blocks.Distinct().Count());   // a category that came back after another one would be listed twice in the window
    }

    [Fact]
    public void Every_word_has_to_match_in_the_category_title_or_description_in_any_letter_case()
    {
        Assert.Contains(SettingsCatalog.Search("FONT"), i => i.Title == "Font size");
        Assert.Contains(SettingsCatalog.Search("editor wrap"), i => i.Title == "Word wrap");
        Assert.Empty(SettingsCatalog.Search("font wrap"));
        Assert.Empty(SettingsCatalog.Search("zzzz"));
    }

    [Fact]
    public void A_font_size_outside_the_limits_is_held_inside_them()
    {
        SettingItem size = SettingsCatalog.Items.Single(i => i.Title == "Font size");
        StudioSettings s = new();
        size.Set(s, 500.0);
        Assert.Equal(EditorSettings.MaxFontSize, s.Editor.FontSize);
        size.Set(s, 1.0);
        Assert.Equal(EditorSettings.MinFontSize, s.Editor.FontSize);
        size.Set(s, double.NaN);
        Assert.Equal(13, s.Editor.FontSize);
        Assert.Equal(13.0, (double)size.Get(new StudioSettings()));
    }

    [Fact]
    public void Toggles_are_read_and_written_through_the_catalog()
    {
        SettingItem wrap = SettingsCatalog.Items.Single(i => i.Title == "Word wrap");
        StudioSettings s = new();
        Assert.False((bool)wrap.Get(s));
        wrap.Set(s, true);
        Assert.True(s.Editor.WordWrap);
        SettingItem live = SettingsCatalog.Items.Single(i => i.Title == "Live rebuild on start");
        Assert.True((bool)live.Get(s));
        live.Set(s, false);
        Assert.False(s.Playback.LiveRebuild);
    }

    [Fact]
    public void Settings_from_a_file_are_normalized_on_load()
    {
        string path = Path.Combine(Path.GetTempPath(), "ample-settings-cat-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            File.WriteAllText(path, "{\"editor\":{\"fontSize\":9000,\"wordWrap\":true},\"playback\":{\"loopSong\":true}}");
            StudioSettings s = StudioSettings.Load(path);
            Assert.Equal(EditorSettings.MaxFontSize, s.Editor.FontSize);
            Assert.True(s.Editor.WordWrap);
            Assert.True(s.Playback.LoopSong);
            Assert.True(s.Playback.LiveRebuild);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
