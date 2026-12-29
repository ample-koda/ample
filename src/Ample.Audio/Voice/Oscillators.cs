using System.Buffers;
using Ample.Audio.Engine;
using Ample.Audio.Random;

namespace Ample.Audio.Voice;

/// <summary>Unison of one oscillator (plan instrument-depth M2).</summary>
/// <param name="Voices">1..16 (the project limit <c>unison</c>).</param>
/// <param name="Detune">The detune of the outermost voices, in cents.</param>
/// <param name="Curve">How the voices spread between: linear, exponential (close to the centre) or supersaw (the spacing of the classic supersaw).</param>
/// <param name="Spread">How far the voices go to the sides, 0..100 %.</param>
/// <param name="Blend">The level of the side voices against the centre, 0..100 %.</param>
/// <param name="PitchSpread">The pitch spread in octaves (chords from one key): the outermost voices move this far.</param>
/// <param name="Phase">random (each voice its own seeded phase) or equal.</param>
public sealed record UnisonSpec(int Voices = 1, double Detune = 0, string Curve = "linear", double Spread = 0, double Blend = 100, double PitchSpread = 0, string Phase = "random")
{
    /// <summary>The detune curves.</summary>
    public static readonly IReadOnlyList<string> Curves = ["linear", "exponential", "supersaw"];
}

/// <summary>One oscillator of a voice (plan instrument-depth M1): its complete option set.</summary>
/// <param name="Wave">sine, triangle, saw, saw-down, square, pulse, white, pink, brown, wavetable or sample.</param>
/// <param name="PulseWidth">The width of a pulse, 1..99 %.</param>
/// <param name="Octave">Octaves up or down.</param>
/// <param name="Semitones">Semitones up or down.</param>
/// <param name="Cents">Fine tuning in cents.</param>
/// <param name="KeyTracking">How much the pitch follows the key, 0..100 % (0: every key plays middle C).</param>
/// <param name="FixedHz">A fixed frequency instead of the key, or 0.</param>
/// <param name="Ratio">The frequency is multiplied by this (FM ratios).</param>
/// <param name="LevelDb">The level in dB.</param>
/// <param name="Pan">The place between left and right, -100..100.</param>
/// <param name="Invert">The phase inverted.</param>
/// <param name="Phase">The start phase, 0..360 degrees.</param>
/// <param name="PhaseMode">reset (at every note start), free (running on the song clock) or random (a seeded start per note).</param>
/// <param name="SyncTo">The oscillator (an earlier one, 0-based) this one is hard-synced to, or -1.</param>
/// <param name="RingWith">The oscillator (an earlier one) this one is ring modulated with, or -1.</param>
/// <param name="RingMix">How much ring modulation, 0..100 %.</param>
/// <param name="AmWith">The oscillator (an earlier one) that modulates the amplitude of this one, or -1.</param>
/// <param name="AmDepth">How deep the amplitude modulation goes, 0..100 %.</param>
/// <param name="Quality">draft (no band limiting), normal (band-limited) or high (band-limited and 4 times oversampled).</param>
/// <param name="Table">The wavetable: a built-in one (basic or pwm) or a project WAV the caller read into a <see cref="Wavetable"/>.</param>
/// <param name="TablePosition">Where in the wavetable, 0..1 (between the frames).</param>
/// <param name="RootNote">The note a sample plays at its own speed.</param>
/// <param name="Unison">The unison.</param>
/// <param name="RightPhase">A phase offset of the right channel only, 0..360 degrees.</param>
/// <param name="RightDetune">A detune of the right channel only, in cents.</param>
/// <param name="RightRandom">A seeded random phase offset of the right channel per note, up to this part of a cycle, 0..100 %.</param>
/// <param name="AmMode">unipolar (gain 1 - d/2 + d/2 x modulator) or bipolar (gain 1 + d x modulator, the modulator turned over when its invert is on).</param>
/// <param name="Mute">The oscillator is not heard; sync, ring and am still read it.</param>
/// <param name="Centred">A pulse is heard without its offset (<see cref="Ample.Language.PulseOffset"/>); sync, ring and am still read the plain wave.</param>
public sealed record OscillatorSpec(
    string Wave = "saw",
    double PulseWidth = 50,
    int Octave = 0,
    double Semitones = 0,
    double Cents = 0,
    double KeyTracking = 100,
    double FixedHz = 0,
    double Ratio = 1,
    double LevelDb = 0,
    double Pan = 0,
    bool Invert = false,
    double Phase = 0,
    string PhaseMode = "reset",
    int SyncTo = -1,
    int RingWith = -1,
    double RingMix = 100,
    int AmWith = -1,
    double AmDepth = 100,
    string Quality = "normal",
    string Table = "basic",
    double TablePosition = 0,
    int RootNote = 60,
    UnisonSpec? Unison = null,
    double RightPhase = 0,
    double RightDetune = 0,
    double RightRandom = 0,
    string AmMode = "unipolar",
    bool Mute = false,
    bool Centred = false)
{
    /// <summary>The waves.</summary>
    public static readonly IReadOnlyList<string> Waves = ["sine", "triangle", "saw", "saw-down", "square", "pulse", "white", "pink", "brown", "wavetable", "sample"];

    /// <summary>The phase modes.</summary>
    public static readonly IReadOnlyList<string> PhaseModes = ["reset", "free", "random"];

    /// <summary>The qualities.</summary>
    public static readonly IReadOnlyList<string> Qualities = ["draft", "normal", "high", "nectar"];

    /// <summary>The AM modes.</summary>
    public static readonly IReadOnlyList<string> AmModes = ["unipolar", "bipolar"];

    /// <summary>Gets a value indicating whether the right channel has its own phase or pitch.</summary>
    public bool RightDiffers => RightPhase != 0 || RightDetune != 0 || RightRandom > 0;
}

