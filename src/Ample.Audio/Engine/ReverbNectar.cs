using Ample.Audio.Voice;

namespace Ample.Audio.Engine;

/// <summary>What the Studio reads of the measured reverb.</summary>
public static class NectarReverb
{
    /// <summary>The T60 at mid frequencies of <c>room { model nectar }</c> in seconds, from the decay and size knobs (0..1); the Studio shows it too.</summary>
    /// <param name="decay">The decay knob.</param>
    /// <param name="size">The size knob.</param>
    /// <returns>Seconds.</returns>
    public static double Seconds(double decay, double size)
    {
        double sized = Math.Max(size, 0.01) / 0.402;
        double a0 = 29.4 * EngineMath.Pow(decay + 0.006, 1.02) * EngineMath.Pow(sized, -0.07), b0 = 0.36 * size;
        return Math.Sqrt((a0 * a0) + (b0 * b0));
    }
}

/// <summary>
/// The measured reverb <c>room { model nectar }</c> (plan/flp-import/reverb-nectar-spec.md): a pre-delay, an onset that grows with the size and starts with a
/// negative tap, four input diffusers, a feedback delay network of eight lines with a decay per band (the lows ring longer), damping and colour inside the loop,
/// and a first-order low cut and high cut outside it. The two sides have their own lines and signs, so a mono source gives two tails that do not correlate, and
/// the right one starts later. Linear and deterministic; powers, sines and tangents come from <see cref="EngineMath"/>. JavaScript twin:
/// <c>nectarWet</c> in web/lib/clientside-reverb-nectar.mjs, sample for sample.
/// </summary>
internal static class ReverbNectar
{
    private const int N = 8;
    private const double Log10E = 0.4342944819032518;

    // the lines against the base length of the size, and the signs into and out of the network, per side (left, right); fixed, so every render is the same
    private static readonly double[][] Lines = [[1, 1.137, 1.271, 1.389, 1.523, 1.657, 1.781, 1.913], [1.021, 1.163, 1.297, 1.421, 1.549, 1.684, 1.811, 1.949]];
    private static readonly double[][] InSigns = [[1, -1, 1, 1, -1, 1, -1, -1], [-1, 1, 1, -1, 1, -1, -1, 1]];
    private static readonly double[][] OutSigns = [[1, 1, -1, 1, -1, -1, 1, -1], [1, -1, -1, 1, 1, 1, -1, -1]];

    // the input diffusers: their lengths against the onset, and their gains at diffusion 1
    private static readonly double[][] Diffusers = [[0.40, 0.53, 0.67, 0.83], [0.43, 0.57, 0.71, 0.89]];
    private static readonly double[] DiffuserGains = [0.75, 0.72, 0.70, 0.68];

    // the early fill above size 0.402: taps of the diffused input between the first sound and the first pass of the shortest line, their places
    // (against that pass) and signs per side; fixed, so every render is the same
    private static readonly double[][] Fill =
    [
        [0.07, 0.13, 0.19, 0.24, 0.31, 0.36, 0.43, 0.48, 0.55, 0.61, 0.66, 0.73, 0.78, 0.85, 0.9, 0.96],
        [0.04, 0.1, 0.16, 0.22, 0.27, 0.34, 0.39, 0.46, 0.51, 0.58, 0.63, 0.7, 0.75, 0.82, 0.87, 0.94],
    ];

    private static readonly double[][] FillSigns =
        [[1, -1, -1, 1, -1, 1, 1, -1, 1, 1, -1, -1, 1, -1, 1, -1], [-1, 1, 1, -1, 1, -1, 1, 1, -1, 1, -1, 1, -1, -1, 1, -1]];

    // damping: knob, extra decay A (dB/s) at the highs, its half point fd (Hz), the -3 dB point of the low pass on the starting spectrum (Hz)
    private static readonly double[][] Damping =
        [[0, 58.6, 1202, 673], [0.1, 50.1, 5229, 3756], [0.166, 43.4, 6850, 5499], [0.3, 37.8, 10851, 8486], [0.5, 28.2, 14215, 11867], [1, 0, 14215, 0]];

