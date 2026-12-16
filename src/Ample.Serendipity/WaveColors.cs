using System.Collections.Concurrent;
using System.Text;
using System.Windows;
using System.Windows.Media;

namespace Ample.Serendipity;

/// <summary>
/// The colour of a block's waveform in a clip (the FL look, owner 2026-12-14): every block its own hue, the same hue as the web app gives it
/// (<c>web/lib/wave-shape.mjs</c> blockHue, FNV-1a of the name), the shape lighter at its edges and darker at the middle line, with a light outline.
/// </summary>
public static class WaveColors
{
    private static readonly ConcurrentDictionary<string, (Brush Fill, Pen Edge)> Cache = new(StringComparer.Ordinal);

    /// <summary>The hue (0 to 359) of a block, as the web app works it out.</summary>
    /// <param name="block">The block name.</param>
    /// <returns>The hue in degrees.</returns>
    public static int Hue(string block)
    {
        uint h = 0x811c9dc5;
        foreach (Rune rune in (block ?? string.Empty).EnumerateRunes())
        {
            h ^= (uint)rune.Value;
            h = unchecked(h * 0x01000193);
        }

        return (int)(h % 360);
    }

    /// <summary>The fill and the outline of a block's waveform (frozen, shared by every view and thread).</summary>
    /// <param name="block">The block name.</param>
    /// <returns>The fill brush and the outline pen.</returns>
    public static (Brush Fill, Pen Edge) For(string block)
    {
        if (Cache.Count > 1024) Cache.Clear();   // a long session with many renamed blocks starts again instead of growing
        return Cache.GetOrAdd(block ?? string.Empty, static name =>
        {
            int hue = Hue(name);
            Color edge = FromHsl(hue, 0.85, 0.78), middle = FromHsl(hue, 0.70, 0.45);
            LinearGradientBrush fill = new(
                new GradientStopCollection { new(edge, 0), new(middle, 0.5), new(edge, 1) }, new Point(0, 0), new Point(0, 1))
            { Opacity = 0.9 };
            fill.Freeze();
            Pen pen = new(new SolidColorBrush(FromHsl(hue, 0.9, 0.85)), 0.75);
            pen.Freeze();
            return (fill, pen);
        });
    }

    /// <summary>A colour from hue (degrees), saturation and lightness (0 to 1), as CSS hsl() does.</summary>
    /// <param name="hue">The hue.</param>
    /// <param name="saturation">The saturation.</param>
    /// <param name="lightness">The lightness.</param>
    /// <returns>The colour.</returns>
    public static Color FromHsl(double hue, double saturation, double lightness)
    {
        double a = saturation * Math.Min(lightness, 1 - lightness);
        byte Channel(int n)
        {
            double k = (n + (hue / 30)) % 12;
            double v = lightness - (a * Math.Max(-1, Math.Min(Math.Min(k - 3, 9 - k), 1)));
            return (byte)Math.Round(Math.Clamp(v, 0, 1) * 255);
        }

        return Color.FromRgb(Channel(0), Channel(8), Channel(4));
    }
}
