namespace Ample.Audio.Engine;

/// <summary>
/// The functions the effects need that must give the same bits on every machine (bug 30 of the Studio review, 2026-11-24): <see cref="Math.Tan(double)"/>,
/// <see cref="Math.Pow(double, double)"/>, <see cref="Math.Sin(double)"/> and the others call the C library of the platform, and Windows, glibc and an arm64 machine
/// differ in the last bit; a filter coefficient one bit away can round a sample the other way, and the same song then gives other bytes.
/// Everything here is made from additions, subtractions, multiplications and divisions (exact IEEE operations on every processor; the JIT of .NET does not fuse a
/// multiplication and an addition) and from operations that are exact by nature (rounding to a whole number, scaling by a power of 2). The results are within a few
/// units in the last place of the true value, not always correctly rounded: that is not needed, only that they are the same everywhere. They are about as fast as the
/// library functions (the correctly rounded <c>DeterministicMath</c> beside it was so slow per sample that the Delay Llama demo took more than 90 seconds).
/// </summary>
internal static class EngineMath
{
    // pi / 2 in three parts (Cody and Waite) for the quadrant reduction. Measured: bit-equal with the JS twin up to |x| = 1e18
    // (pinned by spec-tests/engine-math/golden-bits.tsv); the error grows with |x|, about 5e-10 at 1e7 and 1e-7 at 1e9;
    // past about 2^64 the result is meaningless.
    private const double PiOver2High = 1.5707963267341256;
    private const double PiOver2Mid = 6.077100506506192e-11;
    private const double PiOver2Low = 2.0222662487959506e-21;
    private const double TwoOverPi = 0.6366197723675814;

    // ln 2 in two parts: k * ln 2 is exact in the high part for |k| < 2^20
    private const double Ln2High = 0.6931471803691238;
    private const double Ln2Low = 1.9082149292705877e-10;
    private const double OneOverLn2 = 1.4426950408889634;
    private const double Ln2 = 0.6931471805599453;
    private const double Ln10 = 2.302585092994046;

    // asin: the fdlibm algorithm (a rational approximation on |x| < 0.5, and the half-angle identity above it), additions, multiplications, divisions and a square root only
    private const double Pio2Hi = 1.57079632679489655800e+00, Pio2Lo = 6.12323399573676603587e-17, Pio4Hi = 7.85398163397448278999e-01;
    private const double PS0 = 1.66666666666666657415e-01, PS1 = -3.25565818622400915405e-01, PS2 = 2.01212532134862925881e-01;
    private const double PS3 = -4.00555345006794114027e-02, PS4 = 7.91534994289814532176e-04, PS5 = 3.47933107596021167570e-05;
    private const double QS1 = -2.40339491173441421878e+00, QS2 = 2.02094576023350569471e+00, QS3 = -6.88283971605453293030e-01, QS4 = 7.70381505559019352791e-02;

    /// <summary>The arc sine of <paramref name="x"/> (radians) for -1 to 1 (NaN outside it).</summary>
    internal static double Asin(double x)
    {
        if (double.IsNaN(x) || x > 1.0 || x < -1.0) return double.NaN;
        double ax = Math.Abs(x);
        double r;
        if (ax == 1.0)
        {
            r = Pio2Hi + Pio2Lo;
        }
        else if (ax < 0.5)
        {
            if (ax < 1.0 / 134217728) return x;
            double t = x * x;
            double p = t * (PS0 + (t * (PS1 + (t * (PS2 + (t * (PS3 + (t * (PS4 + (t * PS5))))))))));
            double q = 1 + (t * (QS1 + (t * (QS2 + (t * (QS3 + (t * QS4)))))));
            return x + (x * (p / q));
        }
        else
        {
            double t = (1 - ax) * 0.5;
            double p = t * (PS0 + (t * (PS1 + (t * (PS2 + (t * (PS3 + (t * (PS4 + (t * PS5))))))))));
            double q = 1 + (t * (QS1 + (t * (QS2 + (t * (QS3 + (t * QS4)))))));
            double s = Math.Sqrt(t);
            if (ax >= 0.975)
            {
                r = Pio2Hi - ((2 * (s + (s * (p / q)))) - Pio2Lo);
            }
            else
            {
                double w = BitConverter.Int64BitsToDouble(BitConverter.DoubleToInt64Bits(s) & unchecked((long)0xFFFFFFFF00000000UL));
                double c = (t - (w * w)) / (s + w);
                double pp = (2 * s * (p / q)) - (Pio2Lo - (2 * c));
                double qq = Pio4Hi - (2 * w);
                r = Pio4Hi - (pp - qq);
            }
        }

        return x < 0 ? -r : r;
    }

