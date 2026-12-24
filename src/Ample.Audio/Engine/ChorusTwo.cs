using Ample.Audio.Voice;

namespace Ample.Audio.Engine;

/// <summary>
/// The chorus 2.0 (plan instrument-depth M13): up to eight copies of the sound, each read from a delay line at a time that a low-frequency oscillator moves, spread between
/// left and right, with feedback and a low-cut and high-cut on the copies. The oscillator runs on the song clock, so a range of bars sounds like the same bars of the whole song.
/// Sines come from <see cref="EngineMath"/>; the random shape is a hash of the cycle number, so it needs no state.
/// </summary>
internal static class ChorusTwo
{
    /// <summary>What changes over time, per frame: the depth (ms), the speed (Hz, or null to add up the period curve) and the level of the copies (0..1).</summary>
    internal sealed record Lanes(Func<int, double> Depth, Func<int, double> PeriodMs, Func<int, double> Mix, bool PeriodMoves, Func<long, double>? Cycles = null);

    /// <summary>The value -1..1 of the movement at a phase in cycles.</summary>
    internal static double Wave(string shape, double cycles, int voice, int channel)
    {
        double t = cycles - Math.Floor(cycles);
        switch (shape)
        {
            case "sine":
                return EngineMath.Sin(2 * Math.PI * t);
            case "saw":
                return (2 * t) - 1;
            case "square":
                return t < 0.5 ? 1 : -1;
            case "random":
                long k = (long)Math.Floor(cycles);
                double a = Hash(k, voice, channel), b = Hash(k + 1, voice, channel);
                return a + ((b - a) * (0.5 - (0.5 * EngineMath.Cos(Math.PI * t))));
            default:
                return t < 0.5 ? (4 * t) - 1 : 3 - (4 * t);
        }
    }

    private static double Hash(long cycle, int voice, int channel)
    {
        unchecked
        {
            uint h = ((uint)cycle * 0x9E3779B1u) ^ ((uint)((voice * 131) + (channel * 7919) + 1) * 0x85EBCA6Bu);
            h ^= h >> 16;
            h *= 0x7FEB352Du;
            h ^= h >> 15;
            h *= 0x846CA68Bu;
            h ^= h >> 16;
            return (h / 4294967295.0 * 2) - 1;
        }
    }

    internal static double[][] Process(ChorusPatch s, double[] inLeft, double[] inRight, Lanes lanes, int rate, long songStart)
    {
        int length = inLeft.Length;
        double[][] output = [new double[length], new double[length]];
        Core core = new(s, lanes, rate, songStart);
        for (int i = 0; i < length; i++)
        {
            (output[0][i], output[1][i]) = core.Next(i, inLeft[i], inRight[i]);
        }

        return output;
    }

    /// <summary>
    /// The chorus one frame at a time, with its delay lines, filters and the place of its movement kept between frames: the build runs it over the take,
    /// the live twin (<c>StreamingEffects</c>, Fuse) per buffer, so the two give the same samples.
    /// </summary>
    internal sealed class Core
    {
        private readonly ChorusPatch s;
        private readonly Lanes lanes;
        private readonly int rate, n, ring;
        private readonly long songStart;
        private readonly double[][] line;
        private readonly double[] weightL, weightR;
        private readonly double sumL, sumR, lowCut, highCut, fixedHz;
        private readonly double[] lowState = new double[2], highState = new double[2];
        private double cyclesAdded;

