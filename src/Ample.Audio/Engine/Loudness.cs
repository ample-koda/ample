namespace Ample.Audio.Engine;

/// <summary>
/// An integrated loudness estimate in LUFS (ITU-R BS.1770): K-weighting, 400 ms blocks with 75 percent overlap, an absolute gate at -70 LUFS and a relative gate 10 LU below.
/// It is a measurement for people to read (the build output, the master check), not part of the integer render, so it uses floating point. Channels are weighted equally.
/// </summary>
public static class Loudness
{
    /// <summary>Gets the integrated loudness of mono samples, or null when the sound is too short or all below the gate.</summary>
    /// <param name="samples">The samples.</param>
    /// <param name="sampleRate">The sample rate.</param>
    /// <param name="math">The maths of the block that measures (#2707): the block's own, or SampleMath.Legacy for a meter or an analysis.</param>
    /// <returns>The loudness in LUFS, or null.</returns>
    public static double? IntegratedLufs(short[] samples, int sampleRate, SampleMath math) => IntegratedLufs([samples], sampleRate, math);

    /// <summary>Gets the integrated loudness of one or more channels.</summary>
    /// <param name="channels">The channels.</param>
    /// <param name="sampleRate">The sample rate.</param>
    /// <param name="math">The maths of the block that measures (#2515): the block's own, or SampleMath.Legacy for a meter or an analysis.</param>
    /// <returns>The loudness in LUFS, or null when too short or below the gate.</returns>
    public static double? IntegratedLufs(IReadOnlyList<short[]> channels, int sampleRate, SampleMath math)
    {
        ArgumentNullException.ThrowIfNull(channels);
        if (channels.Count == 0) throw new ArgumentException("A loudness measurement needs at least one channel.", nameof(channels));
        return TooShort(channels[0].Length, sampleRate, 400) ? null : IntegratedLufsOfWeighted([.. channels.Select(c => KWeight(c, sampleRate, math))], sampleRate, math);
    }

    /// <summary>Gets the integrated loudness of mono float samples in -1..1 (the quality check of Ample.Storage measures with it: one function, Z26).</summary>
    /// <param name="samples">The samples.</param>
    /// <param name="sampleRate">The sample rate.</param>
    /// <param name="math">The maths of the measure (#2707): SampleMath.Legacy for the quality check, which never makes a sample.</param>
    public static double? IntegratedLufs(float[] samples, int sampleRate, SampleMath math)
    {
        ArgumentNullException.ThrowIfNull(samples);
        return TooShort(samples.Length, sampleRate, 400) ? null : IntegratedLufsOfWeighted([KWeight(ToDouble(samples), sampleRate, math)], sampleRate, math);
    }

    /// <summary>Gets the integrated loudness of channels that are already K-weighted (<see cref="KWeight(double[], int, SampleMath)"/>), or null when too short or below the gate.</summary>
    /// <param name="weighted">The K-weighted channels (equally weighted).</param>
    /// <param name="sampleRate">The sample rate.</param>
    /// <param name="math">The maths of the block that measures (#2515): the block's own, or SampleMath.Legacy for a meter or an analysis.</param>
    public static double? IntegratedLufsOfWeighted(IReadOnlyList<double[]> weighted, int sampleRate, SampleMath math)
    {
        SameLength(weighted);
        ArgumentNullException.ThrowIfNull(weighted);
        int length = weighted[0].Length;
        if (TooShort(length, sampleRate, 400)) return null;
        int block = (int)(sampleRate * 400L / 1000), hop = (int)(sampleRate * 100L / 1000);

        List<double> energies = [];
        for (int start = 0; start + block <= length; start += hop)
        {
            double sum = 0;
            foreach (double[] channel in weighted)
            {
                double energy = 0;
                for (int i = start; i < start + block; i++)
                {
                    energy += channel[i] * channel[i];
                }

                sum += energy / block;
            }

            energies.Add(sum);
        }

        return Gated(energies, math);
    }

    // the two gates of BS.1770 over the block energies
    internal static double? Gated(List<double> energies, SampleMath math)
    {
        SampleMath m = math;
        double Lufs(double z) => -0.691 + (10 * m.Log10(z));
        List<double> aboveAbsolute = [.. energies.Where(z => z > 0 && Lufs(z) > -70)];
        if (aboveAbsolute.Count == 0)
        {
            return null;
        }

        double relativeGate = Lufs(aboveAbsolute.Average()) - 10;
        List<double> gated = [.. aboveAbsolute.Where(z => Lufs(z) > relativeGate)];
        return gated.Count == 0 ? null : Lufs(gated.Average());
    }

    /// <summary>
    /// Gets the highest short-term loudness (a 3 second window, a new one every 100 ms, no gating, ITU-R BS.1770 / EBU R128) of one or more channels,
    /// or null when the sound is shorter than the window or silent.
    /// </summary>
    /// <param name="channels">The channels (equally weighted).</param>
    /// <param name="sampleRate">The sample rate.</param>
    public static double? ShortTermMaxLufs(IReadOnlyList<short[]> channels, int sampleRate)
    {
        ArgumentNullException.ThrowIfNull(channels);
        if (channels.Count == 0) throw new ArgumentException("A loudness measurement needs at least one channel.", nameof(channels));
        // legacy: a readout (the quality check), never a sample
        return TooShort(channels[0].Length, sampleRate, 3000) ? null : ShortTermMaxLufsOfWeighted([.. channels.Select(c => KWeight(c, sampleRate, SampleMath.Legacy))], sampleRate);
    }