    /// <summary>One line of the network: its length, its broadband loss per pass, the low shelf (b0 b1 b2 a1 a2) and the first-order shelves (b0 b1 a1).</summary>
    internal sealed record Loop(int Length, double Gain, double[]? Low, double[][] Shelves);

    /// <summary>What the knobs set for one side.</summary>
    internal sealed record Design(
        int Pre, (int Length, double Gain)[] Diffusers, Loop[] Loops, double OutGain, double Early, (int Delay, double Gain)[] Fill, double StartPole, double[]? ColourStart,
        double HighCut, double LowCut, double[] InSigns, double[] OutSigns, double Seconds);

    /// <summary>
    /// The pole of the high cut: -3 dB at 450 + 21600 x knob Hz at any rate. The measured filter is off from 0.49 x 44.1 kHz (21609 Hz, knob 0.98) up, so it
    /// is off there at 48 and 96 kHz too, not a low pass near 22 kHz.
    /// </summary>
    internal static double HighCutPole(double knob, int rate)
    {
        double hz = 450 + (21600 * knob);
        return hz >= HighCutOffHz ? 0 : LowPassPole(hz, rate);
    }

    /// <summary>From this corner up the high cut is off (0.49 x 44.1 kHz, where the measured filter has no effect).</summary>
    internal const double HighCutOffHz = 0.49 * 44100;

    /// <summary>The pole a of a one-pole low pass y += (1 - a)(x - y) with -3 dB at <paramref name="hz"/>; 0 (no filter) at or above 0.49 of the rate.</summary>
    internal static double LowPassPole(double hz, int rate)
    {
        if (!(hz > 0) || hz >= 0.49 * rate) return 0;
        double t = 2 - EngineMath.Cos(2 * Math.PI * hz / rate);
        return t - Math.Sqrt((t * t) - 1);
    }

    /// <summary>The pole a of the first-order high pass (1 + a) / 2 (1 - 1/z) / (1 - a/z) with -3 dB at <paramref name="hz"/>.</summary>
    internal static double HighPassPole(double hz, int rate)
    {
        (double s, double c) = EngineMath.SinCos(2 * Math.PI * Math.Min(hz, 0.45 * rate) / rate);
        return (1 - s) / c;
    }

    /// <summary>
    /// A first-order shelf: gain <paramref name="g0"/> at 0 Hz, <paramref name="gInf"/> at the top, the geometric mean of the two at <paramref name="hz"/>. A half
    /// point above a fifth of the rate is not warped to it: the shelf then has the analog shape at a fifth of the rate and reaches gInf at the top. Null when flat.
    /// </summary>
    internal static double[]? Shelf(double g0, double gInf, double hz, int rate)
    {
        if (g0 == gInf) return null;
        double at = Math.Min(hz, 0.2 * rate), part = at * at / ((at * at) + (hz * hz)), w = EngineMath.Tan(Math.PI * at / rate);
        double k = Math.Sqrt(w * w * (1 - part) / part) * Math.Sqrt(gInf / g0);
        return [(gInf + (g0 * k)) / (1 + k), ((g0 * k) - gInf) / (1 + k), (k - 1) / (1 + k)];
    }

    /// <summary>A second-order shelf with Butterworth poles: |H|^2 goes as (g0^2 W^4 + gInf^2 f^4) / (W^4 + f^4), the geometric mean at <paramref name="hz"/>.</summary>
    internal static double[]? Shelf2(double g0, double gInf, double hz, int rate)
    {
        if (g0 == gInf) return null;
        double k = EngineMath.Tan(Math.PI * Math.Min(hz, 0.45 * rate) / rate) * Math.Sqrt(Math.Sqrt(gInf / g0)), kk = k * k;
        double mid = k * Math.Sqrt(2 * g0 * gInf), root2 = Math.Sqrt(2), a0 = 1 + (root2 * k) + kk;
        return [(gInf + mid + (g0 * kk)) / a0, ((2 * g0 * kk) - (2 * gInf)) / a0, (gInf - mid + (g0 * kk)) / a0, ((2 * kk) - 2) / a0, (1 - (root2 * k) + kk) / a0];
    }

