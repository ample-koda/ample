using Ample.Audio.Engine;

namespace Ample.Audio.Voice;

/// <summary>One FM operator (plan instrument-depth M7): an oscillator wave with its own frequency, level, output, feedback and envelope.</summary>
/// <param name="Ratio">The frequency as a multiple of the note's, when <paramref name="FixedHz"/> is 0.</param>
/// <param name="FixedHz">A fixed frequency instead of the note, or 0.</param>
/// <param name="Level">The level of the operator, 0..1: it scales what is heard and what it modulates.</param>
/// <param name="Feedback">The phase modulation of the operator by itself, in radians.</param>
/// <param name="Env">The envelope of the operator; it shapes what is heard and what it modulates.</param>
/// <param name="Output">How much of the operator is heard, 0..1 (0: it only modulates).</param>
/// <param name="Filter">Where it is heard: 1 or 2 (the filter it feeds, as an oscillator does) or off (past the filters, into the amplifier).</param>
/// <param name="Wave">One of <see cref="OscillatorSpec.Waves"/>.</param>
/// <param name="PulseWidth">The width of a pulse, 1..99 %.</param>
/// <param name="Table">The wavetable: basic, pwm or a name in the tables the caller gives.</param>
/// <param name="TablePosition">Where in the wavetable, 0..1.</param>
/// <param name="RootNote">The note a sample plays at its own speed.</param>
/// <param name="Quality">draft (no band limiting) or normal.</param>
/// <param name="Phase">The start phase, 0..360 degrees.</param>
/// <param name="PhaseMode">reset, free (on the song clock) or random (seeded per note).</param>
/// <param name="KeyBreak">The note the keyboard scaling of the level starts from.</param>
/// <param name="KeyLow">dB per octave below <paramref name="KeyBreak"/> (negative: softer further down).</param>
/// <param name="KeyHigh">dB per octave above it.</param>
/// <param name="KeyLowCurve">exponential (the same dB every octave) or linear (the same step of amplitude every octave, the first one of that many dB).</param>
/// <param name="KeyHighCurve">As <paramref name="KeyLowCurve"/>, above the break.</param>
/// <param name="Drawn">One drawn cycle (-1..1) for a wavetable wave, instead of a table by name.</param>
/// <param name="Centred">A pulse is heard without its offset (<see cref="Ample.Language.PulseOffset"/>); what it modulates reads the plain wave.</param>
public sealed record FmOperator(
    double Ratio, double FixedHz, double Level, double Feedback, EnvelopeSpec Env, double Output, string Filter = "1", string Wave = "sine",
    double PulseWidth = 50, string Table = "basic", double TablePosition = 0, int RootNote = 60, string Quality = "normal", double Phase = 0,
    string PhaseMode = "reset", int KeyBreak = 60, double KeyLow = 0, double KeyHigh = 0, string KeyLowCurve = "exponential",
    string KeyHighCurve = "exponential", double[]? Drawn = null, bool Centred = false);

/// <summary>One connection of the modulation matrix of the operators.</summary>
/// <param name="From">The modulating operator (0-based).</param>
/// <param name="To">The modulated operator (0-based).</param>
/// <param name="Amount">phase: the deviation in radians at the modulator's full level. frequency: the deviation as a multiple of the modulator's frequency.
/// ring and amplitude: the depth, 0..1.</param>
/// <param name="Type">phase, frequency, ring or amplitude.</param>
/// <param name="Number">The number of the link section (link N), or 0 for a connection an algorithm makes; the matrix addresses it as linkN.index or linkN.depth.</param>
public sealed record FmLink(int From, int To, double Amount, string Type = "phase", int Number = 0);

/// <summary>The operators of an instrument and how they modulate each other.</summary>
/// <param name="Operators">The operators, 1 to <see cref="FmOperators.MaxOperators"/>.</param>
/// <param name="Links">The connections.</param>
public sealed record FmSpec(IReadOnlyList<FmOperator> Operators, IReadOnlyList<FmLink> Links);

/// <summary>What a voice is doing at a frame, for the operators.</summary>
/// <param name="Pitch">The pitch in semitones (MIDI, may be fractional).</param>
/// <param name="EnvelopeFrame">Frames since the gate opened.</param>
/// <param name="GateOff">Frames since the gate opened at which it closes (long.MaxValue while held).</param>
/// <param name="Velocity">1..127.</param>
/// <param name="Note">The note (key scaling).</param>
public readonly record struct FmFrame(double Pitch, long EnvelopeFrame, long GateOff, int Velocity, int Note);

/// <summary>
/// The FM operators of the voice engine: waves of the oscillators that modulate each other through a free matrix (phase, frequency, ring or amplitude; ring and amplitude are the
/// rules of the oscillators, <see cref="RingMod"/>, applied in the order of the modulators). At every frame they are worked out from the last to the
/// first, so a connection from a higher numbered operator arrives in the same frame and one from a lower numbered operator one frame later. Feedback is the mean of
/// the operator's last two samples. The waves, noises and samples are those of <see cref="Oscillators"/>; a phase connection moves a periodic wave by its
/// phase and a sample by that many periods of its root note. Deterministic: sines from <see cref="EngineMath"/>, noise from the seed. No oversampling yet,
/// so a modulated wave can alias.
/// </summary>
public static partial class FmOperators
{
    /// <summary>The most operators of one instrument.</summary>
    public const int MaxOperators = 8;

