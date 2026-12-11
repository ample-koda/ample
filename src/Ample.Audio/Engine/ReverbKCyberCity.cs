using Ample.Audio.Voice;

namespace Ample.Audio.Engine;

/// <summary>
/// kCyberCity (Airwindows, MIT, <c>kCyberCity.cpp</c> and the double path of <c>kCyberCityProc.cpp</c>) as <c>room { model kcybercity }</c>: a 3264 seat arena
/// of a 3 by 3 early-reflection network and a 6 by 6 feedback matrix of 37 delay lines per side, run at a reduced rate (Bezier undersampling) and wrapped in a
/// slew-driven smoothing of the high end. Translated statement for statement in doubles, in the original order of operations, with the original's
/// room-tone noise: the xorshift generator of the plugin is part of the sound (it moves the regen and the tone of the room), started at the values the
/// plugin takes from the C library's first two <c>rand()</c> calls. Only the dither that the double path has commented out is not there. The three knobs are
/// the plugin's own (regen, positin, dry/wet; 0 to 1). JavaScript twin: <c>KCyberCityModel</c> in web/lib/clientside-reverb-kcybercity.mjs.
/// </summary>
internal static class ReverbKCyberCity
{
    /// <summary>The plugin's own knob values: regen, positin, dry/wet.</summary>
    internal static readonly double[] Defaults = [0.5, 1.0, 0.5];

    /// <summary>pow(x, 3.0) of the C library, correctly rounded (Dekker's exact product).</summary>
    /// <param name="x">The base.</param>
    /// <returns>The cube.</returns>
    internal static double Cube(double x)
    {
        (double h1, double l1) = TwoProduct(x, x);
        (double ph, double pl) = TwoProduct(h1, x);
        pl += l1 * x;
        double s = ph + pl;
        return s + (pl - (s - ph));
    }

    private static (double Hi, double Lo) TwoProduct(double a, double b)
    {
        double p = a * b;
        double c = 134217729.0 * a;
        double ah = c - (c - a), al = a - ah;
        c = 134217729.0 * b;
        double bh = c - (c - b), bl = b - bh;
        return (p, ((((ah * bh) - p) + (ah * bl)) + (al * bh)) + (al * bl));
    }

    /// <summary>The room over a whole signal, the way a host runs the plugin: one block, the knobs as they are written.</summary>
    /// <param name="k">The knobs.</param>
    /// <param name="left">The left input (16-bit scale).</param>
    /// <param name="right">The right input (the left again for a mono source).</param>
    /// <param name="rate">The sample rate.</param>
    /// <param name="cancellationToken">Stops a long render.</param>
    /// <returns>Both sides, dry and wet as the plugin mixes them (16-bit scale).</returns>
    internal static (double[] Left, double[] Right) Process(
        KCyberCityKnobs k, double[] left, double[] right, int rate, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(k);
        ArgumentNullException.ThrowIfNull(left);
        ArgumentNullException.ThrowIfNull(right);
        Model model = new();
        model.Set(k.Regen, k.Position, k.DryWet, rate);
        double[] outLeft = new double[left.Length], outRight = new double[left.Length];
        for (int i = 0; i < left.Length; i++)
        {
            if ((i & 0xFFFF) == 0) cancellationToken.ThrowIfCancellationRequested();
            (double l, double r) = model.Next(left[i] / 32768.0, right[i] / 32768.0);
            outLeft[i] = l * 32768.0;
            outRight[i] = r * 32768.0;
        }

        return (outLeft, outRight);
    }

    /// <summary>The state of one room: the delay lines of both sides, the undersampling, the smoothing and the noise generators.</summary>
    internal sealed class Model
    {
        private const int d3A = 2114;
        private const int d3B = 3309;
        private const int d3C = 3425;
        private const int d3D = 2083;
        private const int d3E = 2178;
        private const int d3F = 2990;
        private const int d3G = 1880;
        private const int d3H = 1903;
        private const int d3I = 2801;
        private const int d6A = 1903;
        private const int d6B = 19;
        private const int d6C = 23;
        private const int d6D = 29;
        private const int d6E = 830;
        private const int d6F = 1449;
        private const int d6G = 41;
        private const int d6H = 43;
        private const int d6I = 47;
        private const int d6J = 1327;
        private const int d6K = 2178;
        private const int d6L = 1657;
        private const int d6M = 2114;
        private const int d6N = 384;
        private const int d6O = 73;
        private const int d6P = 79;
        private const int d6Q = 3309;
        private const int d6R = 2083;
        private const int d6S = 632;
        private const int d6T = 302;
        private const int d6U = 239;
        private const int d6V = 445;
        private const int d6W = 635;
        private const int d6X = 113;
        private const int d6Y = 127;
        private const int d6ZA = 131;
        private const int d6ZB = 2990;
        private const int d6ZC = 70;
        private const int d6ZD = 1880;
        private const int d6ZE = 151;
        private const int d6ZF = 222;
        private const int d6ZG = 24;
        private const int d6ZH = 2801;
        private const int d6ZI = 460;
        private const int d6ZJ = 3425;
        private const int d6ZK = 181;
        private static readonly int[] Early = [19, 23, 24, 29, 41, 43, 47, 70, 73, 79, 113, 127, 131, 151, 181, 222,
                239, 302, 384, 445, 460, 632, 635, 830, 1327, 1449, 1657, 1880, 1903, 2083, 2114, 2178, 2801, 2990,
                3309, 3425];
        private const int bez_AL = 0;
        private const int bez_AR = 1;
        private const int bez_BL = 2;
        private const int bez_BR = 3;
        private const int bez_CL = 4;
        private const int bez_CR = 5;
        private const int bez_SampL = 6;
        private const int bez_SampR = 7;
        private const int bez_cycle = 8;

