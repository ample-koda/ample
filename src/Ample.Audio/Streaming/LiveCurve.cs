using Ample.Audio.Engine;

namespace Ample.Audio.Streaming;

/// <summary>Where a take sits in the song, for a twin of an automated value (W59).</summary>
/// <param name="FirstBar">The first bar of the take (1-based), as the build gave it to the block.</param>
/// <param name="SamplesPerBar">The samples of one bar at the song's rate; a song with later tempos or meters has no such number (<see cref="Song"/>).</param>
/// <param name="SongRate">The rate the build renders at.</param>
/// <param name="DeviceRate">The rate the take is played at (frames handed to the twin count at this rate).</param>
/// <param name="BeatsPerBar">The beats of a bar (a note value of a synced delay is a part of a whole note of four beats).</param>
/// <param name="AmpleVersion">The AMPLE version of the song (an ample 1 song keeps the readings of 0.1.32; issue 1837). Required, no default: a twin reads its block as its song does.</param>
/// <param name="FloatTakes">The song asks for float takes (<c>takes float</c>): the live chain carries floats where the build keeps a float take.</param>
/// <param name="FloatAll">Every block with a float path keeps float takes (ample 3 without takes 16).</param>
public sealed record StreamTiming(
    int FirstBar,
    int SamplesPerBar,
    int SongRate,
    int DeviceRate,
    double BeatsPerBar,
    int AmpleVersion,
    bool FloatTakes,
    bool FloatAll)
{
    private readonly int samplesPerBar = SamplesPerBar;

    /// <summary>Gets the samples of one bar at the song's rate. In a song with later tempos or meters there is no such number: a twin that asks is refused (AMP5820).</summary>
    public int SamplesPerBar
    {
        get => Song is null ? samplesPerBar : throw new Ample.Core.Abstractions.AmpleException("AMP5820", "A live block does not follow a tempo map.");
        init => samplesPerBar = value;
    }

    /// <summary>
    /// Gets the clock of a song with later tempos or meters, from the bar where the take starts, or null. Only the blocks of
    /// <see cref="RenderClock.PlaysLive"/> run live in such a song; their curves are read on this clock.
    /// </summary>
    public Ample.Language.SongClock? Song { get; init; }

    /// <summary>Gets how many bars the block has as Build renders it, for a block of a song with later tempos or meters; 0 when the caller does not know it.</summary>
    public int Bars { get; init; }

    /// <summary>
    /// Gets the bars of the block when this timing shows them as one long bar (<see cref="RenderClock.Live"/>), or null: a twin that makes its sound with the renderer's own
    /// plan hands it on, and the plan asks it where a beat or a step lies.
    /// </summary>
    internal SongSpan? Span { get; init; }

    /// <summary>
    /// Gets the song sample where bar 1 of the block lies, at the song's rate: a block that begins in bar 4 has the samples of three bars of the song before it. 0 for a block that starts with the
    /// song, and for a caller that does not know. A free phase counts from the song with it (<c>FreePhase</c> of the language).
    /// </summary>
    public long ClockStart { get; init; }

    /// <summary>Gets the song sample the take starts at, from its own bar 1.</summary>
    public long FirstSample => FirstBar == 1 ? 0 : (long)(FirstBar - 1) * SamplesPerBar;

    /// <summary>Whether the bar lines lie at the same places as in another timing.</summary>
    /// <param name="other">The other timing.</param>
    /// <returns>True when a note at a beat is at the same frame in both.</returns>
    public bool SameBars(StreamTiming other)
    {
        ArgumentNullException.ThrowIfNull(other);
        return samplesPerBar == other.samplesPerBar && BeatsPerBar == other.BeatsPerBar && (Song?.Identity ?? string.Empty) == (other.Song?.Identity ?? string.Empty);
    }

    // a curve as its reader takes it: the text with its places in seconds, and then a bar length nobody asks (every place is in seconds)
    internal (string Text, int Bar) Clocked(string text) => Song is { } song ? (ClockText.Rewrite(text, song), 1) : (text, samplesPerBar);

    /// <summary>Gets the take mode of the song (<see cref="TakePrecision.ModeOf"/>).</summary>
    public FloatMode FloatMode => TakePrecision.ModeOf(FloatTakes, FloatAll);

    /// <summary>Gets the tempo of the song in thousandths of a bpm, or 0 when the caller does not know it (a tracker that follows the song needs it exactly).</summary>
    public long TempoMilli { get; init; }

    /// <summary>The song sample of a frame of the take.</summary>
    /// <param name="takeFrame">The frame of the take at the device rate.</param>
    /// <returns>The sample from the start of the song, at the song's rate.</returns>
    public long SongSample(long takeFrame) =>
        FirstSample + (DeviceRate == SongRate ? takeFrame : takeFrame * SongRate / Math.Max(1, DeviceRate));
}

