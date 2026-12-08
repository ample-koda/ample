using System.Windows.Media;

namespace Ample.Stairway.Performance;

/// <summary>The AMPLE Neon colours of the Perform screens (the mockups of plan/native-studio-shots/perform; the same table as <see cref="StudioTheme.NeonTable"/>), as frozen brushes.</summary>
public static class PerformancePalette
{
    /// <summary>The page behind everything.</summary>
    public static readonly Brush Back = Solid(0x140B26);

    /// <summary>A panel.</summary>
    public static readonly Brush Panel = Solid(0x1A1030);

    /// <summary>A bar and a card.</summary>
    public static readonly Brush Chrome = Solid(0x221338);

    /// <summary>A line and a chip.</summary>
    public static readonly Brush Line = Solid(0x3D2867);

    /// <summary>The text.</summary>
    public static readonly Brush Text = Solid(0xF4ECFF);

    /// <summary>The quiet text.</summary>
    public static readonly Brush Muted = Solid(0xAB9DCF);

    /// <summary>Hot pink.</summary>
    public static readonly Brush Pink = Solid(0xFF4FB8);

    /// <summary>Cyan.</summary>
    public static readonly Brush Cyan = Solid(0x2DE2FF);

    /// <summary>Amber.</summary>
    public static readonly Brush Amber = Solid(0xFFB02E);

    /// <summary>Lime.</summary>
    public static readonly Brush Lime = Solid(0xA6FF2E);

    /// <summary>Violet.</summary>
    public static readonly Brush Violet = Solid(0xB14CFF);

    /// <summary>The accent of buttons.</summary>
    public static readonly Brush Accent = Solid(0xD6228C);

    /// <summary>A brush of a colour 0xRRGGBB (frozen).</summary>
    /// <param name="rgb">The colour.</param>
    /// <returns>The brush.</returns>
    public static SolidColorBrush Solid(uint rgb) => Solid(rgb, 255);

    /// <summary>A brush of a colour with an alpha (frozen).</summary>
    /// <param name="rgb">The colour.</param>
    /// <param name="alpha">The alpha, 0 to 255.</param>
    /// <returns>The brush.</returns>
    public static SolidColorBrush Solid(uint rgb, byte alpha)
    {
        SolidColorBrush brush = new(Color.FromArgb(alpha, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb));
        brush.Freeze();
        return brush;
    }

    /// <summary>The colour of a lane or a pad: its tint when it has one, else the colour of its role, else violet.</summary>
    /// <param name="tint">The tint of the pad or of the lane (<c>#RRGGBB</c>), or null.</param>
    /// <param name="lane">The lane name (its role gives the colour).</param>
    /// <returns>The colour as 0xRRGGBB.</returns>
    public static uint ColorOf(string? tint, string lane)
    {
        if (PerformanceStyle.Rgb(tint) is { } c) return ((uint)c.R << 16) | ((uint)c.G << 8) | c.B;
        return PerformanceRoles.OfLane(lane) is { } role ? PerformanceRoles.ColorOf(role) : 0xB14CFF;
    }
}
