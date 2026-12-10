namespace Ample.Audio.Engine;

/// <summary>
/// The tank shape of the measured reverb (<c>nectar { shape tank }</c>): a plate tank after Dattorro (J. Dattorro, Effect Design part 1, JAES 1997), the
/// input summed to mono, four input all-passes, then two halves that feed each other, each a moving all-pass, a delay, the loss (decay, damping, colour), a
/// second all-pass and a delay; seven taps per side read the delays and all-passes of both halves. The lengths are the paper's at 29761 Hz times
/// 44100 / 29761 times 0.7115 at size 0.402, and scale with the size as measured (kit H: clicks at sizes 0.2, 0.402 and 0.8 with diffusion 0, all echo
/// times; kit x62: the input all-passes 112, 149, 292 and 399 samples at size 0.402). Diffusion scales the all-pass gains (0: plain delays).
/// </summary>
internal static partial class ReverbNectar
{
    private const double TankFixed = 127, TankScale = 44100.0 / 29761 * 0.7115;
    private static readonly double[] TankIn = [142, 107, 379, 277];
    private static readonly double[] TankInGains = [0.75, 0.75, 0.625, 0.625];

    // per half: the moving all-pass, the delay, the second all-pass, the delay
    private static readonly double[][] TankHalves = [[672, 4453, 1800, 3720], [908, 4217, 2656, 3163]];

    // the taps per side as measured (kit H, in the paper's samples): (half, part 1 = first delay, 2 = second all-pass, 3 = second delay, place, sign);
    // four places differ from the paper's (left 1689, 1565, 2496; right 1727, 3173, 1809, 620) and so do some signs
    private static readonly (int Half, int Part, double At, double Sign)[][] TankOut =
    [
        [(1, 1, 264, 1), (1, 1, 2973, -1), (1, 2, 1913, -1), (1, 3, 2496, -1), (0, 1, 1689, 1), (0, 2, 186, 1), (0, 3, 1565, 1)],
        [(0, 1, 351, 1), (0, 1, 3626, 1), (0, 2, 1727, -1), (0, 3, 3173, -1), (1, 1, 1809, -1), (1, 2, 335, 1), (1, 3, 620, 1)],
    ];

    // the lengths against the size: through the measured loops at 0.2, 0.402 and 0.8 (14482, 22761 and 39319 samples)
    private static double SizeLaw(double size) => 0.27976646 + (1.773438 * size) + (0.04524307 * size * size);

    /// <summary>A delay line read at any place up to its length (and a little more when it moves).</summary>
    private sealed class Line(int length)
    {
        private readonly double[] ring = new double[length + 1];
        private int at;

        public int Length { get; } = length;

        public void Write(double v)
        {
            ring[at] = v;
            at = at + 1 == ring.Length ? 0 : at + 1;
        }

        /// <summary>The sample written d steps ago (d = 1 is the last one written).</summary>
        public double Ago(double d)
        {
            double pos = at - d;
            while (pos < 0) pos += ring.Length;
            int i0 = (int)pos;
            double frac = pos - i0, a = ring[i0];
            if (frac == 0) return a;
            double b = ring[i0 + 1 == ring.Length ? 0 : i0 + 1];
            return a + ((b - a) * frac);
        }
    }

    // a Schroeder all-pass on a line: w = x + g delayed, y = delayed - g w; delayed is the sample written d steps ago
    private static double AllPass(Line line, double v, double g, double d)
    {
        double delayed = line.Ago(d), w = v + (g * delayed);
        line.Write(w);
        return delayed - (g * w);
    }

    // one pass of a half: its broadband loss, its low shelf (state 0-3) and its first-order shelves (two per shelf after that)
    private static double Pass(double y, Loop line, double[] st)
    {
        y *= line.Gain;
        if (line.Low is { } q)
        {
            double next = (q[0] * y) + (q[1] * st[0]) + (q[2] * st[1]) - (q[3] * st[2]) - (q[4] * st[3]);
            st[1] = st[0];
            st[0] = y;
            st[3] = st[2];
            st[2] = next;
            y = next;
        }

        for (int j = 0; j < line.Shelves.Length; j++)
        {
            double[] sh = line.Shelves[j];
            double next = (sh[0] * y) + (sh[1] * st[4 + (2 * j)]) - (sh[2] * st[5 + (2 * j)]);
            st[4 + (2 * j)] = y;
            st[5 + (2 * j)] = next;
            y = next;
        }

        return y;
    }
}