/// <summary>
/// One value per song sample of an automated parameter, as the engine computes it: the points of <c>auto(...)</c> (or a control) joined by straight lines
/// (<see cref="Automation.CurveAt"/>), or a fade (<see cref="Fades.Amount"/>). Asked one sample at a time on the audio thread, without allocating; the segment
/// it was last in is kept, so playing on costs a compare per sample and a seek back starts the search again.
/// </summary>
internal sealed class LiveCurve
{
    private const int FadeOne = 32768;
    private readonly long[] samples = [];
    private readonly int[] gains = [];
    private readonly FadeSpec? fade;
    private readonly long fadeStart;
    private readonly long fadeSpan;
    private int segment;

    private int factor = 1;

    /// <summary>The curve of <see cref="Automation.CurveCenti"/>: values in hundredths, whole points joined in whole numbers.</summary>
    public static LiveCurve? OfCenti(string text, StreamTiming? timing, int min, int max)
    {
        if (timing is null) return null;
        try
        {
            (string read, int bar) = timing.Clocked(text);
            if (Automation.ParseSamples(read, bar, timing.SongRate, 100).Any(p => p.Value % 100 != 0))
            {
                return Of(text, timing, v => Math.Clamp(v, min * 100, max * 100), fades: false, scale: 100);
            }
        }
        catch (Ample.Core.Abstractions.AmpleException)
        {
            return null;
        }

        LiveCurve? whole = Of(text, timing, v => Math.Clamp(v / 100, min, max), fades: false, scale: 100);
        if (whole is not null) whole.factor = 100;
        return whole;
    }

    private LiveCurve(long[] samples, int[] gains)
    {
        this.samples = samples;
        this.gains = gains;
    }

    private LiveCurve(FadeSpec fade, StreamTiming timing)
    {
        this.fade = fade;
        fadeStart = fade.Start.Seconds ? fade.Start.Micro * timing.SongRate / 1_000_000 : (fade.Start.Micro - 1_000_000) * timing.SamplesPerBar / 1_000_000;
        fadeSpan = Math.Max(1, fade.Length.Seconds ? fade.Length.Micro * timing.SongRate / 1_000_000 : fade.Length.Micro * timing.SamplesPerBar / 1_000_000);
    }

    /// <summary>The curve of an automated text, or null when it cannot be followed live (no timing, a malformed text, a fade where the block takes none).</summary>
    /// <param name="text">The parameter's text.</param>
    /// <param name="timing">Where the take sits.</param>
    /// <param name="gainOf">The engine's mapping of a point's value (clamp, dB to gain).</param>
    /// <param name="fades">Whether the block reads a fade (fadein/fadeout) in this parameter.</param>
    /// <param name="scale">100 reads the points as decibels in hundredths.</param>
    /// <param name="fadeScale">The factor of the fade amount (Q15) to the value (32768 for a gain).</param>
    /// <returns>The curve, or null.</returns>
    public static LiveCurve? Of(string text, StreamTiming? timing, Func<int, int> gainOf, bool fades, int fadeScale = 32768, int scale = 1)
    {
        if (timing is null) return null;
        try
        {
            if (Fades.Is(text))
            {
                if (timing.Span is { } bars) text = ClockText.Rewrite(text, bars.Clock);   // a fade a twin wrote itself, with its places in bars
                return fades ? new LiveCurve(Fades.Parse(timing.Clocked(text).Text), timing) { FadeScale = fadeScale } : null;
            }

            (string read, int bar) = timing.Clocked(text);
            IReadOnlyList<(long Sample, int Value)> points = Automation.ParseSamples(read, bar, timing.SongRate, scale);
            if (points.Count == 0) return null;
            return new LiveCurve([.. points.Select(p => p.Sample)], [.. points.Select(p => gainOf(p.Value))]);
        }
        catch (Ample.Core.Abstractions.AmpleException)
        {
            return null;   // the build reports the malformed text; the block plays from its take
        }
    }

    private int FadeScale { get; init; } = 32768;

    /// <summary>Gets the highest value the curve reaches at a point (a fade: its whole amount).</summary>
    public int Highest => fade is not null ? FadeScale : gains.Max() * factor;

    /// <summary>Whether the value changes anywhere from a song sample on.</summary>
    /// <param name="from">The song sample.</param>
    /// <returns>True when a later value differs from the one there.</returns>
    public bool MovesFrom(long from)
    {
        if (fade is not null) return from < fadeStart + fadeSpan;
        int here = At(from);
        for (int k = 0; k < samples.Length; k++)
        {
            if (samples[k] > from && gains[k] * factor != here) return true;
        }

        return false;
    }

    /// <summary>
    /// The curve of an automated mix as the engine's effects read it (percent 0 to 100): a fade gives its amount in percent, any other
    /// curve its points, in bars or in seconds, as the build's one reader takes them. Null when it cannot be followed live.
    /// </summary>
    /// <param name="text">The mix text.</param>
    /// <param name="timing">Where the take sits.</param>
    /// <returns>The curve, or null.</returns>
    public static LiveCurve? OfMix(string text, StreamTiming? timing)
    {
        return Of(text, timing, v => Math.Clamp(v, 0, 10000), fades: true, fadeScale: 10000, scale: 100);   // hundredths of a percent
    }

