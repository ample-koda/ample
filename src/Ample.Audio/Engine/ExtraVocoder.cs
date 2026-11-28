namespace Ample.Audio.Engine;

/// <summary>
/// The vocoder: a voice (the modulator) makes another sound (the carrier, a chord or a pad) speak. Both are split into the same frequency bands by a bank of band-pass filters; the loudness
/// of the voice in every band is followed (attack and release) and sets the loudness of the carrier in that band. Consonants that have no pitch (s, f, t) are made from noise that follows the
/// highest band of the voice (sibilance), so the words stay clear. The carrier bands can be moved by semitones (formant shift: a bigger or smaller robot). The level of the result is matched to
/// the level of the carrier. Doubles and a seeded noise: the same sounds give the same bytes on the same machine.
/// </summary>
public static class Vocoder
{
    /// <summary>The settings of one vocoder.</summary>
    /// <param name="Bands">Number of bands, 4 to 40.</param>
    /// <param name="LowHz">Lowest band centre in Hz.</param>
    /// <param name="HighHz">Highest band centre in Hz.</param>
    /// <param name="AttackMs">How fast a band follows the voice getting louder.</param>
    /// <param name="ReleaseMs">How fast a band lets go when the voice gets quieter.</param>
    /// <param name="Width">Width of a band relative to the space between bands (1 is touching, 2 overlaps a lot).</param>
    /// <param name="Sibilance">How much noise follows the highest band of the voice (0 to 1).</param>
    /// <param name="ShiftSemitones">Moves the carrier bands against those of the voice.</param>
    /// <param name="Mix">0 is the carrier as it is, 1 is the vocoded sound (0 to 1).</param>
    /// <param name="GainDb">The level relative to the carrier.</param>
    public sealed record Settings(
        int Bands = 20, double LowHz = 120, double HighHz = 7500, double AttackMs = 4, double ReleaseMs = 70, double Width = 1.4, double Sibilance = 0.35,
        double ShiftSemitones = 0, double Mix = 1, double GainDb = 0)
    {
        /// <summary>The settings of a vocoder block from its parameters as the engine reads them (the block's value, else the template default).</summary>
        /// <param name="text">The parameters.</param>
        /// <returns>The settings.</returns>
        public static Settings Of(Func<string, string> text)
        {
            ArgumentNullException.ThrowIfNull(text);
            double Num(string name, double fallback) => ExtraEffect.NumberOf(text(name), fallback);
            int Number(string name, int fallback) => (int)Math.Round(Num(name, fallback));
            return new(
                Bands: Number("bands", 20), LowHz: Num("low", 120), HighHz: Num("high", 7500), AttackMs: Num("attack", 4), ReleaseMs: Num("release", 70), Width: Num("width", 140) / 100,
                Sibilance: Num("sibilance", 35) / 100, ShiftSemitones: Num("shift", 0), Mix: Num("mix", 100) / 100, GainDb: Num("gain", 0));
        }
    }

    /// <summary>Vocodes <paramref name="carrier"/> channels with the voice in <paramref name="modulator"/> (mono): returns channels as long as the longest of them.</summary>
    public static double[][] Process(double[] modulator, double[][] carrier, int rate, Settings s, ulong seed, CancellationToken cancellationToken = default)
    {
        int length = Math.Max(modulator.Length, carrier.Max(c => c.Length));
        Bank bank = new(rate, s, seed, carrier.Length);
        double[][] result = new double[carrier.Length][];
        for (int c = 0; c < carrier.Length; c++)
        {
            result[c] = new double[length];
        }

        double[] x = new double[carrier.Length], y = new double[carrier.Length];
        double[] energyOut = new double[carrier.Length], energyCarrier = new double[carrier.Length];
        for (int i = 0; i < length; i++)
        {
            if ((i & 4095) == 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
            }

            for (int c = 0; c < carrier.Length; c++)
            {
                x[c] = i < carrier[c].Length ? carrier[c][i] : 0;
            }

            bank.Step(i < modulator.Length ? modulator[i] : 0, x, y);
            for (int c = 0; c < carrier.Length; c++)
            {
                result[c][i] = y[c];
                energyOut[c] += result[c][i] * result[c][i];
                energyCarrier[c] += x[c] * x[c];
            }
        }

        // the level of the result is the level of the carrier (times the gain), mixed with the carrier itself
        for (int c = 0; c < carrier.Length; c++)
        {
            double scale = ScaleOf(energyOut[c], energyCarrier[c], s);
            for (int i = 0; i < length; i++)
            {
                result[c][i] = Final(i < carrier[c].Length ? carrier[c][i] : 0, result[c][i], scale, s);
            }
        }

        return result;
    }

