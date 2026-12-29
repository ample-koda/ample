namespace Ample.Serendipity;

/// <summary>
/// The room of a clip between the other clips of its block. A block plays one clip at a time (lint L004), so an edge that is dragged stops at the next clip and a clip that is moved takes the
/// nearest free place. The clips of a sound file that begins again in each may overlap by two (<see cref="Flowing"/>): one flows into the other.
/// Clips that overlap already stay as they are: they can get shorter and move away, and never overlap more. Places are in bars; an end is the first place after a clip.
/// </summary>
public static class ClipRoom
{
    private const double Near = 1e-6;

    /// <summary>Where the end of a clip goes.</summary>
    /// <param name="others">The other clips of the block: where each begins and ends.</param>
    /// <param name="at">Where the clip begins.</param>
    /// <param name="end">Where it ends before the change.</param>
    /// <param name="wish">Where its end is asked.</param>
    /// <returns>The place of the end.</returns>
    public static double End(IReadOnlyList<(double At, double End)> others, double at, double end, double wish) =>
        Math.Min(wish, Math.Max(end, others.Where(o => o.At > at + Near).Select(o => o.At).DefaultIfEmpty(double.MaxValue).Min()));

    /// <summary>Where the beginning of a clip goes when its end stays.</summary>
    /// <param name="others">The other clips of the block: where each begins and ends.</param>
    /// <param name="at">Where the clip begins before the change.</param>
    /// <param name="end">Where it ends.</param>
    /// <param name="wish">Where its beginning is asked.</param>
    /// <returns>The place of the beginning.</returns>
    public static double Start(IReadOnlyList<(double At, double End)> others, double at, double end, double wish) =>
        Math.Max(wish, Math.Min(at, others.Where(o => o.End < end - Near).Select(o => o.End).DefaultIfEmpty(double.MinValue).Max()));

    /// <summary>Where a moved clip goes: the place that is asked when it is free, else the nearest place against another clip, or where it was.</summary>
    /// <param name="others">The other clips of the block: where each begins and ends.</param>
    /// <param name="at">Where the clip begins before the move.</param>
    /// <param name="length">Its length.</param>
    /// <param name="wish">Where it is asked.</param>
    /// <param name="last">The place no clip ends after.</param>
    /// <param name="copy">Whether a copy is placed: the place of the clip itself is then taken too, and is only given back when there is no room at all.</param>
    /// <returns>The place.</returns>
    public static double Moved(IReadOnlyList<(double At, double End)> others, double at, double length, double wish, double last, bool copy = false)
    {
        bool Free(double to) => to >= 1 - Near && to + length <= last + Near && !others.Any(o => to < o.End - Near && o.At < to + length - Near);
        if (Free(wish)) return wish;
        IEnumerable<double> free = others.SelectMany(o => new[] { o.End, o.At - length }).Where(Free);
        if (copy) return free.DefaultIfEmpty(at).MinBy(to => Math.Abs(to - wish));
        // where it was comes first: at the same distance it stays
        return free.Prepend(at).MinBy(to => Math.Abs(to - wish));
    }

    /// <summary>
    /// Where a clip goes whose neighbours may lie over a part of it (<see cref="Ample.Language.ClipPlaces.InTurn"/>): the place that is asked when the clips then still follow each other, else
    /// the nearest that does by whole bars. @ample:clip-crossfade
    /// </summary>
    /// <param name="others">The other clips of the block: where each begins and ends.</param>
    /// <param name="now">Where the clip is before the change.</param>
    /// <param name="wish">Where it is asked. A clip that keeps its length is moved, else the edge that differs is.</param>
    /// <param name="last">The place no clip ends after.</param>
    /// <returns>The place.</returns>
    public static (double At, double End) Flowing(IReadOnlyList<(double At, double End)> others, (double At, double End) now, (double At, double End) wish, double last)
    {
        bool Fits((double At, double End) c) => c.At >= 1 && c.End <= last && c.End - c.At >= 1 && Ample.Language.ClipPlaces.InTurn(others.Append(c));
        bool moved = Math.Abs(wish.End - wish.At - (now.End - now.At)) < Near;
        double back = moved ? Math.Sign(now.At - wish.At) : Math.Sign(now.At - wish.At + now.End - wish.End);
        if (back == 0) back = 1;   // a copy on its own place
        (double At, double End) By(double bars) => moved ? (wish.At + bars, wish.End + bars) : wish.At != now.At ? (wish.At + bars, wish.End) : (wish.At, wish.End + bars);
        double most = moved ? last : Math.Abs(now.At - wish.At + now.End - wish.End);
        for (double bars = 0; bars <= most; bars++)
        {
            if (Fits(By(back * bars))) return By(back * bars);
            if (moved && Fits(By(-back * bars))) return By(-back * bars);
        }

        return now;
    }
}
