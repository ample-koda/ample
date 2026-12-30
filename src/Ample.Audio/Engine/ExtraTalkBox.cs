namespace Ample.Audio.Engine;

/// <summary>
/// The talkbox: a voice (the modulator) makes another sound (the carrier, a synth lead) speak. A C# translation of <c>plugins/mdaTalkBox.cpp</c> of mda-vst2 (MIT, Paul Kellett
/// and Elk Audio OS, see docs/third-party-credits.md): the voice is analysed in 50 % overlapping Hann windows by linear prediction (autocorrelation and the Durbin recursion, a 6 dB
/// per octave pre-emphasis first), and the carrier runs through the lattice filter those coefficients describe. Floats and the same order of operations as the original, so the
/// same sounds give the same bytes on the same machine. The result lags the voice by one window (about 16 ms), as in the original.
/// </summary>
public static class TalkBox
{
    private const int BufMax = 1600;
    private const int OrdMax = 50;
    private const float TwoPi = 6.28318530717958647692528676655901f;

    /// <summary>The settings of one talkbox.</summary>
    /// <param name="WetPercent">The level of the speaking carrier, 0 to 400, linear in amplitude: 100 is the gain 0.125 that the original has at its default (the original squares its knob; this does not).</param>
    /// <param name="DryPercent">The level of the voice itself, 0 to 400, linear in amplitude: 100 is the gain 0.5.</param>
    /// <param name="Swap">Whether the two inputs change roles: the carrier input is analysed as the voice, the modulator input is the excitation.</param>
    /// <param name="GainDb">The gain of the result in dB.</param>
    /// <param name="QualityPercent">The order of the prediction filter, 0 to 100: from 0.1 ms to 0.5 ms of the sample rate (4 to 22 at 44100 Hz).</param>
    /// <param name="Exact">Whether the block's maths are the engine's own (math exact, #2515); false is the platform's (ample-legacy-v0.2.2).</param>
    public sealed record Settings(double WetPercent = 100, double DryPercent = 0, bool Swap = false, double QualityPercent = 100, double GainDb = 0, bool Exact = false)
    {
        /// <summary>The settings of a talkbox block from its parameters as the engine reads them (the block's value, else the template default).</summary>
        /// <param name="text">The parameters.</param>
        /// <returns>The settings.</returns>
        public static Settings Of(Func<string, string> text)
        {
            ArgumentNullException.ThrowIfNull(text);
            double Num(string name, double fallback) => ExtraEffect.NumberOf(text(name), fallback);
            return new(
                Num("wet", 100), Num("dry", 0), string.Equals(text("swap").Trim().Trim('"'), "on", StringComparison.Ordinal), Num("quality", 100), Num("gain", 0),
                Ample.Language.MathReading.IsExactWord(text("math")));
        }
    }

    /// <summary>Runs the talkbox over one carrier channel.</summary>
    /// <param name="voice">The voice (the modulator), samples in -1 to 1; shorter than the carrier is padded with silence.</param>
    /// <param name="carrier">The carrier, samples in -1 to 1.</param>
    /// <param name="rate">The sample rate in Hz (the original clamps it to 8000 to 96000 for its window).</param>
    /// <param name="settings">The settings.</param>
    /// <returns>The result, as long as the carrier.</returns>
    public static float[] Process(float[] voice, float[] carrier, int rate, Settings settings)
    {
        ArgumentNullException.ThrowIfNull(voice);
        ArgumentNullException.ThrowIfNull(carrier);
        ArgumentNullException.ThrowIfNull(settings);

        Machine machine = new(rate, settings);
        float[] inOne = settings.Swap ? carrier : voice, inTwo = settings.Swap ? voice : carrier;
        float[] result = new float[carrier.Length];
        for (int s = 0; s < result.Length; s++)
        {
            result[s] = machine.Step(s < inOne.Length ? inOne[s] : 0f, s < inTwo.Length ? inTwo[s] : 0f);
        }

        if (machine.Factor is { } factor)
        {
            for (int i = 0; i < result.Length; i++)
            {
                result[i] *= factor;
            }
        }

        return result;
    }

