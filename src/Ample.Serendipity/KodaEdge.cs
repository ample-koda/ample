namespace Ample.Serendipity;

/// <summary>An edge of the area Koda lives in (the order is the web's: with equal distances the first one wins).</summary>
public enum KodaSide
{
    /// <summary>The left edge.</summary>
    Left,

    /// <summary>The right edge.</summary>
    Right,

    /// <summary>The bottom edge.</summary>
    Bottom,

    /// <summary>The top edge.</summary>
    Top,
}

/// <summary>Where the picture of Koda is drawn on its way to an edge or back: a shift, a scale around its middle and an opacity.</summary>
/// <param name="Tx">The shift to the right.</param>
/// <param name="Ty">The shift down.</param>
/// <param name="Sx">The horizontal scale.</param>
/// <param name="Sy">The vertical scale.</param>
/// <param name="Opacity">The opacity (reduced motion fades; else 1).</param>
public readonly record struct KodaSlide(double Tx = 0, double Ty = 0, double Sx = 1, double Sy = 1, double Opacity = 1)
{
    /// <summary>Gets Koda in its place: no shift, its own size, fully shown (<c>new KodaSlide()</c> would be a scale of nothing).</summary>
    public static KodaSlide None => new(0, 0, 1, 1, 1);
}

/// <summary>
/// Koda goes to the nearest edge and comes back, as on the web (<c>web/app/koda.js</c> <c>nearestEdge</c>, <c>edgeOffsets</c>, <c>paintPresence</c>, and
/// <c>koda-hide</c>, <c>koda-appear</c> and <c>.is-peeking</c> of <c>web/styles/koda-layer.css</c>). Pure numbers, so it is tested against those files.
/// A rectangle is left, top, width and height of Koda in the area; the area is its width and height.
/// </summary>
public static class KodaEdge
{
    /// <summary>How long Koda takes to sink into the edge (koda-hide; the web's timer waits 760 ms).</summary>
    public const double HideSeconds = 0.75;

    /// <summary>How long the jump back out of the edge takes (koda-appear).</summary>
    public const double AppearSeconds = 0.7;

    /// <summary>How long Koda counts as coming back (the web's timer of 900 ms: the jump, then a moment to land).</summary>
    public const double AppearHoldSeconds = 0.9;

    /// <summary>How long Koda takes to look out of the edge (the transition of .is-peeking).</summary>
    public const double PeekSeconds = 0.5;

    /// <summary>How long a fade takes with reduced motion.</summary>
    public const double FadeSeconds = 0.2;

    /// <summary>How far past the edge Koda goes.</summary>
    public const double Beyond = 24;

    /// <summary>How far a peeking Koda comes back from a side edge, and from the top or the bottom.</summary>
    public const double PeekSide = 46, PeekEnd = 64;

    /// <summary>The size of the round note that stays at the edge.</summary>
    public const double TabSize = 34;

    /// <summary>How far under the top of Koda the note sits at a side edge, and how far from its left at the top or the bottom.</summary>
    public const double TabDown = 40, TabAcross = 60;

    /// <summary>How far the note must be pulled from the edge to bring Koda out where it is let go.</summary>
    public const double Pull = 70;

    private static readonly CubicBezier HideEase = new(0.5, 0, 0.8, 0.4);
    private static readonly CubicBezier AppearEase = new(0.3, 1.4, 0.5, 1);
    private static readonly CubicBezier PeekEase = new(0.3, 1.5, 0.5, 1);

    /// <summary>The edge Koda is nearest to.</summary>
    public static KodaSide Nearest(double left, double top, double width, double height, double areaWidth, double areaHeight)
    {
        (KodaSide Side, double Away)[] all =
        [
            (KodaSide.Left, left), (KodaSide.Right, areaWidth - (left + width)), (KodaSide.Bottom, areaHeight - (top + height)), (KodaSide.Top, top),
        ];
        (KodaSide Side, double Away) best = all[0];
        foreach ((KodaSide Side, double Away) one in all) if (one.Away < best.Away) best = one;
        return best.Side;
    }

    /// <summary>The shift that takes Koda out of sight past an edge.</summary>
    public static (double X, double Y) Gone(KodaSide side, double left, double top, double width, double height, double areaWidth, double areaHeight) => side switch
    {
        KodaSide.Left => (-(left + width + Beyond), 0),
        KodaSide.Right => (areaWidth - left + Beyond, 0),
        KodaSide.Top => (0, -(top + height + Beyond)),
        _ => (0, areaHeight - top + Beyond),
    };

    /// <summary>The shift of a Koda that looks out of its edge: out of sight, and a little back.</summary>
    public static (double X, double Y) Peek(KodaSide side, double left, double top, double width, double height, double areaWidth, double areaHeight)
    {
        (double x, double y) = Gone(side, left, top, width, height, areaWidth, areaHeight);
        return side switch
        {
            KodaSide.Left => (x + PeekSide, 0),
            KodaSide.Right => (x - PeekSide, 0),
            KodaSide.Top => (0, y + PeekEnd),
            _ => (0, y - PeekEnd),
        };
    }

