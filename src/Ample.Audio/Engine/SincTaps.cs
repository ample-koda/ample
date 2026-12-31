namespace Ample.Audio.Engine;

/// <summary>
/// The taps of a Blackman-windowed sinc that takes sound from one rate to another. With from / to reduced to down / up, output sample i sits at phase (i * down) mod up between two input
/// samples, so there are only up different sets of taps and the place of a sample is a whole number: nothing drifts in a long file. Only <see cref="EngineMath"/>, so the same bits on every
/// machine. A response of a convolution and a sound file share it; the browser twin is <c>web/lib/sinc-taps.mjs</c>.
/// </summary>
/// <param name="From">The rate of the input.</param>
/// <param name="To">The rate of the output.</param>
/// <param name="Crossings">The zero crossings on each side (of the lower rate).</param>
/// <param name="Passband">Where the filter is 6 dB down, as a part of the half of the lower rate.</param>
internal sealed record SincTaps(int From, int To, int Crossings, double Passband)
{
    private readonly int common = (int)System.Numerics.BigInteger.GreatestCommonDivisor(From, To);

    /// <summary>Gets the number of phases.</summary>
    public int Up => To / common;

    /// <summary>Gets the step in phases from one output sample to the next.</summary>
    public int Down => From / common;

    /// <summary>Gets the cutoff as a part of the half of the input rate.</summary>
    public double Cutoff { get; } = Math.Min(1.0, (double)To / From) * Passband;

    /// <summary>Gets the reach on each side, in input samples.</summary>
    public double Reach => Crossings / Cutoff;

    /// <summary>One tap, <paramref name="t"/> samples of the input from the output sample.</summary>
    /// <param name="t">The distance.</param>
    /// <returns>The tap.</returns>
    public double At(double t)
    {
        double u = Math.PI * Cutoff * t, w = Math.PI * t / Reach;
        double sinc = t == 0 ? 1 : EngineMath.Sin(u) / u;
        double window = 0.42 + (0.5 * EngineMath.Cos(w)) + (0.08 * EngineMath.Cos(2 * w));
        return Cutoff * sinc * window;
    }

    /// <summary>The taps of one phase.</summary>
    /// <param name="phase">The phase, from 0 to <see cref="Up"/>.</param>
    /// <returns>The input sample of the first tap (from the sample before the output sample), and the taps.</returns>
    public (int First, double[] Taps) Phase(int phase)
    {
        double fraction = (double)phase / Up;
        int low = (int)Math.Ceiling(fraction - Reach), high = (int)Math.Floor(fraction + Reach);
        double[] taps = new double[high - low + 1];
        for (int j = low; j <= high; j++) taps[j - low] = At(j - fraction);
        return (low, taps);
    }
}
