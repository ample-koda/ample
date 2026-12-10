namespace Ample.Serendipity;

/// <summary>The arithmetic of the player strip: where a moment is on the strip, which moment a position on it means, and which bars a dragged region covers. No window is needed.</summary>
public static class WaveGeometry
{
    /// <summary>Gets the moment that a position on the strip stands for (held inside the audio).</summary>
    /// <param name="x">The position (pixels from the left).</param>
    /// <param name="width">The width of the strip.</param>
    /// <param name="totalSeconds">The length of the audio.</param>
    /// <returns>The moment in seconds.</returns>
    public static double SecondsAt(double x, double width, double totalSeconds) =>
        width <= 0 || totalSeconds <= 0 || !double.IsFinite(x) ? 0 : Math.Clamp(x / width, 0, 1) * totalSeconds;

    /// <summary>Gets the position on the strip of a moment (held inside the strip).</summary>
    /// <param name="seconds">The moment.</param>
    /// <param name="width">The width of the strip.</param>
    /// <param name="totalSeconds">The length of the audio.</param>
    /// <returns>The position in pixels.</returns>
    public static double XOf(double seconds, double width, double totalSeconds) =>
        totalSeconds <= 0 || !double.IsFinite(seconds) ? 0 : Math.Clamp(seconds / totalSeconds, 0, 1) * width;

    /// <summary>Gets the whole bars that a drag across the strip covers (the bar of each end of the drag and everything between), for the loop.</summary>
    /// <param name="x1">Where the drag started.</param>
    /// <param name="x2">Where it ended (the drag may go either way).</param>
    /// <param name="width">The width of the strip.</param>
    /// <param name="totalSeconds">The length of the audio.</param>
    /// <param name="tempo">Beats per minute.</param>
    /// <param name="beatsPerBar">Beats in a bar.</param>
    /// <returns>The range of bars, or null when the strip, the audio or the tempo cannot tell.</returns>
    public static LoopRange? RegionFromDrag(double x1, double x2, double width, double totalSeconds, double tempo, double beatsPerBar)
    {
        if (width <= 0 || totalSeconds <= 0 || tempo <= 0 || beatsPerBar <= 0) return null;
        double barSeconds = beatsPerBar * 60 / tempo;
        int lastBar = Math.Max(1, (int)Math.Ceiling(totalSeconds / barSeconds));
        int Bar(double x) => Math.Clamp((int)Math.Floor(SecondsAt(x, width, totalSeconds) / barSeconds) + 1, 1, lastBar);
        return LoopRange.Of(Bar(Math.Min(x1, x2)), Bar(Math.Max(x1, x2)));
    }

    /// <summary>
    /// Snaps a moment to the nearest beat, as a DAW does while a region is dragged; with <paramref name="free"/> (Alt held) the moment stays where it is.
    /// </summary>
    /// <param name="seconds">The moment.</param>
    /// <param name="tempo">Beats per minute.</param>
    /// <param name="free">True: no snapping.</param>
    /// <returns>The moment, on a beat unless free.</returns>
    public static double Snap(double seconds, double tempo, bool free)
    {
        if (free || tempo <= 0 || !double.IsFinite(seconds)) return seconds;
        double beat = 60 / tempo;
        return Math.Round(seconds / beat) * beat;
    }

    /// <summary>Tells which edge of a region a position is on (within <paramref name="reach"/> pixels): -1 the start, 1 the end, 0 neither.</summary>
    /// <param name="x">The position.</param>
    /// <param name="startX">Where the region starts on the strip.</param>
    /// <param name="endX">Where it ends.</param>
    /// <param name="reach">How close counts as on the edge.</param>
    /// <returns>-1, 1 or 0.</returns>
    public static int EdgeAt(double x, double startX, double endX, double reach = 5)
    {
        double toStart = Math.Abs(x - startX), toEnd = Math.Abs(x - endX);
        if (toStart > reach && toEnd > reach) return 0;
        return toStart <= toEnd ? -1 : 1;
    }

    /// <summary>Gets the columns of a waveform that cover a stretch of time (both ends included), or null when the stretch is outside the audio.</summary>
    /// <param name="columns">The columns of the waveform.</param>
    /// <param name="totalSeconds">The length of the audio.</param>
    /// <param name="from">The start of the stretch (seconds).</param>
    /// <param name="to">Its end.</param>
    /// <returns>The first and the last column.</returns>
    public static (int First, int Last)? ColumnRange(int columns, double totalSeconds, double from, double to)
    {
        if (columns <= 0 || totalSeconds <= 0 || !double.IsFinite(from) || !double.IsFinite(to) || to <= from || to <= 0 || from >= totalSeconds) return null;
        double perColumn = totalSeconds / columns;
        int first = Math.Clamp((int)Math.Floor(from / perColumn), 0, columns - 1);
        int last = Math.Clamp((int)Math.Ceiling(to / perColumn) - 1, first, columns - 1);
        return (first, last);
    }

    /// <summary>Gets the number of bars between two bar lines worth a label so that labels do not touch: the first of 1, 2, 4, 8 ... bars that is at least <paramref name="minPixels"/> wide.</summary>
    /// <param name="barPixels">The width of one bar.</param>
    /// <param name="minPixels">The least room a label needs.</param>
    /// <returns>The number of bars between labels (1 or more).</returns>
    public static int LabelEvery(double barPixels, double minPixels)
    {
        if (barPixels <= 0 || !double.IsFinite(barPixels)) return 1024;
        int every = 1;
        while (every < 1024 && barPixels * every < minPixels) every *= 2;
        return every;
    }
}
