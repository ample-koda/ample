using System.IO;
using System.Windows.Controls;
using System.Windows.Input;

namespace Ample.Stairway.Tests;

/// <summary>The two key profiles (Visual Studio, FL Studio) with the person's own keys on top, the F5 rule and the keys the menus show.</summary>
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
    [InlineData("view-blocks", "F6")]
    [InlineData("view-roll", "F7")]
    [InlineData("view-toolbox", "F8")]
    [InlineData("view-mixer", "F9")]
    [InlineData("settings", "F10")]
    [InlineData("play-mode", "L")]
    [InlineData("build-play", "Ctrl+B")]
    [InlineData("debug-build", "Ctrl+Shift+F5")]
    [InlineData("debug-breakpoint", "Ctrl+F9")]
    [InlineData("debug-step-over", "Ctrl+F10")]
    [InlineData("debug-step-into", "Ctrl+F11")]
    public void The_FL_Studio_profile_has_the_keys_of_the_owner(string id, string keys) => Assert.Equal(keys, Keys(KeyMap.ProfileFlStudio, id));

    [Fact]
    public void A_key_is_found_in_the_active_profile_only()
    {
        KeyChord f5 = new(Key.F5, ModifierKeys.None);
        Assert.Equal("build-play", KeyMap.CommandFor(null, f5, KeyMap.ProfileVisualStudio)?.Id);
        Assert.Equal("view-playlist", KeyMap.CommandFor(null, f5, KeyMap.ProfileFlStudio)?.Id);
        Assert.Equal("build-play", KeyMap.CommandFor(null, new KeyChord(Key.B, ModifierKeys.Control), KeyMap.ProfileFlStudio)?.Id);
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
        Assert.Equal("Ctrl+B", play.InputGestureText);
        Dictionary<string, string> own = new() { ["build-play"] = "Ctrl+Alt+P" };
        MenuKeys.Show(play, id => KeyMap.KeysOf(own, id, KeyMap.ProfileFlStudio));
        Assert.Equal("Ctrl+Alt+P", play.InputGestureText);
    });

    [Fact]
    public void Every_key_tag_of_the_window_names_a_command()
    {
        string xaml = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "Ample.Stairway", "MainWindow.xaml"));
        List<string> tags = [.. System.Text.RegularExpressions.Regex.Matches(xaml, "Tag=\"keys:([a-z0-9-]+)\"").Select(m => m.Groups[1].Value)];
        Assert.Contains("play-pause", tags);
        Assert.Contains("play-mode", tags);
        Assert.All(tags, id => Assert.NotNull(KeyMap.Find(id)));
    }

    private static void OnSta(Action body)
    {
        Exception? failure = null;
        Thread thread = new(() =>
        {
            try { body(); }
            catch (Exception exception) { failure = exception; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure is not null) throw new InvalidOperationException("The check on the STA thread failed.", failure);
    }
}