    /// <summary>The fewest.</summary>
    public const int MinOperators = 1;

    /// <summary>The most the keyboard scaling multiplies a level by (about 24 dB).</summary>
    public const double MaxKeyGain = 16;

    /// <summary>What the keyboard scaling makes of the level of an operator at a note. It scales what is heard and what the operator modulates.</summary>
    /// <param name="op">The operator.</param>
    /// <param name="note">The note.</param>
    /// <returns>The factor, 0 to <see cref="MaxKeyGain"/>; 1 at the break note.</returns>
    public static double KeyGain(FmOperator op, int note)
    {
        ArgumentNullException.ThrowIfNull(op);
        bool below = note < op.KeyBreak;
        double depth = below ? op.KeyLow : op.KeyHigh, octaves = Math.Abs(note - op.KeyBreak) / 12.0;
        if (depth == 0 || octaves == 0) return 1;
        double gain = (below ? op.KeyLowCurve : op.KeyHighCurve) == "linear"
            ? 1 + ((EngineMath.Exp10(depth / 20) - 1) * octaves)
            : EngineMath.Exp10(depth * octaves / 20);
        return Math.Clamp(gain, 0, MaxKeyGain);
    }

    /// <summary>Adds the heard operators of one voice to both channels of where each goes.</summary>
    /// <param name="fm">The operators.</param>
    /// <param name="at">The voice at a frame (0 is the start of the voice).</param>
    /// <param name="frames">How many frames.</param>
    /// <param name="sampleRate">The sample rate.</param>
    /// <param name="left">The operators of filter 1 are added to it (and those whose own buffers are not given).</param>
    /// <param name="right">As <paramref name="left"/>.</param>
    /// <param name="left2">For the operators of filter 2, or null.</param>
    /// <param name="right2">As <paramref name="left2"/>.</param>
    /// <param name="directLeft">For the operators that go past the filters, or null.</param>
    /// <param name="directRight">As <paramref name="directLeft"/>.</param>
    /// <param name="tables">Wavetables of the project by name, or null for the built-in ones.</param>
    /// <param name="samples">The recordings of sample operators, by the index of the operator.</param>
    /// <param name="seed">The seed of the noise and the random phases of this voice.</param>
    /// <param name="startFrame">The frame of the song the voice starts at (a free phase runs on it).</param>
    /// <param name="moves">What the modulation matrix moves: the offsets per frame by destination (op2.level, link1.index), or null.</param>
    public static void AddInto(
        FmSpec fm, Func<int, FmFrame> at, int frames, int sampleRate, double[] left, double[] right,
        double[]? left2 = null, double[]? right2 = null, double[]? directLeft = null, double[]? directRight = null,
        IReadOnlyDictionary<string, Wavetable>? tables = null, IReadOnlyDictionary<int, SampleRecording>? samples = null, ulong seed = 0, long startFrame = 0,
        IReadOnlyDictionary<string, double[]>? moves = null)
    {
        ArgumentNullException.ThrowIfNull(fm);
        ArgumentNullException.ThrowIfNull(at);
        ArgumentNullException.ThrowIfNull(left);
        ArgumentNullException.ThrowIfNull(right);
        using Run run = new(fm, frames, sampleRate, seed, startFrame, tables, samples, moves, frames, left2 is not null, directLeft is not null);
        run.Next(0, frames, i => at((int)i), 0, left, right, left2, right2, directLeft, directRight);
    }

    private static double[]? Lane(IReadOnlyDictionary<string, double[]>? moves, string path) => moves is not null && moves.TryGetValue(path, out double[]? lane) ? lane : null;

    // Moved runs at every frame (four per frame at quality high): the destinations are found once, a lookup builds strings (the voice-engine buffer review)
    private static readonly ModDestination OpRatio = Find("op", "ratio"), OpDetune = Find("op", "detune"), OpFeedback = Find("op", "feedback"),
        OpLevel = Find("op", "level"), OpOutput = Find("op", "output"), LinkIndex = Find("link", "index"), LinkDepth = Find("link", "depth");

    private static ModDestination Find(string kind, string option) => ModDestinations.Find(kind + "1." + option, (0, 0, 0, 0), 1, 1)!;

    private static ModDestination Destination(string kind, string option) => (kind, option) switch
    {
        ("op", "ratio") => OpRatio,
        ("op", "detune") => OpDetune,
        ("op", "feedback") => OpFeedback,
        ("op", "level") => OpLevel,
        ("op", "output") => OpOutput,
        ("link", "index") => LinkIndex,
        ("link", "depth") => LinkDepth,
        _ => Find(kind, option),
    };
}
