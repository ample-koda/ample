using System.Windows;

namespace Ample.Serendipity.Tests;

/// <summary>The play line is taken at its triangle and follows the pointer; the song jumps when it is let go (2026-12-30).</summary>
public sealed class HeadGrabTests
{
    private static double BarAt(double x) => (x - 200) / 50;   // the bars begin at 200, a bar is 50 wide

    [Theory]
    [InlineData(600, 30, true)]
    [InlineData(592, 30, true)]
    [InlineData(608, 16, true)]
    [InlineData(609, 30, false)]    // beside it: a press there still chooses the loop
    [InlineData(600, 15, false)]    // the sections above the bar numbers
    [InlineData(600, 40, false)]    // the lines under them
    public void The_pointer_takes_the_line_on_its_triangle(double x, double y, bool takes) =>
        Assert.Equal(takes, HeadGrab.Over(new Point(x, y), 600, 200, 16, 40));

    [Fact]
    public void There_is_nothing_to_take_without_a_line_or_behind_the_names()
    {
        Assert.False(HeadGrab.Over(new Point(600, 30), null, 200, 16, 40));
        Assert.False(HeadGrab.Over(new Point(196, 30), 196, 200, 16, 40));
        Assert.False(HeadGrab.Over(new Point(197, 30), 201, 200, 16, 40));
    }

    [Fact]
    public void The_line_follows_the_pointer_from_where_it_was_taken()
    {
        HeadGrab grab = new();
        grab.Take(604, 600, 9);   // four pixels beside the line of bar 9
        grab.MoveTo(704, 200, 1000, BarAt);
        Assert.Equal(11, grab.Bar);
        grab.MoveTo(0, 200, 1000, BarAt);
        Assert.Equal(1, grab.Bar);
        grab.MoveTo(5000, 200, 1000, BarAt);
        Assert.Equal(17, grab.Bar);
        Assert.Equal(17, grab.Drop());
        Assert.False(grab.Held);
    }

    [Fact]
    public void A_press_that_does_not_move_and_a_drag_that_is_given_up_do_not_jump()
    {
        HeadGrab grab = new();
        grab.Take(600, 600, 9);
        grab.MoveTo(602, 200, 1000, BarAt);
        Assert.Null(grab.Drop());
        grab.Take(600, 600, 9);
        grab.MoveTo(700, 200, 1000, BarAt);
        Assert.True(grab.Cancel());
        Assert.Null(grab.Drop());
        Assert.False(grab.Cancel());
    }
}
