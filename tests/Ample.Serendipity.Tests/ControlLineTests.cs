using System.Windows;
using Ample.Audio.Engine;

namespace Ample.Serendipity.Tests;

/// <summary>The curve of a control lane (plan C1): cut down, its range, and points for the visible part only.</summary>
public sealed class ControlLineTests
{
    // a ramp from 0 to 1000 over two seconds (one value per millisecond), starting on bar 2
    private static ControlCurve Ramp(string? unit = null) => new(2, unit, [.. Enumerable.Range(0, 2001).Select(i => i / 2)]);

    [Fact]
    public void A_long_curve_is_cut_down_and_keeps_its_time()
    {
        ControlCurve longCurve = new(1, null, new int[60_000]);   // a minute
        ControlLine line = ControlLine.From(longCurve);
        Assert.True(line.Values.Length <= ControlLine.MaxPoints);
        Assert.Equal(60, line.Values.Length / line.Rate, 0);
    }

    [Fact]
    public void A_general_control_shows_0_to_1000_and_one_with_a_unit_its_own_range()
    {
        Assert.Equal((0d, 1000d), ControlLine.From(new ControlCurve(1, null, [300, 400])).Range());
        Assert.Equal((300d, 400d), ControlLine.From(new ControlCurve(1, "Hz", [300, 400])).Range());
        Assert.Equal((5d, 6d), ControlLine.From(new ControlCurve(1, "dB", [5, 5])).Range());   // a flat curve still has a height
    }

    [Fact]
    public void The_points_start_on_the_first_bar_and_run_bottom_to_top()
    {
        // 100 px a bar, 2 seconds a bar: the ramp of two seconds covers bar 2 (x 100 to 200 when bar 1 starts at 0)
        IReadOnlyList<Point> points = ControlLine.From(Ramp()).Points(0, 100, 2, 0, 1000, 10, 30);
        Assert.Equal(100, points[0].X, 3);
        Assert.Equal(200, points[^1].X, 3);
        Assert.Equal(10 + 30 - 2, points[0].Y, 3);   // 0 at the bottom
        Assert.Equal(10 + 2, points[^1].Y, 3);   // 1000 at the top
        Assert.InRange(points.Count, 100, 102);   // one a pixel column
    }

    [Fact]
    public void Only_the_visible_part_makes_points()
    {
        ControlLine line = ControlLine.From(Ramp());
        IReadOnlyList<Point> part = line.Points(0, 100, 2, 150, 170, 0, 30);
        Assert.Equal(150, part[0].X, 3);
        Assert.Equal(170, part[^1].X, 3);
        Assert.InRange(part.Count, 20, 22);
        Assert.Empty(line.Points(0, 100, 2, 300, 900, 0, 30));   // scrolled past it
    }
}
