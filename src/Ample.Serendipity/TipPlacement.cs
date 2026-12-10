namespace Ample.Serendipity;

/// <summary>A box in pixels.</summary>
/// <param name="Left">The left edge.</param>
/// <param name="Top">The top edge.</param>
/// <param name="Right">The right edge.</param>
/// <param name="Bottom">The bottom edge.</param>
public readonly record struct TipBox(double Left, double Top, double Right, double Bottom)
{
    /// <summary>Whether two boxes overlap (touching edges do not).</summary>
    /// <param name="other">The other box.</param>
    /// <returns>True when they overlap.</returns>
    public bool Overlaps(TipBox other) => Left < other.Right && other.Left < Right && Top < other.Bottom && other.Top < Bottom;
}

/// <summary>Where a popup goes and how big it may be.</summary>
/// <param name="Left">The left edge.</param>
/// <param name="Top">The top edge.</param>
/// <param name="Side">below or above.</param>
/// <param name="MaxWidth">The width it is capped to, or null.</param>
/// <param name="MaxHeight">The height it is capped to (it scrolls inside), or null.</param>
public sealed record TipPlace(double Left, double Top, string Side, double? MaxWidth, double? MaxHeight);

/// <summary>
/// Where a tooltip, hover popup or menu of the Studio goes (owner rule 2026-12-08): never over the hovered line or the hovered token. Below the line when it
/// fits, else above it, else on the side with more room, capped to that room less the edge (it scrolls inside); never beside the line, where a tall popup
/// would cover it. Too wide is capped too. JavaScript twin: <c>web/lib/tip-place.mjs</c>; the shared table <c>spec-tests/tip-placement/cases.json</c>
/// runs both, and <c>TipPlacementCallersTests</c> runs every caller.
/// </summary>
public static class TipPlacement
{
    /// <summary>The space kept between a popup and the edge of the view.</summary>
    public const double Edge = 8;

    /// <summary>Places a popup.</summary>
    /// <param name="width">The width of the popup.</param>
    /// <param name="height">The height of the popup.</param>
    /// <param name="lineTop">The top of the hovered line.</param>
    /// <param name="lineBottom">The bottom of the hovered line.</param>
    /// <param name="token">The hovered token.</param>
    /// <param name="view">The view the popup must stay in.</param>
    /// <param name="gap">The space between the line and the popup.</param>
    /// <returns>The place.</returns>
    public static TipPlace Place(double width, double height, double lineTop, double lineBottom, TipBox token, TipBox view, double gap = 4)
    {
        double w = Math.Min(width, view.Right - view.Left - (2 * Edge));
        double? maxWidth = w < width ? w : null;
        double left = Math.Max(view.Left + Edge, Math.Min(token.Left, view.Right - Edge - w));
        double below = view.Bottom - Edge - (lineBottom + gap), above = lineTop - gap - (view.Top + Edge);
        if (height <= below) return new TipPlace(left, lineBottom + gap, "below", maxWidth, null);
        if (height <= above) return new TipPlace(left, lineTop - gap - height, "above", maxWidth, null);
        return below >= above
            ? new TipPlace(left, lineBottom + gap, "below", maxWidth, Math.Max(0, below))
            : new TipPlace(left, view.Top + Edge, "above", maxWidth, Math.Max(0, above));
    }
}
