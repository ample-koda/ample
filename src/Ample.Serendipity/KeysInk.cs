using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace Ample.Serendipity;

/// <summary>The letter of the computer keyboard that plays a key of the piano.</summary>
/// <param name="Letter">The letter, as this keyboard has it.</param>
/// <param name="High">Whether it is of the row an octave higher.</param>
internal readonly record struct KeyCap(char Letter, bool High);

/// <summary>
/// The colours, lines and names of the keys, made once: a key that goes down paints the keyboard again, and a brush, a pen or a text of its own for each paint is garbage that WPF
/// also keeps lists for (2.4 MB a second while little happened, 2026-12-23). For the window's thread.
/// </summary>
internal sealed class KeysInk
{
    /// <summary>The brush of a white key.</summary>
    public static readonly Brush White = Solid(Color.FromRgb(0xEC, 0xEC, 0xF0));

    /// <summary>The brush of a black key.</summary>
    public static readonly Brush Black = Solid(Color.FromRgb(0x1B, 0x1B, 0x22));

    /// <summary>The brush over a key outside the scale.</summary>
    public static readonly Brush Dim = Solid(Color.FromArgb(0x90, 0x30, 0x30, 0x38));

    /// <summary>The line around an arrow.</summary>
    public static readonly Pen BlackLine = Line(Black);

    private static readonly Brush Name = Solid(Color.FromRgb(0x55, 0x55, 0x60));
    private static readonly Typeface Face = new("Segoe UI");

    // the letters of the computer keyboard, in the colours of the web: the low row, the row an octave higher, and on a black key
    private static readonly Brush LowCap = Solid(Color.FromRgb(0xA8, 0x2A, 0x6C)), HighCap = Solid(Color.FromRgb(0x1B, 0x5F, 0xB3)), BlackCap = Solid(Colors.White);
    private static readonly Typeface CapFace = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);

    private readonly Dictionary<Brush, Pen> lines = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<int, FormattedText> names = [];
    private readonly Dictionary<(KeyCap Cap, bool Black), FormattedText> caps = [];
    private readonly Dictionary<(string Drum, bool Black), FormattedText> drums = [];
    private readonly Dictionary<bool, (Size For, StreamGeometry Shape)> arrows = [];
    private double namesFor;
    private (int First, int Last)? shown;
    private (VirtualKey[] White, VirtualKey[] Black, int Whites) keys = ([], [], 0);

    /// <summary>Gets how many lines, names, arrows and key plans were made (a test).</summary>
    public int Made { get; private set; }

    /// <summary>The keys of a range.</summary>
    /// <param name="first">The first pitch.</param>
    /// <param name="last">The last pitch.</param>
    /// <returns>The white keys, the black keys, and how many whites there are.</returns>
    public (VirtualKey[] White, VirtualKey[] Black, int Whites) KeysOf(int first, int last)
    {
        if (shown == (first, last)) return keys;
        (IReadOnlyList<VirtualKey> all, int whites) = VirtualKeys.Layout(first, last);
        shown = (first, last);
        Made++;
        return keys = ([.. all.Where(k => !k.Black)], [.. all.Where(k => k.Black)], whites);
    }

    /// <summary>A line of one unit in a brush of the theme.</summary>
    /// <param name="brush">The brush.</param>
    /// <returns>The pen; kept for a brush that is frozen, as those of the theme are.</returns>
    public Pen LineOf(Brush brush)
    {
        if (lines.TryGetValue(brush, out Pen? known)) return known;
        Made++;
        if (!brush.IsFrozen) return new Pen(brush, 1);   // it can change under the pen
        if (lines.Count >= 16) lines.Clear();   // themes that were chosen before
        return lines[brush] = Line(brush);
    }

    /// <summary>The letter of the computer keyboard that plays a key.</summary>
    /// <param name="cap">The letter.</param>
    /// <param name="black">Whether it stands on a black key.</param>
    /// <param name="scale">The pixels per unit of the screen it is on.</param>
    /// <returns>The text.</returns>
    public FormattedText CapOf(KeyCap cap, bool black, double scale)
    {
        ForScale(scale);
        if (caps.TryGetValue((cap, black), out FormattedText? known)) return known;
        Made++;
        if (caps.Count >= 128) caps.Clear();   // keyboards that were chosen before
        return caps[(cap, black)] = new FormattedText(
            cap.Letter.ToString(), CultureInfo.InvariantCulture, FlowDirection.LeftToRight, CapFace, 11, black ? BlackCap : cap.High ? HighCap : LowCap, scale);
    }

    /// <summary>The name of a key.</summary>
    /// <param name="pitch">The pitch.</param>
    /// <param name="scale">The pixels per unit of the screen it is on.</param>
    /// <returns>The text.</returns>
    public FormattedText NameOf(int pitch, double scale)
    {
        ForScale(scale);
        if (names.TryGetValue(pitch, out FormattedText? known)) return known;
        Made++;
        return names[pitch] = new FormattedText(VirtualKeys.PitchName(pitch), CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Face, 10, Name, scale);
    }

    /// <summary>The name of a drum on a key.</summary>
    /// <param name="drum">The name.</param>
    /// <param name="black">Whether it stands on a black key.</param>
    /// <param name="scale">The pixels per unit of the screen it is on.</param>
    /// <returns>The text.</returns>
    public FormattedText DrumOf(string drum, bool black, double scale)
    {
        ForScale(scale);
        if (drums.TryGetValue((drum, black), out FormattedText? known)) return known;
        Made++;
        if (drums.Count >= 256) drums.Clear();   // kits that were chosen before
        return drums[(drum, black)] = new FormattedText(drum, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Face, 10, black ? BlackCap : Name, scale);
    }

    private void ForScale(double scale)
    {
        if (namesFor != scale)
        {
            names.Clear();
            caps.Clear();
            drums.Clear();
            namesFor = scale;
        }
    }

    /// <summary>The arrow at an edge for a key that sounds beside the range.</summary>
    /// <param name="low">True for the left edge.</param>
    /// <param name="size">The size of the keyboard.</param>
    /// <returns>The arrow.</returns>
    public Geometry ArrowOf(bool low, Size size)
    {
        if (arrows.TryGetValue(low, out (Size For, StreamGeometry Shape) known) && known.For == size) return known.Shape;
        Made++;
        double tip = low ? 2 : size.Width - 2, back = low ? 12 : size.Width - 12, middle = size.Height / 2;
        StreamGeometry arrow = new();
        using (StreamGeometryContext draw = arrow.Open())
        {
            draw.BeginFigure(new Point(tip, middle), true, true);
            draw.LineTo(new Point(back, middle - 8), true, false);
            draw.LineTo(new Point(back, middle + 8), true, false);
        }

        arrow.Freeze();
        arrows[low] = (size, arrow);
        return arrow;
    }

    private static SolidColorBrush Solid(Color color)
    {
        SolidColorBrush brush = new(color);
        brush.Freeze();
        return brush;
    }

    private static Pen Line(Brush brush)
    {
        Pen pen = new(brush, 1);
        pen.Freeze();
        return pen;
    }
}
