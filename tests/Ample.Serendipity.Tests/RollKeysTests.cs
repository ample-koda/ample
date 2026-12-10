using System.Windows.Input;

namespace Ample.Serendipity.Tests;

/// <summary>The keys of a view (the piano roll): listed in the key map and the settings, run only by that view, never by the window.</summary>
public sealed class RollKeysTests
{
    [Theory]
    [InlineData(Key.C, ModifierKeys.Control, "roll-copy")]
    [InlineData(Key.X, ModifierKeys.Control, "roll-cut")]
    [InlineData(Key.V, ModifierKeys.Control, "roll-paste")]
    [InlineData(Key.V, ModifierKeys.Control | ModifierKeys.Shift, "roll-paste-text")]
    [InlineData(Key.D, ModifierKeys.Control, "roll-duplicate")]
    [InlineData(Key.Q, ModifierKeys.Control, "roll-quantize")]
    [InlineData(Key.S, ModifierKeys.None, "roll-split")]
    [InlineData(Key.Up, ModifierKeys.Alt, "roll-chord-inversion-up")]
    [InlineData(Key.Down, ModifierKeys.Alt, "roll-chord-inversion-down")]
    [InlineData(Key.D2, ModifierKeys.Alt, "roll-chord-drop2")]
    [InlineData(Key.Up, ModifierKeys.Alt | ModifierKeys.Shift, "roll-chord-open")]
    [InlineData(Key.Down, ModifierKeys.Alt | ModifierKeys.Shift, "roll-chord-close")]
    public void The_roll_finds_its_keys_and_the_window_never_runs_them(Key key, ModifierKeys modifiers, string id)
    {
        KeyChord chord = new(key, modifiers);
        Assert.Equal(id, KeyMap.ViewCommandFor(null, "roll", chord)?.Id);
        // the window leaves the key to the focused view: no command of the window, or only the board's own (run only while the board has the focus)
        Assert.True(KeyMap.CommandFor(null, chord) is null or { BoardOnly: true }, KeyMap.CommandFor(null, chord)?.Id);
        Assert.Null(KeyMap.ViewCommandFor(null, "board", chord));
    }

    [Fact]
    public void Own_keys_move_a_roll_command_and_keys_of_two_views_do_not_clash()
    {
        Dictionary<string, string> own = new() { ["roll-quantize"] = "Ctrl+Alt+Q" };
        Assert.Equal("roll-quantize", KeyMap.ViewCommandFor(own, "roll", new KeyChord(Key.Q, ModifierKeys.Control | ModifierKeys.Alt))?.Id);
        Assert.Null(KeyMap.ViewCommandFor(own, "roll", new KeyChord(Key.Q, ModifierKeys.Control)));
        Assert.Empty(KeyMap.Conflicts(null));
        Dictionary<string, string> clash = new() { ["roll-split"] = "F5" };   // a roll key on the keys of the window is a conflict
        Assert.Contains(KeyMap.Conflicts(clash), c => c.Second.Id == "roll-split" || c.First.Id == "roll-split");
    }

    [Fact]
    public void The_quantize_strength_is_held_to_ten_to_a_hundred_percent()
    {
        ControlSettings low = new() { QuantizeStrength = 0 }, high = new() { QuantizeStrength = 500 }, wrong = new() { QuantizeStrength = double.NaN };
        low.Normalize();
        high.Normalize();
        wrong.Normalize();
        Assert.Equal((10, 100, 100), (low.QuantizeStrength, high.QuantizeStrength, wrong.QuantizeStrength));
    }
}