/// <summary>
/// The oscillators of the voice engine (plan instrument-depth ID02): every wave of M1 with unison (M2), hard sync, ring and amplitude modulation, deterministic
/// (sines and exponentials from <see cref="EngineMath"/>, noise from <see cref="StableRng"/>). JavaScript twin: <c>renderOscillators</c> in web/lib/voice-oscillators.mjs,
/// shared corpus spec-tests/voice-oscillators/cases.json.
/// </summary>
public static partial class Oscillators
{
    /// <summary>The length of a wavetable frame.</summary>
    public const int TableSize = 2048;

    /// <summary>The offsets of the unison voices, -1..1 (the centre at 0), by the curve.</summary>
    /// <param name="voices">The voices.</param>
    /// <param name="curve">linear, exponential or supersaw.</param>
    /// <returns>An offset per voice.</returns>
    public static double[] UnisonOffsets(int voices, string curve)
    {
        voices = Math.Clamp(voices, 1, 64);
        if (voices == 1) return [0];
        double[] supersaw = [-1, -0.6667, -0.3333, 0, 0.3200, 0.6400, 1];
        double[] x = new double[voices];
        for (int v = 0; v < voices; v++)
        {
            double t = (2.0 * v / (voices - 1)) - 1;
            x[v] = curve switch
            {
                "exponential" => Math.Sign(t) * t * t,
                "supersaw" => Interpolate(supersaw, (t + 1) / 2),
                _ => t,
            };
        }

        return x;

        static double Interpolate(double[] table, double where)
        {
            double at = where * (table.Length - 1);
            int i = Math.Min((int)Math.Floor(at), table.Length - 2);
            return table[i] + ((table[i + 1] - table[i]) * (at - i));
        }
    }

    private const double TriangleBlampScale = 4;   // the slope of the triangle (4 per cycle): the largest drop of the aliasing in its spectrum

    /// <summary>How many frames the decimation filter of the high quality looks ahead (its delay, made up by rendering that much further).</summary>
    private const int DecimationPad = 15;

    /// <summary>
    /// The decimation filter of the high quality (4 times oversampled): a Blackman-windowed sinc of 4 * 15 * 2 + 7 = 127 taps, cut at 90 % of half the output rate,
    /// made with <see cref="EngineMath"/> so it is the same on every machine. It replaced a plain average of the 4 samples, which let what lies above half the
    /// output rate fold back (measured in the spectrum, 2026-12-01: high had more aliasing than normal).
    /// </summary>
    private static readonly double[] Decimation = MakeDecimation();

    /// <summary>The decimation filter of the high quality, for the FM operators too.</summary>
    internal static double[] DecimationFilter => Decimation;

    /// <summary>The frames the decimation filter looks ahead.</summary>
    internal const int DecimationLookahead = DecimationPad;

