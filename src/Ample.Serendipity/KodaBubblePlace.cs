namespace Ample.Serendipity;

/// <summary>Where the bubble goes so that it stays in the window next to Koda: how far it is moved from its own spot (above Koda, its right edge on Koda's) and how big it may be.</summary>
/// <param name="Dx">The shift to the right (a bubble that would leave the window on the left).</param>
/// <param name="Dy">The shift down (a bubble that hangs under Koda because there is no room above).</param>
/// <param name="MaxWidth">The widest the bubble may be.</param>
/// <param name="MaxHeight">The highest the bubble may be; what is longer scrolls.</param>
/// <param name="Below">Whether the bubble hangs under Koda.</param>
/// <param name="Over">Whether the bubble lies over Koda (a window with no room above or under it).</param>
public readonly record struct KodaBubbleSpot(double Dx, double Dy, double MaxWidth, double MaxHeight, bool Below, bool Over = false);

/// <summary>The place and the size of Koda's bubble. Pure numbers, so it is tested without a window.</summary>
public static class KodaBubblePlace
{
    /// <summary>The space that stays between the bubble and the edge of the window.</summary>
    public const double Edge = 8;

    /// <summary>The space between the bubble and Koda.</summary>
    public const double Gap = 6;

    /// <summary>The narrowest and the widest bubble a person can make.</summary>
    public const double MinWidth = 260, MaxWidth = 640;

    /// <summary>The width of the bubble until a person changes it (the 300 of the text and its padding).</summary>
    public const double DefaultWidth = 327;

    /// <summary>The lowest bubble: the question and the main buttons always fit.</summary>
    public const double MinHeight = 150;

    /// <summary>Holds a width a person asked for, or one from a settings file, to what a bubble can be (0 or nonsense: the default).</summary>
    /// <param name="width">The wanted width.</param>
    public static double Width(double width) => double.IsFinite(width) && width > 0 ? Math.Clamp(width, MinWidth, MaxWidth) : DefaultWidth;

    /// <summary>Holds the height of the answer a person asked for (0 or nonsense: as high as the window lets it be).</summary>
    /// <param name="height">The wanted height of the part that scrolls.</param>
    public static double Height(double height) => double.IsFinite(height) && height > 0 ? Math.Clamp(height, 60, 2000) : 0;

    /// <summary>How far a bubble is moved sideways to be inside the window.</summary>
    /// <param name="left">Its left without a move.</param>
    /// <param name="width">Its width.</param>
    /// <param name="areaWidth">The width of the area.</param>
    public static double Sideways(double left, double width, double areaWidth) =>
        left < Edge ? Edge - left : left + width > areaWidth - Edge ? Math.Max(Edge - left, areaWidth - Edge - left - width) : 0;

    /// <summary>How far a bubble is moved down from where the layout put it (above Koda), by the height it really has.</summary>
    /// <param name="spot">Where it belongs.</param>
    /// <param name="top">Its top without a move.</param>
    /// <param name="height">Its height.</param>
    /// <param name="petTop">The top of Koda's picture.</param>
    /// <param name="petHeight">The height of Koda's picture.</param>
    /// <param name="areaHeight">The height of the area.</param>
    public static double Down(KodaBubbleSpot spot, double top, double height, double petTop, double petHeight, double areaHeight) =>
        spot.Below ? petTop + petHeight + Gap - top
        : spot.Over || top < Edge ? Math.Clamp(top, Edge, Math.Max(Edge, areaHeight - Edge - height)) - top
        : 0;

    /// <summary>Where the bubble goes and how big it may be.</summary>
    /// <param name="petLeft">The left of Koda's picture in its area.</param>
    /// <param name="petTop">Its top.</param>
    /// <param name="petWidth">Its width.</param>
    /// <param name="petHeight">Its height.</param>
    /// <param name="areaWidth">The width of the area Koda lives in.</param>
    /// <param name="areaHeight">Its height.</param>
    /// <param name="width">The width of the bubble.</param>
    /// <param name="height">The height the bubble would like to have.</param>
    /// <param name="need">The height that must always show (the question and the main buttons, and a few lines of the answer).</param>
    public static KodaBubbleSpot Of(
        double petLeft, double petTop, double petWidth, double petHeight, double areaWidth, double areaHeight, double width, double height, double need = MinHeight)
    {
        double above = petTop - Gap - Edge, under = areaHeight - (petTop + petHeight) - Gap - Edge;
        need = Math.Min(Math.Max(need, MinHeight), height);
        // above Koda when it fits there; else under it when it fits there; else where there is most room; and when what must show fits in neither, over Koda
        bool below = above < height && (under >= height || under > above);
        double room = below ? under : above;
        bool over = room < need;
        double maxHeight = over ? Math.Max(60, areaHeight - (2 * Edge)) : room;
        double maxWidth = Math.Max(MinWidth, areaWidth - (2 * Edge));
        double shown = Math.Min(width, maxWidth), high = Math.Min(height, maxHeight);
        double dx = Sideways(petLeft + petWidth - shown, shown, areaWidth);
        double own = petTop - Gap - high;   // the top of the bubble in its own spot, above Koda
        double top = over ? Math.Clamp(own, Edge, Math.Max(Edge, areaHeight - Edge - high)) : below ? petTop + petHeight + Gap : own;
        return new KodaBubbleSpot(dx, top - own, maxWidth, maxHeight, below && !over, over);
    }
}
