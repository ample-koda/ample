// After OpenMPT soundlib/plugins/dmo/WavesReverb.cpp and I3DL2Reverb.cpp (BSD-3-Clause, see LICENSES/OpenMPT.txt).
using Ample.Speech;
using Ample.Tracker.Foundations;

namespace Ample.Tracker.Playing;

internal sealed partial class BuiltIn
{
    private const double Gold = 0.61803401;

    // WavesReverb: four combs of 4096 frames, then two pairs of all-passes of 1024
    private const int PassStart = 16384;

    private static int Rounded(double value) => (int)Math.Floor(value + 0.5);

    private void TuneWaves()
    {
        int d0 = Rounded(rate * 0.045), d1 = Rounded(d0 * 1.18920707), d2 = Rounded(d1 * 1.18920707), d3 = Rounded(d2 * 1.18920707);
        int d4 = Rounded((d0 + d2) * 0.11546667), d5 = Rounded((d1 + d3) * 0.11546667);
        n[0] = d0 - d4;
        n[1] = d2 - d4;
        n[2] = d1 - d5;
        n[3] = d3 - d5;
        n[4] = d4;
        n[5] = d5;
        double slow = -3000 / (rate * (0.001 + Knobs[2] * 2999.999)), high = slow * (1 / (0.001 + Knobs[3] * 0.998) - 1), sum = 0;
        k[0] = Faded(d4 * slow);
        k[1] = Faded(d5 * slow);
        for (int pair = 0; pair < 4; pair++)
        {
            double one = Faded(n[pair] * slow), two = (1 - Faded((n[pair] + n[4 + pair / 2]) * high)) * 0.5, three = one * k[pair / 2];
            double four = three * (((three + 1) * three + 1) * three + 1) + 1;
            k[2 + pair * 2] = one * (1 - two);
            k[3 + pair * 2] = one * two;
            sum += four * four;
        }

        double gain = Decibels(-96 + Knobs[0] * 96), mix = DeterministicMath.Exp10((-96 + Knobs[1] * 96) / 10);
        k[10] = Math.Sqrt(Math.Max(0, 1 - mix)) * gain;
        k[11] = Math.Sqrt(mix) * (4 / Math.Sqrt(sum) * gain);
    }

    private void RunWaves(double[] inL, double[] inR, double[] outL, double[] outR, int at, int frames)
    {
        int comb = Marks[0], pass = Marks[1];
        for (int i = at; i < at + frames; i++)
        {
            double l = inL[i], r = inR[i];
            int c0 = ((n[0] + comb) & 4095) * 4, c1 = ((n[1] + comb) & 4095) * 4 + 1, c2 = ((n[2] + comb) & 4095) * 4 + 2, c3 = ((n[3] + comb) & 4095) * 4 + 3;
            double old0 = Line[((n[0] + comb + 1) & 4095) * 4], old1 = Line[((n[1] + comb + 1) & 4095) * 4 + 1];
            double old2 = Line[((n[2] + comb + 1) & 4095) * 4 + 2], old3 = Line[((n[3] + comb + 1) & 4095) * 4 + 3];
            double a0 = Line[c0], a1 = Line[c1], a2 = Line[c2], a3 = Line[c3];
            int p = PassStart + pass * 4, q = PassStart + ((n[4] + pass) & 1023) * 4, s = PassStart + ((n[5] + pass) & 1023) * 4;
            double one = a1 * Gold + Line[q] * k[0], two = Line[q + 1] * k[0] - a0 * Gold;
            double three = a3 * Gold + Line[s + 2] * k[1], four = Line[s + 3] * k[1] - a2 * Gold;
            Line[p] = (float)Still(two * Gold + a0);
            Line[p + 1] = (float)Still(a1 - one * Gold);
            Line[p + 2] = (float)Still(four * Gold + a2);
            Line[p + 3] = (float)Still(a3 - three * Gold);
            Line[c0] = (float)one;
            Line[c1] = (float)two;
            Line[c2] = (float)three;
            Line[c3] = (float)four;
            outL[i] = l * k[10] + one + three;
            outR[i] = r * k[10] + two + four;
            int w = comb * 4;
            Line[w] = (float)Still(one * k[2] + old0 * k[3] + l * k[11]);
            Line[w + 1] = (float)Still(two * k[4] + old1 * k[5] + r * k[11]);
            Line[w + 2] = (float)Still(three * k[6] + old2 * k[7] - r * k[11]);
            Line[w + 3] = (float)Still(four * k[8] + old3 * k[9] + l * k[11]);
            comb = (comb - 1) & 4095;
            pass = (pass - 1) & 1023;
        }

        Marks[0] = comb;
        Marks[1] = pass;
    }

