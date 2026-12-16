namespace Ample.Core.Tests;

/// <summary>What <see cref="PitchMeter.Measure"/> found for one note: the pitch of the steady part against an expected frequency.</summary>
/// <param name="Cents">The median of the frames, in cents against the expected frequency (NaN when the part has no pitch).</param>
/// <param name="Spread">Highest minus lowest frame, in cents (NaN for a spectral reading).</param>
/// <param name="Clarity">The median clarity of the frames, 0 (noise) to 1 (a pure period).</param>
internal readonly record struct PitchReading(double Cents, double Spread, double Clarity)
{
    /// <summary>Gets whether the pitch came from the spectrum of the whole steady part (a noisy tone with no clear period) and not from the periods; it has no spread.</summary>
    public bool Spectral => double.IsNaN(Spread);

    /// <summary>Gets whether the part has a clear period at all.</summary>
    public bool Pitched => !double.IsNaN(Cents);
}

/// <summary>
/// The tuning measurement of the pitched blocks: the fundamental of the steady part of a note by YIN (de Cheveigne and Kawahara 2002: difference function,
/// cumulative mean normalisation, absolute threshold, parabolic interpolation) over frames, in cents against equal temperament with A = 440 Hz.
/// The search covers 1/3 of the expected frequency up to 6 times it, so an octave or harmonic lock shows as hundreds of cents and not as a wrong tuning.
/// </summary>
internal static class PitchMeter
{
    private const double Threshold = 0.15;

    /// <summary>The frequency of a MIDI note in equal temperament, A4 (69) = 440 Hz.</summary>
    public static double Hz(int pitch) => 440.0 * Math.Pow(2, (pitch - 69) / 12.0);

    /// <summary>Cents of a frequency against another.</summary>
    public static double Cents(double hz, double expectedHz) => 1200 * Math.Log2(hz / expectedHz);

    /// <summary>Measures the samples between two times (the attack is not in them) against the expected frequency.</summary>
    public static PitchReading Measure(IReadOnlyList<double> samples, int rate, double fromSeconds, double toSeconds, double expectedHz)
    {
        int period = (int)Math.Round(rate / expectedHz);
        int tauMin = Math.Max(2, period / 6), tauMax = period * 3;
        int window = Math.Clamp(period * 4, 1024, 4096);
        int start = (int)(fromSeconds * rate), end = Math.Min(samples.Count, (int)(toSeconds * rate));
        int hop = Math.Max(window / 2, 512);
        List<double> cents = [], clarity = [];
        for (int at = start; at + window + tauMax < end; at += hop)
        {
            (double hz, double clear) = Yin(samples, at, window, tauMin, tauMax, rate);
            clarity.Add(clear);
            if (clear >= 0.6) cents.Add(Cents(hz, expectedHz));
        }

        if (clarity.Count == 0) return new PitchReading(double.NaN, 0, 0);
        double medianClarity = Median(clarity);
        if (cents.Count * 2 < clarity.Count) return Spectral(samples, rate, start, end, expectedHz, medianClarity);
        return new PitchReading(Median(cents), cents.Max() - cents.Min(), medianClarity);
    }

