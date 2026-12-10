namespace Ample.Serendipity;

/// <summary>
/// The width of a bar in the arrangement (plan task C6, web "Wider bars" / "Narrower bars"): one step is a factor of 1.2, held between the smallest and the largest width, and a zoom
/// keeps the bar under an anchor (the mouse, or the middle of the lanes for a button) in its place. Pure, so the arithmetic is tested without a window.
/// </summary>
public static class ArrangementZoom
{
    /// <summary>The smallest width of a bar in pixels.</summary>
    public const double MinBarWidth = 3;

    /// <summary>The largest width of a bar in pixels.</summary>
    public const double MaxBarWidth = 240;

    /// <summary>The factor of one step.</summary>
    public const double Step = 1.2;

    /// <summary>Zooms by a number of steps (positive: wider bars) around an anchor.</summary>
    /// <param name="barWidth">The width of a bar now.</param>
    /// <param name="scrollBars">The bar (0-based, fractional) at the left edge of the lanes now.</param>
    /// <param name="anchor">The distance of the anchor from the left edge of the lanes, in pixels.</param>
    /// <param name="steps">The steps (a wheel notch or a button press is one; fractions are allowed).</param>
    /// <returns>The new width and the new left bar; the bar under the anchor stays under it unless the width was already at its limit.</returns>
    public static (double BarWidth, double ScrollBars) Zoom(double barWidth, double scrollBars, double anchor, double steps)
    {
        double width = Math.Clamp(double.IsFinite(barWidth) && barWidth > 0 ? barWidth : 28, MinBarWidth, MaxBarWidth);
        double next = Math.Clamp(width * Math.Pow(Step, double.IsFinite(steps) ? steps : 0), MinBarWidth, MaxBarWidth);
        double barAt = scrollBars + (Math.Max(0, anchor) / width);
        return (next, barAt - (Math.Max(0, anchor) / next));
    }

    /// <summary>The text that says the width of a bar ("28 px").</summary>
    /// <param name="barWidth">The width.</param>
    /// <returns>The text.</returns>
    public static string Label(double barWidth) => Math.Round(barWidth).ToString("0", System.Globalization.CultureInfo.InvariantCulture) + " px";
}
