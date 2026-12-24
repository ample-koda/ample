namespace Ample.Tracker.Foundations;

/// <summary>A tempo from a place on. Bar and Beat count from 1 and a beat is a quarter note. RampBars above 0: the tempo moves there in
/// a straight line over time, over so many bars, from the tempo that held before.</summary>
public readonly record struct TempoEntry(int Bar, Rational Beat, int TempoTenThousandths, int RampBars = 0);

/// <summary>A meter from the start of a bar on.</summary>
public readonly record struct MeterEntry(int Bar, int Numerator, int Denominator);

/// <summary>A place: a bar from 1, and millionths of a quarter note from its start.</summary>
public readonly record struct BarPlace(int Bar, long Microbeats);

/// <summary>Tempo and meter changes of a song, with exact frames: every place is a fraction that is rounded down once.
/// Immutable.</summary>
public sealed partial class TempoMeterMap
{
    /// <summary>Makes a map. Both lists rise by place; the first entry of each stands at bar 1.</summary>
    /// <param name="tempos">The tempos.</param>
    /// <param name="meters">The meters.</param>
    /// <param name="rate">Frames per second.</param>
    /// <returns>The map.</returns>
    /// <exception cref="ArgumentException">A list is empty, does not rise, or has a value out of range, or an entry lies inside a ramp.</exception>
    public static partial TempoMeterMap Create(IReadOnlyList<TempoEntry> tempos, IReadOnlyList<MeterEntry> meters, int rate);

    /// <summary>The first frame of a bar.</summary>
    /// <param name="bar">From 1.</param>
    /// <returns>The frame.</returns>
    public partial long BarStart(int bar);

    /// <summary>The frame of a place; a beat past the bar goes on in the next one.</summary>
    /// <param name="bar">From 1.</param>
    /// <param name="beat">From 1, in quarter notes.</param>
    /// <returns>The frame.</returns>
    public partial long Frame(int bar, Rational beat);

    /// <summary>The frame of a place in millionths of a quarter note.</summary>
    /// <param name="bar">From 1.</param>
    /// <param name="microbeats">From 0.</param>
    /// <returns>The frame.</returns>
    public partial long FrameOf(int bar, long microbeats);

    /// <summary>The place of a frame: the earliest one that <see cref="FrameOf"/> puts at this frame or later.</summary>
    /// <param name="frame">From 0.</param>
    /// <returns>The place.</returns>
    public partial BarPlace Place(long frame);

    /// <summary>The tempo at a frame, in beats per minute.</summary>
    /// <param name="frame">From 0.</param>
    /// <returns>The tempo.</returns>
    public partial double TempoAt(long frame);

    /// <summary>The length of a bar in quarter notes.</summary>
    /// <param name="bar">From 1.</param>
    /// <returns>For example 3.5 in 7/8.</returns>
    public partial double BeatsInBar(int bar);

    /// <summary>Whether there is one tempo and one meter.</summary>
    public partial bool IsConstant { get; }

    /// <summary>The rate that the map was made for.</summary>
    public partial int Rate { get; }

    /// <summary>Everything that decides a frame, as text; part of a cache key.</summary>
    public partial string Identity { get; }
}
