using System.Collections.Concurrent;
using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace Ample.Serendipity.Controls;

/// <summary>The brushes, pens and shapes the fader, toggle, rotary switch and wave controls share with the knob: the same body, rim, highlight and accent.</summary>
internal static class ControlPaint
{
    public static readonly Brush Body = Freeze(new RadialGradientBrush(Color.FromRgb(0x6A, 0x66, 0x82), Color.FromRgb(0x24, 0x20, 0x38))
    {
        GradientOrigin = new Point(0.35, 0.3),
        Center = new Point(0.5, 0.5),
        RadiusX = 0.75,
        RadiusY = 0.75,
    });

    public static readonly Brush Highlight = Freeze(new LinearGradientBrush(Color.FromArgb(0x90, 255, 255, 255), Color.FromArgb(0, 255, 255, 255), 90));
    public static readonly Pen Rim = Freeze(new Pen(new LinearGradientBrush(Color.FromArgb(0x90, 255, 255, 255), Color.FromArgb(0xC0, 0, 0, 0), 90), 1.5));
    public static readonly Brush Groove = Freeze(new SolidColorBrush(Color.FromRgb(0x0B, 0x06, 0x18)));
    public static readonly Pen GroovePen = Freeze(new Pen(new SolidColorBrush(Color.FromArgb(0x99, 0, 0, 0)), 1));
    public static readonly Brush Shadow = Freeze(new SolidColorBrush(Color.FromArgb(0x60, 0, 0, 0)));
    public static readonly Brush Unlit = Freeze(new SolidColorBrush(Color.FromRgb(0x2A, 0x1D, 0x45)));
    public static readonly Brush Muted = Freeze(new SolidColorBrush(Color.FromRgb(0xAB, 0x9D, 0xCF)));
    public static readonly Brush Text = Freeze(new SolidColorBrush(Color.FromRgb(0xF4, 0xEC, 0xFF)));
    public static readonly Pen Tick = Freeze(new Pen(new SolidColorBrush(Color.FromArgb(0x80, 0xAB, 0x9D, 0xCF)), 1));

    private static readonly ConcurrentDictionary<Color, Brush> Solids = new();
    private static readonly ConcurrentDictionary<Color, Brush> Glows = new();
    private static readonly ConcurrentDictionary<(Brush Brush, double Thickness), Pen> Pens = new();

    /// <summary>A frozen brush of one colour, made once and kept (a control asks for it on every draw).</summary>
    /// <param name="color">The colour.</param>
    /// <returns>A frozen brush.</returns>
    public static Brush Solid(Color color) => Solids.GetOrAdd(color, c => Freeze(new SolidColorBrush(c)));

    /// <summary>The soft glow behind a lit part, made once per colour.</summary>
    /// <param name="accent">The accent colour.</param>
    /// <returns>A frozen brush.</returns>
    public static Brush Glow(Color accent) => Glows.GetOrAdd(accent, c => Freeze(new SolidColorBrush(Color.FromArgb(0x50, c.R, c.G, c.B))));

