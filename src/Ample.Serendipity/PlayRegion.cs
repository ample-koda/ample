namespace Ample.Serendipity;

/// <summary>
/// A region of the song to play in a loop, in seconds and not tied to bars (the player strip makes it; a loop range of whole bars is one of them too).
/// </summary>
/// <param name="From">Where it starts (seconds).</param>
/// <param name="To">Where it ends (seconds, after <paramref name="From"/>).</param>
public readonly record struct PlayRegion(double From, double To)
{
    /// <summary>The shortest region (seconds): a shorter drag is a click.</summary>
    public const double MinSeconds = 0.05;

    /// <summary>Gets the length in seconds.</summary>
    public double Seconds => To - From;

    /// <summary>Makes a region from two moments in any order, held inside the audio; null when it is shorter than <see cref="MinSeconds"/>.</summary>
    /// <param name="a">One moment.</param>
    /// <param name="b">The other moment.</param>
    /// <param name="totalSeconds">The length of the audio (0 or less: not held at the end).</param>
    /// <returns>The region, or null.</returns>
    public static PlayRegion? Of(double a, double b, double totalSeconds)
    {
        if (!double.IsFinite(a) || !double.IsFinite(b)) return null;
        double end = totalSeconds > 0 ? totalSeconds : double.MaxValue;
        double low = Math.Clamp(Math.Min(a, b), 0, end), high = Math.Clamp(Math.Max(a, b), 0, end);
        return high - low < MinSeconds ? null : new PlayRegion(low, high);
    }

    /// <summary>Gets the region that a loop range of whole bars covers.</summary>
    /// <param name="range">The bars.</param>
    /// <param name="tempo">Beats per minute.</param>
    /// <param name="beatsPerBar">Beats in a bar.</param>
    /// <returns>The region.</returns>
    public static PlayRegion FromBars(LoopRange range, double tempo, double beatsPerBar) =>
        new(range.From(tempo, beatsPerBar).TotalSeconds, range.To(tempo, beatsPerBar).TotalSeconds);

    /// <summary>Gets the whole bars this region covers exactly (both ends on a bar line, within a millisecond), or null when it is free.</summary>
    /// <param name="tempo">Beats per minute.</param>
    /// <param name="beatsPerBar">Beats in a bar.</param>
    /// <returns>The bars, or null.</returns>
    public LoopRange? AsBars(double tempo, double beatsPerBar)
    {
        if (tempo <= 0 || beatsPerBar <= 0) return null;
        double bar = beatsPerBar * 60 / tempo, first = From / bar, last = To / bar;
        if (Math.Abs(first - Math.Round(first)) * bar > 0.001 || Math.Abs(last - Math.Round(last)) * bar > 0.001) return null;
        int start = (int)Math.Round(first) + 1, end = (int)Math.Round(last);
        return end >= start ? new LoopRange(start, end) : null;
    }

    /// <summary>Tells whether playback at a position has run past the end of the region and has to jump back to its start.</summary>
    /// <param name="position">The playback position.</param>
    /// <returns>True when the position is at or after the end.</returns>
    public bool ShouldWrap(TimeSpan position) => position.TotalSeconds >= To;

    /// <summary>Gets the start as a time.</summary>
    public TimeSpan Start => TimeSpan.FromSeconds(From);
}