    /// <summary>Gets the highest short-term loudness of channels that are already K-weighted (see <see cref="ShortTermMaxLufs"/>).</summary>
    /// <param name="weighted">The K-weighted channels (equally weighted).</param>
    /// <param name="sampleRate">The sample rate.</param>
    public static double? ShortTermMaxLufsOfWeighted(IReadOnlyList<double[]> weighted, int sampleRate)
    {
        SameLength(weighted);
        ArgumentNullException.ThrowIfNull(weighted);
        int length = weighted[0].Length;
        if (TooShort(length, sampleRate, 3000)) return null;
        int window = sampleRate * 3, hop = sampleRate / 10;

        double[][] prefix = [.. weighted.Select(c =>
        {
            double[] sums = new double[c.Length + 1];
            for (int i = 0; i < c.Length; i++)
            {
                sums[i + 1] = sums[i] + (c[i] * c[i]);
            }

            return sums;
        })];
        double best = 0;
        for (int start = 0; start + window <= length; start += hop)
        {
            double z = 0;
            foreach (double[] sums in prefix)
            {
                z += (sums[start + window] - sums[start]) / window;
            }

            best = Math.Max(best, z);
        }

        return best <= 0 ? null : -0.691 + (10 * Math.Log10(best));   // sample-math-ok: an analysis (quality check), never a sample
    }

    /// <summary>
    /// Gets the true peak in dBTP of one or more channels after ITU-R BS.1770-4/-5 Annex 2: 4 times oversampling with the 48 tap, 4 phase
    /// interpolating FIR of the annex (its coefficient table, in floating point, so the 12.04 dB attenuation step is not needed), the absolute value,
    /// and 20 log10. Like libebur128, the result is never below the highest sample (the annex filter reads a lone full sample 0.25 dB low).
    /// Minus infinity for silence. The decision and its sources: plan/agent-findings/native-remarks.md (Z13).
    /// </summary>
    /// <param name="channels">The channels.</param>
    public static double TruePeakDb(IReadOnlyList<short[]> channels)
    {
        ArgumentNullException.ThrowIfNull(channels);
        double peak = 0;
        foreach (short[] x in channels)
        {
            peak = Math.Max(peak, TruePeakOf(x, 1 / 32768d));
        }

        return peak > 0 ? 20 * Math.Log10(peak) : double.NegativeInfinity;   // sample-math-ok: a readout (meters, analyzers), never a sample
    }

    /// <summary>Gets the true peak in dBTP of one or more float channels in -1..1, by the same rule as <see cref="TruePeakDb(IReadOnlyList{short[]})"/>.</summary>
    /// <param name="channels">The channels.</param>
    public static double TruePeakDb(IReadOnlyList<float[]> channels)
    {
        ArgumentNullException.ThrowIfNull(channels);
        double peak = channels.Count == 0 ? 0 : channels.Max(TruePeak);
        return peak > 0 ? 20 * Math.Log10(peak) : double.NegativeInfinity;   // sample-math-ok: a readout (the build report), never a sample
    }

    /// <summary>
    /// Gets the true peak of float samples in -1..1 as an amplitude (1 is full scale), by the same Annex 2 rule as <see cref="TruePeakDb(IReadOnlyList{short[]})"/>: the one function
    /// for both (the quality check of Ample.Storage measures with it, Z23). For samples that are 16-bit values divided by 32768 the result is the same bits.
    /// </summary>
    /// <param name="samples">The samples.</param>
    public static double TruePeak(float[] samples)
    {
        ArgumentNullException.ThrowIfNull(samples);
        return TruePeakOf(samples, 1);
    }

    // the Annex 2 rule on one channel, as an amplitude: the samples times scale, the highest sample as the floor
    private static double TruePeakOf<T>(T[] x, double scale)
        where T : System.Numerics.INumberBase<T>
    {
        double[][] phases = TruePeakPhases;
        int taps = phases[0].Length;
        double peak = 0;
        for (int i = 0; i < x.Length; i++)
        {
            peak = Math.Max(peak, Math.Abs(double.CreateTruncating(x[i]) * scale));
        }

        // the zero-stuffed stream through the filter, also the tail after the last sample (n up to Length + taps - 2)
        for (int n = 0; n < x.Length + taps - 1; n++)
        {
            foreach (double[] h in phases)
            {
                double v = 0;
                for (int j = Math.Max(0, n - x.Length + 1); j < taps && j <= n; j++)
                {
                    v += h[j] * double.CreateTruncating(x[n - j]);
                }

                peak = Math.Max(peak, Math.Abs(v * scale));
            }
        }

        return peak;
    }