    /// <summary>A pen with round caps, made once per brush and width (the brush should be one of the cached ones).</summary>
    /// <param name="brush">The colour.</param>
    /// <param name="thickness">The width.</param>
    /// <returns>A frozen pen.</returns>
    public static Pen Line(Brush brush, double thickness) =>
        Pens.GetOrAdd((brush, thickness), k => Freeze(new Pen(k.Brush, k.Thickness) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }));

    /// <summary>Text for drawing.</summary>
    /// <param name="text">What to write.</param>
    /// <param name="size">The font size.</param>
    /// <param name="brush">The colour.</param>
    /// <param name="owner">The element it is drawn for (for the display scale).</param>
    /// <returns>The formatted text.</returns>
    public static FormattedText Label(string text, double size, Brush brush, Visual owner) =>
        new(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), size, brush, VisualTreeHelper.GetDpi(owner).PixelsPerDip);

    /// <summary>Draws text with its middle at a point.</summary>
    /// <param name="dc">The drawing context.</param>
    /// <param name="text">The text.</param>
    /// <param name="middle">The point.</param>
    public static void Centered(DrawingContext dc, FormattedText text, Point middle) => dc.DrawText(text, new Point(middle.X - (text.Width / 2), middle.Y - (text.Height / 2)));

    /// <summary>The point on a circle.</summary>
    /// <param name="center">The centre.</param>
    /// <param name="radius">The radius.</param>
    /// <param name="degrees">The angle (0 is to the right, clockwise).</param>
    /// <returns>The point.</returns>
    public static Point On(Point center, double radius, double degrees)
    {
        double a = degrees * Math.PI / 180;
        return new Point(center.X + (Math.Cos(a) * radius), center.Y + (Math.Sin(a) * radius));
    }

    /// <summary>A round knob body with a highlight.</summary>
    /// <param name="dc">The drawing context.</param>
    /// <param name="center">The centre.</param>
    /// <param name="radius">The radius.</param>
    public static void Cap(DrawingContext dc, Point center, double radius)
    {
        if (StudioMaterials.On)
        {
            StudioMaterials.RoundCap(dc, center, radius);
            return;
        }

        dc.DrawEllipse(Shadow, null, new Point(center.X, center.Y + 2), radius + 1, radius + 1);
        dc.DrawEllipse(Body, Rim, center, radius, radius);
        dc.DrawEllipse(Highlight, null, new Point(center.X, center.Y - (radius * 0.35)), radius * 0.62, radius * 0.42);
    }

    /// <summary>A rounded body with a highlight.</summary>
    /// <param name="dc">The drawing context.</param>
    /// <param name="box">The rectangle.</param>
    /// <param name="radius">The corner radius.</param>
    public static void Block(DrawingContext dc, Rect box, double radius)
    {
        if (StudioMaterials.On)
        {
            StudioMaterials.Key(dc, box, null);
            return;
        }

        dc.DrawRoundedRectangle(Shadow, null, new Rect(box.X, box.Y + 2, box.Width, box.Height), radius, radius);
        dc.DrawRoundedRectangle(Body, Rim, box, radius, radius);
        dc.DrawRoundedRectangle(Highlight, null, new Rect(box.X + 2, box.Y + 1, Math.Max(0, box.Width - 4), box.Height * 0.4), radius * 0.7, radius * 0.7);
    }

    /// <summary>One period of a wave shape as a line.</summary>
    /// <param name="shape">The shape.</param>
    /// <param name="box">The rectangle it fills.</param>
    /// <returns>The geometry.</returns>
    public static Geometry Wave(WaveShape shape, Rect box)
    {
        const int Steps = 48;
        StreamGeometry g = new();
        using (StreamGeometryContext ctx = g.Open())
        {
            for (int i = 0; i <= Steps; i++)
            {
                double t = (double)i / Steps;
                Point p = new(box.X + (box.Width * t), box.Y + (box.Height / 2) - (Level(shape, t, i) * box.Height / 2));
                if (i == 0) ctx.BeginFigure(p, false, false);
                else ctx.LineTo(p, true, true);
            }
        }

        g.Freeze();
        return g;
    }

    private static double Level(WaveShape shape, double t, int i) => shape switch
    {
        WaveShape.Sine => Math.Sin(2 * Math.PI * t),
        WaveShape.Triangle => 1 - (4 * Math.Abs(((t + 0.25) % 1) - 0.5)),
        WaveShape.Saw => 1 - (2 * ((t + 0.5) % 1)),
        WaveShape.Square => t < 0.5 ? 1 : -1,
        WaveShape.Pulse => t < 0.25 ? 1 : -1,
        _ => (((i * 7919) % 13) / 6.0) - 1,
    };

    private static T Freeze<T>(T value)
        where T : Freezable
    {
        value.Freeze();
        return value;
    }
}

/// <summary>The shapes the wave control can show.</summary>
public enum WaveShape
{
    /// <summary>A sine.</summary>
    Sine,

    /// <summary>A triangle.</summary>
    Triangle,

    /// <summary>A saw.</summary>
    Saw,

    /// <summary>A square.</summary>
    Square,

    /// <summary>A narrow pulse.</summary>
    Pulse,

    /// <summary>Noise.</summary>
    Noise,
}
