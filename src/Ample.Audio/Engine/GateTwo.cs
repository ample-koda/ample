using Ample.Audio.Voice;

namespace Ample.Audio.Engine;

/// <summary>
/// The gate 2.0 (plan instrument-depth M13): the level (peak or rms, of a filtered key when there is one) opens the gate at the threshold and closes it below the threshold minus
/// the hysteresis; closed, the sound is turned down by an expander curve (ratio, knee) up to the range. The reduction in dB moves with the attack (opening) and release (closing)
/// at a fixed number of dB per ms, so the full range takes exactly that long. Hold keeps the gate open after the level falls. The look-ahead opens the gate before a transient
/// without delaying the sound; closing is never earlier. The gate 1.x is <see cref="AudioEffects"/>. Exponentials and logarithms come from <see cref="EngineMath"/>.
/// </summary>
internal static class GateTwo
{
    /// <summary>The reduction in dB of 80 and over is a closed gate: silence.</summary>
    internal const double ClosedDb = 80;

    /// <summary>What changes over time, per frame: the threshold (dB) and the mix (0..1).</summary>
    internal sealed record Lanes(Func<int, double> Threshold, Func<int, double> Mix);

    /// <summary>The reduction in dB (zero or more) of a closed gate for a level of <paramref name="levelDb"/>; the panels draw this function too.</summary>
    /// <param name="levelDb">The level of the sound.</param>
    /// <param name="thresholdDb">The threshold.</param>
    /// <param name="ratio">The expander ratio, 1 to 20.</param>
    /// <param name="kneeDb">The width of the knee.</param>
    /// <param name="rangeDb">The most the sound is turned down.</param>
    /// <returns>The reduction.</returns>
    internal static double Reduction(double levelDb, double thresholdDb, double ratio, double kneeDb, double rangeDb)
    {
        double under = thresholdDb - levelDb, slope = Math.Max(1, ratio) - 1, reduction;
        if (2 * under < -kneeDb)
        {
            reduction = 0;
        }
        else if (kneeDb > 0 && 2 * Math.Abs(under) <= kneeDb)
        {
            double inside = under + (kneeDb / 2);
            reduction = slope * inside * inside / (2 * kneeDb);
        }
        else
        {
            reduction = slope * under;
        }

        return Math.Clamp(reduction, 0, Math.Max(0, rangeDb));
    }

    /// <summary>The gain for a reduction in dB: a reduction of 80 dB or more is silence.</summary>
    internal static double Gain(double reductionDb) => reductionDb <= 0 ? 1 : reductionDb >= ClosedDb ? 0 : EngineMath.Exp10(-reductionDb / 20);

    /// <summary>Gates one or two channels.</summary>
    /// <param name="s">The sections.</param>
    /// <param name="input">The channels, in sample units.</param>
    /// <param name="key">The key channels, or null for the sound itself.</param>
    /// <param name="attackMs">The time to open fully (0: at once).</param>
    /// <param name="holdMs">How long the gate stays open after the level falls.</param>
    /// <param name="releaseMs">The time to close fully.</param>
    /// <param name="lanes">The values over time.</param>
    /// <param name="rate">The sample rate.</param>
    /// <param name="meter">When given (one value per frame), gets the reduction in dB that was applied: the largest of the channels.</param>
    /// <returns>The channels.</returns>
    internal static double[][] Process(GatePatch s, double[][] input, double[][]? key, double attackMs, double holdMs, double releaseMs, Lanes lanes, int rate, double[]? meter = null)
    {
        int length = input[0].Length, n = input.Length;
        // the detector runs on past the end by the look-ahead over silence, as the live twin does: the last frames see what follows the take
        int ahead = s.Listen ? 0 : (int)Math.Round(s.LookaheadMs * rate / 1000.0), total = length + ahead;
        double[][] source = LimiterTwo.Detector(key ?? input, n, total);
        LimiterTwo.Filter(source, s.KeyLowCutHz, s.KeyHighCutHz, rate);
        if (s.Listen) return source;
        double[][] reduction = Reductions(s, source, n, total, attackMs, holdMs, releaseMs, lanes, rate);
        if (ahead > 0) for (int c = 0; c < n; c++) reduction[c] = Earliest(reduction[c], ahead);
        double[][] output = new double[n][];
        for (int c = 0; c < n; c++) output[c] = new double[length];
        for (int i = 0; i < length; i++)
        {
            double mix = lanes.Mix(i), applied = 0;
            for (int c = 0; c < n; c++)
            {
                output[c][i] = (input[c][i] * (1 - mix)) + (input[c][i] * Gain(reduction[c][i]) * mix);
                applied = Math.Max(applied, reduction[c][i]);
            }

            if (meter is not null) meter[i] = applied;
        }

        return output;
    }

