// After OpenMPT soundlib/Snd_flt.cpp (BSD-3-Clause, see LICENSES/OpenMPT.txt).
using Ample.Speech;

namespace Ample.Tracker.Playing;

/// <summary>The numbers of the resonant filter, made once: a cutoff is a whole number of steps, so two tables give every frequency.</summary>
internal static class Filter
{
    /// <summary>Steps of an octave with the range of IT.</summary>
    internal const int Steps = 12288;

    /// <summary>Steps of an octave with the extended range of OpenMPT.</summary>
    internal const int WideSteps = 10240;

    /// <summary>110 x 2^(0.25 + n / 128) for n up to 7 octaves.</summary>
    internal static readonly double[] Coarse = MakeCoarse();

    /// <summary>2^(n / 12288), 96 values.</summary>
    internal static readonly double[] Fine = MakeFine(96, Steps);

    /// <summary>2^(n / 10240), 80 values.</summary>
    internal static readonly double[] WideFine = MakeFine(80, WideSteps);

    /// <summary>10^(-0.009375 n): the damping of a resonance.</summary>
    internal static readonly double[] Damping = MakeDamping();

    /// <summary>The frequency of a cutoff (0 to 127) with an envelope (-256 to 256), at most half the rate.</summary>
    internal static double Frequency(int cutoff, int envelope, bool wide, int rate)
    {
        int step = cutoff * (envelope + 256), size = wide ? 80 : 96;
        double hertz = Coarse[step / size] * (wide ? WideFine[step % size] : Fine[step % size]);
        return Math.Min(Math.Clamp(hertz, 120.0, 20000.0), rate * 0.5);
    }

    private static double[] MakeCoarse()
    {
        double[] table = new double[896];
        for (int i = 0; i < 896; i++) table[i] = 110 * DeterministicMath.Exp2(0.25 + i / 128.0);
        return table;
    }

    private static double[] MakeFine(int count, int octave)
    {
        double[] table = new double[count];
        for (int i = 0; i < count; i++) table[i] = DeterministicMath.Exp2((double)i / octave);
        return table;
    }

    private static double[] MakeDamping()
    {
        double[] table = new double[128];
        for (int i = 0; i < 128; i++) table[i] = DeterministicMath.Exp10(-0.009375 * i);
        return table;
    }
}
