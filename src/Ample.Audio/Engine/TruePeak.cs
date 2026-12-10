namespace Ample.Audio.Engine;

/// <summary>
/// The true-peak level of a sound: the highest value the sound reaches between its samples, found on a copy played 2, 4 or 8 times as fast (a windowed-sinc interpolator
/// of 16 taps). One function for every block that needs it (the limiter 2.0 now; normalize and the master may use it later).
/// </summary>
internal static class TruePeak
{
    private const int Taps = 16, Before = 7;

    /// <summary>How many samples after a sample its level needs (the kernel of the interval after it reaches 8 ahead).</summary>
    internal const int Ahead = Taps - Before - 1;

    /// <summary>The factors that are allowed.</summary>
    internal static bool IsFactor(int factor) => factor is 2 or 4 or 8;

    /// <summary>
    /// For every sample, the largest absolute value of the sample itself and of the interpolated points in the half sample before and after it, so a gain that is held at
    /// both neighbours of an interval also covers the points in it.
    /// </summary>
    /// <param name="x">The sound.</param>
    /// <param name="factor">2, 4 or 8.</param>
    /// <returns>The level per sample, never below the sample's own absolute value.</returns>
    internal static double[] Levels(double[] x, int factor)
    {
        ArgumentNullException.ThrowIfNull(x);
        if (!IsFactor(factor)) throw new ArgumentOutOfRangeException(nameof(factor), "the factor is 2, 4 or 8");
        int length = x.Length;
        double[] level = new double[length];
        for (int i = 0; i < length; i++) level[i] = Math.Abs(x[i]);
        double[][] kernels = Kernels(factor);
        for (int i = 0; i + 1 < length; i++)
        {
            for (int p = 1; p < factor; p++)
            {
                double[] h = kernels[p];
                double sum = 0;
                for (int m = 0; m < Taps; m++)
                {
                    int at = i - Before + m;
                    if (at >= 0 && at < length) sum += x[at] * h[m];
                }

                double v = Math.Abs(sum);
                if (v > level[i]) level[i] = v;
                if (v > level[i + 1]) level[i + 1] = v;
            }
        }

        return level;
    }

    // kernel p/factor of the way from sample i to sample i+1: taps at i-7 .. i+8, Hann window of half width 8, scaled to a sum of 1
    internal static double[][] Kernels(int factor)
    {
        double[][] kernels = new double[factor][];
        for (int p = 1; p < factor; p++)
        {
            double[] h = new double[Taps];
            double offset = (double)p / factor, total = 0;
            for (int m = 0; m < Taps; m++)
            {
                double t = (m - Before) - offset;
                double sinc = Math.Abs(t) < 1e-12 ? 1 : EngineMath.Sin(Math.PI * t) / (Math.PI * t);
                double window = Math.Abs(t) >= 8 ? 0 : 0.5 + (0.5 * EngineMath.Cos(Math.PI * t / 8));
                h[m] = sinc * window;
                total += h[m];
            }

            for (int m = 0; m < Taps; m++) h[m] /= total;
            kernels[p] = h;
        }

        return kernels;
    }
}
