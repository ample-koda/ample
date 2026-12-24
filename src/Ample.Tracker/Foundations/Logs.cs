using Ample.Speech;

namespace Ample.Tracker.Foundations;

/// <summary>The logarithm that DeterministicMath does not have, with additions, multiplications and divisions only.</summary>
internal static class Logs
{
    /// <summary>The logarithm to base 2 of a number above 0, right to about 15 digits; whole powers of 2 are exact.</summary>
    internal static double Log2(double value)
    {
        double whole = 0, x = value;
        while (x >= 1.5) { x /= 2; whole += 1; }
        while (x < 0.75) { x *= 2; whole -= 1; }
        double z = (x - 1) / (x + 1), square = z * z, power = z, sum = 0;
        for (int k = 1; k < 60; k += 2)
        {
            sum += power / k;
            power *= square;
        }

        return whole + sum * 2 * 1.4426950408889634;
    }

    /// <summary>value to the power of a number.</summary>
    internal static double Pow(double value, double power) => DeterministicMath.Exp2(Log2(value) * power);
}
