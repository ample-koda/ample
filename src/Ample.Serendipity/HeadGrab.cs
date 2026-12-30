using System.Windows;
using System.Windows.Media;

namespace Ample.Serendipity;

/// <summary>
/// The play line of a view with a ruler, taken by its triangle and dragged. The line follows the pointer from where it was taken; the song jumps when it is let go.
/// One rule for the Playlist, the Arrangement and the tracks. A press that does not move changes nothing: the line can go on under the pointer.
/// </summary>
internal sealed class HeadGrab
{
    /// <summary>How far beside the line the pointer still takes it.</summary>
    internal const double Reach = 8;

    private const double Least = 3;
    private double from, offset;

    /// <summary>Gets where the line is held (the bar, from 1), or null when nobody holds it.</summary>
    public double? Bar { get; private set; }

    /// <summary>Gets a value indicating whether the pointer holds the line.</summary>
    public bool Held => Bar is not null;

    /// <summary>Gets a value indicating whether the pointer has moved since the line was taken.</summary>
    public bool Moved { get; private set; }

    /// <summary>Whether the pointer is on the triangle.</summary>
    /// <param name="at">The pointer.</param>
    /// <param name="line">The x of the line, or null when there is none.</param>
    /// <param name="left">The left edge of the bars.</param>
    /// <param name="top">The top of the bar numbers.</param>
    /// <param name="bottom">Their bottom.</param>
    /// <returns>True when a press takes the line.</returns>
    public static bool Over(Point at, double? line, double left, double top, double bottom) =>
        line is { } x && x >= left && at.X >= left && Math.Abs(at.X - x) <= Reach && at.Y >= top && at.Y < bottom;

    /// <summary>Takes the line.</summary>
    /// <param name="x">The pointer.</param>
    /// <param name="line">The x of the line.</param>
    /// <param name="bar">The bar of the line.</param>
    public void Take(double x, double line, double bar)
    {
        (from, offset, Bar, Moved) = (x, line - x, bar, false);
    }

    /// <summary>The pointer moved.</summary>
    /// <param name="x">The pointer.</param>
    /// <param name="left">The left edge of the bars.</param>
    /// <param name="right">The right edge of the view.</param>
    /// <param name="barAt">Gives the bar (from 0) at an x.</param>
    public void MoveTo(double x, double left, double right, Func<double, double> barAt)
    {
        if (!Held || (!Moved && Math.Abs(x - from) < Least)) return;
        Moved = true;
        Bar = Math.Max(1, barAt(Math.Clamp(x + offset, left, Math.Max(left, right))) + 1);
    }

    /// <summary>Lets the line go.</summary>
    /// <returns>The bar to jump to, or null when it was not moved.</returns>
    public double? Drop()
    {
        double? place = Moved ? Bar : null;
        Cancel();
        return place;
    }

    /// <summary>Lets the line go without a jump (Esc, or the mouse was taken away).</summary>
    /// <returns>Whether it was held.</returns>
    public bool Cancel()
    {
        bool held = Held;
        (Bar, Moved) = (null, false);
        return held;
    }

    /// <summary>Draws the triangle of the line.</summary>
    /// <param name="dc">Where.</param>
    /// <param name="fill">Its colour.</param>
    /// <param name="x">The line.</param>
    /// <param name="bottom">The bottom of the bar numbers.</param>
    public static void DrawMark(DrawingContext dc, Brush fill, double x, double bottom)
    {
        StreamGeometry mark = new();
        using (StreamGeometryContext g = mark.Open())
        {
            g.BeginFigure(new Point(x - 5, bottom - 8), true, true);
            g.LineTo(new Point(x + 5, bottom - 8), true, false);
            g.LineTo(new Point(x, bottom), true, false);
        }

        mark.Freeze();
        dc.DrawGeometry(fill, null, mark);
    }
}
