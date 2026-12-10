namespace Ample.Audio.Engine;

/// <summary>
/// The linear-phase mode of the peq 2.0: the bands become one symmetric FIR filter whose magnitude is the product of the magnitudes of the bands (the biquads of
/// <c>PeqRenderer.Stages</c>), so nothing is shifted in phase. The filter delays the sound by half its length; the build moves the output back by that many samples
/// (the tail past the end of the sound is filtered with zeros), so the block lines up with the rest of the song. Deterministic: sines and cosines from
/// <see cref="EngineMath"/>, additions and multiplications only. JavaScript twin: web/lib/clientside-peq-two.mjs.
/// </summary>
internal static class PeqLinear
{
    /// <summary>The length of the filter in taps (the filter has one more point, the middle).</summary>
    /// <param name="quality">low, medium or high.</param>
    internal static int Taps(string quality) => quality switch { "low" => 2048, "high" => 32768, _ => 8192 };

    /// <summary>The delay of the filter in samples.</summary>
    /// <param name="quality">low, medium or high.</param>
    internal static int Delay(string quality) => Taps(quality) / 2;

    // in-place radix-2 FFT; the inverse is scaled by 1/n
    internal static void Fft(double[] re, double[] im, bool inverse)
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
            int half = len / 2;
            double[] wr = new double[half], wi = new double[half];
            for (int k = 0; k < half; k++)
            {
                (double s, double c) = EngineMath.SinCos(2 * Math.PI * k / len);
                wr[k] = c;
                wi[k] = inverse ? s : -s;
            }

            for (int i = 0; i < n; i += len)
            {
                for (int k = 0; k < half; k++)
                {
                    int a = i + k, b = a + half;
                    double tr = (re[b] * wr[k]) - (im[b] * wi[k]), ti = (re[b] * wi[k]) + (im[b] * wr[k]);
                    re[b] = re[a] - tr;
                    im[b] = im[a] - ti;
                    re[a] += tr;
                    im[a] += ti;
                }
            }
        }

        if (inverse)
        {
            for (int i = 0; i < n; i++)
            {
                re[i] /= n;
                im[i] /= n;
            }
        }
    }

    /// <summary>The magnitude (linear) of a set of bands at a frequency.</summary>
    /// <param name="bands">The bands.</param>
    /// <param name="frequency">The frequency in Hz.</param>
    /// <param name="rate">The sample rate.</param>
    internal static double Magnitude(IReadOnlyList<PeqRenderer.BandTwo> bands, double frequency, int rate)
    {
        double w = 2 * Math.PI * frequency / rate, power = 1;
        (double s1, double c1) = EngineMath.SinCos(w);
        (double s2, double c2) = EngineMath.SinCos(2 * w);
        foreach (PeqRenderer.BandTwo band in bands)
        {
            foreach ((double b0, double b1, double b2, double a1, double a2) in PeqRenderer.Stages(band.Type, band.Slope, band.Hz, band.Gain, band.Q, rate))
            {
                double nr = b0 + (b1 * c1) + (b2 * c2), ni = -(b1 * s1) - (b2 * s2), dr = 1 + (a1 * c1) + (a2 * c2), di = -(a1 * s1) - (a2 * s2);
                power *= ((nr * nr) + (ni * ni)) / Math.Max(1e-24, (dr * dr) + (di * di));
            }
        }

        return EngineMath.Pow(power, 0.5);
    }

    /// <summary>The symmetric filter of a set of bands: the points 0 to taps, the middle at <see cref="Delay"/>, a Blackman window over them.</summary>
    /// <param name="bands">The bands (none: a single 1 in the middle, the filter that changes nothing).</param>
    /// <param name="quality">low, medium or high.</param>
    /// <param name="rate">The sample rate.</param>
    internal static double[] Kernel(IReadOnlyList<PeqRenderer.BandTwo> bands, string quality, int rate)
    {
        int taps = Taps(quality), size = 1;
        while (size < 2 * taps) size <<= 1;
        double[] re = new double[size], im = new double[size];
        for (int k = 0; k <= size / 2; k++)
        {
            double m = bands.Count == 0 ? 1 : Magnitude(bands, Math.Max(1e-3, (double)k * rate / size), rate);
            re[k] = m;
            if (k > 0 && k < size / 2) re[size - k] = m;
        }

        Fft(re, im, true);   // the zero-phase response: symmetric around point 0
        double[] kernel = new double[taps + 1];
        int middle = taps / 2;
        for (int j = 0; j <= taps; j++)
        {
            double window = 0.42 - (0.5 * EngineMath.Cos(2 * Math.PI * j / taps)) + (0.08 * EngineMath.Cos(4 * Math.PI * j / taps));
            kernel[j] = re[((j - middle) % size + size) % size] * window;
        }

        return kernel;
    }

    /// <summary>Filters a channel with a kernel and moves the output back by the delay of the filter, so it lines up with the input (overlap-add in blocks).</summary>
    /// <param name="x">The samples.</param>
    /// <param name="kernel">The kernel from <see cref="Kernel"/>.</param>
    /// <param name="cancellationToken">Checked once per block.</param>
    internal static double[] Filter(double[] x, double[] kernel, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(x);
        ArgumentNullException.ThrowIfNull(kernel);
        int k = kernel.Length, middle = (k - 1) / 2, size = 1;
        while (size < 2 * k) size <<= 1;
        int block = size - k + 1;
        double[] hr = new double[size], hi = new double[size];
        Array.Copy(kernel, hr, k);
        Fft(hr, hi, false);
        double[] full = new double[x.Length + k - 1];
        double[] re = new double[size], im = new double[size];
        for (int start = 0; start < x.Length; start += block)
        {
            cancellationToken.ThrowIfCancellationRequested();
            int count = Math.Min(block, x.Length - start);
            Array.Clear(re);
            Array.Clear(im);
            Array.Copy(x, start, re, 0, count);
            Fft(re, im, false);
            for (int i = 0; i < size; i++)
            {
                double r = (re[i] * hr[i]) - (im[i] * hi[i]), m = (re[i] * hi[i]) + (im[i] * hr[i]);
                re[i] = r;
                im[i] = m;
            }

            Fft(re, im, true);
            int end = Math.Min(count + k - 1, size);
            for (int i = 0; i < end; i++) full[start + i] += re[i];
        }

        double[] y = new double[x.Length];
        Array.Copy(full, middle, y, 0, x.Length);
        return y;
    }
}
