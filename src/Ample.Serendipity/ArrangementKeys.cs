namespace Ample.Serendipity;

/// <summary>
/// The arithmetic of the keys of the arrangement (plan/native-studio-gaps.md C3), apart from the view so it is tested on its own: moving and resizing a clip by one bar, the bar a
/// split goes at, and moving or resizing the chosen bars on the ruler (twin of web/lib/arrangement-keys.mjs).
/// </summary>
public static class ArrangementKeys
{
    // the last bar a clip can reach; a clip of a longer song that is past it already stays where it is and never jumps back
    private static int LastBar(int at, int length) => Math.Max(TimelineEdits.MaxBar, at + length - 1);

    /// <summary>A clip moved by some bars: its length stays, it stays inside bars 1 to <see cref="TimelineEdits.MaxBar"/>.</summary>
    /// <param name="at">The start bar.</param>
    /// <param name="length">The length.</param>
    /// <param name="delta">The bars to move (negative: earlier).</param>
    /// <returns>The new start and length.</returns>
    public static (int At, int Length) Moved(int at, int length, int delta) =>
        (Math.Clamp(at + delta, 1, LastBar(at, length) - length + 1), length);

    /// <summary>A clip made longer or shorter by some bars: its start stays, it lasts at least one bar and ends by bar <see cref="TimelineEdits.MaxBar"/>.</summary>
    /// <param name="at">The start bar.</param>
    /// <param name="length">The length.</param>
    /// <param name="delta">The bars to add (negative: shorter).</param>
    /// <returns>The new start and length.</returns>
    public static (int At, int Length) Resized(int at, int length, int delta) =>
        (at, Math.Clamp(length + delta, 1, LastBar(at, length) - at + 1));

    /// <summary>
    /// The bar a split of a clip goes at from the keyboard: the bar the song plays now when it lies inside the clip (after its first bar), else the middle of the clip;
    /// null for a clip of one bar.
    /// </summary>
    /// <param name="at">The start bar.</param>
    /// <param name="length">The length.</param>
    /// <param name="playBar">The bar that plays now (1-based, with a fraction), or null.</param>
    /// <returns>The first bar of the second piece, or null.</returns>
    public static int? SplitBar(int at, int length, double? playBar)
    {
        if (length < 2) return null;
        if (playBar is { } now && (int)Math.Floor(now) > at && (int)Math.Floor(now) < at + length) return (int)Math.Floor(now);
        return at + (length / 2);
    }

    /// <summary>
    /// The chosen bars after an arrow on the ruler: without Shift the range moves by one bar, with Shift its last bar moves (its length changes); with no range yet the first
    /// arrow chooses bar 1. The range stays inside the song (bars 1 to <paramref name="lastBar"/>).
    /// </summary>
    /// <param name="range">The range now, or null.</param>
    /// <param name="step">+1 (right) or -1 (left).</param>
    /// <param name="shift">Whether Shift is held.</param>
    /// <param name="lastBar">The last bar of the song.</param>
    /// <returns>The new range.</returns>
    public static LoopRange RulerStep(LoopRange? range, int step, bool shift, int lastBar)
    {
        int last = Math.Max(1, lastBar);
        if (range is not { } r) return LoopRange.Of(1, 1);
        int first = r.Start, bars = r.End - r.Start + 1;
        if (shift) bars = Math.Clamp(bars + step, 1, Math.Max(1, last - first + 1));
        else first = Math.Clamp(first + step, 1, Math.Max(1, last - bars + 1));
        return LoopRange.Of(first, first + bars - 1);
    }
}