        private readonly double[] a3AL = new double[d3A + 5];
        private readonly double[] a3AR = new double[d3A + 5];
        private readonly double[] a3BL = new double[d3B + 5];
        private readonly double[] a3BR = new double[d3B + 5];
        private readonly double[] a3CL = new double[d3C + 5];
        private readonly double[] a3CR = new double[d3C + 5];
        private readonly double[] a3DL = new double[d3D + 5];
        private readonly double[] a3DR = new double[d3D + 5];
        private readonly double[] a3EL = new double[d3E + 5];
        private readonly double[] a3ER = new double[d3E + 5];
        private readonly double[] a3FL = new double[d3F + 5];
        private readonly double[] a3FR = new double[d3F + 5];
        private readonly double[] a3GL = new double[d3G + 5];
        private readonly double[] a3GR = new double[d3G + 5];
        private readonly double[] a3HL = new double[d3H + 5];
        private readonly double[] a3HR = new double[d3H + 5];
        private readonly double[] a3IL = new double[d3I + 5];
        private readonly double[] a3IR = new double[d3I + 5];
        private readonly double[] a6AL = new double[d6A + 5];
        private readonly double[] a6AR = new double[d6A + 5];
        private readonly double[] a6BL = new double[d6B + 5];
        private readonly double[] a6BR = new double[d6B + 5];
        private readonly double[] a6CL = new double[d6C + 5];
        private readonly double[] a6CR = new double[d6C + 5];
        private readonly double[] a6DL = new double[d6D + 5];
        private readonly double[] a6DR = new double[d6D + 5];
        private readonly double[] a6EL = new double[d6E + 5];
        private readonly double[] a6ER = new double[d6E + 5];
        private readonly double[] a6FL = new double[d6F + 5];
        private readonly double[] a6FR = new double[d6F + 5];
        private readonly double[] a6GL = new double[d6G + 5];
        private readonly double[] a6GR = new double[d6G + 5];
        private readonly double[] a6HL = new double[d6H + 5];
        private readonly double[] a6HR = new double[d6H + 5];
        private readonly double[] a6IL = new double[d6I + 5];
        private readonly double[] a6IR = new double[d6I + 5];
        private readonly double[] a6JL = new double[d6J + 5];
        private readonly double[] a6JR = new double[d6J + 5];
        private readonly double[] a6KL = new double[d6K + 5];
        private readonly double[] a6KR = new double[d6K + 5];
        private readonly double[] a6LL = new double[d6L + 5];
        private readonly double[] a6LR = new double[d6L + 5];
        private readonly double[] a6ML = new double[d6M + 5];
        private readonly double[] a6MR = new double[d6M + 5];
        private readonly double[] a6NL = new double[d6N + 5];
        private readonly double[] a6NR = new double[d6N + 5];
        private readonly double[] a6OL = new double[d6O + 5];
        private readonly double[] a6OR = new double[d6O + 5];
        private readonly double[] a6PL = new double[d6P + 5];
        private readonly double[] a6PR = new double[d6P + 5];
        private readonly double[] a6QL = new double[d6Q + 5];
        private readonly double[] a6QR = new double[d6Q + 5];
        private readonly double[] a6RL = new double[d6R + 5];
        private readonly double[] a6RR = new double[d6R + 5];
        private readonly double[] a6SL = new double[d6S + 5];
        private readonly double[] a6SR = new double[d6S + 5];
        private readonly double[] a6TL = new double[d6T + 5];
        private readonly double[] a6TR = new double[d6T + 5];
        private readonly double[] a6UL = new double[d6U + 5];
        private readonly double[] a6UR = new double[d6U + 5];
        private readonly double[] a6VL = new double[d6V + 5];
        private readonly double[] a6VR = new double[d6V + 5];
        private readonly double[] a6WL = new double[d6W + 5];
        private readonly double[] a6WR = new double[d6W + 5];
        private readonly double[] a6XL = new double[d6X + 5];
        private readonly double[] a6XR = new double[d6X + 5];
        private readonly double[] a6YL = new double[d6Y + 5];
        private readonly double[] a6YR = new double[d6Y + 5];
        private readonly double[] a6ZAL = new double[d6ZA + 5];
        private readonly double[] a6ZAR = new double[d6ZA + 5];
        private readonly double[] a6ZBL = new double[d6ZB + 5];
        private readonly double[] a6ZBR = new double[d6ZB + 5];
        private readonly double[] a6ZCL = new double[d6ZC + 5];
        private readonly double[] a6ZCR = new double[d6ZC + 5];
        private readonly double[] a6ZDL = new double[d6ZD + 5];
        private readonly double[] a6ZDR = new double[d6ZD + 5];
        private readonly double[] a6ZEL = new double[d6ZE + 5];
        private readonly double[] a6ZER = new double[d6ZE + 5];
        private readonly double[] a6ZFL = new double[d6ZF + 5];
        private readonly double[] a6ZFR = new double[d6ZF + 5];
        private readonly double[] a6ZGL = new double[d6ZG + 5];
        private readonly double[] a6ZGR = new double[d6ZG + 5];
        private readonly double[] a6ZHL = new double[d6ZH + 5];
        private readonly double[] a6ZHR = new double[d6ZH + 5];
        private readonly double[] a6ZIL = new double[d6ZI + 5];
        private readonly double[] a6ZIR = new double[d6ZI + 5];
        private readonly double[] a6ZJL = new double[d6ZJ + 5];
        private readonly double[] a6ZJR = new double[d6ZJ + 5];
        private readonly double[] a6ZKL = new double[d6ZK + 5];
        private readonly double[] a6ZKR = new double[d6ZK + 5];
        private readonly double[] bez = new double[9];
        private readonly double[] avg32L = new double[33];
        private readonly double[] avg32R = new double[33];
        private readonly double[] avg16L = new double[17];
        private readonly double[] avg16R = new double[17];
        private readonly double[] avg8L = new double[9];
        private readonly double[] avg8R = new double[9];
        private readonly double[] avg4L = new double[5];
        private readonly double[] avg4R = new double[5];
        private readonly double[] avg2L = new double[3];
        private readonly double[] avg2R = new double[3];
        private readonly double[] post32L = new double[33];
        private readonly double[] post32R = new double[33];
        private readonly double[] post16L = new double[17];
        private readonly double[] post16R = new double[17];
        private readonly double[] post8L = new double[9];
        private readonly double[] post8R = new double[9];
        private readonly double[] post4L = new double[5];
        private readonly double[] post4R = new double[5];
        private readonly double[] post2L = new double[3];
        private readonly double[] post2R = new double[3];
        private int c3AL = 1, c3AR = 1, c3BL = 1, c3BR = 1, c3CL = 1, c3CR = 1, c3DL = 1, c3DR = 1, c3EL = 1, c3ER = 1,
                c3FL = 1, c3FR = 1, c3GL = 1, c3GR = 1, c3HL = 1, c3HR = 1, c3IL = 1, c3IR = 1, c6AL = 1, c6AR = 1,
                c6BL = 1, c6BR = 1, c6CL = 1, c6CR = 1, c6DL = 1, c6DR = 1, c6EL = 1, c6ER = 1, c6FL = 1, c6FR = 1,
                c6GL = 1, c6GR = 1, c6HL = 1, c6HR = 1, c6IL = 1, c6IR = 1, c6JL = 1, c6JR = 1, c6KL = 1, c6KR = 1,
                c6LL = 1, c6LR = 1, c6ML = 1, c6MR = 1, c6NL = 1, c6NR = 1, c6OL = 1, c6OR = 1, c6PL = 1, c6PR = 1,
                c6QL = 1, c6QR = 1, c6RL = 1, c6RR = 1, c6SL = 1, c6SR = 1, c6TL = 1, c6TR = 1, c6UL = 1, c6UR = 1,
                c6VL = 1, c6VR = 1, c6WL = 1, c6WR = 1, c6XL = 1, c6XR = 1, c6YL = 1, c6YR = 1, c6ZAL = 1, c6ZAR = 1,
                c6ZBL = 1, c6ZBR = 1, c6ZCL = 1, c6ZCR = 1, c6ZDL = 1, c6ZDR = 1, c6ZEL = 1, c6ZER = 1, c6ZFL = 1,
                c6ZFR = 1, c6ZGL = 1, c6ZGR = 1, c6ZHL = 1, c6ZHR = 1, c6ZIL = 1, c6ZIR = 1, c6ZJL = 1, c6ZJR = 1,
                c6ZKL = 1, c6ZKR = 1;
        private int ld3G = Early[27], ld3H = Early[28], ld3D = Early[29], ld3A = Early[30], ld3E = Early[31],
                ld3I = Early[32], ld3F = Early[33], ld3B = Early[34], ld3C = Early[35];
        private int earlyZero, avgPos, roomTimerL, roomTimerR;
        private double f6AL, f6BL, f6CL, f6DL, f6EL, f6FL, f6FR, f6LR, f6RR, f6XR, f6ZER, f6ZKR, avg6L, avg6R,
                lastDarkL, lastDarkR, roomNoiseL, roomNoiseR = 0.0006;
        private long fpdL = 2490677913L, fpdR = 3448036410L;
        private int slewsing, start;
        private double overallscale, reg6n, regenMax, derez, bezTrim, wet;

        /// <summary>A room at rest, the noise generators at the plugin's start values.</summary>
        internal Model() => Clear();