    // I3DL2: 12 lines of the tail (6 left, 6 right), one that is not there, two of the early echoes, two inputs, two that cross over
    private static readonly int[] LineMs = [67, 62, 53, 43, 32, 22, 75, 69, 60, 48, 36, 25, 0, 3, 3, 407, 400, 10, 10];
    private static readonly int[] LineMore = [5, 5, 5, 5, 5, 5, 5, 5, 5, 5, 5, 5, 0, 0, 0, 1, 1, 0, 0];
    private static readonly double[] EarlyParts = [1, 1, 0, 0.1078, 0.1768, 0.2727, 0.3953, 0.5386, 0.6899, 0.8306, 0.94, 0.98];

    /// <summary>The frames of all lines at the full rate, and a table of where each begins.</summary>
    private int ReverbLength()
    {
        int all = 0;
        for (int i = 0; i < 19; i++)
        {
            n[i] = all;
            all += (int)((long)rate * LineMs[i] / 1000) + LineMore[i] + 1;
        }

        return all;
    }

    /// <summary>k: 0 to 12 decay, 13 to 25 damping, then room filter, early level, tail left, tail right, diffusion. n: 0 to 18 the start of
    /// each line, 19 to 37 its length, 38 and 39 whether there are more lines and the full rate.</summary>
    private void TuneReverb()
    {
        int quality = Whole(Knobs[12], 3);
        bool full = (quality & 2) != 0;
        double own = full ? rate : rate / 2, room = -10000 + Knobs[0] * 10000;
        n[38] = quality & 1;
        n[39] = full ? 1 : 0;
        for (int i = 0; i < 19; i++)
        {
            n[19 + i] = (int)((long)own * LineMs[i] / 1000) + LineMore[i];
        }

        k[30] = Knobs[9] * 0.618034;
        k[27] = Math.Min(1, DeterministicMath.Exp10((room - 10000 + Knobs[5] * 11000) / 2000)) * 0.761;
        double high = DeterministicMath.Exp10((-10000 + Knobs[1] * 10000) / 1000), turn = (20 + Knobs[11] * 19980) * 2 * Math.PI / own;
        k[26] = 0;
        if (high != 1)
        {
            double w = Math.Min(0.9999, DeterministicMath.Cos(turn)), under = w * high * high * w * 4 + high * 8 - high * high * 4 - high * w * 8;
            k[26] = Math.Clamp((w * high * 2 - 2 + Math.Sqrt(Math.Max(0, under))) / (high * 2 - 2), 0.0, 1.0);
        }

        TapReverb(own);
        double left = 1, right = 1, sumLeft = 0, sumRight = 0;
        for (int step = 0; step < 6; step++)
        {
            int at = 5 - step;
            if (step is 2 or 3 && n[38] == 0) continue;
            if (step == 4)
            {
                Decay(12, own, turn);
                left *= k[12] * k[12];
                right *= k[12] * k[12];
            }

            left *= Decay(at, own, turn);
            right *= Decay(at + 6, own, turn);
            double part = step == 0 ? 0.0225 : step == 1 ? 0.04 : step == 2 ? 0.1225 : 0.1444;
            sumLeft += (step == 4 ? right : left) * part;
            sumRight += (step == 4 ? left : right) * part;
        }

        double level = Math.Min(1, DeterministicMath.Exp10((room - 10000 + Knobs[7] * 12000) / 2000)), rest = Math.Max(0, 1 - (left + right) * 0.5);
        k[28] = level * Math.Sqrt(rest / sumLeft);
        k[29] = level * Math.Sqrt(rest / sumRight);
    }

    // k: 31 to 42 hold the taps of the early echoes, in frames; Taps those of the tail
    private readonly int[] taps = new int[19];

    private void TapReverb(double own)
    {
        double first = Knobs[6] * 0.3, tail = Math.Max(Knobs[8] * 0.1, 0.005), dense = Math.Min((Knobs[10] + 0.1) * 0.9091, 1);
        for (int i = 0; i < 12; i++) k[31 + i] = Math.Floor((tail * EarlyParts[i] + first + (i == 0 ? 0.007 : 0)) * own);
        double far = 1, less = 1;
        for (int i = 0; i < 6; i++)
        {
            far *= less;
            less *= 0.93;
            taps[i] = (int)(dense * 0.067 * own * far);
            taps[i + 6] = (int)(dense * 0.075 * own * far);
        }

        taps[12] = (int)(0.01 * own);
        taps[13] = (int)(0.00325 * own);
        taps[14] = (int)(0.00353 * own);
        taps[17] = n[36] - 1;
        taps[18] = n[37] - 1;
    }

    /// <summary>The decay and the damping of a line; gives the energy that comes through it.</summary>
    private double Decay(int line, double own, double turn)
    {
        double ratio = 0.1 + Knobs[4] * 1.9, edge = ratio > 1 ? Math.PI : turn;
        double one = Decibels(taps[line] / own * -60 / (0.1 + Knobs[3] * 19.9)), two = 0;
        double a = (Logs.Pow(one, 2 - 2 / ratio) - 1) / (1 - DeterministicMath.Cos(edge));
        if (a != 0 && double.IsFinite(a))
        {
            double b = -2 * a - 2, under = b * b - a * a * 4, root = under > 0 ? Math.Sqrt(under) : 0;
            two = (root - b) / (a + a);
            if (Math.Abs(two) > 1) two = (-b - root) / (a + a);
            if (!double.IsFinite(two)) two = 0;
        }

        k[line] = one;
        k[13 + line] = two;
        double energy = one * one, spread = k[30] * k[30];
        return spread + energy / (1 - spread * energy) * (1 - spread) * (1 - spread);
    }

