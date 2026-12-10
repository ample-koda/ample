namespace Ample.Audio.Engine;

/// <summary>
/// pow with a small whole exponent, correctly rounded (the exact product rounded once, ties to even), for the ports of the Airwindows plugins,
/// whose knobs go through pow(x, 3.0) and the like: the product is kept as a pair of doubles (Dekker's split, no fused multiply-add, so every
/// machine and the browser twin, web/lib/airwindows-math.mjs, give the same bits). The C library's pow is not correctly rounded: glibc 2.39 gives
/// a cube of 1 - (float)knob that is one bit (1 ULP) away from this on 55 of the 10,001 knob values 0.0000 to 1.0000 (none of the whole
/// percents; mostly exact ties it rounds to odd), its non-FMA build on 29 others, the Windows C runtime (ucrtbase) on 36: the plugin itself
/// gives other bits on other machines, so there is no single C library result to copy. The difference in a render is below -300 dBFS. <see cref="EngineMath.Pow"/> (e^(b ln a)) can be one bit
/// away from both.
/// </summary>
internal static class AirwindowsMath
{
    private const double Split = 134217729;   // 2^27 + 1

    private static (double P, double E) TwoProduct(double a, double b)
    {
        double p = a * b;
        double c = Split * a;
        double ah = c - (c - a), al = a - ah;
        c = Split * b;
        double bh = c - (c - b), bl = b - bh;
        return (p, (((ah * bh) - p) + (ah * bl) + (al * bh)) + (al * bl));
    }

    /// <summary><paramref name="x"/> to the power <paramref name="n"/> (a whole number 0 to 16), rounded once.</summary>
    /// <param name="x">The base.</param>
    /// <param name="n">The exponent.</param>
    /// <returns>The power.</returns>
    internal static double PowInt(double x, int n)
    {
        if (n == 0) return 1;
        double hi = x, lo = 0;
        for (int k = 1; k < n; k++)
        {
            (double p, double e) = TwoProduct(hi, x);
            double rest = e + (lo * x);
            hi = p + rest;
            lo = rest - (hi - p);
        }

        return hi + lo;
    }
}