        private void Clear()
        {
            Array.Clear(a3AL);
            Array.Clear(a3AR);
            Array.Clear(a3BL);
            Array.Clear(a3BR);
            Array.Clear(a3CL);
            Array.Clear(a3CR);
            Array.Clear(a3DL);
            Array.Clear(a3DR);
            Array.Clear(a3EL);
            Array.Clear(a3ER);
            Array.Clear(a3FL);
            Array.Clear(a3FR);
            Array.Clear(a3GL);
            Array.Clear(a3GR);
            Array.Clear(a3HL);
            Array.Clear(a3HR);
            Array.Clear(a3IL);
            Array.Clear(a3IR);
            Array.Clear(a6AL);
            Array.Clear(a6AR);
            Array.Clear(a6BL);
            Array.Clear(a6BR);
            Array.Clear(a6CL);
            Array.Clear(a6CR);
            Array.Clear(a6DL);
            Array.Clear(a6DR);
            Array.Clear(a6EL);
            Array.Clear(a6ER);
            Array.Clear(a6FL);
            Array.Clear(a6FR);
            Array.Clear(a6GL);
            Array.Clear(a6GR);
            Array.Clear(a6HL);
            Array.Clear(a6HR);
            Array.Clear(a6IL);
            Array.Clear(a6IR);
            Array.Clear(a6JL);
            Array.Clear(a6JR);
            Array.Clear(a6KL);
            Array.Clear(a6KR);
            Array.Clear(a6LL);
            Array.Clear(a6LR);
            Array.Clear(a6ML);
            Array.Clear(a6MR);
            Array.Clear(a6NL);
            Array.Clear(a6NR);
            Array.Clear(a6OL);
            Array.Clear(a6OR);
            Array.Clear(a6PL);
            Array.Clear(a6PR);
            Array.Clear(a6QL);
            Array.Clear(a6QR);
            Array.Clear(a6RL);
            Array.Clear(a6RR);
            Array.Clear(a6SL);
            Array.Clear(a6SR);
            Array.Clear(a6TL);
            Array.Clear(a6TR);
            Array.Clear(a6UL);
            Array.Clear(a6UR);
            Array.Clear(a6VL);
            Array.Clear(a6VR);
            Array.Clear(a6WL);
            Array.Clear(a6WR);
            Array.Clear(a6XL);
            Array.Clear(a6XR);
            Array.Clear(a6YL);
            Array.Clear(a6YR);
            Array.Clear(a6ZAL);
            Array.Clear(a6ZAR);
            Array.Clear(a6ZBL);
            Array.Clear(a6ZBR);
            Array.Clear(a6ZCL);
            Array.Clear(a6ZCR);
            Array.Clear(a6ZDL);
            Array.Clear(a6ZDR);
            Array.Clear(a6ZEL);
            Array.Clear(a6ZER);
            Array.Clear(a6ZFL);
            Array.Clear(a6ZFR);
            Array.Clear(a6ZGL);
            Array.Clear(a6ZGR);
            Array.Clear(a6ZHL);
            Array.Clear(a6ZHR);
            Array.Clear(a6ZIL);
            Array.Clear(a6ZIR);
            Array.Clear(a6ZJL);
            Array.Clear(a6ZJR);
            Array.Clear(a6ZKL);
            Array.Clear(a6ZKR);
            Array.Clear(avg32L);
            Array.Clear(avg32R);
            Array.Clear(avg16L);
            Array.Clear(avg16R);
            Array.Clear(avg8L);
            Array.Clear(avg8R);
            Array.Clear(avg4L);
            Array.Clear(avg4R);
            Array.Clear(avg2L);
            Array.Clear(avg2R);
            Array.Clear(post32L);
            Array.Clear(post32R);
            Array.Clear(post16L);
            Array.Clear(post16R);
            Array.Clear(post8L);
            Array.Clear(post8R);
            Array.Clear(post4L);
            Array.Clear(post4R);
            Array.Clear(post2L);
            Array.Clear(post2R);
            Array.Clear(bez);
            bez[bez_cycle] = 1.0;
            c3AL = c3AR = c3BL = c3BR = c3CL = c3CR = c3DL = c3DR = c3EL = c3ER = c3FL = c3FR = c3GL = c3GR =
                    c3HL = c3HR = c3IL = c3IR = c6AL = c6AR = c6BL = c6BR = c6CL = c6CR = c6DL = c6DR =
                    c6EL = c6ER = c6FL = c6FR = c6GL = c6GR = c6HL = c6HR = c6IL = c6IR = c6JL = c6JR =
                    c6KL = c6KR = c6LL = c6LR = c6ML = c6MR = c6NL = c6NR = c6OL = c6OR = c6PL = c6PR =
                    c6QL = c6QR = c6RL = c6RR = c6SL = c6SR = c6TL = c6TR = c6UL = c6UR = c6VL = c6VR =
                    c6WL = c6WR = c6XL = c6XR = c6YL = c6YR = c6ZAL = c6ZAR = c6ZBL = c6ZBR = c6ZCL = c6ZCR =
                    c6ZDL = c6ZDR = c6ZEL = c6ZER = c6ZFL = c6ZFR = c6ZGL = c6ZGR = c6ZHL = c6ZHR = c6ZIL =
                    c6ZIR = c6ZJL = c6ZJR = c6ZKL = c6ZKR = 1;
            ld3G = Early[27];
            ld3H = Early[28];
            ld3D = Early[29];
            ld3A = Early[30];
            ld3E = Early[31];
            ld3I = Early[32];
            ld3F = Early[33];
            ld3B = Early[34];
            ld3C = Early[35];
            earlyZero = avgPos = roomTimerL = roomTimerR = 0;
            f6AL = f6BL = f6CL = f6DL = f6EL = f6FL = f6FR = f6LR = f6RR = f6XR = f6ZER = f6ZKR = avg6L =
                    avg6R = lastDarkL = lastDarkR = roomNoiseL = 0.0;
            roomNoiseR = 0.0006;
            fpdL = 2490677913L;
            fpdR = 3448036410L;
        }