    /// <summary>What the knobs (all 0..1) set, for one side.</summary>
    internal static Design Make(NectarKnobs k, int rate, bool right)
    {
        int side = right ? 1 : 0;
        double s = k.Size, d = k.Diffusion, sized = Math.Max(s, 0.01) / 0.402;

        // decay: T60 at mid frequencies, and longer below 141 Hz and between 141 and 283 Hz
        double t0 = NectarReverb.Seconds(k.Decay, s), r0 = 60 / t0;
        double delta1 = r0 - (60 / Math.Sqrt((t0 * t0) + 2.56)), delta2 = r0 - (60 / Math.Sqrt((t0 * t0) + 0.64));

        // the extra low decay goes as lowDelta W^4 / (W^4 + f^4): through delta1 at 100 Hz and delta2 at 200 Hz
        double rho = Math.Max(0.07, Math.Min(0.95, delta2 / delta1)), lowHz4 = ((rho * 16e8) - 1e8) / (1 - rho);
        double lowDelta = Math.Min(delta1 * (1e8 + lowHz4) / lowHz4, 0.9 * r0), near = 0.06 * r0;

        // at 400 Hz the shelf may slow the decay by 6 % at most (the measured T60 holds from 400 Hz up): a shorter decay pulls its corner down
        double lowHz = Math.Sqrt(Math.Sqrt(lowDelta * lowHz4 / (lowHz4 + 256e8) > near ? near * 256e8 / (lowDelta - near) : lowHz4));

        // damping, interpolated in the knob
        double m = Math.Max(0, Math.Min(1, k.Damping));
        int row = 0;
        while (row < Damping.Length - 2 && m > Damping[row + 1][0]) row++;
        double[] lo = Damping[row], hi = Damping[row + 1];
        double f = (m - lo[0]) / (hi[0] - lo[0]);
        double dampA = lo[1] + ((hi[1] - lo[1]) * f), dampHz = lo[2] + ((hi[2] - lo[2]) * f);

        // the low pass on the starting spectrum: its frequency up to 0.5, then its pole down to none at 1
        // above size 0.402 the low pass on the starting spectrum fades out with the share of the size above 0.402 (measured at size 0.8, damping 0.5: the
        // tail at 8-16 kHz starts as loud as at 4 kHz)
        double startPole = (m <= 0.5 ? LowPassPole(lo[3] + ((hi[3] - lo[3]) * f), rate) : LowPassPole(Damping[4][3], rate) * (1 - m) / 0.5)
            * (s > 0.402 ? 1 - Math.Max(0, Math.Min(1, (s - 0.402) / 0.398)) : 1);
        double tilt = k.Colour < 0.5 ? (0.5 - k.Colour) / 0.5 : 0;
        double onsetMs = 1.72 + (11.57 * s) + (right ? 0.571 + (3.779 * s) : 0);
        int pre = (int)Math.Round(((250 * k.Predelay) + onsetMs) * rate / 1000);
        var diffusers = new (int, double)[Diffusers[side].Length];
        for (int j = 0; j < diffusers.Length; j++) diffusers[j] = (Math.Max(1, (int)Math.Round(Diffusers[side][j] * onsetMs * rate / 1000)), DiffuserGains[j] * d);
        // the shortest line: diffusion 0 answers first at 49.6 ms at size 0.402 (onset, the four diffusers as plain delays, then the line)
        // above size 0.402 the damping is a loss per pass of the line, so its rate per second falls with the line length (measured at size 0.8: 8, 12
        // and 16 kHz decay 14.4, 17.0 and 19.3 dB/s at damping 0.5); at 0.402 and below the rates are as measured
        double dampPass = s > 0.402 ? (9.47 + (45.4 * 0.402)) / (9.47 + (45.4 * s)) : 1;
        double baseMs = 9.47 + (45.4 * s);
        int[] lengths = new int[N];
        for (int i = 0; i < N; i++) lengths[i] = Math.Max(1, (int)Math.Round(Lines[side][i] * baseMs * rate / 1000));

        // the output gain gives the measured starting power: the network holds its energy evenly over all its samples, and a sample is read one pass
        // of its line after it was written, so it is louder by that pass than the decay line drawn back to the start
        double total = 0, held = 0;
        foreach (int length in lengths)
        {
            double g = EngineMath.Exp10(-r0 * length / rate / 20);
            total += length;
            held += 1 / (g * g);
        }

        // above size 0.402 the lines start later than the measured room fills up: the tail is raised by the decay over that gap (at most 4.5 dB), so the
        // energy follows the T60 as measured; the start is 0.5 dB under the measured -32.3 dB, which the early part and the diffusers add back
        double gapDb = Math.Min(4.5, r0 * Math.Max(0, s - 0.402) * 0.1);
        double startDb = -32.8 - (4.9 * EngineMath.Log(sized) * Log10E) + gapDb, outGain = Math.Sqrt(EngineMath.Exp10(startDb / 10) * total / held);
        double product = 1;
        foreach (double g in DiffuserGains) product *= g;

        // the first tap is measured at 0.402 and 1; below 0.402 it stays at 0.214, so the early part never holds more energy than at 0.402
        double firstTap = 0.214 * EngineMath.Pow(Math.Max(sized, 1), -1.84), early = firstTap / product * EngineMath.Pow(d, 2.16);

        // above size 0.402 the shortest line answers late (45.8 ms at size 0.8) while the measured room is already full: taps fill the gap with the
        // starting power of the tail times 1.5 x the share, decaying with the tail and fading out towards that pass (none at or below 0.402); measured at
        // size 0.8: 40-80 ms after the first sound -1.4 dB re 300-600 ms
        double share = s > 0.402 ? Math.Max(0, Math.Min(1, (s - 0.402) / 0.398)) : 0;
        int span = lengths[0];
        var fill = new (int, double)[share > 0 ? Fill[side].Length : 0];
        for (int j = 0; j < fill.Length; j++)
        {
            double place = Fill[side][j];
            int delay = Math.Max(1, (int)Math.Round(place * span));
            fill[j] = (delay, FillSigns[side][j] * Math.Sqrt(EngineMath.Exp10(startDb / 10) * 1.5 * share * span / Fill[side].Length)
                * EngineMath.Exp10(r0 * (span - delay) / rate / 20) * (1 - place));
        }

        var loops = new Loop[N];
        for (int i = 0; i < N; i++)
        {
            double seconds = (double)lengths[i] / rate;
            double[]? damp = dampA > 0 ? Shelf(1, EngineMath.Exp10(-dampA * dampPass * seconds / 20), dampHz, rate) : null;
            double[]? colour = tilt > 0 ? Shelf(EngineMath.Exp10(-tilt * 27.4 * seconds / 20), 1, 1776, rate) : null;
            loops[i] = new Loop(
                lengths[i], EngineMath.Exp10(-r0 * seconds / 20), lowDelta > 0 ? Shelf2(EngineMath.Exp10(lowDelta * seconds / 20), 1, lowHz, rate) : null,
                [.. new[] { damp, colour }.Where(x => x is not null).Select(x => x!)]);
        }

        return new Design(
            pre, diffusers, loops, outGain, early, fill, startPole, tilt > 0 ? Shelf(EngineMath.Exp10(tilt * 2.8 / 20), 1, 2000, rate) : null,
            HighCutPole(k.HighCut, rate), HighPassPole(20 + (2969 * k.LowCut), rate), InSigns[side], OutSigns[side], t0);
    }

