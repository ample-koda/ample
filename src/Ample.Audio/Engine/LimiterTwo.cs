using Ample.Audio.Voice;

namespace Ample.Audio.Engine;

/// <summary>
/// The limiter 2.0 (plan instrument-depth M13): gain in, an optional soft clip, a peak or true-peak level (of a filtered key when there is one), a reduction in dB with a soft
/// knee, then hold, release (four curves or automatic) and a look-ahead window: the gain of a sample is the mean of the lowest gain over the window, so the gain never jumps
/// and no sample goes over the ceiling. The limiter 1.0 is <see cref="AudioEffects"/>. Exponentials and logarithms come from <see cref="EngineMath"/>.
/// </summary>
internal static class LimiterTwo
{
    /// <summary>What changes over time, per frame: the gain in (dB) and the mix (0..1).</summary>
    internal sealed record Lanes(Func<int, double> Gain, Func<int, double> Mix);

    /// <summary>The reduction in dB (zero or more) for a level that is <paramref name="overDb"/> above the ceiling; the output never goes over the ceiling.</summary>
    internal static double Reduction(double overDb, double kneeDb)
    {
        if (2 * overDb < -kneeDb) return 0;
        if (kneeDb > 0 && 2 * Math.Abs(overDb) <= kneeDb)
        {
            double inside = overDb + (kneeDb / 2);
            return inside * inside / (2 * kneeDb);
        }

        return Math.Max(0, overDb);
    }

    /// <summary>Rounds the peaks at the ceiling: a bend that keeps the level below half of the ceiling as it is.</summary>
    internal static double Clip(double x, double ceiling, bool sine)
    {
        if (!sine) return ceiling * EngineMath.Tanh(x / ceiling);
        double a = Math.Abs(x), half = ceiling / 2;
        if (a <= half) return x;
        double t = (a - half) / ceiling;
        double y = t >= Math.PI / 4 ? ceiling : half + (half * EngineMath.Sin(2 * t));
        return x < 0 ? -y : y;
    }

    /// <summary>Limits one or two channels.</summary>
    /// <param name="s">The sections.</param>
    /// <param name="input">The channels, in sample units.</param>
    /// <param name="key">The key channels, or null for the sound itself.</param>
    /// <param name="ceilingDb">The ceiling in dB.</param>
    /// <param name="releaseMs">The release (the longest, with auto release).</param>
    /// <param name="lookaheadMs">The look-ahead.</param>
    /// <param name="lanes">The values over time.</param>
    /// <param name="rate">The sample rate.</param>
    /// <param name="meter">When given (one value per frame), gets the reduction in dB that was applied: the largest of the channels.</param>
    /// <returns>The channels.</returns>
    internal static double[][] Process(
        LimiterPatch s, double[][] input, double[][]? key, double ceilingDb, double releaseMs, double lookaheadMs, Lanes lanes, int rate, double[]? meter = null)
    {
        int length = input[0].Length, n = input.Length;
        double ceiling = Math.Floor(32767 * EngineMath.Exp10(Math.Clamp(ceilingDb, -24, 0) / 20));
        int window = (int)Math.Round(lookaheadMs * rate / 1000.0);
        int ramp = Math.Clamp((int)Math.Round(s.AttackMs * rate / 1000.0), 1, Math.Max(1, window));
        // the detector runs on past the end over silence by what the gain looks ahead (and the true peak reads ahead), as the live twin does
        int total = length + Extra(s, window);
        double[][] sound = new double[n][];
        for (int c = 0; c < n; c++)
        {
            sound[c] = new double[total];
            for (int i = 0; i < length; i++) sound[c][i] = input[c][i] * EngineMath.Exp10(lanes.Gain(i) / 20);
            if (s.ClipAmount > 0)
            {
                bool sine = s.ClipShape == "sine";
                for (int i = 0; i < length; i++) sound[c][i] = ((1 - s.ClipAmount) * sound[c][i]) + (s.ClipAmount * Clip(sound[c][i], ceiling, sine));
            }
        }

        double[][] source = key is null ? [.. sound] : Detector(key, n, total);
        Filter(source, s.KeyLowCutHz, s.KeyHighCutHz, rate);
        if (s.Listen) return source;
        double[][] level = new double[n][];
        for (int c = 0; c < n; c++) level[c] = s.TruePeak ? TruePeak.Levels(source[c], s.Oversample, s.PeakTaps) : [.. source[c].Select(Math.Abs)];
        double[][] state = Released(s, level, n, total, ceiling, releaseMs, rate);
        double[][] output = new double[n][];
        double[] applied = new double[length];
        Array.Fill(applied, 1.0);
        for (int c = 0; c < n; c++)
        {
            double[] gain = Gain(state[c], window, ramp);
            output[c] = new double[length];
            for (int i = 0; i < length; i++)
            {
                output[c][i] = sound[c][i] * gain[i];
                if (gain[i] < applied[i]) applied[i] = gain[i];
            }
        }

        if (meter is not null)
        {
            for (int i = 0; i < length; i++) meter[i] = applied[i] >= 1 ? 0 : -CompressorTwo.Db(applied[i]);
        }

        for (int i = 0; i < length; i++)
        {
            double mix = lanes.Mix(i), back = s.AutoGain ? EngineMath.Exp10(-lanes.Gain(i) / 20) : 1;
            for (int c = 0; c < n; c++) output[c][i] = (input[c][i] * (1 - mix)) + (output[c][i] * back * mix);
        }

        return output;
    }