        private (double Left, double Right) Frame(double inputSampleL, double inputSampleR)
        {
            if (Math.Abs(inputSampleL) < 1.18e-23) inputSampleL = fpdL * 1.18e-17;
            if (Math.Abs(inputSampleR) < 1.18e-23) inputSampleR = fpdR * 1.18e-17;
            double drySampleL = inputSampleL;
            double drySampleR = inputSampleR;
            bez[bez_cycle] += derez;
            bez[bez_SampL] += (inputSampleL * derez);
            bez[bez_SampR] += (inputSampleR * derez);
            if (bez[bez_cycle] > 1.0)
            {
                bez[bez_cycle] = 0.0;
                double earlyFloor = Math.Abs(inputSampleL) + Math.Abs(inputSampleR);
                switch (earlyZero)
                {
                    case 0:
                        earlyFloor = earlyFloor + Math.Abs(a3AL[c3AL]) + Math.Abs(a3AR[c3AR]);
                        if (ld3A != Early[start + 3] && earlyFloor < 0.06125)
                        {
                            for (int x = 0; x < d3A + 2; x++) { a3AL[x] = 0.0; a3AR[x] = 0.0; }
                            ld3A = Early[start + 3];
                        }
                        break;
                    case 1:
                        earlyFloor = earlyFloor + Math.Abs(a3BL[c3BL]) + Math.Abs(a3BR[c3BR]);
                        if (ld3B != Early[start + 7] && earlyFloor < 0.06125)
                        {
                            for (int x = 0; x < d3B + 2; x++) { a3BL[x] = 0.0; a3BR[x] = 0.0; }
                            ld3B = Early[start + 7];
                        }
                        break;
                    case 2:
                        earlyFloor = earlyFloor + Math.Abs(a3CL[c3CL]) + Math.Abs(a3CR[c3CR]);
                        if (ld3C != Early[start + 8] && earlyFloor < 0.06125)
                        {
                            for (int x = 0; x < d3C + 2; x++) { a3CL[x] = 0.0; a3CR[x] = 0.0; }
                            ld3C = Early[start + 8];
                        }
                        break;
                    case 3:
                        earlyFloor = earlyFloor + Math.Abs(a3DL[c3DL]) + Math.Abs(a3DR[c3DR]);
                        if (ld3D != Early[start + 2] && earlyFloor < 0.06125)
                        {
                            for (int x = 0; x < d3D + 2; x++) { a3DL[x] = 0.0; a3DR[x] = 0.0; }
                            ld3D = Early[start + 2];
                        }
                        break;
                    case 4:
                        earlyFloor = earlyFloor + Math.Abs(a3EL[c3EL]) + Math.Abs(a3ER[c3ER]);
                        if (ld3E != Early[start + 4] && earlyFloor < 0.06125)
                        {
                            for (int x = 0; x < d3E + 2; x++) { a3EL[x] = 0.0; a3ER[x] = 0.0; }
                            ld3E = Early[start + 4];
                        }
                        break;
                    case 5:
                        earlyFloor = earlyFloor + Math.Abs(a3FL[c3FL]) + Math.Abs(a3FR[c3FR]);
                        if (ld3F != Early[start + 6] && earlyFloor < 0.06125)
                        {
                            for (int x = 0; x < d3F + 2; x++) { a3FL[x] = 0.0; a3FR[x] = 0.0; }
                            ld3F = Early[start + 6];
                        }
                        break;
                    case 6:
                        earlyFloor = earlyFloor + Math.Abs(a3GL[c3GL]) + Math.Abs(a3GR[c3GR]);
                        if (ld3G != Early[start] && earlyFloor < 0.06125)
                        {
                            for (int x = 0; x < d3G + 2; x++) { a3GL[x] = 0.0; a3GR[x] = 0.0; }
                            ld3G = Early[start];
                        }
                        break;
                    case 7:
                        earlyFloor = earlyFloor + Math.Abs(a3HL[c3HL]) + Math.Abs(a3HR[c3HR]);
                        if (ld3H != Early[start + 1] && earlyFloor < 0.06125)
                        {
                            for (int x = 0; x < d3H + 2; x++) { a3HL[x] = 0.0; a3HR[x] = 0.0; }
                            ld3H = Early[start + 1];
                        }
                        break;
                    case 8:
                        earlyFloor = earlyFloor + Math.Abs(a3IL[c3IL]) + Math.Abs(a3IR[c3IR]);
                        if (ld3I != Early[start + 5] && earlyFloor < 0.06125)
                        {
                            for (int x = 0; x < d3I + 2; x++) { a3IL[x] = 0.0; a3IR[x] = 0.0; }
                            ld3I = Early[start + 5];
                        }
                        break;
                }
                earlyZero++; if (earlyZero > 8) earlyZero = 0;
                inputSampleL = (bez[bez_SampL]);
                inputSampleR = (bez[bez_SampR]);
                a3AL[c3AL] = inputSampleL;
                a3BL[c3BL] = inputSampleL;
                a3CL[c3CL] = inputSampleL;
                a3CR[c3CR] = inputSampleR;
                a3FR[c3FR] = inputSampleR;
                a3IR[c3IR] = inputSampleR;
                c3AL++; if (c3AL > ld3A) c3AL = 0;
                c3BL++; if (c3BL > ld3B) c3BL = 0;
                c3CL++; if (c3CL > ld3C) c3CL = 0;
                c3CR++; if (c3CR > ld3C) c3CR = 0;
                c3FR++; if (c3FR > ld3F) c3FR = 0;
                c3IR++; if (c3IR > ld3I) c3IR = 0;
                double hA = a3AL[c3AL - ((c3AL > ld3A) ? c3AL + 1 : 0)];
                double hB = a3BL[c3BL - ((c3BL > ld3B) ? c3BL + 1 : 0)];
                double hC = a3CL[c3CL - ((c3CL > ld3C) ? c3CL + 1 : 0)];
                double hD = a3CR[c3CR - ((c3CR > ld3C) ? c3CR + 1 : 0)];
                double hE = a3FR[c3FR - ((c3FR > ld3F) ? c3FR + 1 : 0)];
                double hF = a3IR[c3IR - ((c3IR > ld3I) ? c3IR + 1 : 0)];
                a3DL[c3DL] = (((hB + hC) * -2.0) + hA);
                a3EL[c3EL] = (((hA + hC) * -2.0) + hB);
                a3FL[c3FL] = (((hA + hB) * -2.0) + hC);
                a3BR[c3BR] = (((hE + hF) * -2.0) + hD);
                a3ER[c3ER] = (((hD + hF) * -2.0) + hE);
                a3HR[c3HR] = (((hD + hE) * -2.0) + hF);
                c3DL++; if (c3DL > ld3D) c3DL = 0;
                c3EL++; if (c3EL > ld3E) c3EL = 0;
                c3FL++; if (c3FL > ld3F) c3FL = 0;
                c3BR++; if (c3BR > ld3B) c3BR = 0;
                c3ER++; if (c3ER > ld3E) c3ER = 0;
                c3HR++; if (c3HR > ld3H) c3HR = 0;
                hA = a3DL[c3DL - ((c3DL > ld3D) ? c3DL + 1 : 0)];
                hB = a3EL[c3EL - ((c3EL > ld3E) ? c3EL + 1 : 0)];
                hC = a3FL[c3FL - ((c3FL > ld3F) ? c3FL + 1 : 0)];
                hD = a3BR[c3BR - ((c3BR > ld3B) ? c3BR + 1 : 0)];
                hE = a3ER[c3ER - ((c3ER > ld3E) ? c3ER + 1 : 0)];
                hF = a3HR[c3HR - ((c3HR > ld3H) ? c3HR + 1 : 0)];
                a3GL[c3GL] = (((hB + hC) * -2.0) + hA);
                a3HL[c3HL] = (((hA + hC) * -2.0) + hB);
                a3IL[c3IL] = (((hA + hB) * -2.0) + hC);
                a3AR[c3AR] = (((hE + hF) * -2.0) + hD);
                a3DR[c3DR] = (((hD + hF) * -2.0) + hE);
                a3GR[c3GR] = (((hD + hE) * -2.0) + hF);
                c3GL++; if (c3GL > ld3G) c3GL = 0;
                c3HL++; if (c3HL > ld3H) c3HL = 0;
                c3IL++; if (c3IL > ld3I) c3IL = 0;
                c3AR++; if (c3AR > ld3A) c3AR = 0;
                c3DR++; if (c3DR > ld3D) c3DR = 0;
                c3GR++; if (c3GR > ld3G) c3GR = 0;
                hA = a3GL[c3GL - ((c3GL > ld3G) ? c3GL + 1 : 0)];
                hB = a3HL[c3HL - ((c3HL > ld3H) ? c3HL + 1 : 0)];
                hC = a3IL[c3IL - ((c3IL > ld3I) ? c3IL + 1 : 0)];
                hD = a3AR[c3AR - ((c3AR > ld3A) ? c3AR + 1 : 0)];
                hE = a3DR[c3DR - ((c3DR > ld3D) ? c3DR + 1 : 0)];
                hF = a3GR[c3GR - ((c3GR > ld3G) ? c3GR + 1 : 0)];
                double earlyReflectionL = (((hB + hC) * -2.0) + hA) * -0.0625;
                double earlyReflectionR = (((hE + hF) * -2.0) + hD) * -0.0625;
                double applyNonlin = 1.0 - Math.Min(Math.Max(Math.Abs(inputSampleL), Math.Abs(inputSampleR)), 1.0);
                applyNonlin = 1.0 - (applyNonlin * applyNonlin * applyNonlin);
                inputSampleL -= earlyReflectionL;
                inputSampleR -= earlyReflectionR;
                roomTimerL++;
                if (roomTimerL > 19)
                {
                    roomTimerL = 0;
                    if (roomNoiseL > 0.0) roomNoiseL -= Math.Abs((fpdL / 4294967295.0) - 0.5) * 0.08625;
                    else roomNoiseL += Math.Abs((fpdL / 4294967295.0) - 0.5) * 0.08625;
                }
                else roomNoiseL += ((fpdL / 4294967295.0) - 0.5) * 0.08625;
                roomTimerR++;
                if (roomTimerR > 7)
                {
                    roomTimerR = 0;
                    if (roomNoiseR > Math.Min(reg6n + (applyNonlin * 0.00058), regenMax)) roomNoiseR -= Math.Abs((fpdR / 4294967295.0) - 0.5) * 0.000021;
                    else roomNoiseR += Math.Abs((fpdR / 4294967295.0) - 0.5) * 0.000021;
                }
                else roomNoiseR += ((fpdR / 4294967295.0) - 0.5) * 0.000021;
                a6AL[c6AL] = inputSampleL + ((f6BL + roomNoiseL) * roomNoiseR);
                a6BL[c6BL] = inputSampleL + (f6CL * roomNoiseR);
                a6CL[c6CL] = inputSampleL + (f6DL * roomNoiseR);
                a6DL[c6DL] = inputSampleL + (f6EL * roomNoiseR);
                a6EL[c6EL] = inputSampleL + (f6FL * roomNoiseR);
                a6FL[c6FL] = inputSampleL + (f6AL * roomNoiseR);
                a6FR[c6FR] = inputSampleR + ((f6LR + roomNoiseL) * roomNoiseR);
                a6LR[c6LR] = inputSampleR + (f6RR * roomNoiseR);
                a6RR[c6RR] = inputSampleR + (f6XR * roomNoiseR);
                a6XR[c6XR] = inputSampleR + (f6ZER * roomNoiseR);
                a6ZER[c6ZER] = inputSampleR + (f6ZKR * roomNoiseR);
                a6ZKR[c6ZKR] = inputSampleR + (f6FR * roomNoiseR);
                c6AL++; if (c6AL > d6A) c6AL = 0;
                c6BL++; if (c6BL > d6B) c6BL = 0;
                c6CL++; if (c6CL > d6C) c6CL = 0;
                c6DL++; if (c6DL > d6D) c6DL = 0;
                c6EL++; if (c6EL > d6E) c6EL = 0;
                c6FL++; if (c6FL > d6F) c6FL = 0;
                hA = a6AL[c6AL - ((c6AL > d6A) ? d6A + 1 : 0)];
                hB = a6BL[c6BL - ((c6BL > d6B) ? d6B + 1 : 0)];
                hC = a6CL[c6CL - ((c6CL > d6C) ? d6C + 1 : 0)];
                hD = a6DL[c6DL - ((c6DL > d6D) ? d6D + 1 : 0)];
                hE = a6EL[c6EL - ((c6EL > d6E) ? d6E + 1 : 0)];
                hF = a6FL[c6FL - ((c6FL > d6F) ? d6F + 1 : 0)];
                a6GL[c6GL] = ((hA * 2.0) - (hB + hC + hD + hE + hF));
                a6HL[c6HL] = ((hB * 2.0) - (hA + hC + hD + hE + hF));
                a6IL[c6IL] = ((hC * 2.0) - (hA + hB + hD + hE + hF));
                a6JL[c6JL] = ((hD * 2.0) - (hA + hB + hC + hE + hF));
                a6KL[c6KL] = ((hE * 2.0) - (hA + hB + hC + hD + hF));
                a6LL[c6LL] = ((hF * 2.0) - (hA + hB + hC + hD + hE));
                c6GL++; if (c6GL > d6G) c6GL = 0;
                c6HL++; if (c6HL > d6H) c6HL = 0;
                c6IL++; if (c6IL > d6I) c6IL = 0;
                c6JL++; if (c6JL > d6J) c6JL = 0;
                c6KL++; if (c6KL > d6K) c6KL = 0;
                c6LL++; if (c6LL > d6L) c6LL = 0;
                hA = a6GL[c6GL - ((c6GL > d6G) ? d6G + 1 : 0)];
                hB = a6HL[c6HL - ((c6HL > d6H) ? d6H + 1 : 0)];
                hC = a6IL[c6IL - ((c6IL > d6I) ? d6I + 1 : 0)];
                hD = a6JL[c6JL - ((c6JL > d6J) ? d6J + 1 : 0)];
                hE = a6KL[c6KL - ((c6KL > d6K) ? d6K + 1 : 0)];
                hF = a6LL[c6LL - ((c6LL > d6L) ? d6L + 1 : 0)];
                a6ML[c6ML] = ((hA * 2.0) - (hB + hC + hD + hE + hF));
                a6NL[c6NL] = ((hB * 2.0) - (hA + hC + hD + hE + hF));
                a6OL[c6OL] = ((hC * 2.0) - (hA + hB + hD + hE + hF));
                a6PL[c6PL] = ((hD * 2.0) - (hA + hB + hC + hE + hF));
                a6QL[c6QL] = ((hE * 2.0) - (hA + hB + hC + hD + hF));
                a6RL[c6RL] = ((hF * 2.0) - (hA + hB + hC + hD + hE));
                c6ML++; if (c6ML > d6M) c6ML = 0;
                c6NL++; if (c6NL > d6N) c6NL = 0;
                c6OL++; if (c6OL > d6O) c6OL = 0;
                c6PL++; if (c6PL > d6P) c6PL = 0;
                c6QL++; if (c6QL > d6Q) c6QL = 0;
                c6RL++; if (c6RL > d6R) c6RL = 0;
                hA = a6ML[c6ML - ((c6ML > d6M) ? d6M + 1 : 0)];
                hB = a6NL[c6NL - ((c6NL > d6N) ? d6N + 1 : 0)];
                hC = a6OL[c6OL - ((c6OL > d6O) ? d6O + 1 : 0)];
                hD = a6PL[c6PL - ((c6PL > d6P) ? d6P + 1 : 0)];
                hE = a6QL[c6QL - ((c6QL > d6Q) ? d6Q + 1 : 0)];
                hF = a6RL[c6RL - ((c6RL > d6R) ? d6R + 1 : 0)];
                a6SL[c6SL] = ((hA * 2.0) - (hB + hC + hD + hE + hF));
                a6TL[c6TL] = ((hB * 2.0) - (hA + hC + hD + hE + hF));
                a6UL[c6UL] = ((hC * 2.0) - (hA + hB + hD + hE + hF));
                a6VL[c6VL] = ((hD * 2.0) - (hA + hB + hC + hE + hF));
                a6WL[c6WL] = ((hE * 2.0) - (hA + hB + hC + hD + hF));
                a6XL[c6XL] = ((hF * 2.0) - (hA + hB + hC + hD + hE));
                c6SL++; if (c6SL > d6S) c6SL = 0;
                c6TL++; if (c6TL > d6T) c6TL = 0;
                c6UL++; if (c6UL > d6U) c6UL = 0;
                c6VL++; if (c6VL > d6V) c6VL = 0;
                c6WL++; if (c6WL > d6W) c6WL = 0;
                c6XL++; if (c6XL > d6X) c6XL = 0;
                hA = a6SL[c6SL - ((c6SL > d6S) ? d6S + 1 : 0)];
                hB = a6TL[c6TL - ((c6TL > d6T) ? d6T + 1 : 0)];
                hC = a6UL[c6UL - ((c6UL > d6U) ? d6U + 1 : 0)];
                hD = a6VL[c6VL - ((c6VL > d6V) ? d6V + 1 : 0)];
                hE = a6WL[c6WL - ((c6WL > d6W) ? d6W + 1 : 0)];
                hF = a6XL[c6XL - ((c6XL > d6X) ? d6X + 1 : 0)];
                a6YL[c6YL] = ((hA * 2.0) - (hB + hC + hD + hE + hF));
                a6ZAL[c6ZAL] = ((hB * 2.0) - (hA + hC + hD + hE + hF));
                a6ZBL[c6ZBL] = ((hC * 2.0) - (hA + hB + hD + hE + hF));
                a6ZCL[c6ZCL] = ((hD * 2.0) - (hA + hB + hC + hE + hF));
                a6ZDL[c6ZDL] = ((hE * 2.0) - (hA + hB + hC + hD + hF));
                a6ZEL[c6ZEL] = ((hF * 2.0) - (hA + hB + hC + hD + hE));
                c6YL++; if (c6YL > d6Y) c6YL = 0;
                c6ZAL++; if (c6ZAL > d6ZA) c6ZAL = 0;
                c6ZBL++; if (c6ZBL > d6ZB) c6ZBL = 0;
                c6ZCL++; if (c6ZCL > d6ZC) c6ZCL = 0;
                c6ZDL++; if (c6ZDL > d6ZD) c6ZDL = 0;
                c6ZEL++; if (c6ZEL > d6ZE) c6ZEL = 0;
                hA = a6YL[c6YL - ((c6YL > d6Y) ? d6Y + 1 : 0)];
                hB = a6ZAL[c6ZAL - ((c6ZAL > d6ZA) ? d6ZA + 1 : 0)];
                hC = a6ZBL[c6ZBL - ((c6ZBL > d6ZB) ? d6ZB + 1 : 0)];
                hD = a6ZCL[c6ZCL - ((c6ZCL > d6ZC) ? d6ZC + 1 : 0)];
                hE = a6ZDL[c6ZDL - ((c6ZDL > d6ZD) ? d6ZD + 1 : 0)];
                hF = a6ZEL[c6ZEL - ((c6ZEL > d6ZE) ? d6ZE + 1 : 0)];
                a6ZFL[c6ZFL] = ((hA * 2.0) - (hB + hC + hD + hE + hF));
                a6ZGL[c6ZGL] = ((hB * 2.0) - (hA + hC + hD + hE + hF));
                a6ZHL[c6ZHL] = ((hC * 2.0) - (hA + hB + hD + hE + hF));
                a6ZIL[c6ZIL] = ((hD * 2.0) - (hA + hB + hC + hE + hF));
                a6ZJL[c6ZJL] = ((hE * 2.0) - (hA + hB + hC + hD + hF));
                a6ZKL[c6ZKL] = ((hF * 2.0) - (hA + hB + hC + hD + hE));
                c6ZFL++; if (c6ZFL > d6ZF) c6ZFL = 0;
                c6ZGL++; if (c6ZGL > d6ZG) c6ZGL = 0;
                c6ZHL++; if (c6ZHL > d6ZH) c6ZHL = 0;
                c6ZIL++; if (c6ZIL > d6ZI) c6ZIL = 0;
                c6ZJL++; if (c6ZJL > d6ZJ) c6ZJL = 0;
                c6ZKL++; if (c6ZKL > d6ZK) c6ZKL = 0;
                hA = a6ZFL[c6ZFL - ((c6ZFL > d6ZF) ? d6ZF + 1 : 0)];
                hB = a6ZGL[c6ZGL - ((c6ZGL > d6ZG) ? d6ZG + 1 : 0)];
                hC = a6ZHL[c6ZHL - ((c6ZHL > d6ZH) ? d6ZH + 1 : 0)];
                hD = a6ZIL[c6ZIL - ((c6ZIL > d6ZI) ? d6ZI + 1 : 0)];
                hE = a6ZJL[c6ZJL - ((c6ZJL > d6ZJ) ? d6ZJ + 1 : 0)];
                hF = a6ZKL[c6ZKL - ((c6ZKL > d6ZK) ? d6ZK + 1 : 0)];
                f6FR = (((hA * 2.0) - (hB + hC + hD + hE + hF)) + avg6R) * 0.5;
                avg6R = ((hA * 2.0) - (hB + hC + hD + hE + hF));
                f6LR = ((hB * 2.0) - (hA + hC + hD + hE + hF));
                f6RR = ((hC * 2.0) - (hA + hB + hD + hE + hF));
                f6XR = ((hD * 2.0) - (hA + hB + hC + hE + hF));
                f6ZER = ((hE * 2.0) - (hA + hB + hC + hD + hF));
                f6ZKR = ((hF * 2.0) - (hA + hB + hC + hD + hE));
                inputSampleL = ((hA * 2.0) - (hB + hC + hD + hE + hF)) * 0.001953125;
                c6FR++; if (c6FR > d6F) c6FR = 0;
                c6LR++; if (c6LR > d6L) c6LR = 0;
                c6RR++; if (c6RR > d6R) c6RR = 0;
                c6XR++; if (c6XR > d6X) c6XR = 0;
                c6ZER++; if (c6ZER > d6ZE) c6ZER = 0;
                c6ZKR++; if (c6ZKR > d6ZK) c6ZKR = 0;
                hA = a6FR[c6FR - ((c6FR > d6F) ? d6F + 1 : 0)];
                hB = a6LR[c6LR - ((c6LR > d6L) ? d6L + 1 : 0)];
                hC = a6RR[c6RR - ((c6RR > d6R) ? d6R + 1 : 0)];
                hD = a6XR[c6XR - ((c6XR > d6X) ? d6X + 1 : 0)];
                hE = a6ZER[c6ZER - ((c6ZER > d6ZE) ? d6ZE + 1 : 0)];
                hF = a6ZKR[c6ZKR - ((c6ZKR > d6ZK) ? d6ZK + 1 : 0)];
                a6ER[c6ER] = ((hA * 2.0) - (hB + hC + hD + hE + hF));
                a6KR[c6KR] = ((hB * 2.0) - (hA + hC + hD + hE + hF));
                a6QR[c6QR] = ((hC * 2.0) - (hA + hB + hD + hE + hF));
                a6WR[c6WR] = ((hD * 2.0) - (hA + hB + hC + hE + hF));
                a6ZDR[c6ZDR] = ((hE * 2.0) - (hA + hB + hC + hD + hF));
                a6ZJR[c6ZJR] = ((hF * 2.0) - (hA + hB + hC + hD + hE));
                c6ER++; if (c6ER > d6E) c6ER = 0;
                c6KR++; if (c6KR > d6K) c6KR = 0;
                c6QR++; if (c6QR > d6Q) c6QR = 0;
                c6WR++; if (c6WR > d6W) c6WR = 0;
                c6ZDR++; if (c6ZDR > d6ZD) c6ZDR = 0;
                c6ZJR++; if (c6ZJR > d6ZJ) c6ZJR = 0;
                hA = a6ER[c6ER - ((c6ER > d6E) ? d6E + 1 : 0)];
                hB = a6KR[c6KR - ((c6KR > d6K) ? d6K + 1 : 0)];
                hC = a6QR[c6QR - ((c6QR > d6Q) ? d6Q + 1 : 0)];
                hD = a6WR[c6WR - ((c6WR > d6W) ? d6W + 1 : 0)];
                hE = a6ZDR[c6ZDR - ((c6ZDR > d6ZD) ? d6ZD + 1 : 0)];
                hF = a6ZJR[c6ZJR - ((c6ZJR > d6ZJ) ? d6ZJ + 1 : 0)];
                a6DR[c6DR] = ((hA * 2.0) - (hB + hC + hD + hE + hF));
                a6JR[c6JR] = ((hB * 2.0) - (hA + hC + hD + hE + hF));
                a6PR[c6PR] = ((hC * 2.0) - (hA + hB + hD + hE + hF));
                a6VR[c6VR] = ((hD * 2.0) - (hA + hB + hC + hE + hF));
                a6ZCR[c6ZCR] = ((hE * 2.0) - (hA + hB + hC + hD + hF));
                a6ZIR[c6ZIR] = ((hF * 2.0) - (hA + hB + hC + hD + hE));
                c6DR++; if (c6DR > d6D) c6DR = 0;
                c6JR++; if (c6JR > d6J) c6JR = 0;
                c6PR++; if (c6PR > d6P) c6PR = 0;
                c6VR++; if (c6VR > d6V) c6VR = 0;
                c6ZCR++; if (c6ZCR > d6ZC) c6ZCR = 0;
                c6ZIR++; if (c6ZIR > d6ZI) c6ZIR = 0;
                hA = a6DR[c6DR - ((c6DR > d6D) ? d6D + 1 : 0)];
                hB = a6JR[c6JR - ((c6JR > d6J) ? d6J + 1 : 0)];
                hC = a6PR[c6PR - ((c6PR > d6P) ? d6P + 1 : 0)];
                hD = a6VR[c6VR - ((c6VR > d6V) ? d6V + 1 : 0)];
                hE = a6ZCR[c6ZCR - ((c6ZCR > d6ZC) ? d6ZC + 1 : 0)];
                hF = a6ZIR[c6ZIR - ((c6ZIR > d6ZI) ? d6ZI + 1 : 0)];
                a6CR[c6CR] = ((hA * 2.0) - (hB + hC + hD + hE + hF));
                a6IR[c6IR] = ((hB * 2.0) - (hA + hC + hD + hE + hF));
                a6OR[c6OR] = ((hC * 2.0) - (hA + hB + hD + hE + hF));
                a6UR[c6UR] = ((hD * 2.0) - (hA + hB + hC + hE + hF));
                a6ZBR[c6ZBR] = ((hE * 2.0) - (hA + hB + hC + hD + hF));
                a6ZHR[c6ZHR] = ((hF * 2.0) - (hA + hB + hC + hD + hE));
                c6CR++; if (c6CR > d6C) c6CR = 0;
                c6IR++; if (c6IR > d6I) c6IR = 0;
                c6OR++; if (c6OR > d6O) c6OR = 0;
                c6UR++; if (c6UR > d6U) c6UR = 0;
                c6ZBR++; if (c6ZBR > d6ZB) c6ZBR = 0;
                c6ZHR++; if (c6ZHR > d6ZH) c6ZHR = 0;
                hA = a6CR[c6CR - ((c6CR > d6C) ? d6C + 1 : 0)];
                hB = a6IR[c6IR - ((c6IR > d6I) ? d6I + 1 : 0)];
                hC = a6OR[c6OR - ((c6OR > d6O) ? d6O + 1 : 0)];
                hD = a6UR[c6UR - ((c6UR > d6U) ? d6U + 1 : 0)];
                hE = a6ZBR[c6ZBR - ((c6ZBR > d6ZB) ? d6ZB + 1 : 0)];
                hF = a6ZHR[c6ZHR - ((c6ZHR > d6ZH) ? d6ZH + 1 : 0)];
                a6BR[c6BR] = ((hA * 2.0) - (hB + hC + hD + hE + hF));
                a6HR[c6HR] = ((hB * 2.0) - (hA + hC + hD + hE + hF));
                a6NR[c6NR] = ((hC * 2.0) - (hA + hB + hD + hE + hF));
                a6TR[c6TR] = ((hD * 2.0) - (hA + hB + hC + hE + hF));
                a6ZAR[c6ZAR] = ((hE * 2.0) - (hA + hB + hC + hD + hF));
                a6ZGR[c6ZGR] = ((hF * 2.0) - (hA + hB + hC + hD + hE));
                c6BR++; if (c6BR > d6B) c6BR = 0;
                c6HR++; if (c6HR > d6H) c6HR = 0;
                c6NR++; if (c6NR > d6N) c6NR = 0;
                c6TR++; if (c6TR > d6T) c6TR = 0;
                c6ZBR++; if (c6ZBR > d6ZB) c6ZBR = 0;
                c6ZGR++; if (c6ZGR > d6ZG) c6ZGR = 0;
                hA = a6BR[c6BR - ((c6BR > d6B) ? d6B + 1 : 0)];
                hB = a6HR[c6HR - ((c6HR > d6H) ? d6H + 1 : 0)];
                hC = a6NR[c6NR - ((c6NR > d6N) ? d6N + 1 : 0)];
                hD = a6TR[c6TR - ((c6TR > d6T) ? d6T + 1 : 0)];
                hE = a6ZAR[c6ZAR - ((c6ZAR > d6ZA) ? d6ZA + 1 : 0)];
                hF = a6ZGR[c6ZGR - ((c6ZGR > d6ZG) ? d6ZG + 1 : 0)];
                a6AR[c6AR] = ((hA * 2.0) - (hB + hC + hD + hE + hF));
                a6GR[c6GR] = ((hB * 2.0) - (hA + hC + hD + hE + hF));
                a6MR[c6MR] = ((hC * 2.0) - (hA + hB + hD + hE + hF));
                a6SR[c6SR] = ((hD * 2.0) - (hA + hB + hC + hE + hF));
                a6YR[c6YR] = ((hE * 2.0) - (hA + hB + hC + hD + hF));
                a6ZFR[c6ZFR] = ((hF * 2.0) - (hA + hB + hC + hD + hE));
                c6AR++; if (c6AR > d6A) c6AR = 0;
                c6GR++; if (c6GR > d6G) c6GR = 0;
                c6MR++; if (c6MR > d6M) c6MR = 0;
                c6SR++; if (c6SR > d6S) c6SR = 0;
                c6YR++; if (c6YR > d6Y) c6YR = 0;
                c6ZFR++; if (c6ZFR > d6ZF) c6ZFR = 0;
                hA = a6AR[c6AR - ((c6AR > d6A) ? d6A + 1 : 0)];
                hB = a6GR[c6GR - ((c6GR > d6G) ? d6G + 1 : 0)];
                hC = a6MR[c6MR - ((c6MR > d6M) ? d6M + 1 : 0)];
                hD = a6SR[c6SR - ((c6SR > d6S) ? d6S + 1 : 0)];
                hE = a6YR[c6YR - ((c6YR > d6Y) ? d6Y + 1 : 0)];
                hF = a6ZFR[c6ZFR - ((c6ZFR > d6ZF) ? d6ZF + 1 : 0)];
                f6AL = (((hA * 2.0) - (hB + hC + hD + hE + hF)) + avg6L) * 0.5;
                avg6L = ((hA * 2.0) - (hB + hC + hD + hE + hF));
                f6BL = ((hB * 2.0) - (hA + hC + hD + hE + hF));
                f6CL = ((hC * 2.0) - (hA + hB + hD + hE + hF));
                f6DL = ((hD * 2.0) - (hA + hB + hC + hE + hF));
                f6EL = ((hE * 2.0) - (hA + hB + hC + hD + hF));
                f6FL = ((hF * 2.0) - (hA + hB + hC + hD + hE));
                inputSampleR = ((hA * 2.0) - (hB + hC + hD + hE + hF)) * 0.001953125;
                inputSampleL += earlyReflectionL;
                inputSampleR += earlyReflectionR;
                bez[bez_CL] = bez[bez_BL];
                bez[bez_BL] = bez[bez_AL];
                bez[bez_AL] = inputSampleL;
                bez[bez_SampL] = 0.0;
                bez[bez_CR] = bez[bez_BR];
                bez[bez_BR] = bez[bez_AR];
                bez[bez_AR] = inputSampleR;
                bez[bez_SampR] = 0.0;
            }
            double X = bez[bez_cycle] * bezTrim;
            inputSampleL = (bez[bez_BL] + (bez[bez_CL] * (1.0 - X) * (1.0 - X)) + (bez[bez_BL] * 2.0 * (1.0 - X) * X) + (bez[bez_AL] * X * X)) * -0.0625;
            inputSampleR = (bez[bez_BR] + (bez[bez_CR] * (1.0 - X) * (1.0 - X)) + (bez[bez_BR] * 2.0 * (1.0 - X) * X) + (bez[bez_AR] * X * X)) * -0.0625;
            double darkSampleL = inputSampleL;
            double darkSampleR = inputSampleR;
            if (avgPos > 31) avgPos = 0;
            if (slewsing > 31)
            {
                avg32L[avgPos] = darkSampleL; avg32R[avgPos] = darkSampleR;
                darkSampleL = 0.0; darkSampleR = 0.0;
                for (int x = 0; x < 32; x++) { darkSampleL += avg32L[x]; darkSampleR += avg32R[x]; }
                darkSampleL /= 32.0; darkSampleR /= 32.0;
            }
            if (slewsing > 15)
            {
                avg16L[avgPos % 16] = darkSampleL; avg16R[avgPos % 16] = darkSampleR;
                darkSampleL = 0.0; darkSampleR = 0.0;
                for (int x = 0; x < 16; x++) { darkSampleL += avg16L[x]; darkSampleR += avg16R[x]; }
                darkSampleL /= 16.0; darkSampleR /= 16.0;
            }
            if (slewsing > 7)
            {
                avg8L[avgPos % 8] = darkSampleL; avg8R[avgPos % 8] = darkSampleR;
                darkSampleL = 0.0; darkSampleR = 0.0;
                for (int x = 0; x < 8; x++) { darkSampleL += avg8L[x]; darkSampleR += avg8R[x]; }
                darkSampleL /= 8.0; darkSampleR /= 8.0;
            }
            if (slewsing > 3)
            {
                avg4L[avgPos % 4] = darkSampleL; avg4R[avgPos % 4] = darkSampleR;
                darkSampleL = 0.0; darkSampleR = 0.0;
                for (int x = 0; x < 4; x++) { darkSampleL += avg4L[x]; darkSampleR += avg4R[x]; }
                darkSampleL /= 4.0; darkSampleR /= 4.0;
            }
            if (slewsing > 1)
            {
                avg2L[avgPos % 2] = darkSampleL; avg2R[avgPos % 2] = darkSampleR;
                darkSampleL = 0.0; darkSampleR = 0.0;
                for (int x = 0; x < 2; x++) { darkSampleL += avg2L[x]; darkSampleR += avg2R[x]; }
                darkSampleL /= 2.0; darkSampleR /= 2.0;
            }
            double avgSlewL = Math.Min(Math.Abs(lastDarkL - inputSampleL) * 0.09384 * overallscale, 1.0);
            avgSlewL = 1.0 - (1.0 - avgSlewL * 1.0 - avgSlewL);
            inputSampleL = (inputSampleL * (1.0 - avgSlewL)) + (darkSampleL * avgSlewL);
            lastDarkL = darkSampleL;
            double avgSlewR = Math.Min(Math.Abs(lastDarkR - inputSampleR) * 0.09384 * overallscale, 1.0);
            avgSlewR = 1.0 - (1.0 - avgSlewR * 1.0 - avgSlewR);
            inputSampleR = (inputSampleR * (1.0 - avgSlewR)) + (darkSampleR * avgSlewR);
            lastDarkR = darkSampleR;
            inputSampleL = (inputSampleL * wet) + (drySampleL * (1.0 - wet));
            inputSampleR = (inputSampleR * wet) + (drySampleR * (1.0 - wet));
            fpdL ^= (fpdL << 13) & 0xFFFFFFFFL; fpdL ^= fpdL >> 17; fpdL ^= (fpdL << 5) & 0xFFFFFFFFL;
            fpdR ^= (fpdR << 13) & 0xFFFFFFFFL; fpdR ^= fpdR >> 17; fpdR ^= (fpdR << 5) & 0xFFFFFFFFL;
            if (((fpdL - fpdR) & 0xFFFFFFFFL) < 1073741824 || ((fpdR - fpdL) & 0xFFFFFFFFL) < 1073741824)
            {
                fpdR ^= (fpdR << 13) & 0xFFFFFFFFL; fpdR ^= fpdR >> 17; fpdR ^= (fpdR << 5) & 0xFFFFFFFFL;
            }
            return (inputSampleL, inputSampleR);
        }