    /// <summary>Where the note that stays goes (its left and top in the area): against the edge, at the height (or the place across) Koda had.</summary>
    public static (double Left, double Top) Tab(KodaSide side, double left, double top, double areaWidth, double areaHeight)
    {
        double down = Math.Max(10, Math.Min(top + TabDown, areaHeight - TabSize - 10));
        double across = Math.Max(10, Math.Min(left + TabAcross, areaWidth - TabSize - 10));
        return side switch
        {
            KodaSide.Left => (0, down),
            KodaSide.Right => (areaWidth - TabSize, down),
            KodaSide.Top => (across, 0),
            _ => (across, areaHeight - TabSize),
        };
    }

    /// <summary>Koda sinks into the edge (koda-hide): a squash, a small hop, then away and smaller. With reduced motion it only fades.</summary>
    /// <param name="fraction">0 to 1 through the animation.</param>
    /// <param name="gone">The shift that takes Koda out of sight.</param>
    /// <param name="still">Reduced motion.</param>
    public static KodaSlide Hide(double fraction, (double X, double Y) gone, bool still = false)
    {
        double f = Math.Clamp(fraction, 0, 1);
        if (still) return new KodaSlide(Opacity: 1 - f);
        KodaPose p = KodaMotion.Sample(
            [new(0), new(0.18, Sx: 1.08, Sy: 0.9), new(0.35, Ty: -14, Sx: 0.95, Sy: 1.06), new(1, gone.X, gone.Y, 0.6, 0.6)], HideEase, f);
        return new KodaSlide(p.Tx, p.Ty, p.Sx, p.Sy);
    }

    /// <summary>Koda jumps back out of the edge (koda-appear): from away and small, over its place, a squash, and there. With reduced motion it only fades in.</summary>
    /// <param name="fraction">0 to 1 through the animation.</param>
    /// <param name="gone">The shift that had Koda out of sight.</param>
    /// <param name="still">Reduced motion.</param>
    public static KodaSlide Appear(double fraction, (double X, double Y) gone, bool still = false)
    {
        double f = Math.Clamp(fraction, 0, 1);
        if (still) return new KodaSlide(Opacity: f);
        KodaPose p = KodaMotion.Sample(
            [new(0, gone.X, gone.Y, 0.6, 0.6), new(0.55, Ty: -18, Sx: 0.92, Sy: 1.1), new(0.78, Sx: 1.08, Sy: 0.92), new(1)], AppearEase, f);
        return new KodaSlide(p.Tx, p.Ty, p.Sx, p.Sy);
    }

    /// <summary>Koda looks out of the edge: from one shift to another with a small overshoot (the transition of .is-peeking). With reduced motion it is there at once.</summary>
    public static KodaSlide PeekOut(double fraction, (double X, double Y) from, (double X, double Y) to, bool still = false)
    {
        double k = still ? 1 : PeekEase.At(Math.Clamp(fraction, 0, 1));
        return new KodaSlide(from.X + ((to.X - from.X) * k), from.Y + ((to.Y - from.Y) * k));
    }

    /// <summary>
    /// An animation that starts while another one runs goes on from where Koda is: the difference between that place and the first frame of the new animation
    /// fades away over the first part of it, so Koda never jumps.
    /// </summary>
    /// <param name="now">The frame of the new animation.</param>
    /// <param name="first">The first frame of the new animation.</param>
    /// <param name="was">Where Koda was when it started.</param>
    /// <param name="fraction">0 to 1 through the new animation.</param>
    public static KodaSlide From(KodaSlide now, KodaSlide first, KodaSlide was, double fraction)
    {
        double k = 1 - Math.Clamp(fraction / 0.3, 0, 1);
        if (k <= 0) return now;
        return new KodaSlide(
            now.Tx + ((was.Tx - first.Tx) * k), now.Ty + ((was.Ty - first.Ty) * k), now.Sx + ((was.Sx - first.Sx) * k), now.Sy + ((was.Sy - first.Sy) * k),
            Math.Clamp(now.Opacity + ((was.Opacity - first.Opacity) * k), 0, 1));
    }

    /// <summary>What a drag of the note at the edge means: how far it is from the edge, and where along the edge it is.</summary>
    public static (double Away, double Along) TabDrag(KodaSide side, double x, double y, double areaWidth, double areaHeight) => side switch
    {
        KodaSide.Left => (Math.Max(0, x), y),
        KodaSide.Right => (Math.Max(0, areaWidth - x), y),
        KodaSide.Top => (Math.Max(0, y), x),
        _ => (Math.Max(0, areaHeight - y), x),
    };
}
