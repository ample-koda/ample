namespace Ample.Audio.Engine;

/// <summary>
/// The chorus model <c>stereo-ensemble</c> (<c>voices { model stereo-ensemble }</c>): a port of the Airwindows plugin StereoEnsemble (MIT, Chris Johnson,
/// https://github.com/airwindows/airwindows, <c>plugins/LinuxVST/src/StereoEnsemble/StereoEnsembleProc.cpp</c>, the double path). Twelve fixed delay lines of
/// prime lengths (about 30 to 170 ms), six fed from the left and six from the right, each tap weighted and panned; a right tap also hears the left tap
/// before it, as in the plugin. Depth scales every length by 0.66 + depth / 3; level is the plugin's FXlevel (the copies at level, the sound itself at
/// 1 - 0.65 level). Above 88.2 kHz the plugin runs at a quarter, a third or half the rate and fills in between, and so does this port. Differences from the
/// plugin: no denormal noise on silent input (the plugin adds its dither generator times 1.18e-17 to a sample below 1.18e-23, far under 16 bits).
/// JavaScript twin: <c>StereoEnsembleCore</c> in web/lib/stereo-ensemble-core.mjs, the same doubles.
/// </summary>
internal sealed class StereoEnsembleCore
{
    // the lengths of the plugin (dA .. dL), its sizes and its tap levels, in the plugin's order: even lines are fed from the left, odd from the right
    private static readonly double[] Lengths = [7481, 7523, 5779, 5737, 4831, 4861, 3109, 3079, 2203, 2213, 1327, 1321];
    private static readonly int[] Sizes = [7491, 7533, 5789, 5747, 4841, 4871, 3119, 3089, 2213, 2223, 1337, 1331];
    private static readonly double[] Levels = [0.75, 0.15, 0.15, 0.75, 0.63, 0.27, 0.27, 0.63, 0.48, 0.32, 0.32, 0.48];

    private readonly double[][] lines = new double[12][];
    private readonly int[] one = new int[12], maxDelay = new int[12];
    private readonly double[] lastRefL = new double[7], lastRefR = new double[7];
    private readonly int cycleEnd;
    private double outLevel, dry;
    private int cycle;

    /// <summary>The plugin's two knobs, 0 to 1 (kept as float as in the plugin).</summary>
    /// <param name="sampleRate">The rate.</param>
    /// <param name="depth">Depth (A, default 0.5).</param>
    /// <param name="level">FXlevel (B, default 1).</param>
    public StereoEnsembleCore(int sampleRate, double depth, double level)
    {
        double overallscale = 1.0;
        overallscale /= 44100.0;
        overallscale *= sampleRate;
        cycleEnd = Math.Clamp((int)Math.Floor(overallscale), 1, 4);
        for (int i = 0; i < 12; i++)
        {
            lines[i] = new double[Sizes[i]];
            one[i] = 1;
        }

        Set(depth, level);
    }

    private void Set(double depth, double level)
    {
        double delayFactor = 0.66 + ((float)depth / 3.0);
        outLevel = (float)level;
        dry = 1.0 - (outLevel * 0.65);
        for (int i = 0; i < 12; i++) maxDelay[i] = (int)(Lengths[i] * delayFactor);
    }

    /// <summary>New knobs; the lines and the places keep going (the plugin reads its knobs at the start of each buffer in the same way).</summary>
    /// <param name="depth">Depth, 0 to 1.</param>
    /// <param name="level">FXlevel, 0 to 1.</param>
    internal void Retune(double depth, double level) => Set(depth, level);

    /// <summary>Empties the lines as a new core has them, without allocating (a seek); the knobs stay.</summary>
    internal void Reset()
    {
        for (int i = 0; i < 12; i++)
        {
            Array.Clear(lines[i]);
            one[i] = 1;
        }

        Array.Clear(lastRefL);
        Array.Clear(lastRefR);
        cycle = 0;
    }

    /// <summary>The model over a whole take, as the build runs it: 16-bit samples as doubles in (full scale 32768), the same out.</summary>
    /// <param name="depth">Depth, 0 to 1.</param>
    /// <param name="level">FXlevel, 0 to 1.</param>
    /// <param name="left">The left samples.</param>
    /// <param name="right">The right samples (the left again for a mono source).</param>
    /// <param name="rate">The rate.</param>
    /// <param name="ct">Stops a long render.</param>
    /// <returns>Both sides.</returns>
    internal static (double[] Left, double[] Right) Process(double depth, double level, double[] left, double[] right, int rate, CancellationToken ct)
    {
        StereoEnsembleCore core = new(rate, depth, level);
        int n = left.Length;
        double[] l = new double[n], r = new double[n];
        for (int i = 0; i < n; i++)
        {
            if ((i & 0xFFFF) == 0) ct.ThrowIfCancellationRequested();
            (double a, double b) = core.Next(left[i] / 32768.0, (right.Length == n ? right[i] : left[i]) / 32768.0);
            l[i] = a * 32768.0;
            r[i] = b * 32768.0;
        }

        return (l, r);
    }

    /// <summary>One frame in (full scale is 1.0), one frame out.</summary>
    /// <param name="inL">The left sample.</param>
    /// <param name="inR">The right sample.</param>
    /// <returns>The frame.</returns>
    public (double Left, double Right) Next(double inL, double inR)
    {
        if (cycle > cycleEnd - 1) cycle = cycleEnd - 1;
        cycle++;
        if (cycle == cycleEnd)
        {
            double outL = 0.0, outR = 0.0, temp = 0.0;
            for (int i = 0; i < 12; i += 2)
            {
                temp = Tap(i, inL);
                outL += temp * Levels[i];
                temp += Tap(i + 1, inR);
                outR += temp * Levels[i + 1];
            }

            double l = (outL * outLevel) + (inL * dry), r = (outR * outLevel) + (inR * dry);
            Spread(lastRefL, l);
            Spread(lastRefR, r);
            cycle = 0;
        }

        return (lastRefL[cycle], lastRefR[cycle]);
    }

    // writes the input at the place, steps the place back (wrapping at the length) and reads there
    private double Tap(int i, double input)
    {
        double[] d = lines[i];
        d[one[i]] = input;
        one[i]--;
        if (one[i] < 0 || one[i] > maxDelay[i]) one[i] = maxDelay[i];
        return d[one[i]];
    }

    // the plugin's fill between the samples it works out above 88.2 kHz
    private void Spread(double[] last, double x)
    {
        switch (cycleEnd)
        {
            case 4:
                last[0] = last[4];
                last[2] = (last[0] + x) / 2;
                last[1] = (last[0] + last[2]) / 2;
                last[3] = (last[2] + x) / 2;
                last[4] = x;
                break;
            case 3:
                last[0] = last[3];
                last[2] = (last[0] + last[0] + x) / 3;
                last[1] = (last[0] + x + x) / 3;
                last[3] = x;
                break;
            case 2:
                last[0] = last[2];
                last[1] = (last[0] + x) / 2;
                last[2] = x;
                break;
            default:
                last[0] = x;
                break;
        }
    }
}
