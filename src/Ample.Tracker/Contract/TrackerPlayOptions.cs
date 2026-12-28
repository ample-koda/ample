using System.Collections.Immutable;

namespace Ample.Tracker;

/// <summary>What happens after the last row.</summary>
public enum TrackerTail
{
    /// <summary>Silence at the last row's end.</summary>
    Cut,
    /// <summary>Until every voice is silent, at most TailSeconds; with active plugins always TailSeconds.</summary>
    Ring,
}

/// <summary>How sample values between two frames are made.</summary>
public enum TrackerInterpolation
{
    /// <summary>As the module's own program, or as the module says.</summary>
    Song,
    /// <summary>The nearest frame.</summary>
    None,
    /// <summary>A line between two frames.</summary>
    Linear,
    /// <summary>Four frames.</summary>
    Cubic,
    /// <summary>Eight frames, the cleanest.</summary>
    Sinc8,
    /// <summary>The Paula chip with the filter of an Amiga 500.</summary>
    Amiga500,
    /// <summary>The Paula chip with the filter of an Amiga 1200.</summary>
    Amiga1200,
}

/// <summary>How long a tick is when it does not take a whole number of frames.</summary>
public enum TrackerTicks
{
    /// <summary>What is left over goes to the next tick, so a song has one length at every rate.</summary>
    Exact,
    /// <summary>As OpenMPT: the classic and the alternative tempo throw it away at every tick, so the song is a little faster; the modern tempo saves it up.</summary>
    OpenMpt,
}

/// <summary>How fast volumes glide, which keeps a voice from clicking.</summary>
public enum TrackerRamping
{
    /// <summary>As the profile.</summary>
    Song,
    /// <summary>Volumes jump.</summary>
    Off,
    /// <summary>As the profile, also where it would jump.</summary>
#pragma warning disable CA1720 // the word of the setting
    Short,
#pragma warning restore CA1720
    /// <summary>5 ms.</summary>
#pragma warning disable CA1720 // the word of the setting
    Long,
#pragma warning restore CA1720
}

/// <summary>A note from outside the patterns, at an exact frame. Channel 1 to 64 is a virtual channel after the module's own. Off
/// releases the channel; a repeating sample without an instrument, which nothing else ends, is then cut. Cents bends the note, -12000 to
/// 12000. An empty cell that is no Off gives only a new bend to the note that sounds on the channel, from the next tick on.</summary>
public readonly record struct TrackerOutsideNote(long Frame, int Channel, TrackerCell Cell, bool Off, int Cents = 0);

