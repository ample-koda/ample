using Ample.Audio.Voice;

namespace Ample.Audio.Engine;

/// <summary>
/// The compressor 2.0 (plan instrument-depth M13): the level (peak or rms, optionally of a filtered key) goes through a gain curve with a knee (the types hard, medium, vintage
/// and soft), the reduction in dB is smoothed with attack, hold and release (or an automatic release) and looks ahead of the sound. Channels follow each other as far as
/// <c>link</c> says, or the middle and the side are compressed. The 1.x compressor is <see cref="AudioEffects"/>. Exponentials and logarithms come from <see cref="EngineMath"/>.
/// </summary>
/// <summary>A 2.0 dynamics effect (compressor, gate, limiter) one frame at a time for its live twin; its output is <see cref="Latency"/> frames late.</summary>
internal interface ILiveDynamics
{
    /// <summary>Gets the channels it works on (1 for a mono input).</summary>
    int Channels { get; }

    /// <summary>Gets the look-ahead in frames.</summary>
    int Latency { get; }

    /// <summary>Gets the reduction of the frame that came out last, in dB.</summary>
    double LastReductionDb { get; }

    /// <summary>One frame in, the frame <see cref="Latency"/> frames earlier out.</summary>
    /// <param name="t">The frame of the take that goes in.</param>
    /// <param name="x">Its channels.</param>
    /// <param name="key">The key's two channels at this frame, or null.</param>
    /// <param name="output">The channels of the frame that comes out.</param>
    void Next(long t, double[] x, double[]? key, double[] output);
}

internal static class CompressorTwo
{
    /// <summary>The reduction of the vintage types levels off towards this many dB.</summary>
    internal const double VintageLimitDb = 24;

    /// <summary>What changes over time, per frame: the threshold (dB), the ratio, attack and release (ms), the makeup (dB) and the mix (0..1).</summary>
    internal sealed record Lanes(Func<int, double> Threshold, Func<int, double> Ratio, Func<int, double> Attack, Func<int, double> Release, Func<int, double> Makeup, Func<int, double> Mix);

    /// <summary>The change of level in dB (zero or below for ratios over 1) that the curve gives a level of <paramref name="levelDb"/>.</summary>
    internal static double Curve(double levelDb, double thresholdDb, double ratio, double kneeDb, bool vintage, double rangeDb)
    {
        double over = levelDb - thresholdDb, slope = (1 / ratio) - 1, gain;
        if (2 * over < -kneeDb)
        {
            gain = 0;
        }
        else if (kneeDb > 0 && 2 * Math.Abs(over) <= kneeDb)
        {
            double inside = over + (kneeDb / 2);
            gain = slope * inside * inside / (2 * kneeDb);
        }
        else
        {
            gain = slope * over;
        }

        if (vintage && gain < 0) gain = -VintageLimitDb * (1 - EngineMath.Exp(gain / VintageLimitDb));
        if (rangeDb > 0) gain = Math.Clamp(gain, -rangeDb, rangeDb);
        return Math.Clamp(gain, -120, 60);
    }

    internal sealed class Pole
    {
        private double state;

        public double Low(double x, double a) => state += a * (x - state);
    }

    internal sealed class Time(int rate)
    {
        private double lastMs = double.NaN, coefficient;

        public double Coefficient(double ms)
        {
            if (ms != lastMs)
            {
                lastMs = ms;
                coefficient = ms <= 0 ? 1 : 1 - EngineMath.Exp(-1000.0 / (ms * rate));
            }

            return coefficient;
        }
    }

    internal static double Db(double level) => level <= 1e-6 ? -120 : 8.685889638065036 * EngineMath.Log(level);

