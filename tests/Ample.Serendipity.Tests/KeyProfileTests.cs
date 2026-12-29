using System.IO;
using System.Windows.Controls;
using System.Windows.Input;

namespace Ample.Serendipity.Tests;

/// <summary>The two key profiles (Visual Studio, Nectar) with the person's own keys on top, the F5 rule and the keys the menus show.</summary>
public sealed class KeyProfileTests
{
    private static string Keys(string profile, string id) => KeyMap.KeysOf(null, id, profile);

    [Theory]
    [InlineData(KeyMap.ProfileVisualStudio)]
    [InlineData(KeyMap.ProfileFlStudio)]
    public void A_profile_has_no_two_commands_on_one_key_and_every_key_reads(string profile)
    {
        Assert.Empty(KeyMap.Conflicts(null, profile));
        foreach (StudioCommand command in KeyMap.Commands)
        {
            string keys = KeyMap.DefaultFor(profile, command.Id);
            if (keys.Length > 0) Assert.True(KeyMap.TryParse(keys, out KeyChord chord) && chord.ToString() == keys, command.Id + " " + keys);
        }
    }

    [Theory]
    [InlineData("build-play", "F5")]
    [InlineData("play-live", "Ctrl+F5")]
    [InlineData("debug-stop", "Shift+F5")]
    [InlineData("build", "F6")]
    [InlineData("build-alt", "Ctrl+Shift+B")]
    [InlineData("debug-breakpoint", "F9")]
    [InlineData("tracker-window", "Shift+F9")]
    [InlineData("debug-step-over", "F10")]
    [InlineData("debug-step-into", "F11")]
    [InlineData("debug-step-out", "Shift+F11")]
    [InlineData("debug-build", "Alt+F5")]
    [InlineData("view-properties", "F4")]
    [InlineData("view-explorer", "Ctrl+Alt+L")]
    [InlineData("file-switcher", "Ctrl+P")]
    [InlineData("file-switcher-alt", "Ctrl+T")]
    [InlineData("view-blocks", "Ctrl+1")]
    [InlineData("view-playlist", "Ctrl+6")]
    [InlineData("play-pause", "Space")]
    [InlineData("play-mode", "L")]
    public void The_Visual_Studio_profile_has_the_keys_of_the_owner(string id, string keys) => Assert.Equal(keys, Keys(KeyMap.ProfileVisualStudio, id));

    [Theory]
    [InlineData("play-pause", "Space")]
    [InlineData("view-playlist", "F5")]
    [InlineData("view-rack", "F6")]
    [InlineData("view-roll", "F7")]
    [InlineData("view-toolbox", "F8")]
    [InlineData("new-pattern", "F4")]
    [InlineData("pl-tool-draw", "P")]
    [InlineData("pl-tool-erase", "D")]
    [InlineData("rack-clone", "Alt+C")]
    [InlineData("pl-marker-add", "Alt+T")]
    [InlineData("view-properties", "Shift+F8")]
    [InlineData("view-mixer", "F9")]
    [InlineData("settings", "F10")]
    [InlineData("pattern-song", "L")]
    [InlineData("play-mode", "Shift+L")]
    [InlineData("build-play", "Ctrl+Shift+Enter")]
    [InlineData("build-alt", "Ctrl+Shift+B")]
    [InlineData("board-duplicate", "Ctrl+B")]
    [InlineData("board-deselect", "Ctrl+D")]
    [InlineData("file-switcher", "Ctrl+O")]
    [InlineData("go-definition", "Ctrl+F12")]
    [InlineData("debug-build", "Ctrl+Shift+F5")]
    [InlineData("debug-breakpoint", "Ctrl+F9")]
    [InlineData("debug-step-over", "Ctrl+F10")]
    [InlineData("debug-step-into", "Ctrl+F11")]
    public void The_Nectar_profile_has_its_keys(string id, string keys) => Assert.Equal(keys, Keys(KeyMap.ProfileFlStudio, id));