    // ITU-R BS.1770-5 (11/2023) Annex 2, the table "order 48, 4-phase, FIR interpolating": phase 3 is phase 0 reversed and phase 2 is phase 1 reversed
    private static readonly double[] TruePeakPhase0 =
    [
        0.0017089843750, 0.0109863281250, -0.0196533203125, 0.0332031250000, -0.0594482421875, 0.1373291015625,
        0.9721679687500, -0.1022949218750, 0.0476074218750, -0.0266113281250, 0.0148925781250, -0.0083007812500,
    ];

    private static readonly double[] TruePeakPhase1 =
    [
        -0.0291748046875, 0.0292968750000, -0.0517578125000, 0.0891113281250, -0.1665039062500, 0.4650878906250,
        0.7797851562500, -0.2003173828125, 0.1015625000000, -0.0582275390625, 0.0330810546875, -0.0189208984375,
    ];

    internal static readonly double[][] TruePeakPhases = [TruePeakPhase0, TruePeakPhase1, [.. TruePeakPhase1.Reverse()], [.. TruePeakPhase0.Reverse()]];

    private static double[] KWeight(short[] x, int rate, SampleMath math) => KWeight([.. x.Select(v => v / 32768d)], rate, math);

    private static double[] ToDouble(float[] x)
    {
        double[] y = new double[x.Length];
        for (int i = 0; i < x.Length; i++)
        {
            y[i] = x[i];
        }

        return y;
    }

    // shorter than the window, or at a rate no sound has. The rate is a number of a file: in 32 bits a large one wraps around to a small window (SA-14).
    private static bool TooShort(int length, int sampleRate, int windowMs) => sampleRate < 10 || length < sampleRate * (long)windowMs / 1000;

    // the channels of one measurement: at least one, all as long as the first (a sum over channels reads them at the same index)
    private static void SameLength(IReadOnlyList<double[]> channels)
    {
        ArgumentNullException.ThrowIfNull(channels);
        if (channels.Count == 0) throw new ArgumentException("A loudness measurement needs at least one channel.", nameof(channels));
        if (channels.Any(c => c is null || c.Length != channels[0].Length)) throw new ArgumentException("The channels of a loudness measurement must be equally long.", nameof(channels));
    }

    /// <summary>
    /// The K-weighting of ITU-R BS.1770 (a high shelf for the head, then a high-pass at 38 Hz, coefficients derived for the sample rate as in libebur128): the
    /// one function for the master readout, the normalize and meter blocks and the quality check.
    /// </summary>
    /// <param name="x">The samples in -1..1.</param>
    /// <param name="rate">The sample rate.</param>
    /// <param name="math">The maths of the block that measures (#2515): the block's own, or SampleMath.Legacy for a meter or an analysis.</param>
    /// <returns>The weighted samples.</returns>
    public static double[] KWeight(double[] x, int rate, SampleMath math)
    {
        ArgumentNullException.ThrowIfNull(x);
        (Filter shelf, Filter high) = KFilters(rate, math);
        double[] y = new double[x.Length];
        for (int i = 0; i < x.Length; i++)
        {
            y[i] = high.Next(shelf.Next(x[i]));
        }

        return y;
    }

    // one biquad with its state: the whole-array and the streaming measurement run the same one
    internal struct Filter(double b0, double b1, double b2, double a1, double a2)
    {
        private double x1, x2, y1, y2;

        public double Next(double x)
        {
            double v = Vanishing.Settled((b0 * x) + (b1 * x1) + (b2 * x2) - (a1 * y1) - (a2 * y2));
            x2 = x1;
            x1 = x;
            y2 = y1;
            y1 = v;
            return v;
        }
    }

    // stage 1: the high shelf of the head, stage 2: a high-pass at 38 Hz (coefficients derived for the sample rate, as in libebur128)
    internal static (Filter Shelf, Filter High) KFilters(int rate, SampleMath math)
    {
        double f0 = 1681.974450955533, g = 3.999843853973347, q = 0.7071752369554196;
        SampleMath m = math;
        double k = m.Tan(Math.PI * f0 / rate), vh = m.Pow(10, g / 20), vb = m.Pow(vh, 0.4996667741545416);
        double a0 = 1 + (k / q) + (k * k);
        double[] shelfB = [(vh + (vb * k / q) + (k * k)) / a0, 2 * ((k * k) - vh) / a0, (vh - (vb * k / q) + (k * k)) / a0];
        double[] shelfA = [1, 2 * ((k * k) - 1) / a0, (1 - (k / q) + (k * k)) / a0];
        double f1 = 38.13547087602444, q1 = 0.5003270373238773;
        double k1 = m.Tan(Math.PI * f1 / rate);
        double d = 1 + (k1 / q1) + (k1 * k1);
        double[] highB = [1, -2, 1];
        double[] highA = [1, 2 * ((k1 * k1) - 1) / d, (1 - (k1 / q1) + (k1 * k1)) / d];
        return (new Filter(shelfB[0], shelfB[1], shelfB[2], shelfA[1], shelfA[2]), new Filter(highB[0], highB[1], highB[2], highA[1], highA[2]));
    }
}