    /// <summary>Compresses one or two channels.</summary>
    /// <param name="s">The sections.</param>
    /// <param name="input">The channels, in sample units.</param>
    /// <param name="key">The key channels, or null for the sound itself.</param>
    /// <param name="keyLowCutHz">The low-cut of the detector (the largest of the flat key filter and the section).</param>
    /// <param name="lanes">The values over time.</param>
    /// <param name="rate">The sample rate.</param>
    /// <param name="meter">When given (one value per frame), gets the reduction in dB that was applied to the sound: the largest of the channels, positive when turned down.</param>
    /// <returns>The channels.</returns>
    internal static double[][] Process(CompressorPatch s, double[][] input, double[][]? key, double keyLowCutHz, Lanes lanes, int rate, double[]? meter = null)
    {
        int length = input[0].Length, n = input.Length;
        bool ms = s.MidSide && n == 2;
        // the detector runs on past the end by the look-ahead over silence, as the live twin does: the last frames meet the reduction of what follows the take
        int ahead = s.Listen ? 0 : (int)Math.Round(s.LookaheadMs * rate / 1000.0), total = length + ahead;
        double[][] source = Detector(key ?? input, n, total, ms);
        (double lowCut, double highCut) = Cuts(s, keyLowCutHz, rate);
        if (lowCut > 0 || highCut > 0)
        {
            for (int c = 0; c < n; c++)
            {
                KeyFilter filter = new(lowCut, highCut);
                double[] x = source[c];
                for (int i = 0; i < total; i++) x[i] = filter.Next(x[i]);
            }
        }

        if (s.Listen) return Back(source, n, ms);
        double[][] audio = ms ? MidSide(input) : input;
        double[][] reduction = Reduction(s, source, n, total, lanes, rate);
        double[][] output = new double[n][];
        for (int c = 0; c < n; c++) output[c] = new double[length];
        for (int i = 0; i < length; i++)
        {
            double makeupGain = MakeupGain(s, lanes, i);
            int at = i + ahead;
            if (meter is not null)
            {
                double applied = reduction[0][at];
                for (int c = 1; c < n; c++) applied = Math.Max(applied, reduction[c][at]);
                meter[i] = applied;
            }

            for (int c = 0; c < n; c++) output[c][i] = audio[c][i] * EngineMath.Exp10(-reduction[c][at] / 20) * makeupGain;
        }

        output = Back(output, n, ms);
        for (int i = 0; i < length; i++)
        {
            double mix = lanes.Mix(i);
            if (mix >= 1) continue;
            for (int c = 0; c < n; c++) output[c][i] = (input[c][i] * (1 - mix)) + (output[c][i] * mix);
        }

        return output;
    }

    // the sound the detector hears, as n channels (the louder of two key channels for a mono input), in the domain the gain works in
    private static double[][] Detector(double[][] from, int n, int length, bool ms)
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