    /// <summary>
    /// The scale of every carrier channel, measured as Build measures it (W29): the whole voice and carrier through the bank, the energy of the result
    /// against the energy of the carrier. The live twin needs it before its first sample (a dry pass over the inputs' takes, off the audio thread).
    /// </summary>
    /// <param name="modulator">The voice (mono).</param>
    /// <param name="carrier">The carrier channels.</param>
    /// <param name="rate">The rate.</param>
    /// <param name="s">The settings.</param>
    /// <param name="seed">The block's seed.</param>
    /// <returns>The scale of each channel.</returns>
    public static double[] Scales(double[] modulator, double[][] carrier, int rate, Settings s, ulong seed)
    {
        ArgumentNullException.ThrowIfNull(modulator);
        ArgumentNullException.ThrowIfNull(carrier);
        ArgumentNullException.ThrowIfNull(s);
        int length = Math.Max(modulator.Length, carrier.Max(c => c.Length));
        Bank bank = new(rate, s, seed, carrier.Length);
        double[] x = new double[carrier.Length], y = new double[carrier.Length];
        double[] energyOut = new double[carrier.Length], energyCarrier = new double[carrier.Length];
        for (int i = 0; i < length; i++)
        {
            for (int c = 0; c < carrier.Length; c++)
            {
                x[c] = i < carrier[c].Length ? carrier[c][i] : 0;
            }

            bank.Step(i < modulator.Length ? modulator[i] : 0, x, y);
            for (int c = 0; c < carrier.Length; c++)
            {
                energyOut[c] += y[c] * y[c];
                energyCarrier[c] += x[c] * x[c];
            }
        }

        return [.. Enumerable.Range(0, carrier.Length).Select(c => ScaleOf(energyOut[c], energyCarrier[c], s))];
    }

    /// <summary>One sample out: the carrier and the vocoded sound at the measured scale, mixed (as Build mixes them).</summary>
    /// <param name="dry">The carrier sample.</param>
    /// <param name="vocoded">The vocoded sample (the bands and the hiss).</param>
    /// <param name="scale">The scale of the channel.</param>
    /// <param name="s">The settings.</param>
    /// <returns>The sample, before rounding.</returns>
    public static double Final(double dry, double vocoded, double scale, Settings s)
    {
        ArgumentNullException.ThrowIfNull(s);
        double mix = Math.Clamp(s.Mix, 0, 1);
        return (dry * (1 - mix)) + (vocoded * scale * mix);
    }

    /// <summary>A sample of the take: rounded and clipped to 16 bits, as Build writes it.</summary>
    /// <param name="value">The sample.</param>
    /// <returns>The rounded sample.</returns>
    public static short Round(double value) => (short)Math.Clamp(Math.Round(value), short.MinValue, short.MaxValue);

    private static double ScaleOf(double energyOut, double energyCarrier, Settings s)
    {
        double gain = Math.Pow(10, Math.Clamp(s.GainDb, -36, 12) / 20);
        return energyOut > 1e-12 ? Math.Sqrt(energyCarrier / energyOut) * gain : 0;
    }

    private static (double B0, double A1, double A2) Coefficients(double centre, double q, double rate)
    {
        double w = 2 * Math.PI * Math.Min(centre, rate * 0.45) / rate, alpha = Math.Sin(w) / (2 * q), a0 = 1 + alpha;
        return (alpha / a0, -2 * Math.Cos(w) / a0, (1 - alpha) / a0);
    }

    // stage one of a band: the state is kept in the coefficient array (indexes 3 to 6: x1, x2, y1, y2)
    private static double Biquad(double[] k, double x)
    {
        double y = (k[0] * x) - (k[0] * k[4]) - (k[1] * k[5]) - (k[2] * k[6]);
        k[4] = k[3]; k[3] = x; k[6] = k[5]; k[5] = y;
        return y;
    }

    // stage two: the same coefficients, its own state
    private static double Biquad2(double[] k, double[] state, double x)
    {
        double y = (k[0] * x) - (k[0] * state[1]) - (k[1] * state[2]) - (k[2] * state[3]);
        state[1] = state[0]; state[0] = x; state[3] = state[2]; state[2] = y;
        return y;
    }

