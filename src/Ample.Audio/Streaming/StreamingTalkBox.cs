using Ample.Audio.Engine;

namespace Ample.Audio.Streaming;

/// <summary>
/// The talkbox as a live twin (its voice comes in on the modulator at the same take frames as a key). The carrier and the voice run through
/// <see cref="TalkBox.Machine"/>, the stepper Build runs, and the limit of the voice through <see cref="TalkBox.VoiceLimit"/>. Build brings the voice to
/// one level measured over the WHOLE voice (<see cref="TalkBox.MatchVoice"/>, level matched, the default). With level raw the twin is exact; with level
/// matched it is exact when the host measured the take of the modulator (<see cref="TalkBoxMeasured"/>, the segment planner of Pulse does), and otherwise
/// a disclosed approximation (made only where an approximation is allowed) that estimates the level from the voice heard so far (<see cref="LevelEstimate"/>).
/// </summary>
public static partial class StreamingEffects
{
    // the talkbox twin: null without a voice (Build refuses that block) or with a value over time; level matched only when an approximation is allowed
    private static IStreamingEffect? TalkBoxTwin(Func<string, string> text, int sampleRate, int channels, bool keyed, bool approximate, bool off, StreamTiming? timing = null)
    {
        string T(string name) => (text(name) ?? string.Empty).Trim().Trim('"');
        if (off) return Pass("talkbox", timing);
        if (!keyed || TalkBoxAutomated(T)) return null;
        bool raw = T("level") == "raw";
        if (!raw && !approximate) return null;
        return new TalkBoxStream(TalkBox.Settings.Of(T), sampleRate, channels, Ceiling(T), raw ? 1f : null) { Floats = FloatsOf("talkbox", timing) };
    }

    private static bool TalkBoxAutomated(Func<string, string> t)
    {
        string[] names = ["wet", "dry", "swap", "quality", "gain", "level", "limit", "ceiling"];
        return names.Any(n => Automation.Is(t(n)));
    }

    private static double Ceiling(Func<string, string> t) => t("limit") == "on" ? ExtraEffect.NumberOf(t("ceiling"), 9) : double.NaN;

    /// <summary>
    /// The talkbox with the level of its whole voice measured by the host (the gain of <see cref="TalkBox.MatchGain"/> over the take of the modulator): exact, also
    /// with level matched. Null when the values cannot run live (a value over time).
    /// </summary>
    /// <param name="text">The block's parameters.</param>
    /// <param name="sampleRate">The rate.</param>
    /// <param name="channels">The channels.</param>
    /// <param name="voiceGain">The measured gain, or null for a silent voice (it stays as it is).</param>
    /// <param name="timing">Where the take sits in the song (its take mode: ample 3 reads and gives floats), or null.</param>
    /// <returns>The effect, or null.</returns>
    public static IStreamingEffect? TalkBoxMeasured(Func<string, string> text, int sampleRate, int channels, float? voiceGain, StreamTiming? timing = null)
    {
        ArgumentNullException.ThrowIfNull(text);
        string T(string name) => (text(name) ?? string.Empty).Trim().Trim('"');
        if (Automation.Is(T("enabled"))) return null;
        if (T("enabled") == "off") return Pass("talkbox", timing);
        if (TalkBoxAutomated(T)) return null;
        float gain = T("level") == "raw" ? 1f : voiceGain ?? 1f;
        return new TalkBoxStream(TalkBox.Settings.Of(T), sampleRate, Math.Clamp(channels, 1, 2), Ceiling(T), gain) { Floats = FloatsOf("talkbox", timing) };
    }

    /// <summary>
    /// A causal estimate of the level <see cref="TalkBox.MatchVoice"/> brings a voice to: the same rule (the median of the mean squares of the 20 ms blocks within
    /// 30 dB of the loudest, the gain at most 60 dB) over the blocks heard so far, at most the last ten seconds. It moves to its new value over 10 ms; until the
    /// first block is complete it reads the part of it that was heard. An approximation: a voice that gets louder or quieter over its take is matched by the level
    /// of its recent past, not by the level of the whole take. It allocates nothing after it is made.
    /// </summary>
    internal sealed class LevelEstimate
    {
        private const int Window = 500;   // blocks of 20 ms: ten seconds
        private readonly int block;
        private readonly double[] means = new double[Window];
        private readonly double[] sorted = new double[Window];
        private readonly float smooth;
        private int count, next, filled;
        private double sum;
        private float target = 1f;

