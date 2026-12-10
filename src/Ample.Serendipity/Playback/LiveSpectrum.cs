namespace Ample.Serendipity.Playback;

/// <summary>
/// The live spectrum of a panel (F4): the recent output of a live block in bands from 20 Hz to 20 kHz on a log scale, in dB. Display only, on the UI thread:
/// it never reaches a take, so plain floating point and Math.Sin are fine here.
/// </summary>
public static class LiveSpectrum
{
    /// <summary>The number of bands.</summary>
    public const int BandCount = 24;

    /// <summary>The floor of a band, in dB (silence).</summary>
    public const double Floor = -90;

    /// <summary>The bands of some frames.</summary>
    /// <param name="frames">Mono frames, -1..1, a power of two long.</param>
    /// <param name="rate">Their rate.</param>
    /// <returns>The bands in dB, the lowest first.</returns>
    public static IReadOnlyList<double> Bands(float[] frames, int rate)
    {
        ArgumentNullException.ThrowIfNull(frames);
        int n = frames.Length;
        if (n < 64 || (n & (n - 1)) != 0 || rate <= 0) return [];
        double[] re = new double[n], im = new double[n];
        for (int i = 0; i < n; i++) re[i] = frames[i] * (0.5 - (0.5 * Math.Cos(2 * Math.PI * i / (n - 1))));   // a Hann window
        Fft(re, im);
        double[] bands = new double[BandCount];
        double low = Math.Log(20), high = Math.Log(Math.Min(20000, rate / 2.0));
        for (int b = 0; b < BandCount; b++)
        {
            double from = Math.Exp(low + ((high - low) * b / BandCount)), to = Math.Exp(low + ((high - low) * (b + 1) / BandCount));
            int first = Math.Max(1, (int)(from * n / rate)), last = Math.Max(first, Math.Min((n / 2) - 1, (int)(to * n / rate)));
            double power = 0;
            for (int k = first; k <= last; k++) power = Math.Max(power, (re[k] * re[k]) + (im[k] * im[k]));
            double amplitude = Math.Sqrt(power) * 4 / n;   // a full-scale sine reads about 0 dB through the Hann window
            bands[b] = amplitude > 0 ? Math.Max(Floor, 20 * Math.Log10(amplitude)) : Floor;
        }

        return bands;
    }

    // an in-place radix-2 transform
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

        for (int size = 2; size <= n; size <<= 1)
        {
            double angle = -2 * Math.PI / size;
            for (int start = 0; start < n; start += size)
            {
                for (int k = 0; k < size / 2; k++)
                {
                    double wr = Math.Cos(angle * k), wi = Math.Sin(angle * k);
                    int a = start + k, b = a + (size / 2);
                    double tr = (re[b] * wr) - (im[b] * wi), ti = (re[b] * wi) + (im[b] * wr);
                    re[b] = re[a] - tr;
                    im[b] = im[a] - ti;
                    re[a] += tr;
                    im[a] += ti;
                }
            }
        }
    }
}