    /// <summary>The angle of the point (<paramref name="x"/>, <paramref name="y"/>) from -pi to pi, with the edges of <see cref="Math.Atan2(double, double)"/>:
    /// atan t = asin(t / sqrt(1 + t²)) for t up to 1, and pi / 2 minus it above.</summary>
    internal static double Atan2(double y, double x)
    {
        if (double.IsNaN(x) || double.IsNaN(y)) return double.NaN;
        if (y == 0) return x > 0 || (x == 0 && !double.IsNegative(x)) ? y : (double.IsNegative(y) ? -Math.PI : Math.PI);
        if (x == 0) return y > 0 ? Math.PI / 2 : -Math.PI / 2;
        double angle;
        if (double.IsInfinity(y))
        {
            angle = double.IsInfinity(x) ? (x > 0 ? Math.PI / 4 : 3 * Math.PI / 4) : Math.PI / 2;
        }
        else if (double.IsInfinity(x))
        {
            angle = x > 0 ? 0 : Math.PI;
        }
        else
        {
            double ay = Math.Abs(y), ax = Math.Abs(x);
            angle = ay <= ax ? AtanOfRatio(ay / ax) : (Math.PI / 2) - AtanOfRatio(ax / ay);
            if (x < 0) angle = Math.PI - angle;
        }

        return y < 0 ? -angle : angle;
    }

    /// <summary>atan t for t from 0 to 1.</summary>
    private static double AtanOfRatio(double t) => Asin(t / Math.Sqrt(1 + (t * t)));

    /// <summary>The cube root, with the sign of <paramref name="x"/>: Newton steps from a start made of the exponent (a fixed number of steps, the same on every machine).</summary>
    internal static double Cbrt(double x)
    {
        if (x == 0 || !double.IsFinite(x)) return x;
        double a = Math.Abs(x);
        // sample-math-ok: ScaleB(1, n) is the exact power of two 2^n; only the start of the Newton steps below
        double root = Math.ScaleB(1.0, Math.ILogB(a) / 3);
        for (int step = 0; step < 12; step++) root -= ((root * root * root) - a) / (3 * root * root);
        return x < 0 ? -root : root;
    }

    /// <summary>The sine of <paramref name="x"/> (radians).</summary>
    internal static double Sin(double x)
    {
        // only the polynomial this quadrant reads: the same number as SinCos gives
        if (!Turn(x, out double r, out int quadrant)) return double.NaN;
        double v = (quadrant & 1) == 0 ? SinPoly(r) : CosPoly(r);
        return quadrant < 2 ? v : -v;
    }

    /// <summary>The cosine of <paramref name="x"/> (radians).</summary>
    internal static double Cos(double x)
    {
        if (!Turn(x, out double r, out int quadrant)) return double.NaN;
        double v = (quadrant & 1) == 0 ? CosPoly(r) : SinPoly(r);
        return quadrant is 0 or 3 ? v : -v;
    }

    /// <summary>The tangent of <paramref name="x"/> (radians): the sine over the cosine.</summary>
    internal static double Tan(double x)
    {
        (double s, double c) = SinCos(x);
        return s / c;
    }

