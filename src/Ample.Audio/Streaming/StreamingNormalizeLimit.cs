using System.Collections.Concurrent;
using Ample.Audio.Engine;

namespace Ample.Audio.Streaming;

/// <summary>
/// The gain of a normalize with <c>limit on</c>, worked out on its whole input as the build does (a limiter takes some level off, so the gain is corrected in rounds).
/// The input is kept, so another loudness can be worked out while the song plays; each asked value is worked out once.
/// </summary>
public sealed class NormalizeLimited
{
    private readonly Func<double, double, double> gainOf;
    private readonly ConcurrentDictionary<(double Target, double Most), Lazy<double>> known = new();

    internal NormalizeLimited(Func<double, double, double> gainOf) => this.gainOf = gainOf;

    /// <summary>The gain for a loudness, worked out now when it is not known yet (seconds for a long song: never on the audio thread).</summary>
    /// <param name="target">The loudness in LUFS.</param>
    /// <param name="most">The most gain that may be added, in dB.</param>
    /// <returns>The gain in dB.</returns>
    public double GainDb(double target, double most) => known.GetOrAdd((target, most), k => new Lazy<double>(() => gainOf(k.Target, k.Most))).Value;

    /// <summary>The gain when it is known already.</summary>
    /// <param name="target">The loudness in LUFS.</param>
    /// <param name="most">The most gain that may be added, in dB.</param>
    /// <param name="gainDb">The gain in dB.</param>
    /// <returns>False when it must still be worked out.</returns>
    public bool TryKnown(double target, double most, out double gainDb)
    {
        bool there = known.TryGetValue((target, most), out Lazy<double>? made) && made.IsValueCreated;
        gainDb = there ? made!.Value : 0;
        return there;
    }
}

public static partial class StreamingEffects
{
    /// <summary>Whether a normalize ends in a limiter with these values: its gain then needs <see cref="NormalizeAnalysis.Limited"/>.</summary>
    /// <param name="text">The block's parameters.</param>
    /// <returns>True for a loudness with <c>limit on</c>.</returns>
    public static bool NormalizeLimits(Func<string, string> text)
    {
        ArgumentNullException.ThrowIfNull(text);
        string T(string name) => (text(name) ?? string.Empty).Trim().Trim('"');
        return T("enabled") != "off" && T("mode") == "loudness" && T("limit") == "on";
    }

    /// <summary>The analysis of a normalize with these values: with <c>limit on</c> also the gain of the build, worked out now.</summary>
    /// <param name="input">The channels of the input take.</param>
    /// <param name="rate">The rate of the take.</param>
    /// <param name="math">The maths of the block.</param>
    /// <param name="text">The block's parameters.</param>
    /// <returns>The analysis.</returns>
    public static NormalizeAnalysis Analyse(float[][] input, int rate, SampleMath math, Func<string, string> text)
    {
        NormalizeAnalysis made = Analyse(input, rate, math);
        return WithLimit(made, text, math, (target, first, most) => NormalizeRenderer.LimitedGainDb(input, rate, target, first, most, math));
    }

    /// <summary>The same for a 16-bit take.</summary>
    /// <param name="input">The channels of the input take.</param>
    /// <param name="rate">The rate of the take.</param>
    /// <param name="math">The maths of the block.</param>
    /// <param name="text">The block's parameters.</param>
    /// <returns>The analysis.</returns>
    public static NormalizeAnalysis Analyse(short[][] input, int rate, SampleMath math, Func<string, string> text)
    {
        NormalizeAnalysis made = Analyse(input, rate, math);
        return WithLimit(made, text, math, (target, first, most) => NormalizeRenderer.LimitedGainDb(input, rate, target, first, most, math));
    }

    private static NormalizeAnalysis WithLimit(NormalizeAnalysis made, Func<string, string> text, SampleMath math, Func<double, double, double, double> gainOf)
    {
        // silence and a sound too short to measure stay as they are, as in the build
        if (!NormalizeLimits(text) || made.Peak <= 0 || made.Lufs is null) return made;
        NormalizeLimited limited = new((target, most) => gainOf(target, FirstGainDb(made, target, most, math), most));
        (double loudness, double max) = LoudnessOf(text);
        _ = limited.GainDb(loudness, max);
        return made with { Limited = limited };
    }