    /// <summary>
    /// The filter banks, the band followers and the noise of one vocoder, a sample at a time (one function for Build and the live twin, W29): the voice
    /// sample and the carrier samples of a frame in, the vocoded samples (before the scale and the mix) out.
    /// </summary>
    public sealed class Bank
    {
        private readonly int bands;
        private readonly double attack;
        private readonly double release;
        private readonly double sibilance;
        private readonly double hpCoefficient;
        private readonly double[] envelope;
        private readonly double[][] voiceBank;
        private readonly double[][][] carrierBank;
        private readonly double[][] voiceSecond;
        private readonly double[][][] carrierSecond;
        private readonly double[][] fresh;
        private readonly uint firstRng;
        private double sibilantEnvelope;
        private double highPassState;
        private double noiseState;
        private uint rng;

        /// <summary>Initializes a new instance of the <see cref="Bank"/> class.</summary>
        /// <param name="rate">The rate.</param>
        /// <param name="s">The settings.</param>
        /// <param name="seed">The block's seed (the noise of the consonants).</param>
        /// <param name="channels">The carrier channels.</param>
        public Bank(int rate, Settings s, ulong seed, int channels)
        {
            ArgumentNullException.ThrowIfNull(s);
            bands = Math.Clamp(s.Bands, 4, 40);
            double low = Math.Clamp(s.LowHz, 40, rate * 0.2), high = Math.Clamp(s.HighHz, low * 1.5, rate * 0.45), spacing = Math.Log2(high / low) / Math.Max(1, bands - 1);
            double octaves = Math.Max(0.1, spacing * Math.Clamp(s.Width, 0.5, 3)), q = 1 / (Math.Pow(2, octaves / 2) - Math.Pow(2, -octaves / 2));
            double[] centre = new double[bands];
            for (int b = 0; b < bands; b++)
            {
                centre[b] = low * Math.Pow(2, spacing * b);
            }

            attack = 1 - Math.Exp(-1 / (rate * Math.Max(0.1, s.AttackMs) / 1000));
            release = 1 - Math.Exp(-1 / (rate * Math.Max(1, s.ReleaseMs) / 1000));
            double shift = Math.Pow(2, Math.Clamp(s.ShiftSemitones, -24, 24) / 12);
            sibilance = Math.Clamp(s.Sibilance, 0, 1);
            envelope = new double[bands];
            // the filter banks: two cascaded band-passes per band (steeper), one set for the voice and one for every carrier channel (its bands moved by the shift)
            voiceBank = [.. Enumerable.Range(0, bands).Select(b => Coefficients(centre[b], q, rate)).Select(k => new double[] { k.B0, k.A1, k.A2, 0, 0, 0, 0, 0, 0, 0, 0 })];
            double[][] CarrierBands() =>
                [.. Enumerable.Range(0, bands).Select(b => Coefficients(centre[b] * shift, q, rate)).Select(k => new double[] { k.B0, k.A1, k.A2, 0, 0, 0, 0, 0, 0, 0, 0 })];
            carrierBank = [.. Enumerable.Range(0, channels).Select(_ => CarrierBands())];
            voiceSecond = [.. Enumerable.Range(0, bands).Select(_ => new double[4])];
            carrierSecond = [.. Enumerable.Range(0, channels).Select(_ => Enumerable.Range(0, bands).Select(_ => new double[4]).ToArray())];
            fresh = [.. voiceBank.Select(k => (double[])k.Clone())];
            firstRng = (uint)(seed ^ (seed >> 32)) | 1;
            rng = firstRng;
            hpCoefficient = Math.Exp(-2 * Math.PI * 5000 / rate);
        }

        /// <summary>Gets the carrier channels.</summary>
        public int Channels => carrierBank.Length;

        /// <summary>One frame: the voice sample and the carrier samples in, the vocoded samples out.</summary>
        /// <param name="m">The voice sample.</param>
        /// <param name="carrier">The carrier sample of each channel.</param>
        /// <param name="result">The vocoded sample of each channel.</param>
        public void Step(double m, ReadOnlySpan<double> carrier, Span<double> result)
        {
            // the voice into bands: the loudness of every band
            for (int b = 0; b < bands; b++)
            {
                double y = Biquad(voiceBank[b], m);
                y = Biquad2(voiceBank[b], voiceSecond[b], y);
                double level = Math.Abs(y);
                envelope[b] += (level > envelope[b] ? attack : release) * (level - envelope[b]);
            }

            // the part of the voice above 5 kHz (s, f, t) follows its own loudness and makes noise
            highPassState = (hpCoefficient * highPassState) + ((1 - hpCoefficient) * m);
            double hf = m - highPassState;
            sibilantEnvelope += ((Math.Abs(hf) > sibilantEnvelope ? attack : release) * (Math.Abs(hf) - sibilantEnvelope));
            noiseState = (hpCoefficient * noiseState) + ((1 - hpCoefficient) * Noise());
            double hiss = (Noise() - noiseState) * sibilantEnvelope * 4 * sibilance;
            for (int c = 0; c < carrierBank.Length; c++)
            {
                double x = carrier[c], sum = 0;
                for (int b = 0; b < bands; b++)
                {
                    double y = Biquad(carrierBank[c][b], x);
                    y = Biquad2(carrierBank[c][b], carrierSecond[c][b], y);
                    sum += y * envelope[b];
                }

                result[c] = sum + hiss;
            }
        }