        /// <summary>Initializes a new instance of the <see cref="Core"/> class.</summary>
        /// <param name="s">The sections.</param>
        /// <param name="lanes">The values that can move, by the frame of the take.</param>
        /// <param name="rate">Samples per second.</param>
        /// <param name="songStart">The frame of the song the take starts at (the movement follows the song).</param>
        public Core(ChorusPatch s, Lanes lanes, int rate, long songStart)
        {
            this.s = s;
            this.lanes = lanes;
            this.rate = rate;
            this.songStart = songStart;
            n = s.Count;
            double maxDepth = 30, size = Math.Ceiling((s.DelayMs + maxDepth) * rate / 1000.0) + 4;
            ring = (int)size;
            line = [new double[ring], new double[ring]];
            weightL = new double[n];
            weightR = new double[n];
            for (int v = 0; v < n; v++)
            {
                double pos = n == 1 ? 0 : -1 + (2.0 * v / (n - 1));
                weightL[v] = 1 - (s.Spread * (pos + 1) / 2);
                weightR[v] = 1 - (s.Spread * (1 - pos) / 2);
                sumL += weightL[v];
                sumR += weightR[v];
            }

            lowCut = s.LowCutHz > 0 ? 1 - EngineMath.Exp(-2 * Math.PI * Math.Min(s.LowCutHz, rate * 0.49) / rate) : 0;
            highCut = s.HighCutHz > 0 ? 1 - EngineMath.Exp(-2 * Math.PI * Math.Min(s.HighCutHz, rate * 0.49) / rate) : 0;
            fixedHz = s.RateHz;
        }

        /// <summary>One frame.</summary>
        /// <param name="i">The frame of the take (frames must come in order from 0).</param>
        /// <param name="inLeft">The left sample.</param>
        /// <param name="inRight">The right sample.</param>
        /// <returns>The two sides.</returns>
        public (double Left, double Right) Next(long i, double inLeft, double inRight)
        {
            int at32 = (int)Math.Min(int.MaxValue, i);
            double depth = lanes.Depth(at32) * rate / 1000.0, baseCycles;
            if (lanes.Cycles is { } counted)
            {
                baseCycles = counted(i);
            }
            else if (lanes.PeriodMoves)
            {
                baseCycles = cyclesAdded;
                cyclesAdded += 1.0 / Math.Max(2, Math.Floor(lanes.PeriodMs(at32) * rate / 1000.0));
            }
            else
            {
                double hz = fixedHz > 0 ? fixedHz : 1000.0 / lanes.PeriodMs(at32);
                baseCycles = (songStart + i) / (double)rate * hz;
            }

            double mix = lanes.Mix(at32), left = 0, right = 0;
            for (int c = 0; c < 2; c++)
            {
                double wet = 0, input = c == 0 ? inLeft : inRight;
                for (int v = 0; v < n; v++)
                {
                    double cycles = baseCycles + ((double)v / n) + (c == 1 ? s.PhaseDeg / 360.0 : 0);
                    double time = Math.Max(2, (s.DelayMs * rate / 1000.0) + (depth * Wave(s.Shape, cycles, v, c)));
                    double at = i - time, tap = 0;
                    if (at >= 0)
                    {
                        long whole = (long)at;
                        double part = at - whole, a = line[c][whole % ring];
                        tap = part == 0 ? a : a + ((line[c][(whole + 1) % ring] - a) * part);
                    }

                    wet += tap * (c == 0 ? weightL[v] : weightR[v]);
                }

                wet /= c == 0 ? sumL : sumR;
                if (lowCut > 0)
                {
                    lowState[c] += lowCut * (wet - lowState[c]);
                    wet -= lowState[c];
                }

                if (highCut > 0)
                {
                    highState[c] += highCut * (wet - highState[c]);
                    wet = highState[c];
                }

                line[c][i % ring] = input + (s.Feedback * wet);
                double y = (input * (s.Dry ?? (1 - mix))) + (wet * mix);
                if (c == 0) left = y;
                else right = y;
            }

            return (left, right);
        }

        /// <summary>Forgets the delay lines, the filters and the moved place (a seek).</summary>
        public void Reset()
        {
            Array.Clear(line[0]);
            Array.Clear(line[1]);
            Array.Clear(lowState);
            Array.Clear(highState);
            cyclesAdded = 0;
        }
    }
}
