using System.Windows;
using System.Windows.Media;

namespace Ample.Serendipity;

/// <summary>
/// The look of the drawn displays of the editors, made once: a screen (a dark display with rounded corners and a grid: the waveform, the zone map)
/// and a well (a milled groove for a strip: the key range, the velocity range).
/// </summary>
public static class ScreenPaint
{
    /// <summary>Gets the pen of the waveform: light pink.</summary>
    public static Pen Trace { get; } = Frozen(new Pen(Solid(0xFF, 0xFF, 0x9A, 0xD2), 1));

    /// <summary>Gets the pen of the zero line and the octave lines.</summary>
    public static Pen Major { get; } = Frozen(new Pen(Solid(0x30, 0xFF, 0xFF, 0xFF), 1));

    private static readonly Brush Face = Gradient(Color.FromRgb(0x12, 0x0D, 0x18), Color.FromRgb(0x07, 0x05, 0x0A));
    private static readonly Pen Edge = Frozen(new Pen(Gradient(Color.FromRgb(0x05, 0x03, 0x07), Color.FromRgb(0x4A, 0x40, 0x55)), 1));
    private static readonly Pen Grid = Frozen(new Pen(Solid(0x14, 0xFF, 0xFF, 0xFF), 1));
    private static readonly Brush WellFace = Gradient(Color.FromRgb(0x0B, 0x08, 0x10), Color.FromRgb(0x1C, 0x15, 0x24));

    /// <summary>Draws a screen and clips what follows to it; pop once when done.</summary>
    /// <param name="dc">The drawing.</param>
    /// <param name="size">The size of the element.</param>
    /// <param name="columns">Grid columns (0 for none).</param>
    /// <param name="rows">Grid rows (0 for none).</param>
    public static void Screen(DrawingContext dc, Size size, int columns, int rows)
    {
        ArgumentNullException.ThrowIfNull(dc);
        Rect box = new(0.5, 0.5, Math.Max(size.Width - 1, 0), Math.Max(size.Height - 1, 0));
        dc.DrawRoundedRectangle(Face, null, box, 6, 6);
        dc.PushClip(new RectangleGeometry(box, 6, 6));
        for (int i = 1; i < columns; i++) dc.DrawLine(Grid, new Point(Snap(i * size.Width / columns), 0), new Point(Snap(i * size.Width / columns), size.Height));
        for (int i = 1; i < rows; i++) dc.DrawLine(Grid, new Point(0, Snap(i * size.Height / rows)), new Point(size.Width, Snap(i * size.Height / rows)));
        dc.DrawRoundedRectangle(null, Edge, box, 6, 6);
    }

    /// <summary>Draws a well and clips what follows to it; pop once when done.</summary>
    /// <param name="dc">The drawing.</param>
    /// <param name="size">The size of the element.</param>
    public static void Well(DrawingContext dc, Size size)
    {
        ArgumentNullException.ThrowIfNull(dc);
        Rect box = new(0.5, 0.5, Math.Max(size.Width - 1, 0), Math.Max(size.Height - 1, 0));
        dc.DrawRoundedRectangle(WellFace, Edge, box, 4, 4);
        dc.PushClip(new RectangleGeometry(new Rect(1, 1, Math.Max(size.Width - 2, 0), Math.Max(size.Height - 2, 0)), 3.5, 3.5));
    }

    /// <summary>A brush of a colour, frozen.</summary>
    /// <param name="a">Alpha.</param>
    /// <param name="r">Red.</param>
    /// <param name="g">Green.</param>
    /// <param name="b">Blue.</param>
    /// <returns>The brush.</returns>
    public static SolidColorBrush Solid(byte a, byte r, byte g, byte b)
    {
        SolidColorBrush brush = new(Color.FromArgb(a, r, g, b));
        brush.Freeze();
        return brush;
    }

    private static double Snap(double x) => Math.Round(x) + 0.5;

    private static LinearGradientBrush Gradient(Color top, Color bottom)
    {
        LinearGradientBrush brush = new(top, bottom, 90);
        brush.Freeze();
        return brush;
    }

    private static Pen Frozen(Pen pen)
    {
        pen.Freeze();
        return pen;
    }
}