    [Fact]
    public void The_shared_commands_have_the_Nectar_keys_of_the_table_and_a_new_one_has_none_in_the_Visual_Studio_profile()
    {
        using System.Text.Json.JsonDocument table = System.Text.Json.JsonDocument.Parse(
            File.ReadAllText(Path.Combine(global::Ample.Testing.RepoRoot.Folder, "spec-tests", "workflow", "commands.json")));
        foreach (System.Text.Json.JsonElement command in table.RootElement.GetProperty("commands").EnumerateArray())
        {
            string id = command.GetProperty("studio")[0].GetString()!;
            Assert.NotNull(KeyMap.Find(id));
            Assert.Equal(command.GetProperty("studio")[1].GetString(), Keys(KeyMap.ProfileFlStudio, id));
            if (command.GetProperty("newInAmple").GetBoolean()) Assert.Equal(string.Empty, Keys(KeyMap.ProfileVisualStudio, id));
        }
    }

    [Fact]
    public void No_key_is_an_F_key_with_Alt_except_the_one_that_was_there()
    {
        foreach (string profile in new[] { KeyMap.ProfileVisualStudio, KeyMap.ProfileFlStudio })
        {
            string[] found = [.. KeyMap.Commands.Where(c => System.Text.RegularExpressions.Regex.IsMatch(Keys(profile, c.Id), @"Alt\+F\d")).Select(c => c.Id)];
            string[] wasThere = profile == KeyMap.ProfileVisualStudio ? ["debug-build"] : [];
            Assert.Equal(wasThere, found);
        }
    }

    [Fact]
    public void The_profile_keeps_its_stored_id_and_has_another_name() =>
        Assert.Equal("fl-studio", KeyMap.ProfileFlStudio);

    [Fact]
    public void The_texts_of_the_transport_name_the_key_that_holds()
    {
        Assert.Equal(new PlayKey("F5", true), KeyMap.PlayKeyOf(null, KeyMap.ProfileVisualStudio));
        Assert.Equal(new PlayKey("Space", false), KeyMap.PlayKeyOf(null, KeyMap.ProfileFlStudio));
        Dictionary<string, string> own = new() { ["build-play"] = "Ctrl+Alt+P" };
        Assert.Equal(new PlayKey("Ctrl+Alt+P", true), KeyMap.PlayKeyOf(own, KeyMap.ProfileVisualStudio));
        own["build-play"] = string.Empty;
        Assert.Equal("Ready.", TransportRules.Ready(KeyMap.PlayKeyOf(own, KeyMap.ProfileVisualStudio)));
        Assert.Equal("Ready. Space plays.", TransportRules.Ready(KeyMap.PlayKeyOf(null, KeyMap.ProfileFlStudio)));
    }

    [Fact]
    public void A_key_is_found_in_the_active_profile_only()
    {
        KeyChord f5 = new(Key.F5, ModifierKeys.None);
        Assert.Equal("build-play", KeyMap.CommandFor(null, f5, KeyMap.ProfileVisualStudio)?.Id);
        Assert.Equal("view-playlist", KeyMap.CommandFor(null, f5, KeyMap.ProfileFlStudio)?.Id);
        Assert.Equal("build-play", KeyMap.CommandFor(null, new KeyChord(Key.Return, ModifierKeys.Control | ModifierKeys.Shift), KeyMap.ProfileFlStudio)?.Id);
    }

    [Fact]
    public void F5_continues_only_while_a_Debug_build_waits()
    {
        Assert.Equal("debug-continue", KeyMap.BuildPlayOrContinue(debugging: true));
        Assert.Equal("build-play", KeyMap.BuildPlayOrContinue(debugging: false));
    }