        return ms ? MidSide(x) : x;
    }

    private static double[][] MidSide(double[][] x)
    {
        double[] m = new double[x[0].Length], d = new double[x[0].Length];
        for (int i = 0; i < m.Length; i++)
        {
            m[i] = (x[0][i] + x[1][i]) / 2;
            d[i] = (x[0][i] - x[1][i]) / 2;
        }

        return [m, d];
    }

    private static double[][] Back(double[][] x, int n, bool ms)
    {
        if (!ms || n != 2) return x;
        double[] l = new double[x[0].Length], r = new double[x[0].Length];
        for (int i = 0; i < l.Length; i++)
        {
            l[i] = x[0][i] + x[1][i];
            r[i] = x[0][i] - x[1][i];
        }

        return [l, r];
    }

    // the reduction in dB per channel and frame (positive: turned down), smoothed
    private static double[][] Reduction(CompressorPatch s, double[][] source, int n, int length, Lanes lanes, int rate)
    {
        double[][] result = new double[n][];
        if (s.Mode == "nectar")
        {
            // mode nectar: the measured law (CompressorNectar), stereo linked, one reduction for every channel
            Func<int, double>[] detect = [.. source.Select(channel => (Func<int, double>)(i => channel[i]))];
            double kneeDb = s.KneeDb >= 0 ? s.KneeDb : CompressorNectar.KneeDb, ln10 = EngineMath.Log(10);
            double[] gains = CompressorNectar.Gains(detect, length, lanes.Threshold, lanes.Ratio, lanes.Attack, lanes.Release, kneeDb, rate);
            double[] db = new double[length];
            for (int i = 0; i < length; i++) db[i] = gains[i] >= 1 ? 0 : -20 * EngineMath.Log(gains[i]) / ln10;
            for (int c = 0; c < n; c++) result[c] = db;
            return result;
        }

        for (int c = 0; c < n; c++) result[c] = new double[length];
        Smoother smoother = new(s, n, rate);
        double[] frame = new double[n], reduced = new double[n];
        for (int i = 0; i < length; i++)
        {
            for (int c = 0; c < n; c++) frame[c] = source[c][i];
            smoother.Next(frame, lanes.Threshold(i), lanes.Ratio(i), lanes.Attack(i), lanes.Release(i), reduced);
            for (int c = 0; c < n; c++) result[c][i] = reduced[c];
        }

        return result;
    }

    // the low-cut and high-cut coefficients of the detector
    private static (double Low, double High) Cuts(CompressorPatch s, double keyLowCutHz, int rate) => (
        keyLowCutHz > 0 ? 1 - EngineMath.Exp(-2 * Math.PI * Math.Min(keyLowCutHz, rate * 0.49) / rate) : 0,
        s.KeyHighCutHz > 0 ? 1 - EngineMath.Exp(-2 * Math.PI * Math.Min(s.KeyHighCutHz, rate * 0.49) / rate) : 0);

    // the makeup of a frame as a gain (with the automatic makeup of auto-gain)
    private static double MakeupGain(CompressorPatch s, Lanes lanes, int i)
    {
        double makeup = lanes.Makeup(i);
        if (s.AutoGain) makeup += -lanes.Threshold(i) * (1 - (1 / lanes.Ratio(i)));
        return EngineMath.Exp10(makeup / 20);
    }

    /// <summary>The two low-cuts and two high-cuts of the detector of one channel.</summary>
    internal sealed class KeyFilter(double lowCut, double highCut)
    {
        private readonly Pole hp1 = new(), hp2 = new(), lp1 = new(), lp2 = new();

        public double Next(double v)
        {
            if (lowCut > 0)
            {
                v -= hp1.Low(v, lowCut);
                v -= hp2.Low(v, lowCut);
            }

            if (highCut > 0)
            {
                v = lp1.Low(v, highCut);
                v = lp2.Low(v, highCut);
            }

            return v;
        }
    }

    /// <summary>The level, the curve and the smoothing (attack, hold, release, auto release) of every channel, one frame at a time.</summary>
    internal sealed class Smoother
    {
        private readonly CompressorPatch s;
        private readonly int n, holdFrames;
        private readonly double[] level, power, state, slow;
        private readonly int[] hold;
        private readonly Time[] attackTime, releaseTime, slowTime;
        private readonly bool rms, vintage, auto;
        private readonly double window, knee;

        public Smoother(CompressorPatch s, int n, int rate)
        {
            this.s = s;
            this.n = n;
            level = new double[n];
            power = new double[n];
            state = new double[n];
            slow = new double[n];
            hold = new int[n];
            attackTime = [.. Enumerable.Range(0, n).Select(_ => new Time(rate))];
            releaseTime = [.. Enumerable.Range(0, n).Select(_ => new Time(rate))];
            slowTime = [.. Enumerable.Range(0, n).Select(_ => new Time(rate))];
            rms = s.Mode == "rms";
            vintage = s.Type == "vintage";
            auto = s.AutoRelease;
            window = EngineMath.Exp(-1000.0 / (Math.Max(1, s.WindowMs) * rate));
            knee = s.EffectiveKneeDb;
            holdFrames = (int)Math.Round(s.HoldMs * rate / 1000.0);
        }

        /// <summary>The reduction in dB of each channel for the next frame (positive: turned down).</summary>
        public void Next(double[] source, double threshold, double ratio, double attack, double release, double[] result)
        {
            double maxDb = -120;
            for (int c = 0; c < n; c++)
            {
                double x = source[c] / 32768.0;
                if (rms)
                {
                    power[c] = (window * power[c]) + ((1 - window) * x * x);
                    level[c] = Db(Math.Sqrt(power[c]));
                }
                else
                {
                    level[c] = Db(Math.Abs(x));
                }

                maxDb = Math.Max(maxDb, level[c]);
            }

            for (int c = 0; c < n; c++)
            {
                double db = ((1 - s.Link) * level[c]) + (s.Link * maxDb);
                double wanted = -Curve(db, threshold, ratio, knee, vintage, s.RangeDb);
                if (Math.Abs(wanted) > Math.Abs(state[c]) && wanted * state[c] >= 0)
                {
                    state[c] += attackTime[c].Coefficient(attack) * (wanted - state[c]);
                    hold[c] = holdFrames;
                }
                else if (hold[c] > 0)
                {
                    hold[c]--;
                }
                else
                {
                    double ms = release;
                    if (auto) ms = release * (0.2 + (0.8 * Math.Clamp(slow[c] / 6, 0, 1)));
                    state[c] += releaseTime[c].Coefficient(ms) * (wanted - state[c]);
                }

                if (auto) slow[c] += slowTime[c].Coefficient(4 * release) * (Math.Max(state[c], 0) - slow[c]);
                result[c] = state[c];
            }
        }
    }

    /// <summary>
    /// The compressor 2.0 as a live twin (Fuse): the same detector, filters, curve and smoothing as <see cref="Process"/>, one frame at a time, with the
    /// sound held back by the look-ahead (the twin's latency) so each frame meets the reduction of the frame look-ahead later, as in the build.
    /// </summary>
    internal sealed class Live : ILiveDynamics
    {
        private readonly CompressorPatch s;
        private readonly Lanes lanes;
        private readonly int n, ahead, size;
        private readonly bool ms, nectar;
        private readonly KeyFilter[] filters;
        private readonly double lowCut, highCut, kneeDb;
        private readonly Smoother smoother;
        private readonly CompressorNectar.Law law;
        private readonly double[] frame, reduced, back;
        private readonly double[][] audio, input;

        /// <summary>Initializes a new instance of the <see cref="Live"/> class.</summary>
        /// <param name="s">The sections (Mode nectar for the measured law).</param>
        /// <param name="n">The channels the build sees: 1 for a mono input, else 2.</param>
        /// <param name="keyLowCutHz">The low-cut of the detector.</param>
        /// <param name="lanes">The values (fixed in the twin).</param>
        /// <param name="rate">The sample rate.</param>
        public Live(CompressorPatch s, int n, double keyLowCutHz, Lanes lanes, int rate)
        {
            this.s = s;
            this.lanes = lanes;
            this.n = n;
            ms = s.MidSide && n == 2;
            nectar = s.Mode == "nectar";
            ahead = s.Listen ? 0 : (int)Math.Round(s.LookaheadMs * rate / 1000.0);
            size = ahead + 1;
            (lowCut, highCut) = Cuts(s, keyLowCutHz, rate);
            filters = [.. Enumerable.Range(0, n).Select(_ => new KeyFilter(lowCut, highCut))];
            smoother = new(s, n, rate);
            law = new(rate);
            kneeDb = s.KneeDb >= 0 ? s.KneeDb : CompressorNectar.KneeDb;
            frame = new double[n];
            reduced = new double[n];
            back = new double[n];
            audio = [.. Enumerable.Range(0, n).Select(_ => new double[size])];
            input = [.. Enumerable.Range(0, n).Select(_ => new double[size])];
        }

        /// <summary>Gets the channels it works on (1 for a mono input).</summary>
        public int Channels => n;

        /// <summary>Gets the look-ahead in frames: the output of a call is the frame this many frames before the one that went in.</summary>
        public int Latency => ahead;

        /// <summary>Gets the reduction of the frame that came out last, in dB (the largest of the channels).</summary>
        public double LastReductionDb { get; private set; }

        /// <summary>One frame in, the frame <see cref="Latency"/> frames earlier out.</summary>
        /// <param name="t">The frame of the take that goes in.</param>
        /// <param name="x">Its channels (n).</param>
        /// <param name="key">The key's two channels at this frame, or null when the detector hears the sound.</param>
        /// <param name="output">The channels of the frame that comes out (n).</param>
        public void Next(long t, double[] x, double[]? key, double[] output)
        {
            // the detector: the sound or the key (the louder key channel for a mono sound), in the domain the gain works in
            for (int c = 0; c < n; c++)
            {
                double v = key is null ? x[c] : key[c];
                if (n == 1 && key is not null && Math.Abs(key[1]) > Math.Abs(v)) v = key[1];
                frame[c] = v;
            }

            if (ms) (frame[0], frame[1]) = ((frame[0] + frame[1]) / 2, (frame[0] - frame[1]) / 2);
            if (lowCut > 0 || highCut > 0)
            {
                for (int c = 0; c < n; c++) frame[c] = filters[c].Next(frame[c]);
            }

            if (s.Listen)
            {
                if (ms) (output[0], output[1]) = (frame[0] + frame[1], frame[0] - frame[1]);
                else Array.Copy(frame, output, n);
                return;
            }

            int at = (int)Math.Min(int.MaxValue, t), slot = (int)(t % size);
            if (nectar)
            {
                double p = 0;
                for (int c = 0; c < n; c++)
                {
                    double v = frame[c] / 32768.0;
                    p += v * v;
                }

                double gain = law.Next(p / n, lanes.Threshold(at), lanes.Ratio(at), lanes.Attack(at), lanes.Release(at), kneeDb);
                double db = gain >= 1 ? 0 : -20 * EngineMath.Log(gain) / EngineMath.Log(10);
                for (int c = 0; c < n; c++) reduced[c] = db;
            }
            else
            {
                smoother.Next(frame, lanes.Threshold(at), lanes.Ratio(at), lanes.Attack(at), lanes.Release(at), reduced);
            }

            for (int c = 0; c < n; c++) input[c][slot] = x[c];
            if (ms)
            {
                audio[0][slot] = (x[0] + x[1]) / 2;
                audio[1][slot] = (x[0] - x[1]) / 2;
            }
            else
            {
                for (int c = 0; c < n; c++) audio[c][slot] = x[c];
            }

            long i = t - ahead;
            if (i < 0)
            {
                Array.Clear(output, 0, n);
                return;
            }

            int from = (int)(i % size), frameAt = (int)Math.Min(int.MaxValue, i);
            double makeupGain = MakeupGain(s, lanes, frameAt), applied = reduced[0];
            for (int c = 1; c < n; c++) applied = Math.Max(applied, reduced[c]);
            LastReductionDb = applied;
            for (int c = 0; c < n; c++) back[c] = audio[c][from] * EngineMath.Exp10(-reduced[c] / 20) * makeupGain;
            if (ms) (back[0], back[1]) = (back[0] + back[1], back[0] - back[1]);
            double mix = lanes.Mix(frameAt);
            for (int c = 0; c < n; c++) output[c] = mix >= 1 ? back[c] : (input[c][from] * (1 - mix)) + (back[c] * mix);
        }
    }
}

/// <summary>
/// The transfer curve of a compressor with sections for the panels: the same function the engine reduces with (<see cref="CompressorTwo.Curve"/>), so a panel never draws
/// another curve than the one that is heard.
/// </summary>
public static class CompressorTransfer
{
    /// <summary>The output level in dB for an input level in dB.</summary>
    /// <param name="inputDb">The input level.</param>
    /// <param name="thresholdDb">The threshold.</param>
    /// <param name="ratio">The ratio (0.4 to 30; below 1 turns what is over the threshold up).</param>
    /// <param name="patch">The sections: knee, type and range.</param>
    /// <returns>The output level.</returns>
    public static double OutputDb(double inputDb, double thresholdDb, double ratio, CompressorPatch patch)
    {
        ArgumentNullException.ThrowIfNull(patch);
        return inputDb + CompressorTwo.Curve(inputDb, thresholdDb, Math.Max(0.4, ratio), patch.EffectiveKneeDb, patch.Type == "vintage", patch.RangeDb);
    }
}
