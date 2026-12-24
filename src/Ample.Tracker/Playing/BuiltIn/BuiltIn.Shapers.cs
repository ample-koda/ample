// After OpenMPT soundlib/plugins/dmo/Compressor.cpp, Distortion.cpp, Gargle.cpp and ParamEq.cpp (BSD-3-Clause, see LICENSES/OpenMPT.txt).
using Ample.Speech;

namespace Ample.Tracker.Playing;

internal sealed partial class BuiltIn
{
    private void TuneCompressor()
    {
        double each = rate / 1000.0;
        k[0] = Decibels(-60 + Knobs[0] * 120);
        k[1] = DeterministicMath.Exp10(-1 / ((0.01 + Knobs[1] * 499.99) * each));
        k[2] = DeterministicMath.Exp10(-1 / ((50 + Knobs[2] * 2950) * each));
        k[3] = Math.Min(1, ((-60 + Knobs[3] * 60) * 0.16609640474436813 + 32) / 32);
        k[4] = 1 - 1 / (1 + Knobs[4] * 99);
        n[0] = (int)(Knobs[5] * 4 * each + 2);
    }

    private void RunCompressor(double[] inL, double[] inR, double[] outL, double[] outR, int at, int frames)
    {
        int size = Line.Length / 2, write = Marks[0], ahead = (n[0] + size - 1) / 4096;
        double peak = Memory[0], floor = k[3];
        for (int i = at; i < at + frames; i++)
        {
            double l = inL[i], r = inR[i];
            Line[write * 2] = (float)l;
            Line[write * 2 + 1] = (float)r;
            double loud = Math.Abs(LogGain((Math.Abs(l) + Math.Abs(r)) * 536870912.0, 31, 5)) / 2147483648.0;
            peak = loud + (peak - loud) * (peak <= loud ? k[1] : k[2]);
            double gain = Math.Clamp((floor - Math.Max(peak, floor)) * k[4] + 0.9999999, 0.0, 0.9999999);
            int read = (ahead + write) % size;
            double all = PowerOf(gain) * k[0];
            outL[i] = Line[read * 2] * all;
            outR[i] = Line[read * 2 + 1] * all;
            write = write == 0 ? size - 1 : write - 1;
        }

        Marks[0] = write;
        Memory[0] = peak;
    }

    /// <summary>The way back from the logarithm: 0 to 1 becomes 2 to the power of 32 times that less 32, in straight pieces.</summary>
    private static double PowerOf(double gain)
    {
        double all = Math.Floor(gain * 2147483648.0), size = all % 67108864 * 32;
        int exponent = (int)Math.Floor(all / 67108864);
        if (exponent != 0)
        {
            size += 2147483648.0;
            exponent--;
        }

        return Math.Floor(size / (1L << (31 - exponent))) / 2147483648.0;
    }

    private void TuneDistortion()
    {
        double b = Math.Sqrt((2 * DeterministicMath.Cos(TurnOf(Knobs[2])) + 3) / 5);
        k[0] = Math.Sqrt(1 - b * b);
        k[1] = b;
        int edge = (int)(2 + Knobs[1] * 29), width = 0;
        while (edge >> width != 0) width++;
        n[0] = edge;
        n[1] = width;
        double middle = -DeterministicMath.Cos(TurnOf(Knobs[3])), half = TurnOf(Knobs[4]) / 2;
        double sine = DeterministicMath.Sin(half), cosine = DeterministicMath.Cos(half), narrow = (cosine - sine) / (cosine + sine);

        // what makes every edge as loud, rounded to hundredths; that of 9 stands out in OpenMPT, and so it does here
        double even = edge == 9 ? 1.76 : Math.Floor(((1 << width) - 1) * 100.0 / edge + 0.5) / 100;
        k[2] = Decibels(-60 + Knobs[0] * 60) * Math.Sqrt(1 - middle * middle) * Math.Sqrt(1 - narrow * narrow) * even;
        k[3] = middle * (1 + narrow);
        k[4] = narrow;
    }

    /// <summary>A frequency of the distortion as an angle per frame, at most half a turn.</summary>
    private double TurnOf(double knob) => 2 * Math.PI * Math.Min(0.5, (100 + knob * 7900) / rate);

    private void RunDistortion(double[] inL, double[] inR, double[] outL, double[] outR, int at, int frames)
    {
        for (int side = 0; side < 2; side++)
        {
            double[] from = side == 0 ? inL : inR, to = side == 0 ? outL : outR;
            double before = Memory[side * 3], one = Memory[side * 3 + 1], two = Memory[side * 3 + 2];
            for (int i = at; i < at + frames; i++)
            {
                before = Still(from[i] * k[0] + before * k[1]);
                double y = LogGain(before * 1073741824.0, n[0], n[1]) / 1073741824.0 * k[2] - one * k[3] - two * k[4];
                two = one;
                one = Still(y);
                to[i] = y;
            }

            Memory[side * 3] = before;
            Memory[side * 3 + 1] = one;
            Memory[side * 3 + 2] = two;
        }
    }

    private void TuneGargle()
    {
        n[0] = Math.Max(2, rate / (Whole(Knobs[0], 999) + 1));
        n[1] = Knobs[1] < 0.5 ? 1 : 0;
        if (Marks.Length > 0 && Marks[0] >= n[0]) Marks[0] = 0;
    }

    private void RunGargle(double[] inL, double[] inR, double[] outL, double[] outR, int at, int frames)
    {
        int count = Marks[0], period = n[0], half = period / 2;
        for (int i = at; i < at + frames; i++)
        {
            double gain = n[1] != 0 ? (double)(count < half ? count : period - count) / half : count < half ? 1 : 0;
            outL[i] = inL[i] * gain;
            outR[i] = inR[i] * gain;
            count++;
            if (count >= period) count = 0;
        }

        Marks[0] = count;
    }

    private void TuneEqualizer()
    {
        double hertz = Math.Min(80 + Knobs[0] * 15920, Math.Max(80, rate / 3.0)), a = DeterministicMath.Exp10((Knobs[2] - 0.5) * 30 / 40);
        double turn = 2 * Math.PI * hertz / rate, sine = DeterministicMath.Sin(turn), cosine = DeterministicMath.Cos(turn);
        double wide = (1 + Knobs[1] * 35) * 0.028881132523331052 * turn / sine;
        double alpha = sine * (DeterministicMath.Exp(wide) - DeterministicMath.Exp(-wide)) / 2, all = 1 + alpha / a;
        k[0] = (1 + alpha * a) / all;
        k[1] = -2 * cosine / all;
        k[2] = (1 - alpha * a) / all;
        k[3] = (1 - alpha / a) / all;
        n[0] = Knobs[2] == 0.5 ? 1 : 0;
    }

    private void RunEqualizer(double[] inL, double[] inR, double[] outL, double[] outR, int at, int frames)
    {
        for (int side = 0; side < 2; side++)
        {
            double[] from = side == 0 ? inL : inR, to = side == 0 ? outL : outR;
            int m = side * 4;
            for (int i = at; i < at + frames; i++)
            {
                double x = from[i], y = x;
                if (n[0] == 0)
                {
                    y = Still(k[0] * x + k[1] * Memory[m] + k[2] * Memory[m + 1] - k[1] * Memory[m + 2] - k[3] * Memory[m + 3]);
                    Memory[m + 1] = Memory[m];
                    Memory[m] = x;
                    Memory[m + 3] = Memory[m + 2];
                    Memory[m + 2] = y;
                }

                to[i] = y;
            }
        }
    }
}
