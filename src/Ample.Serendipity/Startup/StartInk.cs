using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace Ample.Serendipity.Startup;

/// <summary>What the pictures of the start draw with: brushes, the five letters and Koda. One set for each window, frozen.</summary>
internal sealed class StartInk
{
    /// <summary>The colours of the five steps, from the A to the E.</summary>
    internal static readonly Color[] Steps =
        [Color.FromRgb(0x2D, 0xE2, 0xFF), Color.FromRgb(0x74, 0xB4, 0xF8), Color.FromRgb(0xA3, 0x90, 0xEC), Color.FromRgb(0xD0, 0x70, 0xDF), Color.FromRgb(0xFF, 0x4F, 0xD8)];

    private static readonly string[] Lines =
        ["M26 138 64 36 102 138", "M136 138V36L178 102 220 36V138", "M254 138V36H286A26 26 0 0 1 286 88H254", "M342 36V138H398", "M478 36H436V138H478M436 87H468"];

    private static readonly FontFamily Words = new("Segoe UI");
    private readonly Geometry[] letters = [.. Lines.Select(Frozen)];
    private readonly double[] lengths;
    private readonly Brush word;
    private readonly Brush glow;
    private readonly Brush head;
    private readonly Pen stem = Round(new SolidColorBrush(Color.FromRgb(0xD9, 0x34, 0xB0)), 6);
    private readonly Pen mouth = Round(new SolidColorBrush(Color.FromRgb(0x1A, 0x0B, 0x20)), 2.4);
    private readonly Brush pupil = Solid(Color.FromRgb(0x1A, 0x0B, 0x20));
    private readonly Pen wave = Round(Brushes.White, 8);
    private readonly Geometry waveLine = Frozen("M40 104Q46 87 52 104T64 104 76 104 88 104");
    private readonly Brush noteHead = Solid(Color.FromRgb(0x19, 0xE3, 0xC8));
    private readonly Pen noteStem = Round(new SolidColorBrush(Color.FromRgb(0x19, 0xE3, 0xC8)), 5);
    private readonly Geometry noteLine = Frozen("M519 42V12Q529 15 534 27");
    private readonly Pen thin;
    private readonly Pen thinNow;

    internal StartInk(StartColours colours)
    {
        Colours = colours;
        Text = Solid(colours.Text);
        Muted = Solid(colours.Muted);
        Panel = Solid(colours.Panel);
        Line = Solid(colours.Line);
        lengths = [.. letters.Select(LengthOf)];
        LinearGradientBrush across = new(Steps[0], Steps[^1], new Point(20, 0), new Point(500, 0)) { MappingMode = BrushMappingMode.Absolute };
        word = Freeze(across);
        LinearGradientBrush around = across.Clone();
        around.Opacity = 0.17;
        glow = Freeze(around);
        head = Freeze(new LinearGradientBrush(Color.FromRgb(0xFF, 0x2D, 0x6F), Color.FromRgb(0xB1, 0x3C, 0xFF), new Point(0, 0), new Point(1, 1)));
        thin = Round(new SolidColorBrush(colours.Text) { Opacity = 0.16 }, 3);
        thinNow = Round(new SolidColorBrush(colours.Text) { Opacity = 0.42 }, 3);
        StepFills = [.. Steps.Select(Solid)];
    }

    /// <summary>Gets the colours.</summary>
    internal StartColours Colours { get; }

    /// <summary>Gets the text.</summary>
    internal Brush Text { get; }

    /// <summary>Gets the text that matters less.</summary>
    internal Brush Muted { get; }

    /// <summary>Gets the ground of a block.</summary>
    internal Brush Panel { get; }

    /// <summary>Gets a line.</summary>
    internal Brush Line { get; }

    /// <summary>Gets the colour of each step.</summary>
    internal Brush[] StepFills { get; }