/// <summary>How a module is played. Everything that changes a sample is here and in <see cref="Identity"/>.</summary>
public sealed partial record TrackerPlayOptions
{
    /// <summary>Frames per second, 8000 to 192000.</summary>
    public int SampleRate { get; init; } = 44100;
    /// <summary>The subsong, from 0.</summary>
    public int Sequence { get; init; }
    /// <summary>The order where play begins.</summary>
    public int StartOrder { get; init; }
    /// <summary>The row where play begins.</summary>
    public int StartRow { get; init; }
    /// <summary>Play stops before this order and <see cref="EndRow"/>; -1 is the song's own end.</summary>
    public int EndOrder { get; init; } = -1;
    /// <summary>The row of <see cref="EndOrder"/>.</summary>
    public int EndRow { get; init; }
    /// <summary>Passes after the first; -1 is without end, up to MaxFrames.</summary>
    public int Repeats { get; init; }
    /// <summary>The most frames.</summary>
    public long MaxFrames { get; init; } = 1L << 28;
    /// <summary>What follows the last row.</summary>
    public TrackerTail Tail { get; init; } = TrackerTail.Ring;
    /// <summary>The longest tail, in seconds.</summary>
    public int TailSeconds { get; init; } = 10;
    /// <summary>The profile, or auto for the module's own.</summary>
    public string Profile { get; init; } = "auto";
    /// <summary>How samples are read.</summary>
    public TrackerInterpolation Interpolation { get; init; }
    /// <summary>Width in percent, 0 to 200.</summary>
    public int StereoSeparation { get; init; } = 100;
    /// <summary>How volumes glide.</summary>
    public TrackerRamping Ramping { get; init; }
    /// <summary>What becomes of the part of a frame that a tick has too much.</summary>
    public TrackerTicks Ticks { get; init; }
    /// <summary>The seed of random swing and random waves.</summary>
    public ulong Seed { get; init; }
    /// <summary>1/4 to 4: changes time and not pitch.</summary>
    public Rational TempoFactor { get; init; } = Rational.One;
    /// <summary>Where the ticks of the steady clock (TempoFactor) really fall when the tempo of the song around it changes; empty: nowhere else.</summary>
    public ImmutableArray<TrackerTempoPoint> TempoMap { get; init; } = [];
    /// <summary>Whether the pitch goes along with TempoMap, as on a tape: at twice the first tempo an octave higher.</summary>
    public bool TempoMapMovesPitch { get; init; }
    /// <summary>1/4 to 4: changes pitch and not time.</summary>
    public Rational PitchFactor { get; init; } = Rational.One;
    /// <summary>Per channel 0 (none) or lane 1 to 8; empty is no lanes.</summary>
    public ImmutableArray<int> LaneOfChannel { get; init; } = [];
    /// <summary>Per instrument; wins over the lane of the channel.</summary>
    public ImmutableArray<int> LaneOfInstrument { get; init; } = [];
    /// <summary>Notes from outside, sorted by frame, then channel.</summary>
    public ImmutableArray<TrackerOutsideNote> Notes { get; init; } = [];
    /// <summary>False: the clock runs at the first speed and tempo and only <see cref="Notes"/> play.</summary>
    public bool PlayPatterns { get; init; } = true;
    /// <summary>A bit per instrument (bit 0 of the first word is number 1) that plays without sound.</summary>
    public ulong[] SilentInstruments { get; init; } = [];
    /// <summary>A bit per channel (bit 0 is channel 1).</summary>
    public ulong[] MutedChannels { get; init; } = [];
    /// <summary>A bit per channel; when any is set only those sound.</summary>
    public ulong[] SoloChannels { get; init; } = [];

    /// <summary>The canonical text of everything above that changes a sample; part of a cache key.</summary>
    public partial string Identity { get; }
}

/// <summary>A point of a tempo that changes from outside. Between two points time runs in a straight line, and after the last as before it.</summary>
/// <param name="Steady">The frame at the tempo that play begins with; the first point is at 0 or before it.</param>
/// <param name="Frame">The frame where that place is played.</param>
public readonly record struct TrackerTempoPoint(long Steady, long Frame);

/// <summary>What AMPLE can steer while a module plays.</summary>
public enum TrackerControl
{
    /// <summary>A factor from 0 to 8, per frame.</summary>
    Gain,
    /// <summary>-1 to 1, added, per frame.</summary>
    Pan,
    /// <summary>Cents, added, read at the start of a tick.</summary>
    Pitch,
    /// <summary>-127 to 127, added, read at the start of a tick.</summary>
    Cutoff,
}

/// <summary>Automation from outside. It must be a pure function of the frame: it is not in a saved state.</summary>
public interface ITrackerControls
{
    /// <summary>Whether a channel has a curve. Channel 0 is the whole module.</summary>
    /// <param name="channel">0, or a channel from 1.</param>
    /// <param name="what">The control.</param>
    /// <returns>True when Fill gives values.</returns>
    bool Has(int channel, TrackerControl what);

    /// <summary>Gives the values from a frame on.</summary>
    /// <param name="channel">0, or a channel from 1.</param>
    /// <param name="what">The control.</param>
    /// <param name="frame">The first frame.</param>
    /// <param name="values">Filled whole, one value per frame.</param>
    void Fill(int channel, TrackerControl what, long frame, Span<float> values);
}