    /// <summary>
    /// The talkbox one sample at a time, with the state of the original (the two half-overlapping windows, the pre-emphasis, the lattice): <see cref="Process"/>
    /// runs it over a whole channel and the live twin a buffer at a time, so both give the same floats. It allocates nothing after it is made.
    /// </summary>
    public sealed class Machine
    {
        private const float H0 = 0.3f, H1 = 0.77f;
        private readonly int n, order;
        private readonly float wet, dry;
        private readonly float[] window = new float[BufMax];
        private readonly float[] buf0 = new float[BufMax], buf1 = new float[BufMax], car0 = new float[BufMax], car1 = new float[BufMax];
        private readonly float[] z = new float[OrdMax], r = new float[OrdMax], k = new float[OrdMax], a = new float[OrdMax], at = new float[OrdMax];
        private int p0, p1, kk;
        private float e, fx, d0, d1, d2, d3, d4, u0, u1, u2, u3, u4;

        /// <summary>Initializes a new instance of the <see cref="Machine"/> class.</summary>
        /// <param name="rate">The sample rate in Hz (the original clamps it to 8000 to 96000 for its window).</param>
        /// <param name="settings">The settings.</param>
        public Machine(int rate, Settings settings)
        {
            ArgumentNullException.ThrowIfNull(settings);
            SampleMath m = settings.Exact ? SampleMath.Precise : SampleMath.Legacy;
            float fs = Math.Clamp(rate, 8000, 96000);
            float quality = (float)Math.Clamp(settings.QualityPercent, 0, 100) / 100f;
            n = Math.Min((int)(0.01633f * fs), BufMax);
            order = Math.Min((int)((0.0001f + (0.0004f * quality)) * fs), OrdMax - 1);
            // linear in amplitude: 100 % is the gain the original has at its default (wet 0.125, dry 0.5), 200 % twice that
            wet = 0.125f * (float)Math.Clamp(settings.WetPercent, 0, 400) / 100f;
            dry = 0.5f * (float)Math.Clamp(settings.DryPercent, 0, 400) / 100f;
            Factor = settings.GainDb != 0 ? (float)m.Pow(10, Math.Clamp(settings.GainDb, -60, 36) / 20) : null;
            float dp = TwoPi / n, ph = 0f;
            for (int i = 0; i < n; i++)
            {
                window[i] = 0.5f - (0.5f * (float)m.Cos(ph));
                ph += dp;
            }

            Reset();
        }

        /// <summary>Gets the factor of the gain the result is multiplied by after <see cref="Step"/>, or null for 0 dB.</summary>
        public float? Factor { get; }

        /// <summary>Forgets what was heard (the start of a take).</summary>
        public void Reset()
        {
            Array.Clear(buf0);
            Array.Clear(buf1);
            Array.Clear(car0);
            Array.Clear(car1);
            p0 = 0;
            p1 = n / 2;
            kk = 0;
            e = fx = d0 = d1 = d2 = d3 = d4 = u0 = u1 = u2 = u3 = u4 = 0f;
        }

        /// <summary>Puts an empty machine where its windows are after <paramref name="frame"/> frames (it works on every second frame).</summary>
        /// <param name="frame">The frame of the take that comes next.</param>
        public void PlaceAt(long frame)
        {
            kk = (int)(frame & 1);
            p0 = (int)(frame / 2 % n);
            p1 = (int)(((frame / 2) + (n / 2)) % n);
        }

        /// <summary>Gets the frames of two windows: what an empty machine needs to hear before it speaks as one that heard everything.</summary>
        public int WarmFrames => 4 * n;

