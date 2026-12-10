using System.Windows.Input;

namespace Ample.Serendipity.Tests;

/// <summary>The clip keys of the arrangement are commands of the key map (Settings > Shortcuts lists them), run only by the arrangement, never by the window.</summary>
public sealed class ArrangementKeyMapTests
{
    [Theory]
    [InlineData(Key.Enter, ModifierKeys.None, "arr-timing")]
    [InlineData(Key.Enter, ModifierKeys.Control, "arr-play-block")]
    [InlineData(Key.Enter, ModifierKeys.Shift, "arr-show-source")]
    [InlineData(Key.Left, ModifierKeys.Control, "arr-move-earlier")]
    [InlineData(Key.Right, ModifierKeys.Control, "arr-move-later")]
    [InlineData(Key.Left, ModifierKeys.Shift, "arr-shorter")]
    [InlineData(Key.Right, ModifierKeys.Shift, "arr-longer")]
    [InlineData(Key.S, ModifierKeys.None, "arr-split")]
    [InlineData(Key.D, ModifierKeys.None, "arr-copy")]
    public void The_arrangement_finds_its_keys_and_the_window_never_runs_them(Key key, ModifierKeys modifiers, string id)
    {
        KeyChord chord = new(key, modifiers);
        Assert.Equal(id, KeyMap.ViewCommandFor(null, "arrangement", chord)?.Id);
        Assert.True(KeyMap.CommandFor(null, chord) is null or { BoardOnly: true }, KeyMap.CommandFor(null, chord)?.Id);
    }

    [Fact]
    public void The_same_key_in_the_roll_and_the_arrangement_is_no_conflict_and_own_keys_move_a_clip_command()
    {
        Assert.Empty(KeyMap.Conflicts(null));   // S splits in both views
        Dictionary<string, string> own = new() { ["arr-copy"] = "Ctrl+Alt+D" };
        Assert.Equal("arr-copy", KeyMap.ViewCommandFor(own, "arrangement", new KeyChord(Key.D, ModifierKeys.Control | ModifierKeys.Alt))?.Id);
        Assert.Null(KeyMap.ViewCommandFor(own, "arrangement", new KeyChord(Key.D, ModifierKeys.None)));
        Assert.Equal("Ctrl+Alt+D", KeyMap.KeysOf(own, "arr-copy"));
    }

    [Fact]
    public void Tab_the_arrows_and_delete_stay_the_view_s_own()
    {
        foreach (Key key in new[] { Key.Tab, Key.Left, Key.Right, Key.Up, Key.Down, Key.Delete })
        {
            Assert.Null(KeyMap.ViewCommandFor(null, "arrangement", new KeyChord(key, ModifierKeys.None)));
        }
    }
}