        /// <summary>Initializes a new instance of the <see cref="LevelEstimate"/> class.</summary>
        /// <param name="rate">The sample rate.</param>
        public LevelEstimate(int rate)
        {
            block = Math.Max(1, rate / 50);
            smooth = 1f - (float)EngineMath.Exp(-1.0 / (0.01 * rate));   // an estimate, never a take: the engine's own maths (#2515)
        }

        /// <summary>Gets the gain applied to the last sample.</summary>
        public float Gain { get; private set; } = 1f;

        /// <summary>Forgets the voice (a seek).</summary>
        public void Reset()
        {
            count = next = filled = 0;
            sum = 0;
            target = Gain = 1f;
        }

        /// <summary>One sample of the voice, with the gain of the estimate.</summary>
        /// <param name="v">The sample, -1 to 1.</param>
        /// <returns>The sample brought to the estimated level.</returns>
        public float Step(float v)
        {
            sum += (double)v * v;
            if (++count == block)
            {
                means[next] = sum / block;
                next = (next + 1) % Window;
                filled = Math.Min(Window, filled + 1);
                count = 0;
                sum = 0;
                target = Target();
            }
            else if (filled == 0 && (count & 63) == 0)
            {
                target = GainOf(sum / count, sum / count);   // the first block, as far as it was heard
            }

            Gain += (target - Gain) * smooth;
            return v * Gain;
        }

        private float Target()
        {
            double loudest = 0;
            for (int i = 0; i < filled; i++) loudest = Math.Max(loudest, means[i]);
            int n = 0;
            for (int i = 0; i < filled; i++)
            {
                if (means[i] >= loudest * 1e-3) sorted[n++] = means[i];
            }

            Span<double> active = sorted.AsSpan(0, n);
            active.Sort();
            return GainOf(loudest, n == 0 ? 0 : active[n / 2]);
        }

        // MatchVoice: a silent voice keeps its level; the gain is at most 1000
        private float GainOf(double loudest, double average) =>
            loudest <= 1e-12 || average <= 0 ? Gain : (float)Math.Min(1000.0, TalkBox.TargetRms / Math.Sqrt(average));
    }

    private sealed class TalkBoxStream : IFloatKeyedStreamingEffect, IStatefulEffect
    {
        /// <summary>Gets a value indicating whether the talkbox reads and gives floats (ample 3): nothing rounded or clipped on the way out.</summary>
        public bool Floats { get; init; }

        public bool GivesFloat => Floats;

        public bool TakesFloat(bool inputFloat) => Floats;

        public void ProcessFloat(Span<float> interleaved, int frames, long takeFrame) => ProcessFloat(interleaved, default, frames, takeFrame);

        public void ProcessFloat(Span<float> interleaved, ReadOnlySpan<float> key, int frames, long takeFrame)
        {
            if (takeFrame != expected) Place(takeFrame);
            expected = takeFrame + frames;
            for (int f = 0; f < frames; f++)
            {
                int at = f * channels;
                bool heard = KeyFrames < 0 || takeFrame + f < KeyFrames;
                float left = heard && key.Length > at ? key[at] : 0, right = heard && key.Length > at + channels - 1 ? key[at + channels - 1] : left;
                float voice = (float)((left + (double)right) / 2);
                if (level is not null) voice = level.Step(voice);
                else if (gain != 1f) voice *= gain;
                if (limit is not null) voice = limit.Step(voice);
                for (int ch = 0; ch < channels; ch++)
                {
                    float carrier = interleaved[at + ch];
                    float y = settings.Swap ? Step(ch, carrier, voice) : Step(ch, voice, carrier);
                    if (machines[ch].Factor is { } factor) y *= factor;
                    interleaved[at + ch] = y;
                }

                if (fade > 0) fade--;
            }
        }

        private readonly TalkBox.Settings settings;
        private readonly int rate;
        private readonly int channels;
        private readonly float gain;
        private readonly double ceiling;
        private readonly TalkBox.Machine[] machines;
        private readonly TalkBox.VoiceLimit? limit;
        private readonly LevelEstimate? level;
        private readonly TalkBox.Machine[] before;   // the machines of the place before a jump: they speak until the ones at the new place heard enough
        private long expected = -1;
        private int fade;