    /// <summary>The sine and the cosine of <paramref name="x"/> (radians) together.</summary>
    internal static (double Sin, double Cos) SinCos(double x)
    {
        if (!Turn(x, out double r, out int quadrant)) return (double.NaN, double.NaN);
        double s = SinPoly(r), c = CosPoly(r);
        return quadrant switch
        {
            0 => (s, c),
            1 => (c, -s),
            2 => (-s, -c),
            _ => (-c, s),
        };
    }

    // the quarter turn an angle is in, and what is left of it: |r| <= pi / 4
    private static bool Turn(double x, out double r, out int quadrant)
    {
        (r, quadrant) = (0, 0);
        if (double.IsNaN(x) || double.IsInfinity(x)) return false;
        double k = Math.Round(x * TwoOverPi);
        r = ((x - (k * PiOver2High)) - (k * PiOver2Mid)) - (k * PiOver2Low);
        quadrant = (int)((long)k & 3);
        return true;
    }

    // Taylor series of sin to degree 17 and of cos to degree 18, in Horner form: on |r| <= pi / 4 the first left-out term is below 1e-18
    private static double SinPoly(double r)
    {
        double r2 = r * r;
        double p = -1.0 / 355687428096000;   // -1/17!
        p = (p * r2) + (1.0 / 1307674368000);   // 1/15!
        p = (p * r2) - (1.0 / 6227020800);   // 1/13!
        p = (p * r2) + (1.0 / 39916800);   // 1/11!
        p = (p * r2) - (1.0 / 362880);   // 1/9!
        p = (p * r2) + (1.0 / 5040);   // 1/7!
        p = (p * r2) - (1.0 / 120);   // 1/5!
        p = (p * r2) + (1.0 / 6);   // 1/3!
        return r - (r * r2 * p);
    }

    private static double CosPoly(double r)
    {
        double r2 = r * r;
        double p = -1.0 / 6402373705728000;   // 1/18!
        p = (p * r2) + (1.0 / 20922789888000);   // 1/16!
        p = (p * r2) - (1.0 / 87178291200);   // 1/14!
        p = (p * r2) + (1.0 / 479001600);   // 1/12!
        p = (p * r2) - (1.0 / 3628800);   // 1/10!
        p = (p * r2) + (1.0 / 40320);   // 1/8!
        p = (p * r2) - (1.0 / 720);   // 1/6!
        p = (p * r2) + (1.0 / 24);   // 1/4!
        p = (p * r2) - 0.5;   // 1/2!
        return 1 + (r2 * p);
    }

    /// <summary>e to the power <paramref name="x"/>; 0 below -745 and infinity above 709.</summary>
    internal static double Exp(double x)
    {
        if (double.IsNaN(x)) return double.NaN;
        if (x < -745) return 0;
        if (x > 709) return double.PositiveInfinity;
        double k = Math.Round(x * OneOverLn2);
        double r = (x - (k * Ln2High)) - (k * Ln2Low);   // |r| <= ln 2 / 2
        // e^r by its Taylor series to degree 13 (the next term is below 3e-18 on |r| <= 0.35)
        double p = 1.0 / 6227020800;
        p = (p * r) + (1.0 / 479001600);
        p = (p * r) + (1.0 / 39916800);
        p = (p * r) + (1.0 / 3628800);
        p = (p * r) + (1.0 / 362880);
        p = (p * r) + (1.0 / 40320);
        p = (p * r) + (1.0 / 5040);
        p = (p * r) + (1.0 / 720);
        p = (p * r) + (1.0 / 120);
        p = (p * r) + (1.0 / 24);
        p = (p * r) + (1.0 / 6);
        p = (p * r) + 0.5;
        p = (p * r) + 1;
        p = (p * r) + 1;
        // sample-math-ok: multiplies by the exact power of two 2^k; no rounding on a normal result, the same on every machine
        return Math.ScaleB(p, (int)k);
    }

