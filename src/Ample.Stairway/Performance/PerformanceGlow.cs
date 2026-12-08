using System.Windows.Media;
using System.Windows.Media.Effects;

namespace Ample.Stairway.Performance;

/// <summary>
/// The glows of the Perform screen. A DropShadowEffect is drawn in software and again every time anything under it changes, so a glow is made once per colour, frozen and shared, and a big card gets
/// no blur at all: its glow is two rings that are drawn as plain shapes (<see cref="Rings"/>).
/// </summary>
public static class PerformanceGlow
{
    private static readonly Dictionary<(uint Color, int Blur, int Opacity), DropShadowEffect> Cache = [];

    /// <summary>A shared, frozen glow of a colour (small things only: a pad, a chip).</summary>
    /// <param name="color">The colour as 0xRRGGBB.</param>
    /// <param name="blur">The blur radius.</param>
    /// <param name="opacity">The opacity, 0 to 1.</param>
    /// <returns>The effect.</returns>
    public static DropShadowEffect Of(uint color, double blur, double opacity)
    {
        (uint, int, int) key = (color, (int)blur, (int)Math.Round(opacity * 100));
        if (Cache.TryGetValue(key, out DropShadowEffect? known)) return known;
        DropShadowEffect made = new() { Color = Color.FromRgb((byte)(color >> 16), (byte)(color >> 8), (byte)color), BlurRadius = blur, ShadowDepth = 0, Opacity = opacity };
        made.Freeze();
        Cache[key] = made;
        return made;
    }

    /// <summary>The glow of a big card as two plain rings round its edge (no blur, so nothing is re-drawn in software when the card changes).</summary>
    /// <param name="color">The colour as 0xRRGGBB.</param>
    /// <param name="radius">The corner radius of the card.</param>
    /// <param name="strong">Whether the glow is the strong one.</param>
    /// <returns>The two shapes, to be put behind the card's own edge.</returns>
    public static IReadOnlyList<System.Windows.Shapes.Rectangle> Rings(uint color, double radius, bool strong) =>
    [
        new System.Windows.Shapes.Rectangle
        {
            RadiusX = radius + 4, RadiusY = radius + 4, Margin = new System.Windows.Thickness(-4), IsHitTestVisible = false,
            Stroke = PerformancePalette.Solid(color, (byte)(strong ? 90 : 45)), StrokeThickness = 3,
        },
        new System.Windows.Shapes.Rectangle
        {
            RadiusX = radius + 9, RadiusY = radius + 9, Margin = new System.Windows.Thickness(-9), IsHitTestVisible = false,
            Stroke = PerformancePalette.Solid(color, (byte)(strong ? 36 : 18)), StrokeThickness = 5,
        },
    ];
}
