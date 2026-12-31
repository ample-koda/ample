using System.IO;

namespace Ample.Serendipity.Tests;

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
        size.Set(s, double.NaN);   // no number changes nothing
        Assert.Equal(EditorSettings.MinFontSize, s.Editor.FontSize);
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
        SettingItem live = SettingsCatalog.Items.Single(i => i.Title == "Live rebuild");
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

    [Fact]
    public void Every_number_is_held_inside_the_limits_it_shows()
    {
        List<string> wrong = [];
        foreach (SettingItem item in SettingsCatalog.Items.Where(i => i.Kind == SettingKind.Number))
        {
            StudioSettings s = new();
            double Now() => Convert.ToDouble(item.Get(s), System.Globalization.CultureInfo.InvariantCulture);
            double before = Now();
            item.Set(s, double.NaN);
            if (Now() != before) wrong.Add(item.Title + ": no number changed it");
            foreach (double tried in new[] { item.Max + 1, item.Min - 1, 1e300, -1e300, double.PositiveInfinity, double.NegativeInfinity })
            {
                item.Set(s, tried);
                if (Now() < item.Min || Now() > item.Max) wrong.Add($"{item.Title}: {tried} gave {Now()}");
            }

            item.Set(s, item.Min);
            if (Now() != item.Min) wrong.Add($"{item.Title}: the lowest gave {Now()}");
            item.Set(s, item.Max);
            if (Now() != item.Max) wrong.Add($"{item.Title}: the highest gave {Now()}");
        }

        Assert.True(wrong.Count == 0, string.Join('\n', wrong));
    }

    [Fact]
    public void The_click_is_never_louder_than_its_limit_whoever_sets_it() =>
        Assert.Equal((0, -40, -12), (new PlaybackSettings { ClickDb = 12 }.ClickDb, new PlaybackSettings { ClickDb = -400 }.ClickDb, new PlaybackSettings { ClickDb = double.NaN }.ClickDb));

    [Fact]
    public void Taking_back_Claude_without_a_sandbox_takes_back_what_was_allowed_on_top_of_it()
    {
        StudioSettings s = new();
        (s.Assistant.ClaudeAccepted, s.Assistant.ClaudeManualAccepted, s.Assistant.ClaudeBrowser) = (true, true, true);
        SettingsCatalog.Items.Single(i => i.Title == "Claude without a sandbox").Set(s, "no");
        Assert.Equal((false, false, false), (s.Assistant.ClaudeAccepted, s.Assistant.ClaudeManualAccepted, s.Assistant.ClaudeBrowser));
    }

    // an id is used by links, tests and (later) export: it is never renamed and never used again for something else. A new setting adds its id here.
    private static readonly string[] Ids =
    [
        "assistant.changes", "assistant.claude-accepted", "assistant.claude-browser", "assistant.claude-mode", "assistant.claude-model",
        "assistant.codex-own-tools", "assistant.codex-sign-in", "assistant.effort", "assistant.koda", "assistant.koda-sign-in", "assistant.mode",
        "assistant.model", "assistant.outside", "assistant.provider", "assistant.sessions", "audio.click-level", "audio.cue-device",
        "audio.live-buffer-size", "audio.live-buffers", "audio.live-effects", "audio.live-rebuild", "audio.loop", "audio.output-device",
        "audio.plugin-delay",
        "audio.start-buffer", "audio.start-mode", "audio.too-slow", "board.minimap", "board.play-lights", "board.waveforms", "board.zoom-in",
        "board.zoom-out", "build.memory", "build.threads", "editor.expand-ask-above", "editor.fold-wide-notes", "editor.font-size",
        "editor.hover-delay", "editor.indentation-size", "editor.note-hints", "editor.tab-writes-spaces", "editor.word-wrap", "fuse.approximations",
        "fuse.badges", "fuse.exact-blocks", "fuse.log", "fuse.look-ahead", "fuse.song-look-ahead", "input.key-profile", "input.mouse",
        "input.reset-keys",
        "look.clip-waveforms", "look.floating-header", "look.labels", "look.player-follows-block", "look.player-waveform", "look.playlist-tab",
        "look.plugin-windows", "look.position-format", "look.preview-tab", "look.tab-icons", "look.theme", "look.user-folder", "look.user-folder-text", "midi.key-pressure", "midi.pad-pressure",
        "midi.plugins-on-keys", "plugins.folders", "plugins.spares", "plugins.support", "redux.level", "redux.typing-pause", "roll.quantize-strength", "roll.snap",
        "start.new-song-view", "start.reopen-last", "start.splash", "tracker.chord-channels", "tracker.font-size", "tracker.hear", "tracker.keep-timing",
        "tracker.record-off", "tracker.scheme", "tracker.wrap-orders", "workflow", "workflow.projects-choose",
    ];

    [Fact]
    public void Every_setting_has_an_id_that_stays()
    {
        Assert.All(SettingsCatalog.Items, i => Assert.NotEmpty(i.Id));
        Assert.Equal(SettingsCatalog.Items.Count, SettingsCatalog.Items.Select(i => i.Id).Distinct().Count());
        string[] own = [.. SettingsCatalog.Items.Where(i => i.CommandId is null && i.TrackerKey is null && !(i.Behaviour is { } b && i.Id == "workflow." + b)).Select(i => i.Id)];
        Assert.Empty(own.Except(Ids));
        Assert.Subset(new HashSet<string> { "audio.cue-device" }, Ids.Except(own).ToHashSet());   // only in a build with Perform
    }

    [Theory]
    [InlineData("sound card", "audio.output-device")]
    [InlineData("metronome volume", "audio.click-level")]
    [InlineData("dark", "look.theme")]
    [InlineData("hotkey profile", "input.key-profile")]
    [InlineData("hotkey undo", "keys.undo")]
    [InlineData("startup logo", "start.splash")]
    [InlineData("chooser", "start.reopen-last")]
    public void The_search_finds_a_setting_by_another_word(string typed, string id) => Assert.Contains(SettingsCatalog.Search(typed), i => i.Id == id);

    [Fact]
    public void The_splash_and_the_last_project_are_two_settings()
    {
        StudioSettings settings = new();
        SettingItem splash = SettingsCatalog.Items.Single(i => i.Id == "start.splash"), reopen = SettingsCatalog.Items.Single(i => i.Id == "start.reopen-last");
        Assert.Equal((true, true), ((bool)splash.Get(settings), (bool)reopen.Get(settings)));
        splash.Set(settings, false);
        Assert.Equal((false, true), (settings.Start.Splash, settings.Documents.ReopenLast));
        reopen.Set(settings, false);
        Assert.False(settings.Documents.ReopenLast);
        Assert.Equal(SettingsCatalog.Look, splash.Category);
    }
}
