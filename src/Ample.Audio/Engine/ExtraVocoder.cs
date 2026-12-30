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
    /// <param name="Curves">The parameters that follow curves (curves step 7), or null.</param>
    /// <param name="Exact">Whether the block's maths are the engine's own (math exact, #2515); false is the platform's (ample-legacy-v0.2.2).</param>
    public sealed record Settings(
        int Bands = 20, double LowHz = 120, double HighHz = 7500, double AttackMs = 4, double ReleaseMs = 70, double Width = 1.4, double Sibilance = 0.35,
        double ShiftSemitones = 0, double Mix = 1, double GainDb = 0, VocoderCurves? Curves = null, bool Exact = false)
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
                Sibilance: Num("sibilance", 35) / 100, ShiftSemitones: Num("shift", 0), Mix: Num("mix", 100) / 100, GainDb: Num("gain", 0),
                Exact: Ample.Language.MathReading.IsExactWord(text("math")));
        }
    }

    /// <summary>
    /// The parameters of a vocoder that follow curves (curves step 7), one value per sample in the unit of the song (Hz, percent, semitones, dB), or null for the fixed
    /// value: low, high, width and shift retune the bands every <see cref="CurveBlock"/> samples (their state is kept), sibilance, mix and gain follow every sample.
    /// </summary>
    public sealed record VocoderCurves(double[]? Low, double[]? High, double[]? Width, double[]? Sibilance, double[]? Shift, double[]? Mix, double[]? Gain)
    {
        /// <summary>The parameters that may follow a curve, with their range.</summary>
        internal static readonly (string Name, double Min, double Max)[] Ranges =
            [("low", 40, 2000), ("high", 1000, 16000), ("width", 50, 300), ("sibilance", 0, 100), ("shift", -24, 24), ("mix", 0, 100), ("gain", -36, 12)];

        /// <summary>The curves of a block, one value per sample of its take, or null when nothing in it moves.</summary>
        /// <param name="text">The parameters.</param>
        /// <param name="samplesPerBar">The samples of a bar.</param>
        /// <param name="rate">The rate.</param>
        /// <param name="firstBar">The bar the take starts at.</param>
        /// <param name="length">The samples of the take.</param>
        /// <returns>The curves, or null.</returns>
        internal static VocoderCurves? Of(Func<string, string> text, int samplesPerBar, int rate, int firstBar, int length)
        {
            double[]?[] c = [.. Ranges.Select(p => CurveReader.PerSample(text(p.Name), samplesPerBar, rate, firstBar, length, p.Min, p.Max))];
            return c.All(v => v is null) ? null : new VocoderCurves(c[0], c[1], c[2], c[3], c[4], c[5], c[6]);
        }

        // puts the bank at a sample: the bands every CurveBlock samples, the hiss every sample
        internal void Move(Bank bank, int rate, int i, Settings s)
        {
            if (Retunes && i % CurveBlock == 0)
            {
                bank.Tune(rate, At(Low, i, s.LowHz), At(High, i, s.HighHz), At(Width, i, s.Width * 100) / 100, At(Shift, i, s.ShiftSemitones));
            }

            if (Sibilance is not null) bank.Sibilance = Math.Clamp(At(Sibilance, i, s.Sibilance * 100) / 100, 0, 1);
        }

        /// <summary>Gets whether a curve moves the bands (and not only the levels).</summary>
        public bool Retunes => Low is not null || High is not null || Width is not null || Shift is not null;
    }

    /// <summary>How many samples share one tuning of the bands when low, high, width or shift follow curves.</summary>
    public const int CurveBlock = 32;

    // the maths of the settings' block (#2515)
    private static SampleMath MathOf(Settings s) => s.Exact ? SampleMath.Precise : SampleMath.Legacy;

    private static double At(double[]? curve, int i, double fixedValue) => curve is null ? fixedValue : curve[Math.Min(i, curve.Length - 1)];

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

            s.Curves?.Move(bank, rate, i, s);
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
            if (s.Curves is { } curves && (curves.Mix is not null || curves.Gain is not null))
            {
                // curves step 7: the mix and the gain per sample (the scale is measured at 0 dB, the gain of the sample is put on it)
                double unit = ScaleOf(energyOut[c], energyCarrier[c], s with { GainDb = 0 });
                for (int i = 0; i < length; i++)
                {
                    double mix = Math.Clamp(At(curves.Mix, i, s.Mix * 100) / 100, 0, 1), gain = GainOf(At(curves.Gain, i, s.GainDb), s);
                    double dry = i < carrier[c].Length ? carrier[c][i] : 0;
                    double scaled = unit * gain;   // the same product as ScaleOf, so a constant curve gives the fixed sound to the bit
                    result[c][i] = (dry * (1 - mix)) + (result[c][i] * scaled * mix);
                }

                continue;
            }

            double scale = ScaleOf(energyOut[c], energyCarrier[c], s);
            for (int i = 0; i < length; i++)
            {
                result[c][i] = Final(i < carrier[c].Length ? carrier[c][i] : 0, result[c][i], scale, s);
            }
        }

        return result;
    }

    /// <summary>Where the soft limit starts: a sample at or below it is not touched.</summary>
    internal const double LimitKnee = 0.95;

    /// <summary>Bends a sample above the knee softly towards full scale (it never reaches it), so a peak of the matched level
    /// (a voice of only s sounds can peak far above the carrier) does not clip. Divisions only, the same bytes on every machine.</summary>
    /// <param name="x">The sample.</param>
    /// <returns>The sample, bent above the knee.</returns>
    public static double SoftLimit(double x)
    {
        double a = Math.Abs(x);
        if (a <= LimitKnee) return x;
        double over = a - LimitKnee, room = 1 - LimitKnee;
        return Math.Sign(x) * (LimitKnee + (room * over / (room + over)));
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

            s.Curves?.Move(bank, rate, i, s);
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

    /// <summary>A sample of the 16-bit scale through the soft limit, then rounded: what the take keeps.</summary>
    /// <param name="value">The sample, in the 16-bit scale.</param>
    /// <returns>The 16-bit sample.</returns>
    public static short Limited(double value) => Round(LimitedD(value));

    /// <summary>The soft limit of <see cref="Limited"/> without the rounding (ample 3).</summary>
    /// <param name="value">The sample, in the 16-bit scale.</param>
    /// <returns>The limited sample, in the 16-bit scale.</returns>
    public static double LimitedD(double value) => short.MaxValue * SoftLimit(value / short.MaxValue);

    internal static double ScaleOf(double energyOut, double energyCarrier, Settings s)
    {
        double gain = GainOf(s.GainDb, s);
        return energyOut > 1e-12 ? Math.Sqrt(energyCarrier / energyOut) * gain : 0;
    }

    /// <summary>A level in dB as the factor a vocoder puts on its scale.</summary>
    /// <param name="db">The level.</param>
    /// <param name="s">The settings (their maths).</param>
    /// <returns>The factor.</returns>
    internal static double GainOf(double db, Settings s) => MathOf(s).Pow(10, Math.Clamp(db, -36, 12) / 20);

    private static (double B0, double A1, double A2) Coefficients(double centre, double q, double rate, SampleMath m)
    {
        double w = 2 * Math.PI * Math.Min(centre, rate * 0.45) / rate, alpha = m.Sin(w) / (2 * q), a0 = 1 + alpha;
        return (alpha / a0, -2 * m.Cos(w) / a0, (1 - alpha) / a0);
    }

    // stage one of a band: the state is kept in the coefficient array (indexes 3 to 6: x1, x2, y1, y2)
    private static double Biquad(double[] k, double x)
    {
        double y = Vanishing.Settled((k[0] * x) - (k[0] * k[4]) - (k[1] * k[5]) - (k[2] * k[6]));
        k[4] = k[3]; k[3] = x; k[6] = k[5]; k[5] = y;
        return y;
    }

    /// <summary>How loud the noise of the s and t sounds is against the voice level of the band above 5 kHz, at sibilance 100 %.</summary>
    internal const double HissGain = 1;

    /// <summary>The time of each of the two smoothing stages of the unvoiced detector, in ms (a stage at 8 ms takes a pitch of 125 Hz down by some 16 dB).</summary>
    internal const double UnvoicedMs = 8;

    /// <summary>The share of the voice's power above 5 kHz where the noise starts to open (a voiced vowel stays far under it).</summary>
    internal const double UnvoicedFrom = 0.05;

    /// <summary>The share of the voice's power above 5 kHz where the noise is fully open (an s).</summary>
    internal const double UnvoicedFull = 0.25;

    // stage two: the same coefficients, its own state
    private static double Biquad2(double[] k, double[] state, double x)
    {
        double y = Vanishing.Settled((k[0] * x) - (k[0] * state[1]) - (k[1] * state[2]) - (k[2] * state[3]));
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
        private readonly double[] highPass;
        private readonly double[] voiceHigh = new double[8];
        private readonly double[] noiseHigh = new double[8];
        private readonly double[] envelope;
        private readonly double[] carrierLevel;
        private readonly double[][] voiceBank;
        private readonly double[][][] carrierBank;
        private readonly double[][] voiceSecond;
        private readonly double[][][] carrierSecond;
        private readonly double[][] fresh;
        private readonly uint firstRng;
        private readonly double smooth;
        private readonly SampleMath m;
        private double highPower1;
        private double highPower;
        private double fullPower1;
        private double fullPower;
        private uint rng;

        /// <summary>Initializes a new instance of the <see cref="Bank"/> class.</summary>
        /// <param name="rate">The rate.</param>
        /// <param name="s">The settings.</param>
        /// <param name="seed">The block's seed (the noise of the consonants).</param>
        /// <param name="channels">The carrier channels.</param>
        public Bank(int rate, Settings s, ulong seed, int channels)
        {
            ArgumentNullException.ThrowIfNull(s);
            m = MathOf(s);
            bands = Math.Clamp(s.Bands, 4, 40);
            double low = Math.Clamp(s.LowHz, 40, rate * 0.2), high = Math.Clamp(s.HighHz, low * 1.5, rate * 0.45), spacing = m.Log2(high / low) / Math.Max(1, bands - 1);
            double octaves = Math.Max(0.1, spacing * Math.Clamp(s.Width, 0.5, 3)), q = 1 / (m.Pow(2, octaves / 2) - m.Pow(2, -octaves / 2));
            double[] centre = new double[bands];
            for (int b = 0; b < bands; b++)
            {
                centre[b] = low * m.Pow(2, spacing * b);
            }

            attack = 1 - m.Exp(-1 / (rate * Math.Max(0.1, s.AttackMs) / 1000));
            release = 1 - m.Exp(-1 / (rate * Math.Max(1, s.ReleaseMs) / 1000));
            smooth = 1 - m.Exp(-1 / (rate * UnvoicedMs / 1000));
            double shift = m.Pow(2, Math.Clamp(s.ShiftSemitones, -24, 24) / 12);
            Sibilance = Math.Clamp(s.Sibilance, 0, 1);
            envelope = new double[bands];
            carrierLevel = new double[channels];
            // the filter banks: two cascaded band-passes per band (steeper), one set for the voice and one for every carrier channel (its bands moved by the shift)
            voiceBank = [.. Enumerable.Range(0, bands).Select(b => Coefficients(centre[b], q, rate, m)).Select(k => new double[] { k.B0, k.A1, k.A2, 0, 0, 0, 0, 0, 0, 0, 0 })];
            double[][] CarrierBands() =>
                [.. Enumerable.Range(0, bands).Select(b => Coefficients(centre[b] * shift, q, rate, m)).Select(k => new double[] { k.B0, k.A1, k.A2, 0, 0, 0, 0, 0, 0, 0, 0 })];
            carrierBank = [.. Enumerable.Range(0, channels).Select(_ => CarrierBands())];
            voiceSecond = [.. Enumerable.Range(0, bands).Select(_ => new double[4])];
            carrierSecond = [.. Enumerable.Range(0, channels).Select(_ => Enumerable.Range(0, bands).Select(_ => new double[4]).ToArray())];
            fresh = [.. voiceBank.Select(k => (double[])k.Clone())];
            firstRng = (uint)(seed ^ (seed >> 32)) | 1;
            rng = firstRng;
            highPass = HighPass(Math.Min(5000, rate * 0.45), rate, m);
        }

        /// <summary>Gets the carrier channels.</summary>
        public int Channels => carrierBank.Length;

        /// <summary>Gets or sets how much noise follows the highest band of the voice, 0 to 1 (a curve sets it every sample, curves step 7).</summary>
        public double Sibilance { get; set; }

        /// <summary>
        /// Tunes the bands again (curves step 7): the centres from low to high, the width and the shift of the carrier, as the constructor works them out; the state of
        /// every band is kept, so a moving band does not click.
        /// </summary>
        /// <param name="rate">The rate.</param>
        /// <param name="lowHz">The lowest band centre.</param>
        /// <param name="highHz">The highest band centre.</param>
        /// <param name="width">The width (1 is touching).</param>
        /// <param name="shiftSemitones">The shift of the carrier bands.</param>
        public void Tune(int rate, double lowHz, double highHz, double width, double shiftSemitones)
        {
            double low = Math.Clamp(lowHz, 40, rate * 0.2), high = Math.Clamp(highHz, low * 1.5, rate * 0.45), spacing = m.Log2(high / low) / Math.Max(1, bands - 1);
            double octaves = Math.Max(0.1, spacing * Math.Clamp(width, 0.5, 3)), q = 1 / (m.Pow(2, octaves / 2) - m.Pow(2, -octaves / 2));
            double shift = m.Pow(2, Math.Clamp(shiftSemitones, -24, 24) / 12);
            for (int b = 0; b < bands; b++)
            {
                double centre = low * m.Pow(2, spacing * b);
                (double b0, double a1, double a2) = Coefficients(centre, q, rate, m);
                voiceBank[b][0] = b0; voiceBank[b][1] = a1; voiceBank[b][2] = a2;
                (double c0, double c1, double c2) = Coefficients(centre * shift, q, rate, m);
                foreach (double[][] channel in carrierBank)
                {
                    channel[b][0] = c0; channel[b][1] = c1; channel[b][2] = c2;
                }
            }
        }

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
                envelope[b] = Vanishing.Settled(envelope[b] + ((level > envelope[b] ? attack : release) * (level - envelope[b])));
            }

            // the s, f and t of the voice (plan/findings.md 2026-12-02): an unvoiced detector, as classic vocoders have. The power of the voice above 5 kHz
            // (a 24 dB an octave high-pass) and its whole power are smoothed twice over UnvoicedMs, so the pulses of a voiced pitch do not get through; the noise
            // opens only where the high part is a large share of the voice (an s has most of its power up there, a vowel under one percent), and its level is
            // the level of that high part. Noise that followed a peak follower of the high part, as before, sounded on every vowel and fluttered at its pitch.
            double hf = HighPassed(highPass, voiceHigh, m);
            highPower1 = Vanishing.Settled(highPower1 + (smooth * ((hf * hf) - highPower1)));
            highPower = Vanishing.Settled(highPower + (smooth * (highPower1 - highPower)));
            fullPower1 = Vanishing.Settled(fullPower1 + (smooth * ((m * m) - fullPower1)));
            fullPower = Vanishing.Settled(fullPower + (smooth * (fullPower1 - fullPower)));
            double unvoiced = Math.Clamp(((highPower / (fullPower + 1e-9)) - UnvoicedFrom) / (UnvoicedFull - UnvoicedFrom), 0, 1);
            // the hiss is a voice level, the bands a voice level times a carrier sample: the hiss is put on the level of the carrier, so both are in the same units
            // (before 2026-12-02 it was not, and it was some 10,000 times too quiet to hear: the sibilance did nothing)
            double hiss = HighPassed(highPass, noiseHigh, Noise()) * Math.Sqrt(highPower) * unvoiced * HissGain * Sibilance;
            for (int c = 0; c < carrierBank.Length; c++)
            {
                double x = carrier[c], sum = 0;
                // a slow follower of the carrier (the release both ways), so the hiss does not ripple with the waves of the carrier
                carrierLevel[c] = Vanishing.Settled(carrierLevel[c] + (release * (Math.Abs(x) - carrierLevel[c])));
                for (int b = 0; b < bands; b++)
                {
                    double y = Biquad(carrierBank[c][b], x);
                    y = Biquad2(carrierBank[c][b], carrierSecond[c][b], y);
                    sum += y * envelope[b];
                }

                result[c] = sum + (hiss * carrierLevel[c]);
            }
        }

        /// <summary>Moves the noise of the consonants to where it is at a frame (one draw a frame from the seed since version 2), from the state after <see cref="Reset"/>.</summary>
        /// <param name="frame">The frame.</param>
        public void SkipNoise(long frame)
        {
            // a jump of the linear congruence: x -> a x + c applied once a frame, by squaring
            ulong n = (ulong)Math.Max(0, frame);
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

        /// <summary>Gets how many values <see cref="Export"/> writes (every running value of the bank; the band coefficients are not in it).</summary>
        public int StateLength => (voiceBank.Length * 8) + (voiceSecond.Length * 4) + envelope.Length
            + carrierBank.Sum(c => c.Length * 8) + carrierSecond.Sum(c => c.Length * 4) + carrierLevel.Length + 5 + voiceHigh.Length + noiseHigh.Length;

        /// <summary>Copies every value that <see cref="Step"/> changes (filter memories, envelopes, detector powers, the noise) into a list.</summary>
        /// <param name="to">A span of <see cref="StateLength"/> values.</param>
        public void Export(Span<double> to)
        {
            double[] v = new double[StateLength];
            Walk(v, true);
            v.CopyTo(to);
        }

        /// <summary>Puts values from <see cref="Export"/> of a bank of the same shape back, so the next frames are those the saved bank makes.</summary>
        /// <param name="from">The values.</param>
        public void Import(ReadOnlySpan<double> from)
        {
            if (from.Length != StateLength) throw new ArgumentException($"the state has {from.Length} values, this bank needs {StateLength}", nameof(from));
            Walk(from.ToArray(), false);
        }

        private void Walk(double[] v, bool save)
        {
            int at = 0;
            void Run(double[] a, int from = 0)
            {
                for (int i = from; i < a.Length; i++)
                {
                    if (save) v[at++] = a[i]; else a[i] = v[at++];
                }
            }

            foreach (double[] k in voiceBank) Run(k, 3);
            foreach (double[] k in voiceSecond) Run(k);
            Run(envelope);
            foreach (double[][] c in carrierBank) foreach (double[] k in c) Run(k, 3);
            foreach (double[][] c in carrierSecond) foreach (double[] k in c) Run(k);
            Run(carrierLevel);
            Run(voiceHigh);
            Run(noiseHigh);
            double[] scalars = [highPower1, highPower, fullPower1, fullPower, rng];
            Run(scalars);
            if (!save)
            {
                highPower1 = scalars[0]; highPower = scalars[1]; fullPower1 = scalars[2]; fullPower = scalars[3]; rng = (uint)scalars[4];
            }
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

            Array.Clear(carrierLevel);
            highPower1 = 0;
            highPower = 0;
            fullPower1 = 0;
            fullPower = 0;
            Array.Clear(voiceHigh);
            Array.Clear(noiseHigh);
            rng = firstRng;
        }

        // a high-pass of two RBJ stages (q 0.7071): b0, b1, a1, a2 (b2 is b0)
        private static double[] HighPass(double hz, int rate, SampleMath m)
        {
            double w = 2 * Math.PI * hz / rate, alpha = m.Sin(w) / (2 * 0.7071067811865476), cos = m.Cos(w), a0 = 1 + alpha;
            return [(1 + cos) / 2 / a0, -(1 + cos) / a0, -2 * cos / a0, (1 - alpha) / a0];
        }

        // the two stages, their state in s: x1 x2 y1 y2 of the first, then of the second
        private static double HighPassed(double[] k, double[] s, double x)
        {
            for (int stage = 0; stage < 8; stage += 4)
            {
                double y = Vanishing.Settled((k[0] * x) + (k[1] * s[stage]) + (k[0] * s[stage + 1]) - (k[2] * s[stage + 2]) - (k[3] * s[stage + 3]));
                s[stage + 1] = s[stage]; s[stage] = x; s[stage + 3] = s[stage + 2]; s[stage + 2] = y;
                x = y;
            }

            return x;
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

    // 2 (2026-12-02): the hiss of the s sounds is on the level of the carrier, so sibilance is heard (version 1 made it some 10,000 times too quiet)
    // 3 (2026-12-02): a soft limit above 0.95 of full scale, so an s-heavy voice no longer clips (samples up to 0.95 are unchanged)
    public override string Version => "3";

    /// <summary>The voice of a vocoder as one channel: the two sides of a stereo voice averaged, as Build hears it.</summary>
    /// <param name="left">The left side.</param>
    /// <param name="right">The right side.</param>
    /// <param name="stereo">Whether the voice is stereo.</param>
    /// <returns>The sample.</returns>
    internal static double VoiceOf(int left, int right, bool stereo) => stereo ? (left + (double)right) / 2 : left;

    /// <summary><see cref="VoiceOf(int, int, bool)"/> for samples that are not whole numbers (ample 3).</summary>
    /// <param name="left">The left side.</param>
    /// <param name="right">The right side.</param>
    /// <param name="stereo">Whether the voice is stereo.</param>
    /// <returns>The sample.</returns>
    internal static double VoiceOf(double left, double right, bool stereo) => stereo ? (left + right) / 2 : left;

    protected override bool HasFloatPath => true;

    /// <inheritdoc />
    protected override IReadOnlyList<RenderOutput> ProcessFloat(RenderRequest r, CancellationToken cancellationToken)
    {
        if (!r.Inputs.TryGetValue("modulator", out byte[]? voiceBytes) || !r.Inputs.TryGetValue("carrier", out byte[]? carrierBytes))
        {
            throw new Ample.Core.Abstractions.AmpleException("AMP5398", "A vocoder needs a voice on its modulator input and a sound on its carrier input.");
        }

        (double[] voiceLeft, double[] voiceRight, bool voiceStereo, int rate) = FloatTake.DecodeScaled(voiceBytes);
        (double[] carrierLeft, double[] carrierRight, bool stereo, int carrierRate) = FloatTake.DecodeScaled(carrierBytes);
        if (carrierRate != rate)
        {
            throw new Ample.Core.Abstractions.AmpleException("AMP5398", "The voice and the carrier of a vocoder must have the same sample rate.");
        }

        // the same steps as Process on the 16-bit scale (x * 32768) in double; the soft limit stays (it is the sound), the rounding to 16 bits goes
        double[] mono = new double[voiceLeft.Length];
        for (int i = 0; i < mono.Length; i++)
        {
            mono[i] = VoiceOf(voiceLeft[i], voiceRight[i], voiceStereo);
        }

        double[][] channels = stereo ? [carrierLeft, carrierRight] : [carrierLeft];
        // curves step 7: low, high, width, sibilance, shift, mix and gain may be curves (auto, lfo, env) in the unit of the song
        Vocoder.VocoderCurves? curves = Vocoder.VocoderCurves.Of(name => Text(r, name), r.SamplesPerBar, rate, r.FirstBar, Math.Max(mono.Length, carrierLeft.Length));
        Vocoder.Settings settings = Vocoder.Settings.Of(name => Text(r, name)) with { Curves = curves, Exact = SampleMath.Of(r).Exact };
        double[][] made = Vocoder.Process(mono, channels, rate, settings, r.Seed, cancellationToken);
        foreach (double[] channel in made)
        {
            for (int i = 0; i < channel.Length; i++) channel[i] = Vocoder.LimitedD(channel[i]);
        }

        return Out(EncodeScaled(made[0], stereo ? made[1] : made[0], rate, stereo));
    }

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
        // curves step 7: low, high, width, sibilance, shift, mix and gain may be curves (auto, lfo, env) in the unit of the song
        Vocoder.VocoderCurves? curves = Vocoder.VocoderCurves.Of(name => Text(r, name), r.SamplesPerBar, rate, r.FirstBar, Math.Max(mono.Length, carrier.Left.Length));
        Vocoder.Settings settings = Vocoder.Settings.Of(name => Text(r, name)) with { Curves = curves, Exact = SampleMath.Of(r).Exact };
        double[][] made = Vocoder.Process(mono, channels, rate, settings, r.Seed, cancellationToken);
        short[][] clipped = [.. made.Select(c => c.Select(Vocoder.Limited).ToArray())];
        return Out(Encode(clipped[0], stereo ? clipped[1] : clipped[0], rate, stereo));
    }
}