    // how many frames past the end the detector runs: the look-ahead window and the samples the true peak reads ahead
    internal static int Extra(LimiterPatch s, int window) => s.Listen ? 0 : window + (s.TruePeak ? TruePeak.Ahead(s.PeakTaps) : 0);

    internal static double[][] Detector(double[][] from, int n, int length)
    {
        double[][] x = new double[n][];
        for (int c = 0; c < n; c++)
        {
            x[c] = new double[length];
            for (int i = 0; i < length; i++)
            {
                double v = c < from.Length ? (i < from[c].Length ? from[c][i] : 0) : (i < from[0].Length ? from[0][i] : 0);
                if (n == 1 && from.Length > 1 && i < from[1].Length && Math.Abs(from[1][i]) > Math.Abs(v)) v = from[1][i];
                x[c][i] = v;
            }
        }

        return x;
    }

    // the key filters of the detector, in place; the sound itself is a copy when it is filtered
    internal static void Filter(double[][] source, double lowCutHz, double highCutHz, int rate)
    {
        (double lowCut, double highCut) = Cuts(lowCutHz, highCutHz, rate);
        if (lowCut <= 0 && highCut <= 0) return;
        for (int c = 0; c < source.Length; c++)
        {
            CompressorTwo.KeyFilter filter = new(lowCut, highCut);
            source[c] = [.. source[c]];
            double[] x = source[c];
            for (int i = 0; i < x.Length; i++) x[i] = filter.Next(x[i]);
        }
    }

    // the coefficients of the key low-cut and high-cut
    internal static (double Low, double High) Cuts(double lowCutHz, double highCutHz, int rate) => (
        lowCutHz > 0 ? 1 - EngineMath.Exp(-2 * Math.PI * Math.Min(lowCutHz, rate * 0.49) / rate) : 0,
        highCutHz > 0 ? 1 - EngineMath.Exp(-2 * Math.PI * Math.Min(highCutHz, rate * 0.49) / rate) : 0);

    // the wanted reduction in dB per channel and frame, held and released; it never falls below what the level needs (so the ceiling holds)
    private static double[][] Released(LimiterPatch s, double[][] level, int n, int length, double ceiling, double releaseMs, int rate)
    {
        double[][] result = new double[n][];
        for (int c = 0; c < n; c++) result[c] = new double[length];
        Releaser releaser = new(s, n, ceiling, releaseMs, rate);
        double[] frame = new double[n], state = new double[n];
        for (int i = 0; i < length; i++)
        {
            for (int c = 0; c < n; c++) frame[c] = level[c][i];
            releaser.Next(frame, state);
            for (int c = 0; c < n; c++) result[c][i] = state[c];
        }

        return result;
    }

    /// <summary>The reduction of every channel held and released, one frame at a time.</summary>
    internal sealed class Releaser
    {
        private readonly LimiterPatch s;
        private readonly int n, rate, holdFrames;
        private readonly double releaseMs, ceilingDb;
        private readonly double[] state, slow;
        private readonly int[] hold;
        private readonly CompressorTwo.Time[] slowTime;
        private readonly CompressorTwo.Time fast, smooth;

        public Releaser(LimiterPatch s, int n, double ceiling, double releaseMs, int rate)
        {
            this.s = s;
            this.n = n;
            this.rate = rate;
            this.releaseMs = releaseMs;
            state = new double[n];
            slow = new double[n];
            hold = new int[n];
            slowTime = [.. Enumerable.Range(0, n).Select(_ => new CompressorTwo.Time(rate))];
            fast = new(rate);
            smooth = new(rate);
            ceilingDb = CompressorTwo.Db(ceiling / 32768.0);
            holdFrames = (int)Math.Round(s.HoldMs * rate / 1000.0);
        }

