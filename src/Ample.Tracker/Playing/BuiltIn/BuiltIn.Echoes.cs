// After OpenMPT soundlib/plugins/dmo/Echo.cpp, DigiBoosterEcho.cpp and SymMODEcho.cpp (BSD-3-Clause, see LICENSES/OpenMPT.txt).
using Ample.Speech;

namespace Ample.Tracker.Playing;

internal sealed partial class BuiltIn
{
    private void TuneEcho()
    {
        double back = Knobs[1];
        k[0] = Knobs[0];
        k[1] = back;
        k[2] = Math.Sqrt(1 - back * back);
        n[2] = Knobs[4] > 0.5 ? 1 : 0;

        // sounds that cross over take the delay of the side they come from
        n[0] = (int)Math.Min(rate * 2, (1 + Knobs[2 + n[2]] * 1999) * rate / 1000);
        n[1] = (int)Math.Min(rate * 2, (1 + Knobs[3 - n[2]] * 1999) * rate / 1000);
    }

    private void RunEcho(double[] inL, double[] inR, double[] outL, double[] outR, int at, int frames)
    {
        int size = rate * 2, write = Marks[0], cross = n[2];
        double wet = k[0], back = k[1], first = k[2];
        for (int i = at; i < at + frames; i++)
        {
            int left = write - n[0], right = write - n[1];
            if (left < 0) left += size;
            if (right < 0) right += size;
            double l = inL[i], r = inR[i], lateL = Line[left * 2 + cross], lateR = Line[right * 2 + 1 - cross];
            Line[write * 2] = (float)Still(l * first + lateL * back);
            Line[write * 2 + 1] = (float)Still(r * first + lateR * back);
            outL[i] = l * (1 - wet) + lateL * wet;
            outR[i] = r * (1 - wet) + lateR * wet;
            write++;
            if (write == size) write = 0;
        }

        Marks[0] = write;
    }

    private static int Whole(double value, int most) => (int)Math.Floor(value * most + 0.5);

    private void TuneDigiBooster()
    {
        int delay = Whole(Knobs[0], 255), back = Whole(Knobs[1], 255), mix = Whole(Knobs[2], 255), cross = Whole(Knobs[3], 255);
        n[0] = (int)Math.Min(Line.Length / 2 - 1, ((long)(delay != 0 ? delay : 167) * rate + 250) / 500);
        k[0] = mix / 256.0;
        k[1] = (256 - mix) / 256.0;
        k[2] = cross * back / 65536.0;
        k[3] = cross * (256 - back) / 65536.0;
        k[4] = (cross - 256) * back / 65536.0;
        k[5] = (cross - 256) * (back - 256) / 65536.0;
    }

    private void RunDigiBooster(double[] inL, double[] inR, double[] outL, double[] outR, int at, int frames)
    {
        int size = Line.Length / 2, write = Marks[0];
        for (int i = at; i < at + frames; i++)
        {
            int read = write - n[0];
            if (read < 0) read += size;
            double l = inL[i], r = inR[i], lateL = Line[read * 2], lateR = Line[read * 2 + 1];
            Line[write * 2] = (float)Still(l * k[5] + r * k[3] + lateL * k[4] + lateR * k[2]);
            Line[write * 2 + 1] = (float)Still(r * k[5] + l * k[3] + lateR * k[4] + lateL * k[2]);
            outL[i] = l * k[1] + lateL * k[0];
            outR[i] = r * k[1] + lateR * k[0];
            write++;
            if (write == size) write = 0;
        }

        Marks[0] = write;
    }

    /// <summary>The frames of 127 ticks at 32 BPM: the longest echo.</summary>
    private int SymTicks() => 127 * (rate * 5 / 64 + 1) + 1;

    private void TuneSymMod()
    {
        int kind = Whole(Knobs[0], 127), back = Whole(Knobs[2], 127);
        if (kind > 4) kind = 0;
        n[0] = kind;
        n[1] = Whole(Knobs[1], 127);
        k[0] = kind == 3 ? 1 - DeterministicMath.Exp2(-(back + 1.0)) : DeterministicMath.Exp2(-back);
    }

    private void RunSymMod(double[] inL, double[] inR, double[] outL, double[] outR, int at, int frames)
    {
        int size = Line.Length / 2, write = Marks[0], kind = n[0];
        int delay = (int)Math.Clamp((long)n[1] * Marks[1], 1, size - 1);
        double back = k[0];
        for (int i = at; i < at + frames; i++)
        {
            double l = inL[i], r = inR[i];
            if (kind == 0)
            {
                // an echo that is off keeps what is in its line
                outL[i] = l;
                outR[i] = r;
                continue;
            }

            int read = write - delay;
            if (read < 0) read += size;
            double lateL = Line[read * 2], lateR = Line[read * 2 + 1], allL = l + lateL, allR = r + lateR, middle = lateL + (l + r) * 0.5;
            Line[write * 2] = (float)Still((kind == 1 ? allL : kind == 4 ? middle : allR) * back);
            Line[write * 2 + 1] = (float)Still((kind == 1 ? allR : kind == 4 ? middle : allL) * back);
            outL[i] = allL;
            outR[i] = allR;
            write++;
            if (write == size) write = 0;
        }

        Marks[0] = write;
    }
}