    /// <summary>
    /// The fallback for a tone with no clear period (breath, reverb, inharmonic bells): the strongest harmonic comb (sum of the log magnitudes at 1 to 4 times a
    /// frequency) of the Hann-windowed spectrum of the whole part, between 1/3 and 6 times the expected frequency, refined by a parabola. It counts only when that
    /// peak stands 8 times over the median of the band (noise reaches about 3.5).
    /// </summary>
    private static PitchReading Spectral(IReadOnlyList<double> samples, int rate, int start, int end, double expectedHz, double clarity)
    {
        int count = end - start;
        if (count < rate / 4) return new PitchReading(double.NaN, 0, clarity);
        int size = 1;
        while (size < count * 2) size <<= 1;
        double[] re = new double[size], im = new double[size];
        for (int i = 0; i < count; i++) re[i] = samples[start + i] * (0.5 - (0.5 * Math.Cos(2 * Math.PI * (i + 0.5) / count)));
        Fft(re, im);
        double[] mag = new double[size / 2];
        for (int k = 0; k < mag.Length; k++) mag[k] = Math.Sqrt((re[k] * re[k]) + (im[k] * im[k]));
        double binHz = (double)rate / size;
        int lo = Math.Max(2, (int)(expectedHz / 3 / binHz)), hi = Math.Min(mag.Length / 4 - 1, (int)(expectedHz * 6 / binHz));
        int best = lo;
        double bestScore = double.NegativeInfinity;
        for (int k = lo; k <= hi; k++)
        {
            double score = 0;
            for (int h = 1; h <= 4; h++) score += Math.Log(mag[k * h] + 1e-9);
            if (score > bestScore)
            {
                bestScore = score;
                best = k;
            }
        }

        double[] band = [.. mag[lo..(hi + 1)].Order()];
        double prominence = mag[best] / Math.Max(band[band.Length / 2], 1e-12);
        if (prominence < 8) return new PitchReading(double.NaN, 0, clarity);
        double a = Math.Log(mag[best - 1] + 1e-9), b = Math.Log(mag[best] + 1e-9), c = Math.Log(mag[best + 1] + 1e-9), denominator = a - (2 * b) + c;
        double refined = best + (Math.Abs(denominator) > 1e-12 ? 0.5 * (a - c) / denominator : 0);
        return new PitchReading(Cents(refined * binHz, expectedHz), double.NaN, clarity);
    }

    private static void Fft(double[] re, double[] im)
    {
        int n = re.Length;
        for (int i = 1, j = 0; i < n; i++)
        {
            int bit = n >> 1;
            for (; (j & bit) != 0; bit >>= 1) j ^= bit;
            j ^= bit;
            if (i < j)
            {
                (re[i], re[j]) = (re[j], re[i]);
                (im[i], im[j]) = (im[j], im[i]);
            }
        }

        for (int len = 2; len <= n; len <<= 1)
        {
            double angle = -2 * Math.PI / len, wr = Math.Cos(angle), wi = Math.Sin(angle);
            for (int i = 0; i < n; i += len)
            {
                double cr = 1, ci = 0;
                for (int j = 0; j < len / 2; j++)
                {
                    int u = i + j, v = i + j + (len / 2);
                    double xr = (re[v] * cr) - (im[v] * ci), xi = (re[v] * ci) + (im[v] * cr);
                    re[v] = re[u] - xr;
                    im[v] = im[u] - xi;
                    re[u] += xr;
                    im[u] += xi;
                    (cr, ci) = ((cr * wr) - (ci * wi), (cr * wi) + (ci * wr));
                }
            }
        }
    }

    private static (double Hz, double Clarity) Yin(IReadOnlyList<double> x, int at, int window, int tauMin, int tauMax, int rate)
    {
        double[] cmnd = new double[tauMax + 1];
        double running = 0;
        cmnd[0] = 1;
        for (int tau = 1; tau <= tauMax; tau++)
        {
            double d = 0;
            for (int j = 0; j < window; j++)
            {
                double diff = x[at + j] - x[at + j + tau];
                d += diff * diff;
            }

            running += d;
            cmnd[tau] = running > 0 ? d * tau / running : 1;
        }

        int best = -1;
        for (int tau = tauMin; tau < tauMax; tau++)
        {
            if (cmnd[tau] >= Threshold) continue;
            while (tau + 1 < tauMax && cmnd[tau + 1] < cmnd[tau]) tau++;
            best = tau;
            break;
        }

        if (best < 0)
        {
            best = tauMin;
            for (int tau = tauMin; tau < tauMax; tau++) if (cmnd[tau] < cmnd[best]) best = tau;
        }

        double refined = best;
        if (best > 1 && best < tauMax)
        {
            double a = cmnd[best - 1], b = cmnd[best], c = cmnd[best + 1], denominator = a - (2 * b) + c;
            if (Math.Abs(denominator) > 1e-12) refined = best + (0.5 * (a - c) / denominator);
        }

        return (rate / refined, Math.Clamp(1 - cmnd[best], 0, 1));
    }

    private static double Median(List<double> values)
    {
        double[] sorted = [.. values.Order()];
        return sorted.Length % 2 == 1 ? sorted[sorted.Length / 2] : (sorted[(sorted.Length / 2) - 1] + sorted[sorted.Length / 2]) / 2;
    }
}