        /// <summary>The values of a block: the knobs (0 to 1) and the rate. Safe to call again at any block (a turn keeps the tail).</summary>
        /// <param name="regen">Regen (A).</param>
        /// <param name="position">Positin (B), which of the 27 early-reflection layouts.</param>
        /// <param name="dryWet">Dry/Wet (C).</param>
        /// <param name="rate">The sample rate.</param>
        internal void Set(double regen, double position, double dryWet, int rate)
        {
            float a = (float)regen, b = (float)position, c = (float)dryWet;
            overallscale = 1.0;
            overallscale /= 44100.0;
            overallscale *= rate;
            slewsing = (int)Math.Floor(overallscale * 2.0);
            if (slewsing < 2) slewsing = 2;
            if (slewsing > 32) slewsing = 32;
            reg6n = (1.0 - Cube(1.0 - a)) * 0.0013425;
            regenMax = 0.0013425;
            derez = 1.0;
            derez = Math.Min(Math.Max(derez / overallscale, 0.0005), 1.0);
            int bezFraction = (int)(1.0 / derez);
            bezTrim = (double)bezFraction / (bezFraction + 1.0);
            derez = 1.0 / bezFraction;
            bezTrim = 1.0 - (derez * bezTrim);
            start = (int)(b * 27.0);
            wet = c;
        }

        /// <summary>One frame (the plugin's samples at full scale 1.0).</summary>
        /// <param name="left">The left input.</param>
        /// <param name="right">The right input.</param>
        /// <returns>The two outputs.</returns>
        internal (double Left, double Right) Next(double left, double right) => Frame(left, right);

        /// <summary>Empties the room and starts the noise again (a new instance without allocating).</summary>
        internal void Reset() => Clear();
    }
}