    private static (double Loudness, double Most) LoudnessOf(Func<string, string> text)
    {
        string T(string name) => (text(name) ?? string.Empty).Trim().Trim('"');
        return (ExtraEffect.NumberOf(T("loudness"), -18), NormalizeRenderer.MaxGainOf(ExtraEffect.NumberOf(T("max_gain"), 48)));
    }

    // the gain before the limiter takes anything off
    private static double FirstGainDb(NormalizeAnalysis a, double loudness, double most, SampleMath math) =>
        NormalizeRenderer.GainDb(a.Peak, () => a.Lufs, "loudness", -1, loudness, most, peakStops: false, math).Db;

    // the gain and then the limiter of the build. A loudness that was not worked out yet plays with the gain before the limiter and moves to its own on the next bar line
    private static LimitedNormalizeStream LimitedNormalize(Func<string, string> text, NormalizeAnalysis analysis, int channels, StreamTiming? timing, SampleMath math)
    {
        int rate = timing?.SongRate ?? 44100;
        (double loudness, double most) = LoudnessOf(text);
        bool floats = FloatsOf("normalize", timing);
        double Linear(double db) => Dsp.DbToLinear(db, math);
        double gain = 0;
        bool known = analysis.Later is null && (analysis.Limited is null ? analysis.Peak <= 0 || analysis.Lufs is null : analysis.Limited.TryKnown(loudness, most, out gain));
        if (!known) gain = analysis.Later is null ? FirstGainDb(analysis, loudness, most, math) : 0;
        NormalizeStream raised = new(Linear(gain), channels, timing, !known) { Floats = floats, Over = true };
        analysis.Later?.When(measured => raised.Retarget(Linear(measured.Limited?.GainDb(loudness, most) ?? FirstGainDb(measured, loudness, most, math))));
        if (!known && analysis.Limited is { } later) _ = Task.Run(() => raised.Retarget(Linear(later.GainDb(loudness, most))));
        (int look, int release) = MasterLimiterTimes(rate);
        LimiterStream sixteen = new(false, (long)FixedAudio.GainFromCentiDb(-10) * 32767 >> 15, look, release, channels);
        return new LimitedNormalizeStream(raised, floats ? new FloatMasterTwin(sixteen, -10, rate, channels, timing, keepsFloat: true) : sixteen) { Floats = floats };
    }

    // a normalize with limit on: the gain, not clipped, and the limiter after it
    private sealed class LimitedNormalizeStream(NormalizeStream gain, IStreamingEffect limiter) : IFloatStreamingEffect, IStatefulEffect
    {
        public bool Floats { get; init; }

        public string BlockType => "normalize";

        public bool Exact => gain.Exact;

        public int LatencyFrames => limiter.LatencyFrames;

        public bool GivesFloat => Floats;

        public bool TakesFloat(bool inputFloat) => Floats;

        public void Process(Span<int> interleaved, int frames)
        {
            gain.Process(interleaved, frames);
            limiter.Process(interleaved, frames);
        }

        public void Process(Span<int> interleaved, int frames, long takeFrame)
        {
            gain.Process(interleaved, frames);
            limiter.Process(interleaved, frames, takeFrame);
        }

        public void ProcessFloat(Span<float> interleaved, int frames, long takeFrame)
        {
            gain.ProcessFloat(interleaved, frames, takeFrame);
            ((IFloatStreamingEffect)limiter).ProcessFloat(interleaved, frames, takeFrame);
        }

        public void Reset()
        {
            gain.Reset();
            limiter.Reset();
        }

        public long[] SaveState() => ((IStatefulEffect)limiter).SaveState();

        public void RestoreState(long[] state) => ((IStatefulEffect)limiter).RestoreState(state);
    }
}