        /// <summary>One sample: <paramref name="o"/> is analysed (the voice), <paramref name="x"/> speaks (the carrier). Before the gain.</summary>
        /// <param name="o">The analysed sample, -1 to 1.</param>
        /// <param name="x">The excitation sample, -1 to 1.</param>
        /// <returns>The result.</returns>
        public float Step(float o, float x)
        {
            float dr = o;

            float p = d0 + (H0 * x); d0 = d1; d1 = x - (H0 * p);
            float q = d2 + (H1 * d4); d2 = d3; d3 = d4 - (H1 * q);
            d4 = x;
            x = p + q;

            if (kk++ != 0)
            {
                kk = 0;
                car0[p0] = car1[p1] = x;
                x = o - e; e = o;

                float w = window[p0];
                fx = buf0[p0] * w; buf0[p0] = x * w;
                if (++p0 >= n) { Lpc(buf0, car0); p0 = 0; }

                w = 1f - w;
                fx += buf1[p1] * w; buf1[p1] = x * w;
                if (++p1 >= n) { Lpc(buf1, car1); p1 = 0; }
            }

            p = u0 + (H0 * fx); u0 = u1; u1 = fx - (H0 * p);
            q = u2 + (H1 * u4); u2 = u3; u3 = u4 - (H1 * q);
            u4 = fx;
            x = p + q;

            return (wet * x) + (dry * dr);
        }

        // the scratch is cleared as the original's fresh arrays are
        private void Lpc(float[] buf, float[] car)
        {
            Array.Clear(z);
            Array.Clear(r);
            Array.Clear(k);
            int o = order, nn = n;
            for (int j = 0; j <= o; j++, nn--)
            {
                float sum = 0f;
                for (int i = 0; i < nn; i++)
                {
                    sum += buf[i] * buf[i + j];
                }

                r[j] = sum;
            }

            r[0] *= 1.001f;
            if (r[0] < 0.00001f)
            {
                Array.Clear(buf, 0, n);
                return;
            }

            float g = Durbin(o);
            for (int i = 0; i <= o; i++)
            {
                k[i] = Math.Clamp(k[i], -0.995f, 0.995f);
            }

            for (int i = 0; i < n; i++)
            {
                float x = g * car[i];
                for (int j = o; j > 0; j--)
                {
                    x -= k[j] * z[j - 1];
                    z[j] = z[j - 1] + (k[j] * x);
                }

                buf[i] = z[0] = x;
            }
        }

        private float Durbin(int p)
        {
            Array.Clear(a);
            Array.Clear(at);
            float err = r[0];
            for (int i = 1; i <= p; i++)
            {
                k[i] = -r[i];
                for (int j = 1; j < i; j++)
                {
                    at[j] = a[j];
                    k[i] -= a[j] * r[i - j];
                }

                if (Math.Abs(err) < 1.0e-20f)
                {
                    err = 0f;
                    break;
                }

                k[i] /= err;
                a[i] = k[i];
                for (int j = 1; j < i; j++)
                {
                    a[j] = at[j] + (k[i] * at[i - j]);
                }

                err *= 1f - (k[i] * k[i]);
            }

            if (err < 1.0e-20f)
            {
                err = 0f;
            }

            return (float)Math.Sqrt(err);
        }
    }

    /// <summary>The average level the voice is brought to by <see cref="MatchVoice"/> (RMS, 0.1 is -20 dBFS).</summary>
    public const float TargetRms = 0.1f;

    /// <summary>
    /// Brings the voice to a fixed average level, so that a quiet and a loud recording of the same words give the same result: the average is the median of the mean squares of the 20 ms blocks that
    /// are within 30 dB of the loudest block (pauses do not count, one burst does not set the level). The gain is at most 60 dB; a silent voice stays as it is.
    /// </summary>
    /// <param name="voice">The voice, samples in -1 to 1.</param>
    /// <param name="rate">The sample rate in Hz.</param>
    /// <returns>A new array.</returns>
    public static float[] MatchVoice(float[] voice, int rate)
    {
        ArgumentNullException.ThrowIfNull(voice);
        if (MatchGain(voice, rate) is not { } gain)
        {
            return [.. voice];
        }

        return [.. voice.Select(v => v * gain)];
    }

