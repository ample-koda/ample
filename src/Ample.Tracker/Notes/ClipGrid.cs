using Ample.Tracker.Foundations;

namespace Ample.Tracker.Notes;

/// <summary>The bars of the song that takes the notes: one tempo, whole ticks in a beat.</summary>
internal sealed class ClipGrid
{
    /// <summary>The ticks of a bar.</summary>
    internal readonly long BarTicks;

    private readonly int ppq;
    private readonly int tempo;
    private readonly int rate;

    internal ClipGrid(int ppq, int beatsPerBar, int tempo, int rate)
    {
        this.ppq = ppq;
        this.tempo = tempo;
        this.rate = rate;
        BarTicks = (long)ppq * beatsPerBar;
    }

    /// <summary>The nearest tick of a frame, from the start of the song.</summary>
    internal long TickOf(long frame) => Near(frame, ppq);

    /// <summary>The nearest millionth of a beat of a frame.</summary>
    internal long MicroOf(long frame) => Near(frame, 1_000_000);

    /// <summary>The nearest millionth of a beat of a tick.</summary>
    internal long MicroOfTick(long tick) => (tick * 2_000_000 + ppq) / (ppq * 2L);

    /// <summary>frame x parts x tempo / (60 seconds x 10,000 x rate), to the nearest whole number. In 128 bits and without garbage: a note
    /// with a vibrato asks this for each of its pieces, and the largest product (2^43 x 2^21 x 2^31) fits.</summary>
    private long Near(long frame, int parts) =>
        (long)((((Int128)frame * (2L * parts) * tempo) + (600_000L * rate)) / (1_200_000L * rate));

    /// <summary>The beats per minute of a row, in ten-thousandths. In the classic mode a tick is 2.5 seconds over the tempo, in the
    /// alternative mode one second over it, and in the modern mode the tempo is what it says.</summary>
    internal static int TempoOf(TempoMode mode, int written, int speed, int rowsPerBeat, Rational factor)
    {
        long above = mode == TempoMode.Modern ? 1 : mode == TempoMode.Alternative ? 60 : 24;
        long below = mode == TempoMode.Modern ? 1 : (long)Math.Max(1, speed) * Math.Max(1, rowsPerBeat);
        long down = below * factor.Denominator;
        return (int)Math.Clamp(Big.Floor(
            Big.Add(Big.Mul(Big.Mul(Big.Of(above * 2), Big.Of(written)), Big.Of(factor.Numerator)), Big.Of(down)), Big.Of(down * 2)), 1, int.MaxValue);
    }
}