    private static double[] MakeDecimation()
    {
        const int Middle = (4 * DecimationPad) + 3, Length = (2 * Middle) + 1;
        const double Cut = 0.9 * 0.5 / 4;
        double[] h = new double[Length];
        double sum = 0;
        for (int n = 0; n < Length; n++)
        {
            int x = n - Middle;
            double sinc = x == 0 ? 2 * Cut : EngineMath.Sin(2 * Math.PI * Cut * x) / (Math.PI * x);
            double t = 2 * Math.PI * n / (Length - 1);
            h[n] = sinc * (0.42 - (0.5 * EngineMath.Cos(t)) + (0.08 * EngineMath.Cos(2 * t)));
            sum += h[n];
        }

        for (int n = 0; n < Length; n++) h[n] /= sum;
        return h;
    }

    /// <summary>The polyBLAMP residual (the integral of the polyBLEP) at a corner of a wave: t is the phase since the corner, dt the phase step.</summary>
    private static double PolyBlamp(double t, double dt)
    {
        if (dt <= 0) return 0;
        if (t < dt)
        {
            t = (t / dt) - 1;
            return -t * t * t / 3;
        }

        if (t > 1 - dt)
        {
            t = ((t - 1) / dt) + 1;
            return t * t * t / 3;
        }

        return 0;
    }

    private static double PolyBlep(double t, double dt)
    {
        if (dt <= 0) return 0;
        if (t < dt)
        {
            t /= dt;
            return t + t - (t * t) - 1;
        }

        if (t > 1 - dt)
        {
            t = (t - 1) / dt;
            return (t * t) + t + t + 1;
        }

        return 0;
    }

    private static double Read(double[] frame, double phase)
    {
        double at = phase * frame.Length;
        int i = (int)Math.Floor(at) % frame.Length;
        double frac = at - Math.Floor(at);
        return frame[i] + ((frame[(i + 1) % frame.Length] - frame[i]) * frac);
    }

    /// <summary>The average of a pulse over a cycle: high for its width and low for the rest.</summary>
    /// <param name="width">The width, 1..99 %.</param>
    /// <returns>The average, -0.98..0.98.</returns>
    internal static double PulseOffset(double width) => (2 * Math.Clamp(width, 1, 99) / 100) - 1;

    /// <summary>One sample of a periodic wave at a phase 0..1 with the phase step dt (for band limiting).</summary>
    internal static double Shape(string wave, double phase, double dt, Wavetable? table, bool bandLimit, double pulseWidth, double tablePosition)
    {
        double width = Math.Clamp(pulseWidth, 1, 99) / 100;
        switch (wave)
        {
            case "sine":
                return EngineMath.Sin(2 * Math.PI * phase);
            case "triangle":
                {
                    // band-limited with a polyBLAMP at its two corners (measured in its spectrum, 2026-12-01: it was not band-limited)
                    double v = phase < 0.5 ? (4 * phase) - 1 : 3 - (4 * phase);
                    if (!bandLimit) return v;
                    double half = phase + 0.5;
                    return v + (TriangleBlampScale * dt * (PolyBlamp(phase, dt) - PolyBlamp(half - Math.Floor(half), dt)));
                }
            case "saw":
                return (2 * phase) - 1 - (bandLimit ? PolyBlep(phase, dt) : 0);
            case "saw-down":
                return 1 - (2 * phase) + (bandLimit ? PolyBlep(phase, dt) : 0);
            case "square" or "pulse":
                {
                    double w = wave == "square" ? 0.5 : width;
                    double v = phase < w ? 1 : -1;
                    if (bandLimit)
                    {
                        v += PolyBlep(phase, dt);
                        double shifted = phase - w;
                        v -= PolyBlep(shifted - Math.Floor(shifted), dt);
                    }

                    return v;
                }

            case "wavetable":
                {
                    if (table is null || table.Frames == 0) return 0;
                    int level = bandLimit ? Wavetable.LevelFor(dt, 1) : Wavetable.Levels - 1;   // the most harmonics below half the (oversampled) rate
                    double at = Math.Clamp(tablePosition, 0, 1) * (table.Frames - 1);
                    int f = Math.Min((int)Math.Floor(at), table.Frames - 1);
                    double a = Read(table.Frame(level, f), phase);
                    return f + 1 < table.Frames ? a + ((Read(table.Frame(level, f + 1), phase) - a) * (at - f)) : a;
                }

            default:
                return 0;
        }
    }