    /// <summary>
    /// The gain <see cref="MatchVoice"/> gives the whole voice, or null for a silent voice (it stays as it is). A host that has the whole voice (the take of
    /// the modulator) gives it to the live twin, which then plays the build's level exactly.
    /// </summary>
    /// <param name="voice">The voice, samples in -1 to 1.</param>
    /// <param name="rate">The sample rate in Hz.</param>
    /// <returns>The gain, or null.</returns>
    public static float? MatchGain(ReadOnlySpan<float> voice, int rate)
    {
        int block = Math.Max(1, rate / 50);
        List<double> means = [];
        for (int from = 0; from < voice.Length; from += block)
        {
            double sum = 0;
            int end = Math.Min(voice.Length, from + block);
            for (int i = from; i < end; i++)
            {
                sum += (double)voice[i] * voice[i];
            }

            means.Add(sum / (end - from));
        }

        double loudest = means.Count == 0 ? 0 : means.Max();
        if (loudest <= 1e-12)
        {
            return null;
        }

        double[] active = [.. means.Where(m => m >= loudest * 1e-3).Order()];
        double average = active[active.Length / 2];   // the median: one burst does not set the level
        return (float)Math.Min(1000.0, TargetRms / Math.Sqrt(average));
    }

    /// <summary>
    /// Keeps the peaks of the voice (a plosive) from going far above the words: a gain that drops at once when a sample is above the ceiling and comes back over 30 ms.
    /// </summary>
    /// <param name="voice">The voice, samples in -1 to 1.</param>
    /// <param name="rate">The sample rate in Hz.</param>
    /// <param name="ceilingDb">The ceiling in dB above <see cref="TargetRms"/>.</param>
    /// <param name="exact">Whether the block's maths are the engine's own (math exact, #2515).</param>
    /// <returns>A new array.</returns>
    public static float[] LimitVoice(float[] voice, int rate, double ceilingDb, bool exact)
    {
        ArgumentNullException.ThrowIfNull(voice);
        VoiceLimit limit = new(rate, ceilingDb, exact);
        float[] result = new float[voice.Length];
        for (int i = 0; i < voice.Length; i++)
        {
            result[i] = limit.Step(voice[i]);
        }

        return result;
    }

    /// <summary>The limit of <see cref="LimitVoice"/> one sample at a time (it looks at no sample ahead, so the live twin runs the same steps).</summary>
    public sealed class VoiceLimit
    {
        private readonly float ceiling, back;
        private float gain = 1f;

        /// <summary>Initializes a new instance of the <see cref="VoiceLimit"/> class.</summary>
        /// <param name="rate">The sample rate in Hz.</param>
        /// <param name="ceilingDb">The ceiling in dB above <see cref="TargetRms"/>.</param>
        /// <param name="exact">Whether the block's maths are the engine's own (math exact, #2515).</param>
        public VoiceLimit(int rate, double ceilingDb, bool exact)
        {
            SampleMath m = exact ? SampleMath.Precise : SampleMath.Legacy;
            ceiling = TargetRms * (float)m.Pow(10, ceilingDb / 20);
            back = 1f - (float)m.Exp(-1.0 / (0.03 * rate));
        }

        /// <summary>Forgets the gain (the start of a take).</summary>
        public void Reset() => gain = 1f;

        /// <summary>One sample of the voice.</summary>
        /// <param name="v">The sample.</param>
        /// <returns>The limited sample.</returns>
        public float Step(float v)
        {
            float a = Math.Abs(v);
            float want = a > ceiling ? ceiling / a : 1f;
            gain = want < gain ? want : gain + ((want - gain) * back);
            return v * gain;
        }
    }
}

/// <summary>The talkbox block: its carrier on the audio input, its voice on the modulator input.</summary>
internal sealed class TalkBoxRenderer : ExtraEffect
{
    public override string BlockType => "talkbox";

    public override string Version => "3";

    protected override bool HasFloatPath => true;

