using System.Globalization;
using System.Text;

namespace Ample.Audio.Engine;

/// <summary>
/// The linear phase of the peq 2.0 with bands that move (<c>phase { mode linear  follow-curves on }</c>): the bands are read on a fixed grid of the song clock (every
/// <see cref="Grid"/> samples, from sample 0), each grid point gets its own symmetric filter (<see cref="PeqLinear.Kernel"/>), and the output is the two filters
/// around each sample crossfaded with a straight line (a hat of one grid on each filter). A move faster than a grid is smoothed to the grid by that crossfade. The delay
/// is the one of the fixed filter (the build moves the output back by it), a dynamic band is read at the grid points from its detector, and when no band moves
/// the part is filtered by the fixed filter, byte for byte as without the option. The cost is counted before any filter is made. JavaScript twin:
/// web/lib/clientside-peq-two.mjs.
/// </summary>
internal static class PeqLinearMoving
{
    /// <summary>The most filter points (the filters made times their taps) one block may design.</summary>
    internal const double MaxCost = 400_000_000;

    /// <summary>The distance in samples between two filters.</summary>
    /// <param name="quality">low, medium or high.</param>
    internal static int Grid(string quality) => PeqLinear.Taps(quality) / 8;

    /// <summary>How many filters one part needs for a sound of this length (grid points from sample 0 to one past the last).</summary>
    /// <param name="length">The samples.</param>
    /// <param name="quality">low, medium or high.</param>
    internal static int Designs(int length, string quality) => length <= 0 ? 1 : ((length - 1) / Grid(quality)) + 2;

    /// <summary>The cost of the parts, counted before the work: the filters times their taps, times the bands that move (each one is evaluated for every filter).</summary>
    /// <param name="parts">How many parts have bands.</param>
    /// <param name="length">The samples.</param>
    /// <param name="quality">low, medium or high.</param>
    /// <param name="movingBands">How many bands move (a curve or a dynamic band); one counts as before.</param>
    internal static double Cost(int parts, int length, string quality, int movingBands = 1) => (double)parts * Designs(length, quality) * PeqLinear.Taps(quality) * Math.Max(1, movingBands);

    private static double At(double[]? curve, int i, double fixedValue) => curve is null ? fixedValue : curve[Math.Min(i, curve.Length - 1)];

    // the bands of a part at every grid point: the fixed values, the curves, and a dynamic band read from its detector (the same rule as RunBand, at the grid points)
    private static PeqRenderer.BandTwo[][] Trajectory(IReadOnlyList<PeqRenderer.BandTwo> bands, Func<PeqRenderer.BandTwo, double[][]> listen, int length, string quality, int rate, CancellationToken cancellationToken)
    {
        int designs = Designs(length, quality), grid = Grid(quality);
        PeqRenderer.BandTwo[][] result = new PeqRenderer.BandTwo[designs][];
        for (int j = 0; j < designs; j++) result[j] = new PeqRenderer.BandTwo[bands.Count];
        for (int k = 0; k < bands.Count; k++)
        {
            PeqRenderer.BandTwo b = bands[k];
            bool dynamic = b.Dynamic != "off";
            double env = 0, attack = 0, release = 0;
            (double B0, double B1, double B2, double A1, double A2) dc = default;
            double[][] detect = listen(b), det = detect.Select(_ => new double[4]).ToArray();
            if (dynamic)
            {
                attack = EngineMath.Exp(-1 / (Math.Max(0.1, b.AttackMs) * 0.001 * rate));
                release = EngineMath.Exp(-1 / (Math.Max(1, b.ReleaseMs) * 0.001 * rate));
                dc = PeqRenderer.DetectorStage(b.Type, Math.Clamp(b.Hz, 20, 20000), b.Q, rate);
            }

            int next = 0;
            for (int i = 0; i < length; i++)
            {
                if (i % grid == 0)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    result[next][k] = At(b, i, env, ref dc, rate, dynamic);
                    next++;
                }

                if (!dynamic) continue;
                double peak = 0;
                for (int c = 0; c < detect.Length; c++)
                {
                    double x = detect[c][i];
                    double[] ds = det[c];
                    double o = (dc.B0 * x) + (dc.B1 * ds[0]) + (dc.B2 * ds[1]) - (dc.A1 * ds[2]) - (dc.A2 * ds[3]);
                    ds[1] = ds[0]; ds[0] = x; ds[3] = ds[2]; ds[2] = o;
                    peak = Math.Max(peak, Math.Abs(o));
                }

                env = peak > env ? (attack * env) + ((1 - attack) * peak) : (release * env) + ((1 - release) * peak);
            }

            for (; next < designs; next++) result[next][k] = At(b, Math.Max(0, length - 1), env, ref dc, rate, dynamic);
        }