    [Fact]
    public void An_own_key_wins_over_the_profile_and_is_saved_and_read_back()
    {
        string folder = Path.Combine(Path.GetTempPath(), "ample-keys-" + Guid.NewGuid().ToString("N"));
        string path = Path.Combine(folder, "settings.json");
        try
        {
            StudioSettings settings = new();
            settings.Shortcuts.Profile = KeyMap.ProfileFlStudio;
            Assert.Null(settings.Shortcuts.TrySet("stop", "Ctrl+Alt+Q"));
            Assert.Null(settings.Shortcuts.TrySet("view-mixer", "F9"));   // the key of the profile: no line is kept
            Assert.True(settings.Save(path));
            StudioSettings read = StudioSettings.Load(path);
            Assert.Equal(KeyMap.ProfileFlStudio, read.Shortcuts.Profile);
            Assert.Equal("Ctrl+Alt+Q", KeyMap.KeysOf(read.Shortcuts.Keys, "stop", read.Shortcuts.Profile));
            Assert.Equal("F9", KeyMap.KeysOf(read.Shortcuts.Keys, "view-mixer", read.Shortcuts.Profile));
            Assert.Equal(["stop"], read.Shortcuts.Keys.Keys);
            Assert.Equal("stop", KeyMap.CommandFor(read.Shortcuts.Keys, new KeyChord(Key.Q, ModifierKeys.Control | ModifierKeys.Alt), read.Shortcuts.Profile)?.Id);
            Assert.Null(KeyMap.CommandFor(read.Shortcuts.Keys, new KeyChord(Key.Escape, ModifierKeys.None), read.Shortcuts.Profile));
            Assert.Equal("view-mixer", KeyMap.CommandFor(read.Shortcuts.Keys, new KeyChord(Key.F9, ModifierKeys.None), read.Shortcuts.Profile)?.Id);
        }
        finally
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void An_unknown_profile_in_a_file_gives_the_default_one()
    {
        ShortcutSettings shortcuts = new() { Profile = "emacs" };
        shortcuts.Normalize();
        Assert.Equal(KeyMap.ProfileVisualStudio, shortcuts.Profile);
    }

    [Fact]
    public void Keys_that_another_command_has_are_refused_and_nothing_changes()
    {
        ShortcutSettings shortcuts = new();
        StudioCommand? taken = shortcuts.TrySet("stop", "F5");
        Assert.Equal("build-play", taken?.Id);
        Assert.Empty(shortcuts.Keys);
        Assert.Empty(KeyMap.Conflicts(shortcuts.Keys, shortcuts.Profile));
        Assert.Null(shortcuts.TrySet("stop", string.Empty));   // no keys never clash
        Assert.Null(shortcuts.TrySet("stop", "Ctrl+Alt+Q"));
        shortcuts.ResetAll();
        Assert.Empty(shortcuts.Keys);
    }

    [Fact]
    public void The_menu_shows_the_keys_of_the_active_profile() => OnSta(() =>
    {
        MenuItem play = new() { Header = "_Build and play", Tag = "keys:build-play" };
        MenuKeys.Show(play, id => KeyMap.KeysOf(null, id, KeyMap.ProfileVisualStudio));
        Assert.Equal("F5", play.InputGestureText);
        MenuKeys.Show(play, id => KeyMap.KeysOf(null, id, KeyMap.ProfileFlStudio));
        Assert.Equal("Ctrl+Shift+Enter", play.InputGestureText);
        Dictionary<string, string> own = new() { ["build-play"] = "Ctrl+Alt+P" };
        MenuKeys.Show(play, id => KeyMap.KeysOf(own, id, KeyMap.ProfileFlStudio));
        Assert.Equal("Ctrl+Alt+P", play.InputGestureText);
    });

    [Fact]
    public void Every_key_tag_of_the_window_names_a_command()
    {
        string xaml = File.ReadAllText(Path.Combine(global::Ample.Testing.RepoRoot.Folder, "src", "Ample.Serendipity", "MainWindow.xaml"));
        List<string> tags = [.. System.Text.RegularExpressions.Regex.Matches(xaml, "Tag=\"keys:([a-z0-9-]+)\"").Select(m => m.Groups[1].Value)];
        Assert.Contains("play-pause", tags);
        Assert.Contains("play-mode", tags);
        Assert.All(tags, id => Assert.NotNull(KeyMap.Find(id)));
    }

    private static void OnSta(Action body)
    {
        Exception? failure = null;
        WpfThread.Run(() =>
        {
            try { body(); }
            catch (Exception exception) { failure = exception; }
        });
        if (failure is not null) throw new InvalidOperationException("The check on the STA thread failed.", failure);
    }
}
