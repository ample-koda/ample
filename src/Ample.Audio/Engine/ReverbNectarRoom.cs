namespace Ample.Audio.Engine;

internal static partial class ReverbNectar
{
    /// <summary>
    /// The room of the measured reverb one sample at a time with its state: the same arithmetic in the same order as the whole-buffer render (<see cref="Wet"/>
    /// runs it over an array), so a streaming twin that feeds it the frames of a take in any buffer size gets the build's samples bit for bit.
    /// </summary>
    internal abstract class Room
    {
        /// <summary>One sample in (one side's input), one sample of wet out (before the wet level).</summary>
        /// <param name="x">The input sample.</param>
        /// <returns>The wet sample.</returns>
        public abstract double Next(double x);

        /// <summary>Makes the room of a side. <paramref name="origin"/> is the song frame of the first sample it will be given (the lines move on the song clock).</summary>
        /// <param name="k">The knobs.</param>
        /// <param name="rate">The sample rate.</param>
        /// <param name="right">The right side.</param>
        /// <param name="origin">The song frame of the first sample.</param>
        /// <returns>The room.</returns>
        public static Room Create(Voice.NectarKnobs k, int rate, bool right, long origin) =>
            k.Shape == "tank" ? new TankRoom(k, rate, right, origin) : new LinesRoom(k, rate, right, origin);
    }

    private sealed class LinesRoom : Room
    {
        private readonly Design z;
        private readonly double depth, scale = Math.Sqrt(1.0 / N), startA, hc, lc, lcGain;
        private readonly bool moving;
        private readonly int apCount;
        private readonly double[][] apRings, rings, sx, sy;
        private readonly int[] apAt, at;
        private readonly double[] lx1 = new double[N], lx2 = new double[N], ly1 = new double[N], ly2 = new double[N];
        private readonly double[] mc = new double[N], ms = new double[N], stepC = new double[N], stepS = new double[N], o = new double[N];
        private readonly double[]? fillRing, preRing;
        private int fillAt, preAt;
        private double lp, cx, cy, hcy, lcx, lcy;

        public LinesRoom(Voice.NectarKnobs k, int rate, bool right, long origin)
        {
            z = Make(k, rate, right);
            depth = Math.Clamp(k.ModulationDepth, 0, 5) * rate / 1000;
            double modRate = Math.Clamp(k.ModulationRate, 0, 10);
            moving = depth > 0 && modRate > 0;
            apCount = z.Diffusers.Length;
            apRings = new double[apCount][];
            apAt = new int[apCount];
            for (int j = 0; j < apCount; j++) apRings[j] = new double[z.Diffusers[j].Length];
            rings = new double[N][];
            at = new int[N];
            sx = new double[N][];
            sy = new double[N][];
            for (int i = 0; i < N; i++)
            {
                rings[i] = new double[z.Loops[i].Length + (moving ? (int)Math.Ceiling(depth) + 2 : 0)];
                sx[i] = new double[z.Loops[i].Shelves.Length];
                sy[i] = new double[z.Loops[i].Shelves.Length];
            }

            // each line's delay moves between its length and its length + depth: d = length + depth (1 - cos) / 2, the cosine turned one step per sample
            if (moving)
            {
                for (int i = 0; i < N; i++)
                {
                    double hz = modRate * ModRates[i], turns = (hz * origin / rate) + ModPhases[i] + (right ? 0.0625 : 0);
                    (ms[i], mc[i]) = EngineMath.SinCos(2 * Math.PI * (turns - Math.Floor(turns)));
                    (stepS[i], stepC[i]) = EngineMath.SinCos(2 * Math.PI * hz / rate);
                }
            }

            startA = z.StartPole;
            hc = z.HighCut;
            lc = z.LowCut;
            lcGain = (1 + lc) / 2;
            fillRing = z.Fill.Length > 0 ? new double[z.Loops[0].Length] : null;
            preRing = z.Pre > 0 ? new double[z.Pre] : null;
        }

        public override double Next(double x)
        {
            double u;
            if (preRing is null)
            {
                u = x;
            }
            else
            {
                u = preRing[preAt];
                preRing[preAt] = x;
                preAt = preAt + 1 == preRing.Length ? 0 : preAt + 1;
            }

            if (startA > 0)
            {
                lp += (1 - startA) * (u - lp);
                u = lp;
            }

            if (z.ColourStart is { } cs)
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
                double read;
                if (moving)
                {
                    // the sample written d steps ago, read between two samples (linear)
                    double[] ring = rings[i];
                    double pos = at[i] - (line.Length + (depth * (1 - mc[i]) / 2));
                    if (pos < 0) pos += ring.Length;
                    int i0 = (int)pos;
                    double frac = pos - i0, a = ring[i0], b = ring[i0 + 1 == ring.Length ? 0 : i0 + 1];
                    read = a + ((b - a) * frac);
                    double c = (mc[i] * stepC[i]) - (ms[i] * stepS[i]);
                    ms[i] = (ms[i] * stepC[i]) + (mc[i] * stepS[i]);
                    mc[i] = c;
                }
                else
                {
                    read = rings[i][at[i]];
                }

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
                for (int t = 0; t < z.Fill.Length; t++) s += z.Fill[t].Gain * fillRing[(fillAt - z.Fill[t].Delay + fillRing.Length) % fillRing.Length];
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
            return yOut;
        }
    }