    /// <summary>A pen with round ends.</summary>
    /// <param name="brush">The brush.</param>
    /// <param name="thick">How thick.</param>
    /// <returns>The pen.</returns>
    internal static Pen Round(Brush brush, double thick) =>
        Freeze(new Pen(brush, thick) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round });

    /// <summary>A geometry that never changes.</summary>
    /// <param name="path">The path.</param>
    /// <returns>The geometry.</returns>
    internal static Geometry Frozen(string path) => Freeze(Geometry.Parse(path));

    /// <summary>A movement that starts fast and lands softly.</summary>
    /// <param name="part">How far in time, 0 to 1 (clamped).</param>
    /// <returns>How far in place.</returns>
    internal static double Ease(double part) => 1 - Math.Pow(1 - Math.Clamp(part, 0, 1), 3);

    /// <summary>The words of a picture.</summary>
    /// <param name="text">The text.</param>
    /// <param name="size">The size.</param>
    /// <param name="brush">The colour.</param>
    /// <param name="dpi">The pixels per unit.</param>
    /// <param name="bold">Whether it is heavier.</param>
    /// <returns>The text to draw.</returns>
    internal static FormattedText Said(string text, double size, Brush brush, double dpi, bool bold = false) => new(
        text,
        CultureInfo.InvariantCulture,
        FlowDirection.LeftToRight,
        new Typeface(Words, FontStyles.Normal, bold ? FontWeights.SemiBold : FontWeights.Normal, FontStretches.Normal),
        size,
        brush,
        dpi);

    /// <summary>Draws a line for a part of its length.</summary>
    /// <param name="dc">Where.</param>
    /// <param name="line">The line.</param>
    /// <param name="length">Its length.</param>
    /// <param name="brush">The colour.</param>
    /// <param name="thick">How thick.</param>
    /// <param name="part">How much of it, 0 to 1.</param>
    internal static void Trace(DrawingContext dc, Geometry line, double length, Brush brush, double thick, double part)
    {
        if (part <= 0) return;
        Pen pen = new(brush, thick) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round, DashCap = PenLineCap.Round };
        if (part < 1) pen.DashStyle = new DashStyle([Math.Max(0.001, length * part / thick), 10_000], 0);   // a dash is measured in the thickness of the pen
        dc.DrawGeometry(null, pen, line);
    }

    /// <summary>The length of a line.</summary>
    /// <param name="line">The line.</param>
    /// <returns>The length.</returns>
    internal static double LengthOf(Geometry line)
    {
        double length = 0;
        foreach (PathFigure figure in line.GetFlattenedPathGeometry().Figures)
        {
            Point at = figure.StartPoint;
            foreach (PathSegment segment in figure.Segments)
            {
                foreach (Point next in segment is PolyLineSegment many ? many.Points : [((LineSegment)segment).Point])
                {
                    length += (next - at).Length;
                    at = next;
                }
            }
        }

        return length;
    }

    /// <summary>Draws the word AMPLE in a field of 560 by 170.</summary>
    /// <param name="dc">Where.</param>
    /// <param name="part">How much of each letter is drawn, 0 to 1.</param>
    /// <param name="now">The letter that waits for its step; -1: the letters that are not there yet are not shown at all.</param>
    /// <param name="lift">How far a letter jumps up.</param>
    /// <param name="note">Whether the note stands behind the E.</param>
    internal void Word(DrawingContext dc, Func<int, double> part, int now, Func<int, double>? lift, bool note)
    {
        for (int i = 0; i < letters.Length; i++)
        {
            double drawn = part(i);
            dc.PushTransform(new TranslateTransform(0, lift?.Invoke(i) ?? 0));
            if (now >= 0) dc.DrawGeometry(null, i == now ? thinNow : thin, letters[i]);
            Trace(dc, letters[i], lengths[i], glow, 27, drawn);
            Trace(dc, letters[i], lengths[i], word, 15, drawn);
            if (i == 0 && drawn >= 1) dc.DrawGeometry(null, wave, waveLine);
            dc.Pop();
        }

        if (!note) return;
        dc.PushTransform(new RotateTransform(-20, 512, 44));
        dc.DrawEllipse(noteHead, null, new Point(512, 44), 8, 6);
        dc.Pop();
        dc.DrawGeometry(null, noteStem, noteLine);
    }

    /// <summary>Draws Koda, an eighth note.</summary>
    /// <param name="dc">Where.</param>
    /// <param name="x">The point under the head.</param>
    /// <param name="y">The point under the head, down the screen.</param>
    /// <param name="scale">The size.</param>
    /// <param name="squash">How flat, 0 to 1.</param>
    /// <param name="wink">Whether one eye is shut.</param>
    internal void Koda(DrawingContext dc, double x, double y, double scale, double squash, bool wink)
    {
        double high = 16 - (squash * 5), wide = 21 + (squash * 4), middle = -high, tip = middle - 50 + (squash * 8);
        dc.PushTransform(new MatrixTransform(scale, 0, 0, scale, x, y));
        StreamGeometry flag = new();
        using (StreamGeometryContext to = flag.Open())
        {
            to.BeginFigure(new Point(17, middle - 3), false, false);
            to.LineTo(new Point(17, tip), true, true);
            to.QuadraticBezierTo(new Point(31, tip + 5), new Point(32, tip + 24), true, true);
        }

        dc.DrawGeometry(null, stem, flag);
        dc.PushTransform(new RotateTransform(-14, 0, middle));
        dc.DrawEllipse(head, null, new Point(0, middle), wide, high);
        dc.Pop();
        Eye(dc, -7, middle - 1, wink);
        Eye(dc, 7, middle - 4, false);
        Curve(dc, new Point(-2, middle + 7), new Point(2, middle + 10.4), new Point(6, middle + 6.4));
        dc.Pop();
    }

    private static T Freeze<T>(T thing)
        where T : Freezable
    {
        thing.Freeze();
        return thing;
    }

    private static Brush Solid(Color colour) => Freeze(new SolidColorBrush(colour));

    private void Eye(DrawingContext dc, double x, double y, bool shut)
    {
        if (shut)
        {
            Curve(dc, new Point(x - 4, y + 1), new Point(x, y - 4), new Point(x + 4, y + 1));
            return;
        }

        dc.DrawEllipse(Brushes.White, null, new Point(x, y), 4.6, 5.6);
        dc.DrawEllipse(pupil, null, new Point(x + 1.2, y + 0.6), 2.6, 2.6);
    }

    private void Curve(DrawingContext dc, Point from, Point by, Point to)
    {
        StreamGeometry line = new();
        using (StreamGeometryContext context = line.Open())
        {
            context.BeginFigure(from, false, false);
            context.QuadraticBezierTo(by, to, true, true);
        }

        dc.DrawGeometry(null, mouth, line);
    }
}
