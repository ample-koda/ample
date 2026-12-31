using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Ample.Serendipity;

/// <summary>
/// The mark of AMPLE Flux, the source control of AMPLE: an F drawn as a history. The work goes up from the dot where the idea starts, and two
/// branches flow away from it, each to a checkpoint. The same lines as docs/brand/flux (written by tools/brand/make-flux-redux-logos.mjs, whose
/// test holds the two together). AMPLE Redux, the journal of every edit, is another thing with a mark of its own.
/// </summary>
internal static class FluxMark
{
    /// <summary>The name, as it is written in a sentence.</summary>
    public const string Name = "AMPLE Flux";

    /// <summary>The line that goes with the name.</summary>
    public const string Tagline = "Try anything, keep everything.";

    /// <summary>The lines of the mark on a grid of 64: the work that bends into the upper branch, and the lower branch.</summary>
    public const string Lines = "M18 50 V25 C18 17 23 13 31 13 H45 M18 41 C18 34 22 30 29 30 H37";

    /// <summary>The lines of the small mark (16 units and less): thicker, and only the dot of the start.</summary>
    public const string SmallLines = "M18 50 V26 C18 17 23 14 31 14 H48 M18 42 C18 35 22 32 29 32 H40";

    /// <summary>The colours of the mark on a dark fill: the line from cyan to magenta, and the green dot.</summary>
    internal static readonly (Color From, Color To, Color Dot) Bright = (Color.FromRgb(0x2d, 0xe2, 0xff), Color.FromRgb(0xff, 0x4f, 0xd8), Color.FromRgb(0x19, 0xe3, 0xc8));

    /// <summary>The same hues for a light fill, where the bright ones cannot be told from the fill (FluxMarkTests counts the ratios).</summary>
    internal static readonly (Color From, Color To, Color Dot) Deep = (Color.FromRgb(0x08, 0x78, 0x96), Color.FromRgb(0xb8, 0x14, 0x92), Color.FromRgb(0x0a, 0x7f, 0x6e));

    private static readonly Color PanelOfDark = Color.FromRgb(0x25, 0x25, 0x26);   // "Panel" in App.xaml, which every theme maps

    private static (Color From, Color To, Color Dot) Pair => PairOn(StudioTheme.Map(PanelOfDark));

    private static Color Green => Pair.Dot;

    private static Color Cyan => Pair.From;

    private static Color Magenta => Pair.To;

    /// <summary>The colours for a fill: the set whose weakest colour stands out most against it.</summary>
    /// <param name="fill">The colour behind the mark.</param>
    /// <returns>The colours.</returns>
    internal static (Color From, Color To, Color Dot) PairOn(Color fill) => Weakest(Bright, fill) >= Weakest(Deep, fill) ? Bright : Deep;

    /// <summary>The contrast ratio of two colours as WCAG 2 counts it (1 to 21).</summary>
    /// <param name="a">One colour.</param>
    /// <param name="b">The other.</param>
    /// <returns>The ratio.</returns>
    internal static double Ratio(Color a, Color b)
    {
        static double Part(byte v) => v / 255.0 <= 0.03928 ? v / 255.0 / 12.92 : Math.Pow(((v / 255.0) + 0.055) / 1.055, 2.4);
        static double Light(Color c) => (0.2126 * Part(c.R)) + (0.7152 * Part(c.G)) + (0.0722 * Part(c.B));
        double x = Light(a), y = Light(b);
        return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05);
    }

    private static double Weakest((Color From, Color To, Color Dot) pair, Color fill) => Math.Min(Ratio(pair.From, fill), Math.Min(Ratio(pair.To, fill), Ratio(pair.Dot, fill)));

    /// <summary>The mark in the colours of AMPLE, for a start page or a dialog.</summary>
    /// <param name="size">The width and the height, in units.</param>
    /// <returns>The picture; it takes no clicks and has no name of its own.</returns>
    public static FrameworkElement Colour(double size)
    {
        LinearGradientBrush flow = new(Cyan, Magenta, new Point(0, 1), new Point(1, 0));
        flow.Freeze();
        Canvas canvas = Sheet();
        canvas.Children.Add(Line(Lines, flow, 5));
        canvas.Children.Add(Dot(18, 50, 4.6, Frozen(Green)));
        canvas.Children.Add(Dot(46, 13, 3.6, Frozen(Magenta)));
        canvas.Children.Add(Dot(38, 30, 3.6, Frozen(Magenta)));
        return Box(canvas, size);
    }

    /// <summary>The small mark in one colour, for a status bar, a tab or a menu.</summary>
    /// <param name="size">The width and the height, in units.</param>
    /// <param name="ink">The colour of the lines.</param>
    /// <returns>The picture; it takes no clicks and has no name of its own.</returns>
    public static FrameworkElement Small(double size, Brush ink)
    {
        Canvas canvas = Sheet();
        canvas.Children.Add(Line(SmallLines, ink, 7));
        canvas.Children.Add(Dot(18, 50, 6, ink));
        return Box(canvas, size);
    }

    /// <summary>The small mark in the colours of AMPLE, for a menu or a status bar.</summary>
    /// <param name="size">The width and the height, in units.</param>
    /// <param name="lines">The lines of the small mark; those of Flux when none are given (AMPLE Redux gives its own).</param>
    /// <returns>The picture; it takes no clicks and has no name of its own.</returns>
    public static FrameworkElement SmallColour(double size, string lines = SmallLines)
    {
        LinearGradientBrush flow = new(Cyan, Magenta, new Point(0, 1), new Point(1, 0));
        flow.Freeze();
        Canvas canvas = Sheet();
        canvas.Children.Add(Line(lines, flow, 7));
        canvas.Children.Add(Dot(18, 50, 6, Frozen(Green)));
        return Box(canvas, size);
    }

    /// <summary>The name as the wordmark writes it: AMPLE light, FLUX bold and in the colours of the mark.</summary>
    /// <param name="size">The size of the letters.</param>
    /// <returns>The text; a screen reader reads "AMPLE FLUX".</returns>
    public static TextBlock Wordmark(double size)
    {
        LinearGradientBrush flow = new(Cyan, Magenta, 0);
        flow.Freeze();
        TextBlock words = new() { FontSize = size };
        words.Inlines.Add(new System.Windows.Documents.Run("AMPLE ") { FontWeight = FontWeights.Light });
        words.Inlines.Add(new System.Windows.Documents.Run("FLUX") { FontWeight = FontWeights.Bold, Foreground = flow });
        return words;
    }

    private static Canvas Sheet() => new() { Width = 64, Height = 64 };

    private static Viewbox Box(Canvas canvas, double size) =>
        new() { Child = canvas, Width = size, Height = size, Stretch = Stretch.Uniform, IsHitTestVisible = false, SnapsToDevicePixels = false };

    private static Path Line(string data, Brush stroke, double width) => new()
    {
        Data = Geometry.Parse(data),
        Stroke = stroke,
        StrokeThickness = width,
        StrokeStartLineCap = PenLineCap.Round,
        StrokeEndLineCap = PenLineCap.Round,
        StrokeLineJoin = PenLineJoin.Round,
    };

    private static Ellipse Dot(double x, double y, double r, Brush fill)
    {
        Ellipse dot = new() { Width = r * 2, Height = r * 2, Fill = fill };
        Canvas.SetLeft(dot, x - r);
        Canvas.SetTop(dot, y - r);
        return dot;
    }

    private static SolidColorBrush Frozen(Color colour)
    {
        SolidColorBrush brush = new(colour);
        brush.Freeze();
        return brush;
    }
}