        /// <summary>The reduction in dB of each channel for the next frame, from the level of each channel.</summary>
        public void Next(double[] level, double[] result)
        {
            double top = 0;
            for (int c = 0; c < n; c++) top = Math.Max(top, level[c]);
            for (int c = 0; c < n; c++)
            {
                double mixed = ((1 - s.Link) * level[c]) + (s.Link * top);
                double wanted = Reduction(CompressorTwo.Db(mixed / 32768.0) - ceilingDb, s.KneeDb);
                if (wanted >= state[c])
                {
                    state[c] = wanted;
                    hold[c] = holdFrames;
                }
                else if (hold[c] > 0)
                {
                    hold[c]--;
                }
                else
                {
                    double ms = releaseMs;
                    if (s.AutoRelease) ms = releaseMs * (0.2 + (0.8 * Math.Clamp(slow[c] / 6, 0, 1)));
                    state[c] = s.Curve switch
                    {
                        "linear" => Math.Max(wanted, state[c] - (10.0 * 1000 / (Math.Max(ms, 1e-3) * rate))),
                        "fast" => state[c] + (fast.Coefficient(ms / 8) * (wanted - state[c])),
                        "slow" => SlowStep(state[c], wanted, ms, rate),
                        _ => state[c] + (smooth.Coefficient(ms / 3) * (wanted - state[c])),
                    };
                    if (state[c] < wanted) state[c] = wanted;
                }

                if (s.AutoRelease) slow[c] += slowTime[c].Coefficient(4 * releaseMs) * (state[c] - slow[c]);
                result[c] = state[c];
            }
        }
    }

    /// <summary>
    /// The limiter 2.0 as a live twin (Fuse): gain in, clip, detector, the true peak (half its kernel late), release, the lowest gain over the look-ahead and the mean of the
    /// ramp, one frame at a time with the same sums as the build; the sound is held back by the look-ahead plus that half (the twin's latency).
    /// </summary>
    internal sealed class Live : ILiveDynamics
    {
        private readonly LimiterPatch s;
        private readonly Lanes lanes;
        private readonly int n, window, ramp, late, factor, size, reach;
        private readonly double ceiling;
        private readonly bool filtered, sine;
        private readonly CompressorTwo.KeyFilter[] filters;
        private readonly Releaser releaser;
        private readonly double[][]? kernels;
        private readonly double[] frame, levels, state;
        private readonly double[][] sound, input, source, level, prefix, queueValue;
        private readonly long[][] queueAt;
        private readonly long[] head, tail;

        /// <summary>Initializes a new instance of the <see cref="Live"/> class.</summary>
        /// <param name="s">The sections.</param>
        /// <param name="n">The channels the build sees: 1 for a mono input, else 2.</param>
        /// <param name="ceilingDb">The ceiling in dB.</param>
        /// <param name="releaseMs">The release.</param>
        /// <param name="lookaheadMs">The look-ahead.</param>
        /// <param name="lanes">The values (fixed in the twin).</param>
        /// <param name="rate">The sample rate.</param>
        public Live(LimiterPatch s, int n, double ceilingDb, double releaseMs, double lookaheadMs, Lanes lanes, int rate)
        {
            this.s = s;
            this.lanes = lanes;
            this.n = n;
            ceiling = Math.Floor(32767 * EngineMath.Exp10(Math.Clamp(ceilingDb, -24, 0) / 20));
            window = (int)Math.Round(lookaheadMs * rate / 1000.0);
            ramp = Math.Clamp((int)Math.Round(s.AttackMs * rate / 1000.0), 1, Math.Max(1, window));
            late = Extra(s, window);
            factor = s.Oversample;
            kernels = s.TruePeak ? TruePeak.Kernels(factor, s.PeakTaps) : null;
            reach = TruePeak.Ahead(s.PeakTaps);
            size = late + Math.Max(ramp, s.PeakTaps) + 4;
            sine = s.ClipShape == "sine";
            (double lowCut, double highCut) = Cuts(s.KeyLowCutHz, s.KeyHighCutHz, rate);
            filtered = lowCut > 0 || highCut > 0;
            filters = [.. Enumerable.Range(0, n).Select(_ => new CompressorTwo.KeyFilter(lowCut, highCut))];
            releaser = new(s, n, ceiling, releaseMs, rate);
            frame = new double[n];
            levels = new double[n];
            state = new double[n];
            double[][] Rings() => [.. Enumerable.Range(0, n).Select(_ => new double[size])];
            sound = Rings();
            input = Rings();
            source = Rings();
            level = Rings();
            prefix = Rings();
            queueValue = Rings();
            queueAt = [.. Enumerable.Range(0, n).Select(_ => new long[size])];
            head = new long[n];
            tail = new long[n];
        }

        /// <inheritdoc/>
        public int Channels => n;

        /// <inheritdoc/>
        public int Latency => late;

        /// <inheritdoc/>
        public double LastReductionDb { get; private set; }

