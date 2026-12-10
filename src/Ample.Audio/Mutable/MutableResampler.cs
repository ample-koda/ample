using Ample.Speech;

namespace Ample.Audio.Mutable;

/// <summary>
/// Takes a module that runs at its own rate (Plaits 48 kHz, Elements 32 kHz) to the take's rate, and an input to the module's rate: a
/// windowed sinc (Blackman, 32 taps, cutoff at 0.95 of the lower Nyquist) read from a table of 1024 phases with linear interpolation between
/// them. Built from exact IEEE operations and <see cref="DeterministicMath"/>, so the same bits everywhere. Shared by the macro and modal
/// blocks; web/lib/mutable-resampler.mjs is its twin.
/// </summary>
internal static class MutableResampler
{
    /// <summary>The half width of the kernel, in input samples.</summary>
    public const int HalfWidth = 16;

    private const int Phases = 1024;
    private static readonly Dictionary<(int, int), double[]> Tables = [];

    internal static double[] Table(int sourceRate, int rate)
    {
        lock (Tables)
        {
            if (Tables.TryGetValue((sourceRate, rate), out double[]? table)) return table;
            double cutoff = 0.95 * Math.Min(1.0, rate / (double)sourceRate);
            table = new double[(Phases + 1) * 2 * HalfWidth];
            for (int phase = 0; phase <= Phases; phase++)
            {
                double fraction = phase / (double)Phases;
                double sum = 0;
                for (int t = 0; t < 2 * HalfWidth; t++)
                {
                    double x = t - (HalfWidth - 1) - fraction;
                    double sinc = x == 0 ? 1.0 : DeterministicMath.Sin(Math.PI * cutoff * x) / (Math.PI * cutoff * x);
                    double w = (x + HalfWidth) / (2.0 * HalfWidth);
                    double window = 0.42 - (0.5 * DeterministicMath.Cos(2 * Math.PI * w)) + (0.08 * DeterministicMath.Cos(4 * Math.PI * w));
                    double tap = sinc * window;
                    table[(phase * 2 * HalfWidth) + t] = tap;
                    sum += tap;
                }

                for (int t = 0; t < 2 * HalfWidth; t++) table[(phase * 2 * HalfWidth) + t] /= sum;
            }

            Tables[(sourceRate, rate)] = table;
            return table;
        }
    }

    /// <summary>Gets the kernel table from <paramref name="sourceRate"/> to <paramref name="rate"/> (made once, shared), for <see cref="SampleAt"/>.</summary>
    public static double[] TableOf(int sourceRate, int rate) => Table(sourceRate, rate);

    /// <summary>
    /// Output sample <paramref name="n"/> of <see cref="Resample"/>, read from a ring of the input (the streaming twins of macro and modal): the same taps and
    /// the same sum in the same order, so the same bits. The ring holds input sample i at <c>i &amp; mask</c> and must hold every i from n's first tap to its
    /// last one that is below <paramref name="inputLength"/>.
    /// </summary>
    public static float SampleAt(double[] table, float[] ring, int mask, long inputLength, long n, int sourceRate, int rate)
    {
        long position = n * sourceRate;
        long index = position / rate;
        double fraction = (position % rate) / (double)rate * Phases;
        int phase = (int)fraction;
        double between = fraction - phase;
        int a = phase * 2 * HalfWidth, b = Math.Min(phase + 1, Phases) * 2 * HalfWidth;
        double sum = 0;
        for (int t = 0; t < 2 * HalfWidth; t++)
        {
            long i = index - HalfWidth + 1 + t;
            if (i < 0 || i >= inputLength) continue;
            double tap = table[a + t] + ((table[b + t] - table[a + t]) * between);
            sum += ring[(int)(i & mask)] * tap;
        }

        return (float)sum;
    }

    /// <summary>The last input sample output sample <paramref name="n"/> reads (its last tap).</summary>
    public static long LastTap(long n, int sourceRate, int rate) => (n * sourceRate / rate) + HalfWidth;

    /// <summary>The number of source samples needed for <paramref name="length"/> samples at <paramref name="rate"/> (with the look-ahead).</summary>
    public static int SourceLength(int length, int sourceRate, int rate) => checked((int)(((long)length * sourceRate / rate) + HalfWidth + 2));

    /// <summary>
    /// One sample of <see cref="Resample"/>, for a twin that reads the input as it grows in a ring: the same arithmetic as the loop below, nothing allocated.
    /// </summary>
    /// <param name="table">The kernel of <see cref="Table"/>.</param>
    /// <param name="sourceRate">The rate of the input.</param>
    /// <param name="rate">The rate of the output.</param>
    /// <param name="n">The index of the output sample.</param>
    /// <param name="ring">The input by index and <paramref name="mask"/> (only indices in the kernel's reach are read).</param>
    /// <param name="mask">The size of the ring minus one (a power of two).</param>
    /// <param name="inputLength">The length of the whole input.</param>
    /// <returns>The output sample.</returns>
    public static float At(double[] table, int sourceRate, int rate, long n, float[] ring, int mask, long inputLength)
    {
        long position = n * sourceRate;
        long index = position / rate;
        double fraction = (position % rate) / (double)rate * Phases;
        int phase = (int)fraction;
        double between = fraction - phase;
        int a = phase * 2 * HalfWidth, b = Math.Min(phase + 1, Phases) * 2 * HalfWidth;
        double sum = 0;
        for (int t = 0; t < 2 * HalfWidth; t++)
        {
            long i = index - HalfWidth + 1 + t;
            if (i < 0 || i >= inputLength) continue;
            double tap = table[a + t] + ((table[b + t] - table[a + t]) * between);
            sum += ring[i & mask] * tap;
        }

        return (float)sum;
    }

    /// <summary>Fills <paramref name="output"/> (at <paramref name="rate"/>) from <paramref name="input"/> at <paramref name="sourceRate"/>;
    /// samples outside the input are 0. At the same rate the input is copied.</summary>
    public static void Resample(float[] input, int sourceRate, float[] output, int rate, CancellationToken token = default)
    {
        if (sourceRate == rate)
        {
            Array.Copy(input, output, Math.Min(input.Length, output.Length));
            return;
        }

        double[] table = Table(sourceRate, rate);
        for (int n = 0; n < output.Length; n++)
        {
            if ((n & 0x3FFF) == 0) token.ThrowIfCancellationRequested();
            long position = (long)n * sourceRate;
            long index = position / rate;
            double fraction = (position % rate) / (double)rate * Phases;
            int phase = (int)fraction;
            double between = fraction - phase;
            int a = phase * 2 * HalfWidth, b = Math.Min(phase + 1, Phases) * 2 * HalfWidth;
            double sum = 0;
            for (int t = 0; t < 2 * HalfWidth; t++)
            {
                long i = index - HalfWidth + 1 + t;
                if (i < 0 || i >= input.Length) continue;
                double tap = table[a + t] + ((table[b + t] - table[a + t]) * between);
                sum += input[i] * tap;
            }

            output[n] = (float)sum;
        }
    }
}