        return result;
    }

    /// <summary>A band at a grid point as a fixed band, where its curves hold only the value of that point (the live twin).</summary>
    /// <param name="b">The band.</param>
    /// <param name="env">The level its detector has there.</param>
    /// <param name="rate">The sample rate.</param>
    internal static PeqRenderer.BandTwo Fixed(PeqRenderer.BandTwo b, double env, int rate)
    {
        (double B0, double B1, double B2, double A1, double A2) unused = default;
        return At(b, 0, env, ref unused, rate, b.Dynamic != "off");
    }

    // one band at one grid point as a fixed band
    private static PeqRenderer.BandTwo At(PeqRenderer.BandTwo b, int i, double env, ref (double B0, double B1, double B2, double A1, double A2) dc, int rate, bool dynamic)
    {
        double hz = Math.Clamp(At(b.HzCurve, i, b.Hz), 20, 20000), gain = Math.Clamp(At(b.GainCurve, i, b.Gain), -24, 24), q = Math.Clamp(At(b.QCurve, i, b.Q), 0.1, 18);
        if (dynamic)
        {
            double level = 8.685889638065037 * EngineMath.Log(Math.Max(env, 1e-9) / 32768);
            double over = b.Dynamic == "above" ? level - b.Threshold : b.Threshold - level;
            double move = over > 0 ? over * (1 - (1 / Math.Max(1, b.Ratio))) : 0;
            gain = Math.Abs(gain) < 1e-9 ? 0 : gain * Math.Min(1, move / Math.Abs(gain));
            if (b.HzCurve is not null || b.QCurve is not null) dc = PeqRenderer.DetectorStage(b.Type, hz, q, rate);
        }

        return new PeqRenderer.BandTwo(b.Type, b.Slope, "stereo", "off", 0, 1, 0, 0, null, hz, null, gain, null, q);
    }

    // the values that make a filter, exact (the bits of the numbers): two grid points with the same key have the same filter
    private static string Key(PeqRenderer.BandTwo[] bands)
    {
        StringBuilder sb = new();
        foreach (PeqRenderer.BandTwo b in bands)
        {
            sb.Append(b.Type).Append(b.Slope.ToString(CultureInfo.InvariantCulture));
            foreach (double v in new[] { b.Hz, b.Gain, b.Q }) sb.Append(' ').Append(BitConverter.DoubleToInt64Bits(v).ToString("x", CultureInfo.InvariantCulture));
            sb.Append(';');
        }

        return sb.ToString();
    }

    /// <summary>Filters one part: the fixed filter when no band moves, else the crossfade of the filters of the grid.</summary>
    /// <param name="x">The samples of the part.</param>
    /// <param name="bands">The bands of the part (with their curves and dynamics).</param>
    /// <param name="detect">The signals a dynamic band listens to (by band).</param>
    /// <param name="quality">low, medium or high.</param>
    /// <param name="rate">The sample rate.</param>
    /// <param name="cancellationToken">Checked once per grid point.</param>
    internal static double[] Filter(double[] x, IReadOnlyList<PeqRenderer.BandTwo> bands, Func<PeqRenderer.BandTwo, double[][]> detect, string quality, int rate, CancellationToken cancellationToken = default)
    {
        int n = x.Length, taps = PeqLinear.Taps(quality), grid = Grid(quality), middle = taps / 2;
        PeqRenderer.BandTwo[][] path = Trajectory(bands, detect, n, quality, rate, cancellationToken);
        string[] keys = [.. path.Select(Key)];
        if (keys.All(k => k == keys[0])) return PeqLinear.Filter(x, PeqLinear.Kernel(path[0], quality, rate), cancellationToken);
        int size = 1;
        while (size < (2 * grid) + taps) size <<= 1;
        double[] output = new double[n], re = new double[size], im = new double[size];
        string lastKey = string.Empty;
        (double[] Re, double[] Im) h = ([], []);   // the spectrum of the last filter, kept while the next grid point has the same filter
        for (int j = 0; j < path.Length; j++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            int a = Math.Max(0, (j - 1) * grid), b = Math.Min(n, (j + 1) * grid);
            if (a >= b) continue;
            if (keys[j] != lastKey)
            {
                double[] hr = new double[size], hi = new double[size];
                Array.Copy(PeqLinear.Kernel(path[j], quality, rate), hr, taps + 1);
                PeqLinear.Fft(hr, hi, false);
                h = (hr, hi);
                lastKey = keys[j];
            }

            Array.Clear(re);
            Array.Clear(im);
            int first = a - middle, count = b - a + (2 * middle);
            for (int i = 0; i < count; i++)
            {
                int at = first + i;
                if (at >= 0 && at < n) re[i] = x[at];
            }

            PeqLinear.Fft(re, im, false);
            for (int i = 0; i < size; i++)
            {
                double r = (re[i] * h.Re[i]) - (im[i] * h.Im[i]), m = (re[i] * h.Im[i]) + (im[i] * h.Re[i]);
                re[i] = r;
                im[i] = m;
            }

            PeqLinear.Fft(re, im, true);
            for (int s = a; s < b; s++) output[s] += (grid - Math.Abs(s - (j * grid))) / (double)grid * re[s - a + (2 * middle)];
        }

        return output;
    }
}