        // gain: the level of the whole voice (1 for level raw), or null to estimate it as the voice comes in
        public TalkBoxStream(TalkBox.Settings settings, int rate, int channels, double ceiling, float? gain)
        {
            this.settings = settings;
            this.rate = rate;
            this.channels = channels;
            this.gain = gain ?? 1f;
            this.ceiling = ceiling;
            machines = new TalkBox.Machine[channels];
            before = new TalkBox.Machine[channels];
            for (int c = 0; c < channels; c++) (machines[c], before[c]) = (new TalkBox.Machine(rate, settings), new TalkBox.Machine(rate, settings));
            limit = double.IsNaN(ceiling) ? null : new TalkBox.VoiceLimit(rate, ceiling, settings.Exact);
            level = gain is null ? new LevelEstimate(rate) : null;
        }

        public string BlockType => "talkbox";

        // level raw or a measured level: every step is the build's; an estimated level is not
        public bool Exact => level is null;

        public int LatencyFrames => 0;

        public long KeyFrames { get; set; } = -1;

        public void Process(Span<int> interleaved, int frames) => Process(interleaved, [], frames, expected < 0 ? 0 : expected);

        public void Process(Span<int> interleaved, int frames, long takeFrame) => Process(interleaved, [], frames, takeFrame);

        public void Process(Span<int> interleaved, ReadOnlySpan<int> key, int frames, long takeFrame)
        {
            if (takeFrame != expected) Place(takeFrame);
            expected = takeFrame + frames;
            for (int f = 0; f < frames; f++)
            {
                int at = f * channels;
                bool heard = KeyFrames < 0 || takeFrame + f < KeyFrames;
                int left = heard && key.Length > at ? key[at] : 0, right = heard && key.Length > at + channels - 1 ? key[at + channels - 1] : left;
                float voice = (float)(VocoderRenderer.VoiceOf(left, right, true) / 32768.0);
                if (level is not null) voice = level.Step(voice);
                else if (gain != 1f) voice *= gain;
                if (limit is not null) voice = limit.Step(voice);
                for (int ch = 0; ch < channels; ch++)
                {
                    float carrier = interleaved[at + ch] / 32768f;
                    float y = settings.Swap ? Step(ch, carrier, voice) : Step(ch, voice, carrier);
                    if (machines[ch].Factor is { } factor) y *= factor;
                    interleaved[at + ch] = Math.Clamp((int)Math.Round(y * 32768.0), short.MinValue, short.MaxValue);
                }

                if (fade > 0) fade--;
            }
        }

        // The windows lie where the frame puts them. After a jump without a Reset (a new lap) the voice goes on: the machines change places, and the
        // ones that spoke fade out while the ones at the new place, which start empty, fill their windows.
        private void Place(long takeFrame)
        {
            if (expected >= 0)
            {
                for (int c = 0; c < channels; c++) (machines[c], before[c]) = (before[c], machines[c]);
                fade = machines[0].WarmFrames;
            }

            foreach (TalkBox.Machine m in machines)
            {
                m.Reset();
                m.PlaceAt(takeFrame);
            }
        }

        private float Step(int ch, float analysed, float speaks)
        {
            float y = machines[ch].Step(analysed, speaks);
            if (fade == 0) return y;
            float old = before[ch].Step(analysed, speaks);
            return old + ((y - old) * Math.Clamp(1f - (2f * fade / machines[ch].WarmFrames), 0f, 1f));
        }

        public void Reset()
        {
            expected = -1;
            fade = 0;
            foreach (TalkBox.Machine m in machines) m.Reset();
            limit?.Reset();
            level?.Reset();
        }

        // the analysis windows, the filters, the limit, the level estimate and the next frame (plan/pulse/segments-on-demand.md phase 3, checkpoints)
        public long[] SaveState() => StateWalk.Save(this);

        public void RestoreState(long[] state) => StateWalk.Restore(this, state);

        public override string ToString() => level is null ? "talkbox, level of the whole voice" : "talkbox, level estimated";
    }
}
