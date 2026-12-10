namespace Ample.Serendipity;

/// <summary>A loop range of whole bars (1-based, both ends included) and the times it covers.</summary>
/// <param name="Start">The first bar.</param>
/// <param name="End">The last bar.</param>
public readonly record struct LoopRange(int Start, int End)
{
    /// <summary>Makes a range from two bars in any order; a bar below 1 counts as 1.</summary>
    /// <param name="a">One bar.</param>
    /// <param name="b">The other bar.</param>
    /// <returns>The range, the lower bar first.</returns>
    public static LoopRange Of(int a, int b)
    {
        int low = Math.Max(1, Math.Min(a, b)), high = Math.Max(1, Math.Max(a, b));
        return new LoopRange(low, high);
    }

    /// <summary>Gets where the range starts.</summary>
    /// <param name="tempo">Beats per minute.</param>
    /// <param name="beatsPerBar">Beats in a bar.</param>
    /// <returns>The time of the start of the first bar.</returns>
    public TimeSpan From(double tempo, double beatsPerBar) => Time(Start - 1, tempo, beatsPerBar);

    /// <summary>Gets where the range ends (the end of the last bar).</summary>
    /// <param name="tempo">Beats per minute.</param>
    /// <param name="beatsPerBar">Beats in a bar.</param>
    /// <returns>The time of the end of the last bar.</returns>
    public TimeSpan To(double tempo, double beatsPerBar) => Time(End, tempo, beatsPerBar);

    /// <summary>Tells whether playback at a position has run past the end of the range and has to jump back to its start.</summary>
    /// <param name="position">The playback position.</param>
    /// <param name="tempo">Beats per minute.</param>
    /// <param name="beatsPerBar">Beats in a bar.</param>
    /// <returns>True when the position is at or after the end.</returns>
    public bool ShouldWrap(TimeSpan position, double tempo, double beatsPerBar) => position >= To(tempo, beatsPerBar);

    private static TimeSpan Time(int bars, double tempo, double beatsPerBar) =>
        tempo <= 0 || beatsPerBar <= 0 ? TimeSpan.Zero : TimeSpan.FromSeconds(bars * beatsPerBar * 60 / tempo);
}
