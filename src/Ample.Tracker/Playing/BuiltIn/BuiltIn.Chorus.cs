// After OpenMPT soundlib/plugins/dmo/Chorus.cpp and Flanger.cpp (BSD-3-Clause, see LICENSES/OpenMPT.txt).
using Ample.Speech;

namespace Ample.Tracker.Playing;

internal sealed partial class BuiltIn
{
    private void TuneChorus()
    {
        bool flanger = Kind == BuiltInKind.Flanger;
        int depth = flanger ? 3 : 1, shape = flanger ? 1 : 3;
        double samples = Knobs[6] * (flanger ? 4 : 20) * rate / 1000, turn = Knobs[2] * 10 / rate;
        bool square = Knobs[shape] < 0.5;
        k[0] = Knobs[0];
        k[1] = (-99 + Knobs[5] * 198) / 100;
        k[2] = Knobs[depth] * samples * 2048;
        k[3] = square ? turn * 2 : DeterministicMath.Sin(turn * Math.PI) * 2;
        n[0] = (int)Math.Floor(4096 * (samples + 2) + 0.5);
        n[1] = Whole(Knobs[4], 4);
        if (n[2] != (square ? 1 : 0) && Memory.Length > 0)
        {
            Memory[0] = 0;
            Memory[1] = square ? 0.5 : 1;
        }

        n[2] = square ? 1 : 0;
    }

    private void StartChorus()
    {
        Memory[0] = 0;
        Memory[1] = n[2] != 0 ? 0.5 : 1;
        Marks[1] = n[0];
        Marks[2] = n[0];
    }

    /// <summary>The frame of the line at a place in 1/4096 of one.</summary>
    private static int PlaceOf(int position, int size)
    {
        int place = position >> 12;
        return place >= size ? place - size : place;
    }

    private void RunChorus(double[] inL, double[] inR, double[] outL, double[] outR, int at, int frames)
    {
        bool flanger = Kind == BuiltInKind.Flanger && !old;
        int size = flanger ? Line.Length / 2 : Line.Length, other = flanger ? size : 0, base0 = n[0], phase = n[1], write = Marks[0], late = Marks[1], lateR = Marks[2];
        double wet = k[0], back = k[1], depth = k[2], step = k[3], low = Memory[0], high = Memory[1];
        for (int i = at; i < at + frames; i++)
        {
            double l = inL[i], r = inR[i];
            int read = PlaceOf((write << 12) + base0, size);
            if (flanger)
            {
                Line[write] = (float)Still(Line[read] * back + l);
                Line[size + write] = (float)Still(Line[size + read] * back + r);
            }
            else Line[write] = (float)Still(Line[read] * back + (l + r) * 0.5);

            double waveLow, waveHigh;
            if (n[2] != 0)
            {
                low += step;
                high += step;
                if (low > 1) low -= 2;
                if (high > 1) high -= 2;
                waveLow = Math.Abs(low) * 2 - 1;
                waveHigh = Math.Abs(high) * 2 - 1;
            }
            else
            {
                low += high * step;
                high -= low * step;
                waveLow = low;
                waveHigh = high;
            }

            if (flanger)
            {
                // the dry sound waits two frames
                double dryL = Memory[4], dryR = Memory[5];
                Memory[4] = Memory[2];
                Memory[5] = Memory[3];
                Memory[2] = l;
                Memory[3] = r;
                l = dryL;
                r = dryR;
            }

            int one = PlaceOf((write << 12) + late, size), two = one + 1 == size ? 0 : one + 1;
            double part = (late & 4095) / 4096.0, wetL = (Line[two] - Line[one]) * part + Line[one];
            one = PlaceOf((write << 12) + lateR, size);
            two = one + 1 == size ? 0 : one + 1;
            part = (lateR & 4095) / 4096.0;
            double wetR = (Line[other + two] - Line[other + one]) * part + Line[other + one];
            outL[i] = l + (wetL - l) * wet;
            outR[i] = r + (wetR - r) * wet;
            int swing = (int)(waveLow * depth), swingR = (int)((phase % 2 != 0 ? waveHigh : waveLow) * depth);
            late = base0 + (phase < 4 ? swing : -swing);
            lateR = base0 + (phase < 2 ? -swingR : swingR);
            write = write == 0 ? size - 1 : write - 1;
        }

        Marks[0] = write;
        Marks[1] = late;
        Marks[2] = lateR;
        Memory[0] = low;
        Memory[1] = high;
    }
}