    // the smallest reduction in the window [i, i + ahead]: the gate is open as soon as it opens within the window, and closing is not earlier
    private static double[] Earliest(double[] reduction, int ahead)
    {
        int length = reduction.Length;
        double[] result = new double[length];
        int[] queue = new int[length];
        int head = 0, tail = 0, next = 0;
        for (int i = 0; i < length; i++)
        {
            int last = Math.Min(length - 1, i + ahead);
            for (; next <= last; next++)
            {
                while (tail > head && reduction[queue[tail - 1]] >= reduction[next]) tail--;
                queue[tail++] = next;
            }

            while (queue[head] < i) head++;
            result[i] = reduction[queue[head]];
        }

        return result;
    }

    // the reduction in dB per channel and frame: the open or closed state with hysteresis and hold, the expander curve when closed, then the slope of attack and release
    private static double[][] Reductions(GatePatch s, double[][] source, int n, int length, double attackMs, double holdMs, double releaseMs, Lanes lanes, int rate)
    {
        double[][] result = new double[n][];
        for (int c = 0; c < n; c++) result[c] = new double[length];
        Reducer reducer = new(s, n, attackMs, holdMs, releaseMs, rate);
        double[] frame = new double[n], reduced = new double[n];
        for (int i = 0; i < length; i++)
        {
            for (int c = 0; c < n; c++) frame[c] = source[c][i];
            reducer.Next(frame, lanes.Threshold(i), reduced);
            for (int c = 0; c < n; c++) result[c][i] = reduced[c];
        }

        return result;
    }

    /// <summary>The level, the open or closed state and the slopes of every channel, one frame at a time.</summary>
    internal sealed class Reducer
    {
        private readonly GatePatch s;
        private readonly int n, holdFrames;
        private readonly double[] level, power, peak, state;
        private readonly int[] hold;
        private readonly bool[] open;
        private readonly bool rms;
        private readonly double window, range, openStep, closeStep;

        public Reducer(GatePatch s, int n, double attackMs, double holdMs, double releaseMs, int rate)
        {
            this.s = s;
            this.n = n;
            level = new double[n];
            power = new double[n];
            peak = new double[n];
            state = new double[n];
            hold = new int[n];
            open = new bool[n];
            rms = s.Mode == "rms";
            window = EngineMath.Exp(-1000.0 / (Math.Max(1, s.WindowMs) * rate));
            holdFrames = (int)Math.Round(holdMs * rate / 1000.0);
            range = Math.Clamp(s.RangeDb, 0, ClosedDb);
            openStep = attackMs <= 0 ? double.PositiveInfinity : range * 1000.0 / (attackMs * rate);
            closeStep = range * 1000.0 / (Math.Max(releaseMs, 1e-3) * rate);
            Array.Fill(state, range);
        }

        /// <summary>The reduction in dB of each channel for the next frame.</summary>
        public void Next(double[] source, double threshold, double[] result)
        {
            double maxDb = -120;
            for (int c = 0; c < n; c++)
            {
                double x = source[c] / 32768.0;
                if (rms)
                {
                    power[c] = (window * power[c]) + ((1 - window) * x * x);
                    level[c] = CompressorTwo.Db(Math.Sqrt(power[c]));
                }
                else
                {
                    peak[c] = Math.Max(Math.Abs(x), peak[c] * window);
                    level[c] = CompressorTwo.Db(peak[c]);
                }

                maxDb = Math.Max(maxDb, level[c]);
            }

            for (int c = 0; c < n; c++)
            {
                double db = ((1 - s.Link) * level[c]) + (s.Link * maxDb);
                if (db > (open[c] ? threshold - s.HysteresisDb : threshold))
                {
                    open[c] = true;
                    hold[c] = holdFrames;
                }
                else if (open[c] && hold[c] > 0)
                {
                    hold[c]--;
                }
                else
                {
                    open[c] = false;
                }

                double target = open[c] ? 0 : Reduction(db, threshold, s.Ratio, s.KneeDb, range);
                state[c] = target < state[c] ? Math.Max(target, state[c] - openStep) : Math.Min(target, state[c] + closeStep);
                result[c] = state[c];
            }
        }
    }

