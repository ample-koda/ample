using System.Windows;
using System.Windows.Media;

namespace Ample.Serendipity;

/// <summary>
/// The colours of the high contrast of Windows, and what a colour of the Studio becomes in them. The theme of Windows can be dark or light: nothing here takes a dark
/// back for granted.
/// </summary>
/// <param name="Window">The back.</param>
/// <param name="Text">The text.</param>
/// <param name="Highlight">What is chosen.</param>
/// <param name="Grey">What cannot be used.</param>
public sealed record ContrastPalette(Color Window, Color Text, Color Highlight, Color Grey)
{
    /// <summary>The least contrast of a colour on the back (WCAG for text).</summary>
    public const double Least = 4.5;

    /// <summary>Gets a value indicating whether the person has high contrast on.</summary>
    public static bool IsOn => SystemParameters.HighContrast;

    /// <summary>The colours of Windows now.</summary>
    /// <returns>The palette.</returns>
    public static ContrastPalette OfWindows() => new(SystemColors.WindowColor, SystemColors.WindowTextColor, SystemColors.HighlightColor, SystemColors.GrayTextColor);

    /// <summary>The contrast of two colours, 1 to 21 (WCAG).</summary>
    /// <param name="a">A colour.</param>
    /// <param name="b">Another one.</param>
    /// <returns>The ratio.</returns>
    public static double Ratio(Color a, Color b)
    {
        double one = Light(a), two = Light(b);
        return (Math.Max(one, two) + 0.05) / (Math.Min(one, two) + 0.05);
    }

    /// <summary>
    /// What a colour of the dark palette becomes: a dark grey the back, a middle one a line, a light one the text; another colour stays when it can be read on the back.
    /// </summary>
    /// <param name="c">The colour.</param>
    /// <returns>The colour; the alpha stays.</returns>
    public Color Of(Color c)
    {
        int most = Math.Max(c.R, Math.Max(c.G, c.B)), least = Math.Min(c.R, Math.Min(c.G, c.B));
        Color to = most - least > 0x20 ? (Ratio(c, Window) >= Least ? c : Text) : most < 0x36 ? Window : most < 0x78 ? Mix(Window, Text, 0.55) : Text;
        return Color.FromArgb(c.A, to.R, to.G, to.B);
    }

    /// <summary>The colours that have a job, by their resource key. A chosen thing is a tint of the highlight, on which the text keeps its contrast.</summary>
    /// <returns>The keys and their colours.</returns>
    public IReadOnlyDictionary<string, Color> Named()
    {
        Color chosen = Tint(0.35), over = Tint(0.18);
        Dictionary<string, Color> named = new()
        {
            ["Selection"] = chosen,
            ["Hover"] = over,
            ["Accent"] = Ratio(Highlight, Window) >= 3 ? Highlight : Text,
            ["FocusLine"] = Text,
            ["DisabledText"] = Ratio(Grey, Window) >= 3 ? Grey : Text,
        };
        foreach (string back in new[] { "Back", "Panel", "Chrome", "Field", "PopupBack", "ChipBack", "TitleBack", "ToolbarBack", "StatusBack", "TipBack" }) named[back] = Window;
        foreach (string text in new[] { "Text", "Muted", "Line", "TipLine", "TitleLine", "FieldHoverLine", "TabActiveText" }) named[text] = Text;
        foreach (string sign in new[] { "Error", "Warning", "StatusGood" }) named[sign] = Text;   // these have a shape and a word of their own
        return named;
    }

    // as much of the highlight over the back as leaves the text readable
    private Color Tint(double part)
    {
        for (double p = part; p > 0.02; p -= 0.05) if (Mix(Window, Highlight, p) is var made && Ratio(made, Text) >= 7) return made;
        return Window;
    }

    private static Color Mix(Color a, Color b, double t) => Color.FromRgb(Part(a.R, b.R, t), Part(a.G, b.G, t), Part(a.B, b.B, t));

    private static byte Part(byte a, byte b, double t) => (byte)Math.Round(a + ((b - a) * t));

    private static double Light(Color c)
    {
        static double Linear(byte v)
        {
            double s = v / 255.0;
            return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
        }

        return (0.2126 * Linear(c.R)) + (0.7152 * Linear(c.G)) + (0.0722 * Linear(c.B));
    }
}