    private double At(int line, int tap)
    {
        int place = (Marks[line] + tap) % Math.Max(1, n[19 + line]);
        return Line[n[line] + place];
    }

    private void Put(int line, double value) => Line[n[line] + Marks[line]] = (float)Still(value);

    /// <summary>One line of the tail: it decays, loses its highs and spreads the sound.</summary>
    private double Pass(int line, double value)
    {
        double late = At(line, taps[line]);
        late += (Memory[line] - late) * k[13 + line];
        Memory[line] = Still(late);
        double result = late * k[line] + value * k[30];
        Put(line, value - result * k[30]);
        return result;
    }

    /// <summary>Memory: 0 to 11 the damping of the lines, 12 and 13 that of the room, 14 and 15 what goes round, 16 and 17 the last result, 18
    /// and 19 the one before, 20 and 21 the input that waits at half the rate, 22 and 23 the damping of the lines that cross
    /// over. Marks[20] is 1 between two frames at half the rate.</summary>
    private void RunReverb(double[] inL, double[] inR, double[] outL, double[] outR, int at, int frames)
    {
        for (int i = at; i < at + frames; i++)
        {
            double l = inL[i], r = inR[i];
            if (n[39] != 0)
            {
                StepReverb(l, r);
                outL[i] = Memory[16];
                outR[i] = Memory[17];
                continue;
            }

            if (Marks[20] == 0)
            {
                Memory[20] = l;
                Memory[21] = r;
                Marks[20] = 1;
                outL[i] = (Memory[18] + Memory[16]) * 0.5;
                outR[i] = (Memory[19] + Memory[17]) * 0.5;
                continue;
            }

            Marks[20] = 0;
            outL[i] = Memory[16];
            outR[i] = Memory[17];
            StepReverb((Memory[20] + l) * 0.5, (Memory[21] + r) * 0.5);
        }
    }

    private void StepReverb(double inL, double inR)
    {
        double left = (Memory[12] - inL) * k[26] + inL, right = (Memory[13] - inR) * k[26] + inR;
        Memory[12] = Still(left);
        Memory[13] = Still(right);
        Put(15, left);
        Put(16, right);
        double early = At(15, (int)k[33]) * 0.68 - At(15, (int)k[35]) * 0.5 - At(15, (int)k[37]) * 0.62 - At(15, (int)k[39]) * 0.5 - At(15, (int)k[41]) * 0.62;
        double other = At(16, (int)k[34]) * 0.707 - At(16, (int)k[36]) * 0.6 - At(16, (int)k[38]) * 0.5 - At(16, (int)k[40]) * 0.6 - At(16, (int)k[42]) * 0.5;
        if (n[38] != 0)
        {
            double was = early;
            early = At(13, taps[13]) + was * 0.618034;
            Put(13, was - early * 0.618034);
            was = other;
            other = At(14, taps[14]) + was * 0.618034;
            Put(14, was - other * 0.618034);
        }

        double roundL = At(15, (int)k[31]) + Memory[14], roundR = At(16, (int)k[32]) + Memory[15], sumL = 0, sumR = 0;
        double goL = (roundR - roundL) * 0.707, goR = (roundL + roundR) * -0.707;
        for (int step = 0; step < 6; step++)
        {
            int line = 5 - step;
            if (step is 2 or 3 && n[38] == 0) continue;
            if (step == 4)
            {
                double lateL = At(17, taps[17]) * k[12], lateR = At(18, taps[18]) * k[12];
                Put(17, goL);
                Put(18, goR);
                goL = Still((Memory[22] - lateL) * k[25] + lateL);
                goR = Still((Memory[23] - lateR) * k[25] + lateR);
                Memory[22] = goL;
                Memory[23] = goR;
            }

            goL = Pass(line, goL);
            goR = Pass(line + 6, goR);
            double part = step == 0 ? -0.15 : step == 1 ? -0.2 : step == 2 ? 0.35 : step == 4 ? 0.38 : -0.38;
            sumL += (step == 4 ? goR : goL) * part;
            sumR += (step == 4 ? goL : goR) * part;
        }

        Memory[14] = Still(goL);
        Memory[15] = Still(goR);
        Memory[18] = Memory[16];
        Memory[19] = Memory[17];
        Memory[16] = early * k[27] + sumL * k[28];
        Memory[17] = other * k[27] + sumR * k[29];
        for (int i = 0; i < 19; i++)
        {
            if (n[19 + i] > 0) Marks[i] = Marks[i] == 0 ? n[19 + i] - 1 : Marks[i] - 1;
        }
    }
}