    /// <summary>10 to the power <paramref name="x"/> (a level in decibels is 10^(dB / 20)).</summary>
    internal static double Exp10(double x) => Exp(x * Ln10);

    /// <summary>2 to the power <paramref name="x"/> (octaves).</summary>
    internal static double Exp2(double x) => Exp(x * Ln2);

    /// <summary>The hyperbolic tangent: (e^2x - 1) / (e^2x + 1), with the sign kept and large values at ±1.</summary>
    internal static double Tanh(double x)
    {
        if (double.IsNaN(x) || x == 0) return x;   // tanh of -0 is -0: Math.Sign gives an int, so the sign of a zero would be lost below
        double a = Math.Abs(x);
        if (a > 20) return Math.Sign(x);
        double e = Exp(2 * a);
        return Math.Sign(x) * ((e - 1) / (e + 1));
    }

    /// <summary>
    /// The natural logarithm of a positive <paramref name="x"/>: the exponent of 2 is taken apart exactly, and Newton's method on <see cref="Exp"/> finds the rest
    /// (a fixed number of steps, so the same steps run on every machine). Not a number for less than zero.
    /// </summary>
    internal static double Log(double x)
    {
        if (double.IsNaN(x) || x < 0) return double.NaN;
        if (x == 0) return double.NegativeInfinity;
        if (double.IsPositiveInfinity(x)) return double.PositiveInfinity;
        int exponent = Math.ILogB(x);
        double m = Math.ScaleB(x, -exponent);   // sample-math-ok: 1 <= m < 2, exact power-of-two scaling of a finite number
        double y = (m - 1) - ((m - 1) * (m - 1) / 2);   // a start close to ln m
        for (int step = 0; step < 5; step++) y = y - 1 + (m / Exp(y));
        return y + (exponent * Ln2);
    }

    /// <summary>The logarithm in base 2 (octaves): the exponent of 2 exactly, plus <see cref="Log"/> of the rest over ln 2. A power of 2 gives its exponent exactly.</summary>
    internal static double Log2(double x)
    {
        if (double.IsNaN(x) || x <= 0 || double.IsPositiveInfinity(x)) return Log(x);
        int exponent = Math.ILogB(x);
        // sample-math-ok: exact power-of-two scaling into 1 <= m < 2, then the deterministic Log
        return exponent + (Log(Math.ScaleB(x, -exponent)) / LogOf2);
    }

    /// <summary>The logarithm in base 10 (a level in decibels is 20 log10 of the amplitude): <see cref="Log"/> over <see cref="LogOf10"/>. Edges as <see cref="Log"/>.</summary>
    internal static double Log10(double x) => Log(x) / LogOf10;

    /// <summary><paramref name="a"/> to the power <paramref name="b"/> for a positive base: e^(b ln a); 1 when b is 0, 0 for a base of 0 and a positive power.</summary>
    internal static double Pow(double a, double b)
    {
        if (b == 0) return 1;
        if (a == 0) return b > 0 ? 0 : double.PositiveInfinity;
        if (a < 0) return double.NaN;
        double log = a == 2 ? LogOf2 : a == 10 ? LogOf10 : Log(a);   // the same Log, computed once for the common bases
        return Exp(b * log);
    }

    /// <summary>Log(2), the value <see cref="Log"/> gives (not the constant ln 2: the bits are those of Log).</summary>
    internal static readonly double LogOf2 = Log(2);

    /// <summary>Log(10), the value <see cref="Log"/> gives.</summary>
    internal static readonly double LogOf10 = Log(10);

    /// <summary>Log(11), the value <see cref="Log"/> gives (the nectar volume curve).</summary>
    internal static readonly double LogOf11 = Log(11);

    /// <summary>Log(26), the value <see cref="Log"/> gives (the nectar knob).</summary>
    internal static readonly double LogOf26 = Log(26);
}
