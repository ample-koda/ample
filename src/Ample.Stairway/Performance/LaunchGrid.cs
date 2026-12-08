namespace Ample.Stairway.Performance;

/// <summary>What a launch waits for: the next beat or the next bar line (plan/native-studio-performance.md 4).</summary>
public enum Quantize
{
    /// <summary>The next bar line.</summary>
    Bar,

    /// <summary>The next beat.</summary>
    Beat,
}

/// <summary>
/// The quantize points of a Performance set, in frames of the set (the song's rate; frame 0 is bar 1 of the grid). Integer arithmetic only, so a
/// point is the same frame on every machine (AGENTS.md: no floating point in what decides frames). The beats of a bar may be a fraction of a frame
/// apart (a bar of 88200 frames in 7 beats): beat <c>n</c> of a bar is at <c>n * bar * 1000 / round(beats * 1000)</c>, rounded down.
/// </summary>
public sealed class LaunchGrid
{
    private readonly long bar;
    private readonly long milliBeats;   // the beats of a bar, times 1000

    /// <summary>Initializes a new instance of the <see cref="LaunchGrid"/> class.</summary>
    /// <param name="framesPerBar">The frames of one bar (<c>BuildEngine.Clock</c>, the song's rate).</param>
    /// <param name="beatsPerBar">The beats of one bar (the meter's top number; a fraction is kept to a thousandth).</param>
    public LaunchGrid(long framesPerBar, double beatsPerBar)
    {
        if (framesPerBar < 1) throw new ArgumentOutOfRangeException(nameof(framesPerBar), "A bar has at least one frame.");
        if (!(beatsPerBar >= 1) || double.IsInfinity(beatsPerBar)) throw new ArgumentOutOfRangeException(nameof(beatsPerBar), "A bar has at least one beat.");
        bar = framesPerBar;
        milliBeats = (long)Math.Round(beatsPerBar * 1000, MidpointRounding.AwayFromZero);
    }

    /// <summary>Gets the frames of one bar.</summary>
    public long FramesPerBar => bar;

    /// <summary>Gets the beats of one bar.</summary>
    public double BeatsPerBar => milliBeats / 1000.0;

    /// <summary>The frame of a beat of the grid (beat 0 is frame 0).</summary>
    /// <param name="beat">The beat, counted from 0.</param>
    /// <returns>The frame.</returns>
    public long BeatFrame(long beat) => beat <= 0 ? 0 : MulDiv(beat * 1000, bar, milliBeats);

    /// <summary>The first quantize point at or after a frame of the set; a frame before 0 gives 0.</summary>
    /// <param name="from">The frame.</param>
    /// <param name="quantize">The bar or the beat.</param>
    /// <returns>The frame of the point.</returns>
    public long Next(long from, Quantize quantize)
    {
        if (from <= 0) return 0;
        if (quantize == Quantize.Bar) return (from + bar - 1) / bar * bar;
        long beat = MulDiv(from, milliBeats, bar * 1000);   // the beat at or before the frame (rounded down)
        while (BeatFrame(beat) < from) beat++;
        while (beat > 0 && BeatFrame(beat - 1) >= from) beat--;
        return BeatFrame(beat);
    }

    /// <summary>The beat a frame of the set lies on, as a number of beats from frame 0 (for the capture; not used to decide frames).</summary>
    /// <param name="frame">The frame.</param>
    /// <returns>The beats.</returns>
    public double BeatOf(long frame) => frame * (milliBeats / 1000.0) / bar;

    // a * b / c without the overflow of a * b for the sizes a set has (hours of frames)
    private static long MulDiv(long a, long b, long c) => (long)((Int128)a * b / c);
}
