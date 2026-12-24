using System.Globalization;
using System.Numerics;
using Ample.Audio.Engine;
using Ample.Language;

namespace Ample.Audio.Voice;

/// <summary>One point of a multi-point envelope: the segment to it takes <paramref name="Ms"/> and ends at <paramref name="Level"/>.</summary>
/// <param name="Ms">How long the segment to this point takes, in ms.</param>
/// <param name="Level">The level at the point, 0..1.</param>
/// <param name="Curve">linear, exponential, logarithmic or s-curve (<see cref="Envelope.Shape"/>).</param>
/// <param name="Tension">How strong the curve bends, 0..1.</param>
public sealed record EnvelopePoint(double Ms, double Level, string Curve = "linear", double Tension = 0.5);

/// <summary>
/// A multi-point envelope (plan instrument-depth M4): up to 32 points, a loop between two points and a sustain point.
/// While the gate is held it runs to the sustain point and stays there, or, with a loop, runs to the loop end and repeats the segments after the loop start (the
/// first repeat starts from the level of the loop end, so nothing jumps). When the gate closes it goes on from the level it has with the segments after the
/// sustain point (or the loop end). Without either, the gate changes nothing and the envelope plays to its last point.
/// </summary>
/// <param name="Points">The points (1 to 32).</param>
/// <param name="LoopStart">The point the loop goes back to, or -1.</param>
/// <param name="LoopEnd">The point where the loop turns, or -1.</param>
/// <param name="SustainPoint">The point it holds while the gate is held, or -1.</param>
/// <param name="LoopCount">How many times the loop section (the segments after the loop start up to the loop end) plays in all, the first pass included;
/// after that the envelope holds the level of the loop end while the gate is held. 0 loops for as long as the gate is held.</param>
public sealed record MultiEnvelopeSpec(
    IReadOnlyList<EnvelopePoint> Points, int LoopStart = -1, int LoopEnd = -1, int SustainPoint = -1, int LoopCount = 0)
{
    /// <summary>The most points.</summary>
    public const int MaxPoints = 32;
}

/// <summary>An LFO of the voice engine (plan instrument-depth M5).</summary>
/// <param name="Shape">sine, triangle, saw-up, saw-down, square, pulse, sample-hold, smooth-random or custom.</param>
/// <param name="RateHz">The rate in Hz (when <paramref name="Sync"/> is empty).</param>
/// <param name="Sync">A tempo-synced cycle: a note value (1/64 to 32/1, with d for dotted and t for triplet) or a number of bars (1 bar to 32 bars); empty for Hz.</param>
/// <param name="Width">The width of a pulse, 0..1.</param>
/// <param name="Phase">The start phase, 0..1 (a one-shot always runs its one cycle from 0 to 1).</param>
/// <param name="DelayMs">How long it stays still after the note starts.</param>
/// <param name="FadeInMs">How long it takes after the delay to reach its full depth.</param>
/// <param name="Retrigger">note (starts at every note) or free (runs on the song clock).</param>
/// <param name="Output">bipolar (-1..1), unipolar (0..1) or one-shot (one cycle, then it stays at its end, unipolar: an envelope).</param>
/// <param name="Points">The points (x 0..1, y -1..1) of a custom shape.</param>
/// <param name="Seed">The seed of the random shapes.</param>
public sealed record LfoSpec(
    string Shape = "sine",
    double RateHz = 1,
    string Sync = "",
    double Width = 0.5,
    double Phase = 0,
    double DelayMs = 0,
    double FadeInMs = 0,
    string Retrigger = "note",
    string Output = "bipolar",
    IReadOnlyList<(double X, double Y)>? Points = null,
    ulong Seed = 0)
{
    /// <summary>
    /// Gets the clock of a song with later tempos or meters, from the bar where the block starts, or null: a synced rate then counts the quarter notes that pass
    /// (<see cref="Ample.Language.SongClock.QuartersAt"/>), so its phase never jumps when the tempo changes.
    /// </summary>
    public Ample.Language.SongClock? Clock { get; init; }

    /// <summary>The shapes.</summary>
    public static readonly IReadOnlyList<string> Shapes = ["sine", "triangle", "saw-up", "saw-down", "square", "pulse", "sample-hold", "smooth-random", "custom"];

    /// <summary>The outputs.</summary>
    public static readonly IReadOnlyList<string> Outputs = ["bipolar", "unipolar", "one-shot"];
}