    /// <summary>How many points the quality nectar averages per sample for a frequency, as the nectar oscillator: max(1, floor(f x 1024 / 44100)).</summary>
    /// <param name="hz">The frequency.</param>
    /// <returns>The number of points.</returns>
    internal static int NectarPoints(double hz) => Math.Max(1, (int)Math.Floor(hz * 1024 / 44100));

    // the plain saw, square and triangle (the nectar triangle starts at 0 going up); end: the point lies exactly on the end of a cycle, which takes the end value
    private static double NectarPlain(string wave, double p, bool end) => end ? NectarPlain(wave, 1.0, false) : wave switch
    {
        "saw" => (2 * p) - 1,
        "square" => p < 0.5 ? 1 : -1,
        _ => p < 0.25 ? 4 * p : p < 0.75 ? 2 - (4 * p) : (4 * p) - 4,
    };

    /// <summary>One sample of the saw, square or triangle of the quality nectar: the average of the plain wave at <paramref name="points"/> even places within the sample.</summary>
    /// <param name="wave">saw, square or triangle.</param>
    /// <param name="phase">The phase at the sample, 0..1.</param>
    /// <param name="dt">The phase step of a sample.</param>
    /// <param name="points">The number of points (<see cref="NectarPoints"/>).</param>
    /// <param name="first">The first sample of the note: its phase 0 is a start, not the end of a cycle.</param>
    /// <returns>The sample.</returns>
    internal static double NectarShape(string wave, double phase, double dt, int points, bool first = false)
    {
        double sum = 0;
        for (int j = 0; j < points; j++)
        {
            double q = phase + (j * dt / points), p = q - Math.Floor(q);
            sum += NectarPlain(wave, p, p == 0 && !(first && j == 0));
        }

        return sum / points;
    }

    /// <summary>The frequency of an oscillator for a pitch (semitones, MIDI note with a fraction) and a unison pitch offset in semitones.</summary>
    /// <param name="o">The oscillator.</param>
    /// <param name="pitch">The pitch of the note.</param>
    /// <param name="offset">Unison detune and pitch spread in semitones.</param>
    /// <returns>The frequency in Hz.</returns>
    public static double Frequency(OscillatorSpec o, double pitch, double offset = 0)
    {
        ArgumentNullException.ThrowIfNull(o);
        return Frequency(o, o.Semitones, o.Cents, pitch, offset);
    }

    // the same with the semitones and cents a lane moves: no copy of the spec per frame (the voice-engine buffer review)
    private static double Frequency(OscillatorSpec o, double semitones, double cents, double pitch, double offset)
    {
        if (o.FixedHz > 0) return o.FixedHz * o.Ratio * EngineMath.Exp2(offset / 12);
        double tracked = 60 + ((pitch - 60) * Math.Clamp(o.KeyTracking, 0, 100) / 100);
        double semis = tracked + (12 * o.Octave) + semitones + (cents / 100) + offset;
        return 440 * EngineMath.Exp2((semis - 69) / 12) * o.Ratio;
    }

    /// <summary>
    /// Renders the oscillators of one voice (one note) into a stereo buffer: every oscillator with its unison, level and pan, sync, ring and amplitude modulation
    /// from earlier oscillators. The pitch may change per frame (glide, modulation).
    /// </summary>
    /// <param name="oscillators">The oscillators (sync, ring and AM only refer to earlier ones).</param>
    /// <param name="pitch">The pitch of the note at a frame of the note (semitones).</param>
    /// <param name="frames">How many frames.</param>
    /// <param name="sampleRate">The sample rate.</param>
    /// <param name="seed">The seed of the note (noise, random phases).</param>
    /// <param name="startFrame">The frame of the song the note starts at (a free-running phase runs on the song clock).</param>
    /// <param name="tables">Wavetables by name (a project WAV, <see cref="Wavetable.FromSamples"/>), or null for the built-in ones.</param>
    /// <param name="samples">Samples by oscillator index for the sample wave (-1..1), or null.</param>
    /// <param name="lanes">What the modulation matrix gives an option at every frame, or null.</param>
    /// <returns>Left and right.</returns>
    public static (double[] Left, double[] Right) Render(
        IReadOnlyList<OscillatorSpec> oscillators, Func<long, double> pitch, int frames, int sampleRate, ulong seed, long startFrame = 0,
        IReadOnlyDictionary<string, Wavetable>? tables = null, IReadOnlyDictionary<int, SampleRecording>? samples = null, OscillatorLanes? lanes = null)
    {
        double[] left = new double[frames], right = new double[frames];
        RenderInto(oscillators, pitch, frames, sampleRate, seed, left, right, startFrame, tables, samples, lanes);
        return (left, right);
    }

