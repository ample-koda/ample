// After OpenMPT soundlib/Tables.cpp and WindowedFIR.cpp (BSD-3-Clause, see LICENSES/OpenMPT.txt).
using Ample.Speech;

namespace Ample.Tracker.Playing;

/// <summary>The weights that read a sample between its frames, made once.</summary>
internal static class Kernel
{
    /// <summary>Places between two frames of the eight-point sinc.</summary>
    internal const int Phases = 4096;

    /// <summary>Four weights for each 1/256 of a frame, whole numbers of 1/16384.</summary>
    internal static readonly double[] Cubic = MakeCubic();

    /// <summary>Eight weights for each place, for a sample that is read at its own rate or slower.</summary>
    internal static readonly double[] Sinc = MakeSinc(9.6377, 0.97);

    /// <summary>The same for a sample that is read more than 1.1875 times as fast.</summary>
    internal static readonly double[] SincDown = MakeSinc(8.5, 0.5);

    /// <summary>The same for a sample that is read more than 1.5 times as fast.</summary>
    internal static readonly double[] SincDownMore = MakeSinc(7.0, 0.425);

    private static double[] MakeCubic()
    {
        double[] table = new double[1024];
        for (int i = 0; i < 256; i++)
        {
            double t = i / 256.0, tt = t * t, ttt = tt * t;
            table[i * 4] = Math.Truncate((-0.5 * t + tt - 0.5 * ttt) * 16384) / 16384;
            table[i * 4 + 1] = Math.Truncate((1 - 2.5 * tt + 1.5 * ttt) * 16384) / 16384;
            table[i * 4 + 2] = Math.Truncate((0.5 * t + 2 * tt - 1.5 * ttt) * 16384) / 16384;
            table[i * 4 + 3] = Math.Truncate((-0.5 * tt + 0.5 * ttt) * 16384) / 16384;
        }

        return table;
    }

    private static double[] MakeSinc(double beta, double cutoff)
    {
        double[] table = new double[Phases * 8];
        double all = Bessel(beta), wide = Math.PI * cutoff;
        for (int phase = 0; phase < Phases; phase++)
        {
            for (int tap = 0; tap < 8; tap++)
            {
                double x = 3 - tap + (double)phase / Phases, turn = x * wide, value = 1;
                if (x != 0) value = DeterministicMath.Sin(turn) * Bessel(beta * Math.Sqrt(Math.Max(0.0, 1 - x * x / 16))) / (all * turn);
                table[phase * 8 + tap] = value * cutoff;
            }
        }

        return table;
    }

    /// <summary>The modified Bessel function of order 0, by its series.</summary>
    internal static double Bessel(double y)
    {
        double sum = 1, term = 1, half = y * y / 4;
        for (int k = 1; k <= 40; k++)
        {
            term *= half / (k * k);
            sum += term;
        }

        return sum;
    }
}