/// <summary>
/// The envelopes and LFOs of the voice engine beyond the DAHDSR envelope (plan instrument-depth ID04): multi-point envelopes, LFOs, tempo-synced times and the
/// output forms. Every value is a closed form of the frame (no state), so a range build gives the frames of the full build. Sines and exponentials come from
/// <see cref="EngineMath"/>; the random shapes draw their steps from <see cref="NoteRandom.Step"/>, the generator of the random curves. JavaScript twin:
/// web/lib/voice-modulators.mjs; shared corpus spec-tests/voice-modulators/cases.json.
/// </summary>
public static class Modulators
{
    private const long RandomSteps = 1 << 24;

    /// <summary>The length of a tempo-synced time in seconds: a note value (a part of a whole note of four beats, whatever the meter; d dotted, t triplet) or bars.</summary>
    /// <param name="text">1/64 to 32/1 (1/8d, 1/4t), or 1 bar to 32 bars.</param>
    /// <param name="bpm">The tempo.</param>
    /// <param name="beatsPerBar">The beats of a bar.</param>
    /// <returns>The seconds.</returns>
    public static double SyncedSeconds(string text, double bpm, int beatsPerBar = 4)
    {
        ArgumentNullException.ThrowIfNull(text);
        string t = text.Trim();
        double beats;
        if (t.EndsWith("bars", StringComparison.Ordinal) || t.EndsWith("bar", StringComparison.Ordinal))
        {
            string number = t.TrimEnd('s')[..^3].Trim();
            if (!double.TryParse(number, NumberStyles.Float, CultureInfo.InvariantCulture, out double bars) || bars < 1 || bars > 32) throw Bad(text);
            beats = bars * beatsPerBar;
        }
        else
        {
            double factor = t.EndsWith('d') ? 1.5 : t.EndsWith('t') ? 2.0 / 3 : 1;
            if (factor != 1) t = t[..^1];
            string[] parts = t.Split('/');
            if (parts.Length != 2 || !int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out int n)
                || !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out int d) || n < 1 || d < 1) throw Bad(text);
            double whole = (double)n / d;
            if (whole < 1.0 / 64 || whole > 32) throw Bad(text);
            beats = 4 * whole * factor;
        }

        return beats * 60 / bpm;
    }

    private static ArgumentException Bad(string text) =>
        new($"\"{text}\" is not a synced time: write a note value from 1/64 to 32/1 (1/8d dotted, 1/4t triplet) or 1 to 32 bars.", nameof(text));

    /// <summary>The output of an envelope level: unipolar (0..1) or bipolar (-1..1), inverted or not.</summary>
    /// <param name="level">The level, 0..1.</param>
    /// <param name="bipolar">Bipolar.</param>
    /// <param name="invert">Inverted.</param>
    /// <returns>The value.</returns>
    public static double Output(double level, bool bipolar, bool invert)
    {
        double v = bipolar ? (2 * level) - 1 : level;
        return !invert ? v : bipolar ? -v : 1 - v;
    }

    /// <summary>The level of a multi-point envelope at a frame (<see cref="MultiEnvelopeSpec"/>).</summary>
    /// <param name="e">The envelope.</param>
    /// <param name="frame">Frames since the gate opened.</param>
    /// <param name="gateOff">Frames since the gate opened at which it closes (long.MaxValue while held).</param>
    /// <param name="sampleRate">The sample rate.</param>
    /// <param name="startLevel">The level it starts from.</param>
    /// <returns>The level.</returns>
    public static double Level(MultiEnvelopeSpec e, long frame, long gateOff, int sampleRate, double startLevel = 0)
    {
        ArgumentNullException.ThrowIfNull(e);
        IReadOnlyList<EnvelopePoint> p = e.Points;
        int n = p.Count;
        if (n is < 1 or > MultiEnvelopeSpec.MaxPoints) throw new ArgumentException("A multi-point envelope has 1 to 32 points.", nameof(e));
        bool looping = e.LoopStart >= 0 && e.LoopEnd > e.LoopStart && e.LoopEnd < n;
        int sustain = e.SustainPoint >= 0 && e.SustainPoint < n ? e.SustainPoint : -1;
        double Dur(int i) => Math.Max(0, p[i].Ms) * sampleRate / 1000.0;
        double In(int i, double from, double f)
        {
            double d = Dur(i);
            return d <= 0 ? p[i].Level : from + ((p[i].Level - from) * Envelope.Shape(p[i].Curve, f / d, p[i].Tension));
        }

        // run segments first..last from a level; gives the level after f frames, or the end level and the frames left
        (double Level, double Left, bool Inside) Run(int first, int last, double from, double f)
        {
            for (int i = first; i <= last; i++)
            {
                double d = Dur(i);
                if (f < d) return (In(i, from, f), 0, true);
                f -= d;
                from = p[i].Level;
            }

            return (from, f, false);
        }

        double Held(long at)
        {
            int stop = looping ? e.LoopEnd : sustain >= 0 ? sustain : n - 1;
            (double level, double left, bool inside) = Run(0, stop, startLevel, at);
            if (inside || !looping) return level;
            double length = 0;
            for (int i = e.LoopStart + 1; i <= e.LoopEnd; i++) length += Dur(i);
            if (length <= 0) return level;
            if (e.LoopCount > 0 && left >= (e.LoopCount - 1) * length) return p[e.LoopEnd].Level;
            return Run(e.LoopStart + 1, e.LoopEnd, p[e.LoopEnd].Level, left % length).Level;
        }

        int release = looping ? e.LoopEnd + 1 : sustain >= 0 ? sustain + 1 : -1;
        if (frame < 0) return startLevel;
        if (frame < gateOff || release < 0) return Held(frame);
        return Run(release, n - 1, Held(gateOff), frame - gateOff).Level;
    }

    /// <summary>The value of an LFO at a frame.</summary>
    /// <param name="s">The LFO.</param>
    /// <param name="noteFrame">Frames since the note started (delay, fade-in and a note retrigger count from it).</param>
    /// <param name="songFrame">Frames since the song started (a free LFO runs on it).</param>
    /// <param name="sampleRate">The sample rate.</param>
    /// <param name="bpm">The tempo (a synced rate).</param>
    /// <param name="beatsPerBar">The beats of a bar.</param>
    /// <returns>The value: -1..1 bipolar, 0..1 unipolar and one-shot.</returns>
    public static double Lfo(LfoSpec s, long noteFrame, long songFrame, int sampleRate, double bpm = 120, int beatsPerBar = 4) =>
        new PreparedLfo(s, sampleRate, bpm, beatsPerBar).Value(noteFrame, songFrame);

    private static double SmoothRandom(double a, double b, double t) => a + ((b - a) * (1 - EngineMath.Cos(Math.PI * t)) / 2);

    /// <summary>The points of a custom shape in the order of x (a stable sort: points with the same x keep their order).</summary>
    /// <param name="points">The points.</param>
    /// <returns>The sorted points.</returns>
    internal static (double X, double Y)[] Sorted(IReadOnlyList<(double X, double Y)>? points) => [.. (points ?? []).OrderBy(q => q.X)];

    /// <summary>
    /// An LFO made ready once for many frames (the buffer review): the rate, the seed key and the sorted points of a custom shape are worked out once, and the last
    /// two random steps are kept, so a value allocates nothing. <see cref="Lfo"/> is this with one value; the values are the same, bit for bit.
    /// </summary>
    public sealed class PreparedLfo
    {
        private readonly LfoSpec s;
        private readonly int sampleRate;
        private readonly double hz;
        private readonly double perQuarter;   // the cycles in a quarter note, for a synced rate on the clock of the song (0: the rate in Hz holds)
        private readonly ulong key;
        private readonly (double X, double Y)[] points;
        private long stepA = long.MinValue, stepB = long.MinValue;
        private double valueA, valueB;

        /// <summary>Initializes a new instance of the <see cref="PreparedLfo"/> class.</summary>
        /// <param name="lfo">The LFO.</param>
        /// <param name="sampleRate">The sample rate.</param>
        /// <param name="bpm">The tempo (a synced rate).</param>
        /// <param name="beatsPerBar">The beats of a bar.</param>
        public PreparedLfo(LfoSpec lfo, int sampleRate, double bpm = 120, int beatsPerBar = 4)
        {
            ArgumentNullException.ThrowIfNull(lfo);
            s = lfo;
            this.sampleRate = sampleRate;
            hz = s.Sync.Length > 0 ? 1 / SyncedSeconds(s.Sync, bpm, beatsPerBar) : Math.Max(0, s.RateHz);
            perQuarter = s.Sync.Length > 0 && s.Clock is not null ? 1 / SyncedSeconds(s.Sync, 60, beatsPerBar) : 0;
            key = NoteRandom.Explicit(new BigInteger(s.Seed));
            points = s.Shape == "custom" ? Sorted(s.Points) : [];
        }

        // the quarter notes since the song or the note started
        private double Quarters(long noteFrame, long songFrame)
        {
            double scale = s.Clock!.Rate / (double)sampleRate, now = s.Clock.QuartersAt(songFrame * scale);
            return s.Retrigger == "free" ? now : now - s.Clock.QuartersAt((songFrame - noteFrame) * scale);
        }

        // one random step of the seeded LFO, -1..1; the last two steps are kept (sample-hold asks one, smooth-random two in a row)
        private double Random(long k)
        {
            if (k == stepA) return valueA;
            if (k == stepB) return valueB;
            double value = (NoteRandom.Step(key, "lfo.random", k, RandomSteps) / (double)(RandomSteps - 1) * 2) - 1;
            (stepA, valueA, stepB, valueB) = (stepB, valueB, k, value);
            return value;
        }

        /// <summary>The value of the LFO at a frame.</summary>
        /// <param name="noteFrame">Frames since the note started (delay, fade-in and a note retrigger count from it).</param>
        /// <param name="songFrame">Frames since the song started (a free LFO runs on it).</param>
        /// <returns>The value: -1..1 bipolar, 0..1 unipolar and one-shot.</returns>
        public double Value(long noteFrame, long songFrame)
        {
            double ms = noteFrame * 1000.0 / sampleRate;
            double depth = ms < s.DelayMs ? 0 : s.FadeInMs > 0 ? Math.Clamp((ms - s.DelayMs) / s.FadeInMs, 0, 1) : 1;
            double cycles = (perQuarter > 0 ? Quarters(noteFrame, songFrame) * perQuarter : (s.Retrigger == "free" ? songFrame : noteFrame) * hz / sampleRate) + s.Phase;
            bool once = s.Output == "one-shot";
            double phase = once ? Math.Clamp(cycles - s.Phase, 0, 1) : cycles - Math.Floor(cycles);
            long step = once ? 0 : (long)Math.Floor(cycles);   // a one-shot never starts a second cycle: at its end the random shapes hold the end of the cycle
            double v = s.Shape switch
            {
                "triangle" => phase < 0.25 ? 4 * phase : phase < 0.75 ? 2 - (4 * phase) : (4 * phase) - 4,
                "saw-up" => (2 * phase) - 1,
                "saw-down" => 1 - (2 * phase),
                "square" => phase < 0.5 ? 1 : -1,
                "pulse" => phase < Math.Clamp(s.Width, 0, 1) ? 1 : -1,
                "sample-hold" => Random(step),
                "smooth-random" => SmoothRandom(Random(step), Random(step + 1), phase),
                "custom" => Custom(points, phase),
                _ => EngineMath.Sin(2 * Math.PI * phase),
            };
            return s.Output == "bipolar" ? v * depth : (v + 1) / 2 * depth;
        }
    }

    // a custom shape: straight lines between the points (x 0..1), and from the last point round to the first
    private static double Custom((double X, double Y)[] p, double phase)
    {
        if (p.Length == 0) return 0;
        for (int i = 0; i + 1 < p.Length; i++)
        {
            if (phase >= p[i].X && phase <= p[i + 1].X)
            {
                double w = p[i + 1].X - p[i].X;
                return w <= 0 ? p[i + 1].Y : p[i].Y + ((p[i + 1].Y - p[i].Y) * (phase - p[i].X) / w);
            }
        }

        (double X, double Y) last = p[^1], first = (p[0].X + 1, p[0].Y);
        double x = phase < p[0].X ? phase + 1 : phase, span = first.X - last.X;
        return span <= 0 ? last.Y : last.Y + ((first.Y - last.Y) * (x - last.X) / span);
    }
}