    /// <summary>
    /// The work of one note: every voice of every oscillator times its oversampling (4 for quality high), as a long. More than
    /// <see cref="Ample.Language.VoiceLimits.MaxProduct"/> is given as <c>MaxProduct + 1</c>. The one rule for the note guard of
    /// <see cref="RenderInto"/> and the patch check of the synth 2.0 (AMP5351).
    /// </summary>
    /// <param name="oscillators">The oscillators of the note.</param>
    /// <returns>The oscillator voices the note runs, capped at MaxProduct + 1.</returns>
    public static long NoteWork(IReadOnlyList<OscillatorSpec> oscillators)
    {
        ArgumentNullException.ThrowIfNull(oscillators);
        long work = 0;
        foreach (OscillatorSpec o in oscillators)
        {
            long one = Ample.Language.VoiceLimits.Product(UnisonOffsets((o.Unison ?? new UnisonSpec()).Voices, "linear").Length, o.Quality == "high" ? 4 : 1);
            work += one < 0 ? Ample.Language.VoiceLimits.MaxProduct + 1 : one;
            if (work > Ample.Language.VoiceLimits.MaxProduct) return Ample.Language.VoiceLimits.MaxProduct + 1;
        }

        return work;
    }

    /// <summary>
    /// Renders the oscillators of one note into buffers the caller supplies (the voice-engine buffer review: no frame-sized allocation of its own). The work
    /// buffers of every oscillator come from <see cref="ArrayPool{T}.Shared"/>, are cleared over the frames used and given back at the end, so the samples are
    /// those of <see cref="Render"/>, bit for bit.
    /// </summary>
    /// <param name="oscillators">The oscillators (an oscillator may sync to, ring or AM with an earlier one).</param>
    /// <param name="pitch">The pitch of the note at a frame (a MIDI number, may be fractional: glide, bends).</param>
    /// <param name="frames">How many frames.</param>
    /// <param name="sampleRate">The sample rate.</param>
    /// <param name="seed">The seed of the noise and the random phases.</param>
    /// <param name="left">The left output, at least <paramref name="frames"/> long; its first frames are overwritten.</param>
    /// <param name="right">The right output, as long.</param>
    /// <param name="startFrame">The frame of the song the note starts at (a free phase runs on it).</param>
    /// <param name="tables">Wavetables by name (a project WAV, <see cref="Wavetable.FromSamples"/>), or null for the built-in ones.</param>
    /// <param name="samples">The samples of sample oscillators, by the index of the oscillator.</param>
    /// <param name="lanes">What the modulation matrix gives an option at every frame (see <see cref="OscillatorLanes"/>), or null.</param>
    /// <param name="groups">Per oscillator 0 or 1: an oscillator of group 1 is added to <paramref name="left2"/> and <paramref name="right2"/> (the second filter of a split routing), or null.</param>
    /// <param name="left2">The left output of group 1, at least <paramref name="frames"/> long.</param>
    /// <param name="right2">The right output of group 1.</param>
    public static void RenderInto(
        IReadOnlyList<OscillatorSpec> oscillators, Func<long, double> pitch, int frames, int sampleRate, ulong seed, double[] left, double[] right, long startFrame = 0,
        IReadOnlyDictionary<string, Wavetable>? tables = null, IReadOnlyDictionary<int, SampleRecording>? samples = null, OscillatorLanes? lanes = null,
        int[]? groups = null, double[]? left2 = null, double[]? right2 = null)
    {
        ArgumentNullException.ThrowIfNull(oscillators);
        ArgumentNullException.ThrowIfNull(pitch);
        ArgumentNullException.ThrowIfNull(left);
        ArgumentNullException.ThrowIfNull(right);
        if (left.Length < frames || right.Length < frames) throw new ArgumentException("The output buffers are shorter than the frames.", nameof(left));
        using Run run = new(oscillators, frames, sampleRate, seed, startFrame, tables, samples, groups, frames);
        run.Next(0, frames, pitch, lanes, left, right, left2, right2);
    }

