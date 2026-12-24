namespace Ample.Serendipity;

/// <summary>Where the window of the Playlist's minimap stands and where a click on it scrolls to (bars and pixels only, so it can be tested).</summary>
public static class MinimapMath
{
    /// <summary>The height of the strip.</summary>
    public const double Height = 34;

    /// <summary>Gives whether the minimap shows: the song does not fit in the view, or the view stands away from its start.</summary>
    /// <param name="width">The width of the bars area.</param>
    /// <param name="barWidth">The width of a bar.</param>
    /// <param name="bars">The bars of the song.</param>
    /// <param name="scroll">The bars scrolled past.</param>
    /// <returns>True to show it.</returns>
    public static bool Shown(double width, double barWidth, double bars, double scroll) => width > 0 && bars > 0 && (bars * barWidth > width + 0.5 || scroll > 0.01);

    /// <summary>Gives the window of the view on the minimap, kept inside it.</summary>
    /// <param name="width">The width of the minimap (and of the bars area).</param>
    /// <param name="barWidth">The width of a bar.</param>
    /// <param name="bars">The bars of the song.</param>
    /// <param name="scroll">The bars scrolled past.</param>
    /// <returns>The left edge and the width in pixels.</returns>
    public static (double Left, double Width) Window(double width, double barWidth, double bars, double scroll)
    {
        double k = width / Math.Max(1, bars);
        double size = Math.Clamp(width / barWidth * k, Math.Min(6, width), width);
        return (Math.Clamp(scroll * k, 0, width - size), size);
    }

    /// <summary>Gives the scroll that puts the bar under a click in the middle of the view.</summary>
    /// <param name="x">The click, from the left of the minimap.</param>
    /// <param name="width">The width of the minimap.</param>
    /// <param name="barWidth">The width of a bar.</param>
    /// <param name="bars">The bars of the song.</param>
    /// <returns>The bars to scroll past, never past the end of the song.</returns>
    public static double ScrollFor(double x, double width, double barWidth, double bars)
    {
        double shown = width / barWidth, bar = Math.Clamp(x / width, 0, 1) * bars;
        return Math.Clamp(bar - (shown / 2), 0, Math.Max(0, bars - shown));
    }
}