    /// <summary>The room's answer to one channel (wet only, before the wet level).</summary>
    internal static double[] Wet(NectarKnobs k, double[] x, int rate, bool right, CancellationToken cancellationToken = default)
    {
        Design z = Make(k, rate, right);
        int length = x.Length;
        double[] wet = new double[length];
        int apCount = z.Diffusers.Length;
        double[][] apRings = new double[apCount][];
        int[] apAt = new int[apCount];
        for (int j = 0; j < apCount; j++) apRings[j] = new double[z.Diffusers[j].Length];
        double[][] rings = new double[N][];
        int[] at = new int[N];
        double[] lx1 = new double[N], lx2 = new double[N], ly1 = new double[N], ly2 = new double[N];
        double[][] sx = new double[N][], sy = new double[N][];
        for (int i = 0; i < N; i++)
        {
            rings[i] = new double[z.Loops[i].Length];
            sx[i] = new double[z.Loops[i].Shelves.Length];
            sy[i] = new double[z.Loops[i].Shelves.Length];
        }

        double scale = Math.Sqrt(1.0 / N);
        double[] o = new double[N];
        double startA = z.StartPole, hc = z.HighCut, lc = z.LowCut, lcGain = (1 + lc) / 2;
        double[]? cs = z.ColourStart;
        double lp = 0, cx = 0, cy = 0, hcy = 0, lcx = 0, lcy = 0;
        double[]? fillRing = z.Fill.Length > 0 ? new double[z.Loops[0].Length] : null;
        int fillAt = 0;
        for (int n = 0; n < length; n++)
        {
            if ((n & 0xFFFF) == 0) cancellationToken.ThrowIfCancellationRequested();
            double u = n >= z.Pre ? x[n - z.Pre] : 0;
            if (startA > 0)
            {
                lp += (1 - startA) * (u - lp);
                u = lp;
            }

            if (cs is not null)
            {
                double y = (cs[0] * u) + (cs[1] * cx) - (cs[2] * cy);
                cx = u;
                cy = y;
                u = y;
            }

            for (int j = 0; j < apCount; j++)
            {
                double[] ring = apRings[j];
                double g = z.Diffusers[j].Gain, delayed = ring[apAt[j]], w = u + (g * delayed);
                u = delayed - (g * w);
                ring[apAt[j]] = w;
                apAt[j] = apAt[j] + 1 == ring.Length ? 0 : apAt[j] + 1;
            }

            double outSum = 0;
            for (int i = 0; i < N; i++)
            {
                Loop line = z.Loops[i];
                double read = rings[i][at[i]];
                outSum += z.OutSigns[i] * read;
                double y = read * line.Gain;
                if (line.Low is { } q)
                {
                    double next = (q[0] * y) + (q[1] * lx1[i]) + (q[2] * lx2[i]) - (q[3] * ly1[i]) - (q[4] * ly2[i]);
                    lx2[i] = lx1[i];
                    lx1[i] = y;
                    ly2[i] = ly1[i];
                    ly1[i] = next;
                    y = next;
                }

                for (int j = 0; j < line.Shelves.Length; j++)
                {
                    double[] sh = line.Shelves[j];
                    double next = (sh[0] * y) + (sh[1] * sx[i][j]) - (sh[2] * sy[i][j]);
                    sx[i][j] = y;
                    sy[i][j] = next;
                    y = next;
                }

                o[i] = y;
            }

            // the Hadamard matrix of eight, in three rounds of butterflies
            for (int h = 1; h < N; h *= 2)
            {
                for (int i = 0; i < N; i += 2 * h)
                {
                    for (int j = i; j < i + h; j++)
                    {
                        double a = o[j], b = o[j + h];
                        o[j] = a + b;
                        o[j + h] = a - b;
                    }
                }
            }

            double into = u * scale;
            for (int i = 0; i < N; i++)
            {
                rings[i][at[i]] = (o[i] * scale) + (z.InSigns[i] * into);
                at[i] = at[i] + 1 == rings[i].Length ? 0 : at[i] + 1;
            }

            double s = (outSum * z.OutGain) - (z.Early * u);
            if (fillRing is not null)
            {
                // the ring holds the diffused input of the last pass of the shortest line; a tap of delay d reads the sample of d steps ago
                fillRing[fillAt] = u;
                foreach ((int delay, double gain) in z.Fill) s += gain * fillRing[(fillAt - delay + fillRing.Length) % fillRing.Length];
                fillAt = fillAt + 1 == fillRing.Length ? 0 : fillAt + 1;
            }

            if (hc > 0)
            {
                hcy += (1 - hc) * (s - hcy);
                s = hcy;
            }

            double yOut = (lcGain * (s - lcx)) + (lc * lcy);
            lcx = s;
            lcy = yOut;
            wet[n] = yOut;
        }

        return wet;
    }
}