    private sealed class TankRoom : Room
    {
        private readonly Design z;
        private readonly double d, scale, depth, tapGain, g1, g2, startA, hc, lc, lcGain;
        private readonly int extra;
        private readonly bool moving;
        private readonly Line[] inAp = new Line[4], ap1 = new Line[2], dl1 = new Line[2], ap2 = new Line[2], dl2 = new Line[2];
        private readonly Loop[] loss = new Loop[2];
        private readonly double[][] st = new double[2][];
        private readonly (int Half, int Part, double At, double Sign)[] taps;
        private readonly double[] mc = new double[2], ms = new double[2], stepC = new double[2], stepS = new double[2], halfOut = new double[2], into = new double[2];
        private readonly double[]? preRing;
        private int preAt;
        private double lp, cx, cy, hcy, lcx, lcy;

        public TankRoom(Voice.NectarKnobs k, int rate, bool right, long origin)
        {
            z = Make(k, rate, right);
            int side = right ? 1 : 0;
            d = Math.Clamp(k.Diffusion, 0, 1);
            scale = TankScale * SizeLaw(k.Size) / SizeLaw(0.402) * rate / 44100;
            double sc = scale;
            int Len(double v) => Math.Max(1, (int)Math.Round(v * sc));
            int pre = (int)Math.Round((250 * k.Predelay * rate / 1000) + (TankFixed * rate / 44100));
            preRing = pre > 0 ? new double[pre] : null;
            depth = Math.Clamp(k.ModulationDepth, 0, 5) * rate / 1000;
            double modRate = Math.Clamp(k.ModulationRate, 0, 10);
            moving = depth > 0 && modRate > 0;
            extra = moving ? (int)Math.Ceiling(depth) + 2 : 0;
            for (int j = 0; j < 4; j++) inAp[j] = new Line(Len(TankIn[j]));
            int loop = 0;
            for (int h = 0; h < 2; h++)
            {
                ap1[h] = new Line(Len(TankHalves[h][0]) + extra);
                dl1[h] = new Line(Len(TankHalves[h][1]));
                ap2[h] = new Line(Len(TankHalves[h][2]));
                dl2[h] = new Line(Len(TankHalves[h][3]));
                loop += Len(TankHalves[h][0]) + Len(TankHalves[h][1]) + Len(TankHalves[h][2]) + Len(TankHalves[h][3]);
            }

            for (int h = 0; h < 2; h++)
            {
                loss[h] = LoopOf(Len(TankHalves[h][0]) + Len(TankHalves[h][1]) + Len(TankHalves[h][2]) + Len(TankHalves[h][3]), rate, z.Law);
                st[h] = new double[4 + (2 * loss[h].Shelves.Length)];
            }

            // each side reads seven taps, and the sound goes into both halves: fourteen echoes per round; the gain gives the measured starting power
            tapGain = Math.Sqrt(EngineMath.Exp10(z.StartDb / 10) * loop / 14);
            taps = TankOut[side];
            g1 = 0.70 * d;
            g2 = 0.50 * d;
            if (moving)
            {
                for (int i = 0; i < 2; i++)
                {
                    double hz = modRate * ModRates[i], turns = (hz * origin / rate) + ModPhases[i];
                    (ms[i], mc[i]) = EngineMath.SinCos(2 * Math.PI * (turns - Math.Floor(turns)));
                    (stepS[i], stepC[i]) = EngineMath.SinCos(2 * Math.PI * hz / rate);
                }
            }

            startA = z.StartPole;
            hc = z.HighCut;
            lc = z.LowCut;
            lcGain = (1 + lc) / 2;
        }

        public override double Next(double x)
        {
            double u;
            if (preRing is null)
            {
                u = x;
            }
            else
            {
                u = preRing[preAt];
                preRing[preAt] = x;
                preAt = preAt + 1 == preRing.Length ? 0 : preAt + 1;
            }

            if (startA > 0)
            {
                lp += (1 - startA) * (u - lp);
                u = lp;
            }

            if (z.ColourStart is { } cs)
            {
                double y = (cs[0] * u) + (cs[1] * cx) - (cs[2] * cy);
                cx = u;
                cy = y;
                u = y;
            }

            for (int j = 0; j < 4; j++) u = AllPass(inAp[j], u, TankInGains[j] * d, inAp[j].Length);

            // the taps read what the lines hold before this sample is written
            double s = 0;
            for (int t = 0; t < taps.Length; t++)
            {
                (int half, int part, double place, double sign) = taps[t];
                Line line = part == 1 ? dl1[half] : part == 2 ? ap2[half] : dl2[half];
                s += sign * line.Ago(Math.Min(line.Length, Math.Max(1, Math.Round(place * scale))));
            }

            into[0] = u + halfOut[1];
            into[1] = u + halfOut[0];
            for (int h = 0; h < 2; h++)
            {
                double move = moving ? depth * (1 - mc[h]) / 2 : 0;
                double v = AllPass(ap1[h], into[h], -g1, ap1[h].Length - extra + move);
                double a = dl1[h].Ago(dl1[h].Length);
                dl1[h].Write(v);
                a = Pass(a, loss[h], st[h]);
                double b = AllPass(ap2[h], a, g2, ap2[h].Length);
                halfOut[h] = dl2[h].Ago(dl2[h].Length);
                dl2[h].Write(b);
            }

            if (moving)
            {
                for (int i = 0; i < 2; i++)
                {
                    double c = (mc[i] * stepC[i]) - (ms[i] * stepS[i]);
                    ms[i] = (ms[i] * stepC[i]) + (mc[i] * stepS[i]);
                    mc[i] = c;
                }
            }

            s = (s * tapGain) - (z.Early * u);
            if (hc > 0)
            {
                hcy += (1 - hc) * (s - hcy);
                s = hcy;
            }

            double yOut = (lcGain * (s - lcx)) + (lc * lcy);
            lcx = s;
            lcy = yOut;
            return yOut;
        }
    }
}