        /// <summary>Moves the noise of the consonants to where it is at a frame (two draws a frame from the seed), from the state after <see cref="Reset"/>.</summary>
        /// <param name="frame">The frame.</param>
        public void SkipNoise(long frame)
        {
            // a jump of the linear congruence: x -> a x + c applied 2 x frame times, by squaring
            ulong n = 2 * (ulong)Math.Max(0, frame);
            uint a = 1103515245u, c = 12345u, mul = 1, add = 0;
            while (n > 0)
            {
                if ((n & 1) != 0)
                {
                    mul *= a;
                    add = (add * a) + c;
                }

                c = (a + 1) * c;
                a *= a;
                n >>= 1;
            }

            rng = (mul * firstRng) + add;
        }

        /// <summary>Back to the state before the first frame (the noise starts again from the seed).</summary>
        public void Reset()
        {
            for (int b = 0; b < bands; b++)
            {
                Array.Copy(fresh[b], voiceBank[b], fresh[b].Length);
                Array.Clear(voiceSecond[b]);
                envelope[b] = 0;
            }

            for (int c = 0; c < carrierBank.Length; c++)
            {
                for (int b = 0; b < bands; b++)
                {
                    Array.Clear(carrierBank[c][b], 3, carrierBank[c][b].Length - 3);
                    Array.Clear(carrierSecond[c][b]);
                }
            }

            sibilantEnvelope = 0;
            highPassState = 0;
            noiseState = 0;
            rng = firstRng;
        }

        private double Noise()
        {
            rng = (rng * 1103515245u) + 12345u;
            return (((rng >> 16) & 0x7FFF) / 16384.0) - 1;
        }
    }
}

/// <summary>The vocoder block: the voice on its modulator input makes the sound on its carrier input speak.</summary>
internal sealed class VocoderRenderer : ExtraEffect
{
    public override string BlockType => "vocoder";

    public override string Version => "1";

    /// <summary>The voice of a vocoder as one channel: the two sides of a stereo voice averaged, as Build hears it.</summary>
    /// <param name="left">The left side.</param>
    /// <param name="right">The right side.</param>
    /// <param name="stereo">Whether the voice is stereo.</param>
    /// <returns>The sample.</returns>
    internal static double VoiceOf(int left, int right, bool stereo) => stereo ? (left + (double)right) / 2 : left;

    protected override IReadOnlyList<RenderOutput> Process(RenderRequest r, CancellationToken cancellationToken)
    {
        if (!r.Inputs.TryGetValue("modulator", out byte[]? voiceBytes) || !r.Inputs.TryGetValue("carrier", out byte[]? carrierBytes))
        {
            throw new Ample.Core.Abstractions.AmpleException("AMP5398", "A vocoder needs a voice on its modulator input and a sound on its carrier input.");
        }

        (StereoBuffer voice, int rate) = ChannelAudio.Decode(voiceBytes);
        (StereoBuffer carrier, int carrierRate) = ChannelAudio.Decode(carrierBytes);
        if (carrierRate != rate)
        {
            throw new Ample.Core.Abstractions.AmpleException("AMP5398", "The voice and the carrier of a vocoder must have the same sample rate.");
        }

        bool stereo = ChannelAudio.IsStereo(carrierBytes);
        double[] mono = new double[voice.Left.Length];
        bool voiceStereo = ChannelAudio.IsStereo(voiceBytes);
        for (int i = 0; i < mono.Length; i++)
        {
            mono[i] = VoiceOf(voice.Left[i], voice.Right[i], voiceStereo);
        }

        double[][] channels = stereo ? [[.. carrier.Left.Select(v => (double)v)], [.. carrier.Right.Select(v => (double)v)]] : [[.. carrier.Left.Select(v => (double)v)]];
        double[][] made = Vocoder.Process(mono, channels, rate, Vocoder.Settings.Of(name => Text(r, name)), r.Seed, cancellationToken);
        short[][] clipped = [.. made.Select(c => c.Select(Vocoder.Round).ToArray())];
        return Out(Encode(clipped[0], stereo ? clipped[1] : clipped[0], rate, stereo));
    }
}