    internal static double Unit(StableRng rng) => (rng.Next() >> 11) * (1.0 / (1UL << 53));

    /// <summary>One sample of a recording at a place, between its samples; 0 before it and after it.</summary>
    internal static double SampleAt(double[]? data, double position)
    {
        // compared as a double: a position past the int range (a recording at an extreme rate) is past the end, not an index that wraps (#2015 review)
        double floor = Math.Floor(position);
        if (data is null || floor < 0 || floor + 1 >= data.Length) return 0;
        int at = (int)floor;
        return data[at] + ((data[at + 1] - data[at]) * (position - at));
    }

    /// <summary>The state of one noise source: white, pink (Paul Kellet's filter) or brown (a leaky integral of white noise).</summary>
    internal struct NoiseState
    {
        private double pink0, pink1, pink2, pink3, pink4, pink5, pink6, brown;

        public double Next(string wave, StableRng rng)
        {
            if (wave == "white") return (2 * Unit(rng)) - 1;
            if (wave == "brown")
            {
                brown = (0.98 * brown) + (((2 * Unit(rng)) - 1) * 0.1);
                return brown * 3.5;
            }

            double w = (2 * Unit(rng)) - 1;
            pink0 = (0.99886 * pink0) + (w * 0.0555179);
            pink1 = (0.99332 * pink1) + (w * 0.0750759);
            pink2 = (0.96900 * pink2) + (w * 0.1538520);
            pink3 = (0.86650 * pink3) + (w * 0.3104856);
            pink4 = (0.55000 * pink4) + (w * 0.5329522);
            pink5 = (-0.7616 * pink5) - (w * 0.0168980);
            double s = (pink0 + pink1 + pink2 + pink3 + pink4 + pink5 + pink6 + (w * 0.5362)) * 0.11;
            pink6 = w * 0.115926;
            return s;
        }
    }
}

/// <summary>
/// What the modulation matrix gives the options of the oscillators at every frame of a note (plan instrument-depth ID06): per oscillator (0-based) an array of the
/// value of the option at each frame, in the unit of the option (semitones, cents, dB, -100..100 pan, %, 0..1, degrees), or null when no slot moves it.
/// </summary>
/// <param name="count">The number of oscillators.</param>
public sealed class OscillatorLanes(int count)
{
    /// <summary>Gets or sets the frame of the note that index 0 of every lane stands for (0 for lanes over the whole note; a run that goes on reads windows).</summary>
    public long Base { get; set; }

    /// <summary>Gets the semitones.</summary>
    public double[]?[] Pitch { get; } = new double[]?[count];

    /// <summary>Gets the cents.</summary>
    public double[]?[] Fine { get; } = new double[]?[count];

    /// <summary>Gets the level in dB.</summary>
    public double[]?[] LevelDb { get; } = new double[]?[count];

    /// <summary>Gets the pan, -100..100.</summary>
    public double[]?[] Pan { get; } = new double[]?[count];

    /// <summary>Gets the pulse width, 1..99 %.</summary>
    public double[]?[] Width { get; } = new double[]?[count];

    /// <summary>Gets the wavetable position, 0..1.</summary>
    public double[]?[] Position { get; } = new double[]?[count];

    /// <summary>Gets the phase in degrees (a phase modulation of the wave).</summary>
    public double[]?[] Phase { get; } = new double[]?[count];

    /// <summary>Gets the ring modulation amount, %.</summary>
    public double[]?[] Ring { get; } = new double[]?[count];

    /// <summary>Gets the amplitude modulation depth, %.</summary>
    public double[]?[] Am { get; } = new double[]?[count];

    /// <summary>Gets the unison detune in cents.</summary>
    public double[]?[] Detune { get; } = new double[]?[count];

    /// <summary>Gets the unison spread, %.</summary>
    public double[]?[] Spread { get; } = new double[]?[count];

    /// <summary>Gets the unison blend, %.</summary>
    public double[]?[] Blend { get; } = new double[]?[count];

    /// <summary>Gets the unison pitch spread in octaves.</summary>
    public double[]?[] PitchSpread { get; } = new double[]?[count];
}
