using System.Numerics;

namespace Ample.Tracker.Foundations;

// The twin (web/lib/tracker/foundations/big.mjs) is written by hand over BigInt.

/// <summary>Whole numbers without a limit, as functions, so that C# and JavaScript read the same.</summary>
internal static class Big
{
    /// <summary>A whole number.</summary>
    internal static BigInteger Of(long value) => value;

    /// <summary>a times b.</summary>
    internal static BigInteger Mul(BigInteger a, BigInteger b) => a * b;

    /// <summary>a plus b.</summary>
    internal static BigInteger Add(BigInteger a, BigInteger b) => a + b;

    /// <summary>a minus b.</summary>
    internal static BigInteger Sub(BigInteger a, BigInteger b) => a - b;

    /// <summary>a divided by b above 0, rounded down.</summary>
    internal static long Floor(BigInteger a, BigInteger b)
    {
        BigInteger q = BigInteger.DivRem(a, b, out BigInteger rest);
        return (long)(rest.Sign < 0 ? q - 1 : q);
    }

    /// <summary>a divided by b, which goes into it.</summary>
    internal static BigInteger Exact(BigInteger a, BigInteger b) => a / b;

    /// <summary>The largest number that goes into both.</summary>
    internal static BigInteger Gcd(BigInteger a, BigInteger b) => BigInteger.GreatestCommonDivisor(a, b);

    /// <summary>Below 0, 0 or above 0 as a is smaller, equal or larger than b.</summary>
    internal static int Compare(BigInteger a, BigInteger b) => a.CompareTo(b);

    /// <summary>a divided by b above 0, as a double with at least 20 bits behind the point.</summary>
    internal static double Ratio(BigInteger a, BigInteger b) => (double)((a << 24) / b) / 16777216.0;
}