    /// <summary>The value at a song sample.</summary>
    /// <param name="absolute">The sample from the start of the song.</param>
    /// <returns>The value.</returns>
    public int At(long absolute) => Raw(absolute) * factor;

    private int Raw(long absolute)
    {
        if (fade is not null)
        {
            long end = fadeStart + fadeSpan;
            int p = absolute <= fadeStart ? 0 : absolute >= end ? FadeOne : (int)((absolute - fadeStart) * FadeOne / fadeSpan);
            int amount = fade.In ? Fades.ShapeOf(fade.Shape, p) : Fades.ShapeOf(fade.Shape, FadeOne - p);
            return FadeScale == 32768 ? amount : (int)((long)amount * FadeScale / 32768);
        }

        if (segment > 0 && absolute < samples[segment]) segment = 0;   // a seek back
        while (segment + 1 < samples.Length && absolute >= samples[segment + 1]) segment++;
        if (absolute < samples[0] || segment + 1 >= samples.Length) return absolute < samples[0] ? gains[0] : gains[^1];
        long from = samples[segment], to = samples[segment + 1];
        return (int)(gains[segment] + ((gains[segment + 1] - (long)gains[segment]) * (absolute - from) / Math.Max(1, to - from)));
    }
}

/// <summary>What a normalize (W30) or a denoise (Z63) needs from its whole input, measured once on the input's take.</summary>
/// <param name="Peak">The largest absolute sample.</param>
/// <param name="Lufs">The integrated loudness, or null for silence.</param>
public sealed record NormalizeAnalysis(double Peak, double? Lufs)
{
    /// <summary>Gets the input take of a denoise with its noise floor learnt (Z63), or null for a normalize.</summary>
    public DenoiseInput? Denoise { get; init; }

    /// <summary>Gets the gain of a normalize with limit on, or null when it has none (another mode, silence, a sound too short to measure).</summary>
    public NormalizeLimited? Limited { get; init; }

    /// <summary>Gets what says that a normalize gets another sound than the measured one, or null: only the keys have it.</summary>
    public NormalizeGuard? Guard { get; init; }

    /// <summary>Gets a value indicating whether nothing is measured yet: the normalize adds nothing, and gives nothing louder than what its target promises (only the keys have it).</summary>
    public bool Waits { get; init; }

    /// <summary>Gets the notes a ring mod follows (<see cref="StreamingEffects.HeldNotes"/>), or null.</summary>
    public string? RingNotes { get; init; }

    /// <summary>Gets the scales of a vocoder measured on its inputs' takes (W29), or null.</summary>
    public VocoderInput? Vocoder { get; init; }

    /// <summary>Gets the impulse response of a convolution (W28), or null.</summary>
    public Engine.ConvolutionImpulse? Impulse { get; init; }

    /// <summary>
    /// Gets the measurement that comes later, or null when this one is the measurement. Pulse has no take of the input yet (a stand-in is silence, never measured):
    /// the normalize plays at 0 dB and moves to the measured gain on a bar line once the take lands.
    /// </summary>
    public NormalizeLater? Later { get; init; }

    /// <summary>Gets what the controls of the block steer (<c>cutoff 110 Hz + 1100 * env.level</c>, or a connected control); null when it reads none.</summary>
    public SteeredValues? Steered { get; init; }

    /// <summary>Gets whether a control steers the block and its content could not be had: the block then has no twin and plays from its take.</summary>
    public bool ControlLost { get; init; }

    /// <summary>A normalize that waits for the take of its input: 0 dB until it lands.</summary>
    /// <param name="later">Where the measurement comes from.</param>
    /// <returns>The provisional analysis.</returns>
    public static NormalizeAnalysis Provisional(NormalizeLater later) => new(0, null) { Later = later };
}

/// <summary>The measurement of a normalize's input that lands after the tree was made (Pulse); thread-safe, the gain moves on the audio thread.</summary>
public sealed class NormalizeLater
{
    private readonly object gate = new();
    private readonly List<Action<NormalizeAnalysis>> listeners = [];
    private NormalizeAnalysis? measured;

    /// <summary>Gets the measurement once it landed, or null.</summary>
    public NormalizeAnalysis? Measured
    {
        get
        {
            lock (gate) return measured;
        }
    }

    /// <summary>Calls the action with the measurement when it lands, or now when it landed already.</summary>
    /// <param name="action">The action.</param>
    public void When(Action<NormalizeAnalysis> action)
    {
        ArgumentNullException.ThrowIfNull(action);
        NormalizeAnalysis? now;
        lock (gate)
        {
            now = measured;
            if (now is null) listeners.Add(action);
        }

        if (now is not null) action(now);
    }

    /// <summary>The measurement landed (once; a second one is ignored).</summary>
    /// <param name="analysis">The analysis of the input's take.</param>
    public void Land(NormalizeAnalysis analysis)
    {
        ArgumentNullException.ThrowIfNull(analysis);
        Action<NormalizeAnalysis>[] tell;
        lock (gate)
        {
            if (measured is not null) return;
            measured = analysis;
            tell = [.. listeners];
            listeners.Clear();
        }

        foreach (Action<NormalizeAnalysis> action in tell) action(analysis);
    }
}