    /// <inheritdoc />
    protected override IReadOnlyList<RenderOutput> ProcessFloat(RenderRequest r, CancellationToken cancellationToken)
    {
        if (!r.Inputs.TryGetValue("modulator", out byte[]? voiceBytes) || !r.Inputs.TryGetValue("in", out byte[]? carrierBytes))
        {
            throw new Ample.Core.Abstractions.AmpleException("AMP5482", "A talkbox needs a voice on its modulator input and a sound on its audio input.");
        }

        (float[] voiceLeft, float[] voiceRight, bool voiceStereo, int rate) = FloatTake.Decode(voiceBytes);
        (float[] carrierLeft, float[] carrierRight, bool stereo, int carrierRate) = FloatTake.Decode(carrierBytes);
        if (carrierRate != rate)
        {
            throw new Ample.Core.Abstractions.AmpleException("AMP5482", "The voice and the carrier of a talkbox must have the same sample rate.");
        }

        // the same steps as Process on float takes: the voice is the mean of its channels, nothing is rounded or clipped on the way out
        float[] mono = new float[voiceLeft.Length];
        for (int i = 0; i < mono.Length; i++)
        {
            mono[i] = (float)(voiceStereo ? ((double)voiceLeft[i] + voiceRight[i]) / 2 : voiceLeft[i]);
        }

        if (Text(r, "level") != "raw") mono = TalkBox.MatchVoice(mono, rate);
        bool exact = SampleMath.Of(r).Exact;
        if (Text(r, "limit") == "on") mono = TalkBox.LimitVoice(mono, rate, Num(r, "ceiling", 9), exact);
        TalkBox.Settings settings = TalkBox.Settings.Of(name => Text(r, name)) with { Exact = exact };
        float[] left = TalkBox.Process(mono, carrierLeft, rate, settings);
        float[] right = stereo ? TalkBox.Process(mono, carrierRight, rate, settings) : left;
        return Out(EncodeFloat(left, right, rate, stereo));
    }

    protected override IReadOnlyList<RenderOutput> Process(RenderRequest r, CancellationToken cancellationToken)
    {
        if (!r.Inputs.TryGetValue("modulator", out byte[]? voiceBytes) || !r.Inputs.TryGetValue("in", out byte[]? carrierBytes))
        {
            throw new Ample.Core.Abstractions.AmpleException("AMP5482", "A talkbox needs a voice on its modulator input and a sound on its audio input.");
        }

        (StereoBuffer voice, int rate) = ChannelAudio.Decode(voiceBytes);
        (StereoBuffer carrier, int carrierRate) = ChannelAudio.Decode(carrierBytes);
        if (carrierRate != rate)
        {
            throw new Ample.Core.Abstractions.AmpleException("AMP5482", "The voice and the carrier of a talkbox must have the same sample rate.");
        }

        bool stereo = ChannelAudio.IsStereo(carrierBytes), voiceStereo = ChannelAudio.IsStereo(voiceBytes);
        float[] mono = new float[voice.Left.Length];
        for (int i = 0; i < mono.Length; i++)
        {
            mono[i] = (float)(VocoderRenderer.VoiceOf(voice.Left[i], voice.Right[i], voiceStereo) / 32768.0);
        }

        if (Text(r, "level") != "raw") mono = TalkBox.MatchVoice(mono, rate);
        bool exact = SampleMath.Of(r).Exact;
        if (Text(r, "limit") == "on") mono = TalkBox.LimitVoice(mono, rate, Num(r, "ceiling", 9), exact);
        TalkBox.Settings settings = TalkBox.Settings.Of(name => Text(r, name)) with { Exact = exact };
        short[] Run(short[] channel) => [.. TalkBox.Process(mono, [.. channel.Select(v => v / 32768f)], rate, settings).Select(v => (short)Math.Clamp((int)Math.Round(v * 32768.0), short.MinValue, short.MaxValue))];
        short[] left = Run(carrier.Left);
        short[] right = stereo ? Run(carrier.Right) : left;
        return Out(Encode(left, right, rate, stereo));
    }
}