        /// <inheritdoc/>
        public void Next(long t, double[] x, double[]? key, double[] output)
        {
            int at = (int)Math.Min(int.MaxValue, t), slot = (int)(t % size);
            double gainIn = EngineMath.Exp10(lanes.Gain(at) / 20);
            for (int c = 0; c < n; c++)
            {
                double v = x[c] * gainIn;
                if (s.ClipAmount > 0) v = ((1 - s.ClipAmount) * v) + (s.ClipAmount * Clip(v, ceiling, sine));
                sound[c][slot] = v;
                input[c][slot] = x[c];
            }

            for (int c = 0; c < n; c++)
            {
                double v = key is null ? sound[c][slot] : key[c];
                if (n == 1 && key is not null && Math.Abs(key[1]) > Math.Abs(v)) v = key[1];
                frame[c] = filtered ? filters[c].Next(v) : v;
                source[c][slot] = frame[c];
                level[c][slot] = Math.Abs(frame[c]);
            }

            if (s.Listen)
            {
                Array.Copy(frame, output, n);
                return;
            }

            long j = t;
            if (kernels is not null)
            {
                // the interval after sample t - reach is complete now: its points raise the level of both its ends
                j = t - reach;
                if (j < 0)
                {
                    Array.Clear(output, 0, n);
                    return;
                }

                for (int c = 0; c < n; c++)
                {
                    for (int p = 1; p < factor; p++)
                    {
                        double[] h = kernels[p];
                        double sum = 0;
                        for (int m = 0; m < h.Length; m++)
                        {
                            long tap = j - (reach - 1) + m;
                            if (tap >= 0) sum += source[c][tap % size] * h[m];
                        }

                        double v = Math.Abs(sum);
                        int here = (int)(j % size), next = (int)((j + 1) % size);
                        if (v > level[c][here]) level[c][here] = v;
                        if (v > level[c][next]) level[c][next] = v;
                    }
                }
            }

            int js = (int)(j % size);
            for (int c = 0; c < n; c++) levels[c] = level[c][js];
            releaser.Next(levels, state);
            for (int c = 0; c < n; c++)
            {
                // the lowest wanted gain over the window, and its running sum (the build's prefix sum, added in the same order)
                double need = EngineMath.Exp10(-state[c] / 20);
                while (tail[c] > head[c] && queueValue[c][(tail[c] - 1) % size] >= need) tail[c]--;
                queueValue[c][tail[c] % size] = need;
                queueAt[c][tail[c] % size] = j;
                tail[c]++;
                while (queueAt[c][head[c] % size] < j - window) head[c]++;
                double floor = queueValue[c][head[c] % size];
                prefix[c][(j + 1) % size] = prefix[c][j % size] + floor;
            }

            long k = j - window;
            if (k < 0)
            {
                Array.Clear(output, 0, n);
                return;
            }

            int from = (int)(k % size), frameAt = (int)Math.Min(int.MaxValue, k);
            double mix = lanes.Mix(frameAt), back = s.AutoGain ? EngineMath.Exp10(-lanes.Gain(frameAt) / 20) : 1, applied = 1;
            for (int c = 0; c < n; c++)
            {
                double gain = (prefix[c][(j + 1) % size] - prefix[c][(j + 1 - ramp) % size]) / ramp;
                if (gain < applied) applied = gain;
                output[c] = (input[c][from] * (1 - mix)) + (sound[c][from] * gain * back * mix);
            }

            LastReductionDb = applied >= 1 ? 0 : -CompressorTwo.Db(applied);
        }
    }

    // the gain moves a part of what is left every sample (the limiter without sections)
    private static double SlowStep(double db, double wanted, double ms, int rate)
    {
        double gain = EngineMath.Exp10(-db / 20);
        gain += (1 - gain) / Math.Max(1, ms * rate / 1000.0);
        return Math.Max(wanted, gain >= 1 ? 0 : -CompressorTwo.Db(gain));
    }

    // the gain per frame: the lowest wanted gain over the window of the look-ahead, then the mean of the last <ramp> of those, so the gain is down before the peak
    private static double[] Gain(double[] reduction, int window, int ramp)
    {
        int length = reduction.Length, total = length + window;
        double[] need = new double[total], floor = new double[total];
        for (int i = 0; i < total; i++) need[i] = i < length ? EngineMath.Exp10(-reduction[i] / 20) : 1;
        int[] queue = new int[total];
        int head = 0, tail = 0;
        for (int i = 0; i < total; i++)
        {
            while (tail > head && need[queue[tail - 1]] >= need[i]) tail--;
            queue[tail++] = i;
            while (queue[head] < i - window) head++;
            floor[i] = need[queue[head]];
        }

        double[] prefix = new double[total + 1];
        for (int i = 0; i < total; i++) prefix[i + 1] = prefix[i] + floor[i];
        double[] gain = new double[length];
        for (int k = 0; k < length; k++)
        {
            int from = k + window - ramp + 1, to = k + window;
            gain[k] = (prefix[to + 1] - prefix[from]) / ramp;
        }

        return gain;
    }
}
