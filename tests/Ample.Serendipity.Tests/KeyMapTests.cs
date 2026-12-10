using System.IO;
using System.Windows.Input;

namespace Ample.Serendipity.Tests;

/// <summary>The shortcut table: key texts read and written, the person's keys over the defaults, and conflicts found.</summary>
public sealed class KeyMapTests
{
    [Theory]
    [InlineData("Ctrl+S", Key.S, ModifierKeys.Control)]
    [InlineData("shift+ctrl+s", Key.S, ModifierKeys.Control | ModifierKeys.Shift)]
    [InlineData("F5", Key.F5, ModifierKeys.None)]
    [InlineData("Ctrl+,", Key.OemComma, ModifierKeys.Control)]
    [InlineData("Ctrl+1", Key.D1, ModifierKeys.Control)]
    [InlineData("Esc", Key.Escape, ModifierKeys.None)]
    [InlineData("Space", Key.Space, ModifierKeys.None)]
    [InlineData("Ctrl++", Key.OemPlus, ModifierKeys.Control)]
    [InlineData("Ctrl+Alt+R", Key.R, ModifierKeys.Control | ModifierKeys.Alt)]
    public void Key_texts_read(string text, Key key, ModifierKeys modifiers)
    {
        Assert.True(KeyMap.TryParse(text, out KeyChord chord));
        Assert.Equal(new KeyChord(key, modifiers), chord);
    }

    [Theory]
    [InlineData("")]
    [InlineData("Ctrl")]
    [InlineData("Ctrl+Ctrl+S")]
    [InlineData("S+Ctrl")]
    [InlineData("Ctrl+S+T")]
    [InlineData("Ctrl+Nonsense")]
    [InlineData("Ctrl+42")]
    [InlineData("LeftCtrl")]
    [InlineData("None")]
    public void Wrong_key_texts_do_not_read(string text) => Assert.False(KeyMap.TryParse(text, out _));

    [Fact]
    public void Every_default_reads_and_writes_back_the_same_and_no_two_defaults_conflict()
    {
        foreach (StudioCommand command in KeyMap.Commands.Where(c => c.DefaultKeys.Length > 0))
        {
            Assert.True(KeyMap.TryParse(command.DefaultKeys, out KeyChord chord), command.Id);
            Assert.Equal(command.DefaultKeys, chord.ToString());
        }

        Assert.Empty(KeyMap.Conflicts(null));
        Assert.Equal(KeyMap.Commands.Count, KeyMap.Commands.Select(c => c.Id).Distinct().Count());
    }

    [Fact]
    public void The_persons_keys_replace_the_default_and_an_empty_text_means_no_keys()
    {
        Dictionary<string, string> own = new() { ["build-play"] = "Ctrl+B", ["stop"] = string.Empty };
        Assert.Equal("build-play", KeyMap.CommandFor(own, new KeyChord(Key.B, ModifierKeys.Control))?.Id);
        Assert.Null(KeyMap.CommandFor(own, new KeyChord(Key.F5, ModifierKeys.None)));
        Assert.Null(KeyMap.CommandFor(own, new KeyChord(Key.Escape, ModifierKeys.None)));
        Assert.Equal("save", KeyMap.CommandFor(own, new KeyChord(Key.S, ModifierKeys.Control))?.Id);
    }

    [Fact]
    public void Two_commands_on_the_same_keys_are_a_conflict_named_once()
    {
        Dictionary<string, string> own = new() { ["redux"] = "Ctrl+S" };
        (StudioCommand first, StudioCommand second, string keys) = Assert.Single(KeyMap.Conflicts(own));
        Assert.Equal(("save", "redux", "Ctrl+S"), (first.Id, second.Id, keys));
    }

    [Theory]
    [InlineData(Key.LeftCtrl, Key.None, ModifierKeys.Control, null)]
    [InlineData(Key.System, Key.R, ModifierKeys.Alt | ModifierKeys.Control, "Ctrl+Alt+R")]
    [InlineData(Key.F5, Key.None, ModifierKeys.None, "F5")]
    public void A_key_press_becomes_a_chord_and_a_modifier_alone_does_not(Key key, Key system, ModifierKeys modifiers, string? text) =>
        Assert.Equal(text, KeyMap.FromPress(key, system, modifiers)?.ToString());
}

/// <summary>The shortcuts in settings.json are held to known commands and readable keys.</summary>
public sealed class ShortcutSettingsTests
{
    [Fact]
    public void Unknown_commands_and_unreadable_keys_are_dropped_and_keys_are_written_one_way()
    {
        ShortcutSettings s = new()
        {
            Keys = new()
            {
                ["build-play"] = "ctrl+b",
                ["stop"] = "",
                ["nonsense"] = "Ctrl+Q",
                ["save"] = "Ctrl+Nothing",
                ["redux"] = "Ctrl+Alt+R",   // the default: no line needed
            },
        };
        s.Normalize();
        Assert.Equal(new Dictionary<string, string> { ["build-play"] = "Ctrl+B", ["stop"] = string.Empty }, s.Keys);
    }

    [Fact]
    public void A_settings_file_with_shortcuts_reads_back()
    {
        string file = Path.Combine(Path.GetTempPath(), "ample-keys-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            File.WriteAllText(file, "{\"shortcuts\":{\"keys\":{\"build-play\":\"F6\",\"x\":\"F7\"}}}");
            StudioSettings settings = StudioSettings.Load(file);
            Assert.Equal("F6", KeyMap.KeysOf(settings.Shortcuts.Keys, "build-play"));
            Assert.Equal("Ctrl+S", KeyMap.KeysOf(settings.Shortcuts.Keys, "save"));
            Assert.Single(settings.Shortcuts.Keys);
            File.WriteAllText(file, "{\"shortcuts\":null}");
            Assert.Empty(StudioSettings.Load(file).Shortcuts.Keys);
        }
        finally
        {
            File.Delete(file);
        }
    }

    [Fact]
    public void Every_command_is_a_setting_in_the_shortcuts_category()
    {
        string[] ids = [.. SettingsCatalog.Items.Where(i => i.Kind == SettingKind.Shortcut).Select(i => i.CommandId!)];
        Assert.Equal(KeyMap.Commands.Select(c => c.Id), ids);
        Assert.All(SettingsCatalog.Items.Where(i => i.Kind == SettingKind.Shortcut), i => Assert.Equal("Shortcuts", i.Category));
    }
}
