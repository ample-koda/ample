using System.Windows;

namespace Ample.Serendipity.Tests;

/// <summary>Moving the selection with the keyboard: the Tab order in rows, leaving the view past the end, and the nearest item in the direction of an arrow.</summary>
public sealed class KeyboardNavTests
{
    // a board of three rows: a b c on top (b a little lower than a), d alone in the middle, e f at the bottom
    private static readonly (string Item, Rect Box)[] Board =
    [
        ("c", new Rect(400, 0, 100, 60)),
        ("a", new Rect(0, 0, 100, 60)),
        ("b", new Rect(200, 20, 100, 60)),
        ("d", new Rect(220, 200, 100, 60)),
        ("f", new Rect(400, 400, 100, 60)),
        ("e", new Rect(0, 400, 100, 60)),
    ];

    [Fact]
    public void The_tab_order_reads_rows_from_the_top_each_from_the_left()
    {
        Assert.Equal(["a", "b", "c", "d", "e", "f"], KeyboardNav.TabOrder(Board));
    }

    [Fact]
    public void Tab_past_the_last_item_lets_the_focus_leave_and_shift_tab_goes_back()
    {
        List<string> order = KeyboardNav.TabOrder(Board);
        Assert.Equal("a", KeyboardNav.Step(order, null, back: false));
        Assert.Equal("f", KeyboardNav.Step(order, null, back: true));
        Assert.Equal("c", KeyboardNav.Step(order, "b", back: false));
        Assert.Equal("a", KeyboardNav.Step(order, "b", back: true));
        Assert.Null(KeyboardNav.Step(order, "f", back: false));
        Assert.Null(KeyboardNav.Step(order, "a", back: true));
        Assert.Equal("a", KeyboardNav.Step(order, "gone", back: false));   // an item that is no longer there starts again
        Assert.Null(KeyboardNav.Step(new List<string>(), null, back: false));
    }

    [Theory]
    [InlineData("a", NavDirection.Right, "b")]
    [InlineData("b", NavDirection.Right, "c")]
    [InlineData("c", NavDirection.Right, null)]
    [InlineData("b", NavDirection.Down, "d")]    // straight below wins over e and f
    [InlineData("d", NavDirection.Down, "f")]    // e and f are as far below; f is nearer across (centres 450 and 50 against 270)
    [InlineData("d", NavDirection.Up, "b")]
    [InlineData("e", NavDirection.Right, "f")]   // f is level with e; d is nearer but off to the side
    [InlineData("a", NavDirection.Left, null)]
    [InlineData("a", NavDirection.Up, null)]
    public void An_arrow_goes_to_the_nearest_item_that_way_preferring_straight_ahead(string from, NavDirection direction, string? expected)
    {
        Rect box = Board.Single(b => b.Item == from).Box;
        Assert.Equal(expected, KeyboardNav.Nearest(Board, box, direction));
    }

    [Fact]
    public void The_board_keeps_k_and_shift_k_and_l_stays_the_play_mode()
    {
        Assert.True(BoardKeys.Owns(System.Windows.Input.Key.K, System.Windows.Input.ModifierKeys.None));
        Assert.True(BoardKeys.Owns(System.Windows.Input.Key.K, System.Windows.Input.ModifierKeys.Shift));
        Assert.False(BoardKeys.Owns(System.Windows.Input.Key.K, System.Windows.Input.ModifierKeys.Control));
        Assert.False(BoardKeys.Owns(System.Windows.Input.Key.L, System.Windows.Input.ModifierKeys.None));
        KeyChord l = new(System.Windows.Input.Key.L, System.Windows.Input.ModifierKeys.None);
        Assert.Equal("play-mode", KeyMap.CommandFor(new Dictionary<string, string>(), l)?.Id);   // L is the play mode everywhere, also on the board
        KeyChord k = new(System.Windows.Input.Key.K, System.Windows.Input.ModifierKeys.None);
        Assert.Null(KeyMap.CommandFor(new Dictionary<string, string>(), k));   // K is free
    }
}
