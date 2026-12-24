using System.Windows;
using System.Windows.Media;

namespace Ample.Serendipity.Tracker;

/// <summary>The colours of the pattern grid, made from the theme: every text keeps a contrast of at least 4.5 to 1 with what is behind it.</summary>
public sealed class TrackerColors
{
    /// <summary>The lowest contrast of a text.</summary>
    public const double Contrast = 4.5;

    private TrackerColors(FrameworkElement place)
    {
        Color back = Of(place, "Back", Colors.Black), text = Of(place, "Text", Colors.White), accent = Skin.ThemeAccent(place);
        text = Readable(text, back, text);
        Color bar = Mix(back, text, 0.10), beat = Mix(back, text, 0.05);
        Back = Solid(back);
        Bar = Solid(bar);
        Beat = Solid(beat);
        Text = Solid(Readable(text, bar, text));
        Muted = Solid(Readable(Of(place, "Muted", text), bar, text));
        Instrument = Solid(Readable(accent, bar, text));
        Volume = Solid(Readable(Skin.Shift(accent, 90), bar, text));
        Effect = Solid(Readable(Skin.Shift(accent, 200), bar, text));
        Error = Solid(Readable(Of(place, "Error", Colors.OrangeRed), bar, text));
        Selection = Solid(Color.FromArgb(0x55, accent.R, accent.G, accent.B));
        Playing = Solid(Color.FromArgb(0x40, text.R, text.G, text.B));
        Line = Pen(Mix(back, text, 0.25), 1);
        Cursor = Pen(text, 2);
        Filled = Pen(Mix(back, text, 0.6), 1, dotted: true);
    }

    /// <summary>Gets the background.</summary>
    public Brush Back { get; }

    /// <summary>Gets the background of the first row of a measure.</summary>
    public Brush Bar { get; }

    /// <summary>Gets the background of the first row of a beat.</summary>
    public Brush Beat { get; }

    /// <summary>Gets the notes.</summary>
    public Brush Text { get; }

    /// <summary>Gets empty places and row numbers.</summary>
    public Brush Muted { get; }

    /// <summary>Gets the instrument numbers.</summary>
    public Brush Instrument { get; }

    /// <summary>Gets the volume column.</summary>
    public Brush Volume { get; }

    /// <summary>Gets the effects.</summary>
    public Brush Effect { get; }

    /// <summary>Gets a warning.</summary>
    public Brush Error { get; }

    /// <summary>Gets the selection.</summary>
    public Brush Selection { get; }

    /// <summary>Gets the row that sounds.</summary>
    public Brush Playing { get; }

    /// <summary>Gets the lines between channels.</summary>
    public Pen Line { get; }

    /// <summary>Gets the frame of the cursor.</summary>
    public Pen Cursor { get; }

    /// <summary>Gets the line under a cell that a fill line made.</summary>
    public Pen Filled { get; }

    /// <summary>The colours of the theme that a control stands in.</summary>
    /// <param name="place">The control.</param>
    /// <returns>The colours.</returns>
    public static TrackerColors For(FrameworkElement place) => new(place ?? throw new ArgumentNullException(nameof(place)));

    /// <summary>A colour, moved toward the text colour until it can be read; when that is not enough, black or white.</summary>
    /// <param name="wanted">The colour.</param>
    /// <param name="back">What is behind it.</param>
    /// <param name="text">The text colour of the theme.</param>
    /// <returns>A colour with enough contrast.</returns>
    public static Color Readable(Color wanted, Color back, Color text)
    {
        for (int step = 0; step <= 10; step++)
        {
            Color now = Mix(wanted, text, step / 10.0);
            if (ContrastOf(now, back) >= Contrast) return now;
        }

        return ContrastOf(Colors.White, back) >= ContrastOf(Colors.Black, back) ? Colors.White : Colors.Black;
    }

    /// <summary>The contrast of two colours as WCAG counts it.</summary>
    /// <param name="a">A colour.</param>
    /// <param name="b">Another one.</param>
    /// <returns>From 1 to 21.</returns>
    public static double ContrastOf(Color a, Color b)
    {
        double x = Light(a), y = Light(b);
        return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05);
    }

    private static double Light(Color c)
    {
        static double Part(byte value)
        {
            double v = value / 255.0;
            return v <= 0.04045 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
        }

        return (0.2126 * Part(c.R)) + (0.7152 * Part(c.G)) + (0.0722 * Part(c.B));
    }

    private static Color Mix(Color a, Color b, double part) => Color.FromRgb(
        (byte)Math.Round(a.R + ((b.R - a.R) * part)), (byte)Math.Round(a.G + ((b.G - a.G) * part)), (byte)Math.Round(a.B + ((b.B - a.B) * part)));

    private static Color Of(FrameworkElement place, string key, Color otherwise) => place.TryFindResource(key) is SolidColorBrush brush ? brush.Color : otherwise;

    private static Brush Solid(Color color) => StaticFrozen.Of(new SolidColorBrush(color));

    private static Pen Pen(Color color, double width, bool dotted = false) =>
        StaticFrozen.Of(new Pen(Solid(color), width) { DashStyle = dotted ? DashStyles.Dot : DashStyles.Solid });
}