    /// <summary>
    /// The gate 2.0 as a live twin (Fuse): the build's detector, filters and reducer one frame at a time; the sound is held back by the look-ahead (the twin's
    /// latency) so each frame meets the smallest reduction of the frames up to look-ahead later, as in the build.
    /// </summary>
    internal sealed class Live : ILiveDynamics
    {
        private readonly GatePatch s;
        private readonly Lanes lanes;
        private readonly int n, ahead, size;
        private readonly CompressorTwo.KeyFilter[] filters;
        private readonly bool filtered;
        private readonly Reducer reducer;
        private readonly double[] frame, reduced;
        private readonly double[][] input, queueValue;
        private readonly long[][] queueAt;
        private readonly long[] head, tail;

        /// <summary>Initializes a new instance of the <see cref="Live"/> class.</summary>
        /// <param name="s">The sections.</param>
        /// <param name="n">The channels the build sees: 1 for a mono input, else 2.</param>
        /// <param name="attackMs">The time to open fully.</param>
        /// <param name="holdMs">The hold.</param>
        /// <param name="releaseMs">The time to close fully.</param>
        /// <param name="lanes">The values (fixed in the twin).</param>
        /// <param name="rate">The sample rate.</param>
        public Live(GatePatch s, int n, double attackMs, double holdMs, double releaseMs, Lanes lanes, int rate)
        {
            this.s = s;
            this.lanes = lanes;
            this.n = n;
            ahead = s.Listen ? 0 : (int)Math.Round(s.LookaheadMs * rate / 1000.0);
            size = ahead + 2;
            (double lowCut, double highCut) = LimiterTwo.Cuts(s.KeyLowCutHz, s.KeyHighCutHz, rate);
            filtered = lowCut > 0 || highCut > 0;
            filters = [.. Enumerable.Range(0, n).Select(_ => new CompressorTwo.KeyFilter(lowCut, highCut))];
            reducer = new(s, n, attackMs, holdMs, releaseMs, rate);
            frame = new double[n];
            reduced = new double[n];
            input = [.. Enumerable.Range(0, n).Select(_ => new double[size])];
            queueValue = [.. Enumerable.Range(0, n).Select(_ => new double[size])];
            queueAt = [.. Enumerable.Range(0, n).Select(_ => new long[size])];
            head = new long[n];
            tail = new long[n];
        }

        /// <summary>Gets the channels it works on.</summary>
        public int Channels => n;

        /// <summary>Gets the look-ahead in frames.</summary>
        public int Latency => ahead;

        /// <summary>Gets the reduction of the frame that came out last, in dB.</summary>
        public double LastReductionDb { get; private set; }

        /// <summary>One frame in, the frame <see cref="Latency"/> frames earlier out.</summary>
        /// <param name="t">The frame of the take that goes in.</param>
        /// <param name="x">Its channels (n).</param>
        /// <param name="key">The key's two channels at this frame, or null.</param>
        /// <param name="output">The channels of the frame that comes out.</param>
        public void Next(long t, double[] x, double[]? key, double[] output)
        {
            for (int c = 0; c < n; c++)
            {
                double v = key is null ? x[c] : key[c];
                if (n == 1 && key is not null && Math.Abs(key[1]) > Math.Abs(v)) v = key[1];
                frame[c] = filtered ? filters[c].Next(v) : v;
            }

            if (s.Listen)
            {
                Array.Copy(frame, output, n);
                return;
            }

            reducer.Next(frame, lanes.Threshold((int)Math.Min(int.MaxValue, t)), reduced);
            int slot = (int)(t % size);
            for (int c = 0; c < n; c++)
            {
                input[c][slot] = x[c];
                // the smallest reduction of the last look-ahead + 1 frames: a queue that keeps rising values
                while (tail[c] > head[c] && queueValue[c][(tail[c] - 1) % size] >= reduced[c]) tail[c]--;
                queueValue[c][tail[c] % size] = reduced[c];
                queueAt[c][tail[c] % size] = t;
                tail[c]++;
                while (queueAt[c][head[c] % size] < t - ahead) head[c]++;
            }

            long i = t - ahead;
            if (i < 0)
            {
                Array.Clear(output, 0, n);
                return;
            }

            int from = (int)(i % size);
            double mix = lanes.Mix((int)Math.Min(int.MaxValue, i)), applied = 0;
            for (int c = 0; c < n; c++)
            {
                double r = queueValue[c][head[c] % size];
                output[c] = (input[c][from] * (1 - mix)) + (input[c][from] * Gain(r) * mix);
                applied = Math.Max(applied, r);
            }

            LastReductionDb = applied;
        }
    }
}
