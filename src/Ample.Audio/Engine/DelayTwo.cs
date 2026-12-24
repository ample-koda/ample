using Ample.Audio.Voice;

namespace Ample.Audio.Engine;

/// <summary>
/// The delay 2.0 (plan instrument-depth M13): up to two echo lines with their own time. The first echo is the sound as it went in; the filters and the
/// saturation work on what goes round again. With a count the echoes are that many stages in a row, so exactly that many are heard. Sines and exponentials
/// come from <see cref="EngineMath"/>.
/// </summary>
internal static class DelayTwo
{
    /// <summary>What changes over time: the echo times in samples, the feedback (0..1) and the level of the echoes, per frame.</summary>
    internal sealed record Lanes(Func<int, double> Left, Func<int, double> Right, Func<int, double> Feedback, Func<int, double> Mix, Func<int, double>? Freeze = null);

    private sealed class OnePole
    {
        private double state;

        public double Low(double x, double a) => state += a * (x - state);
    }

    /// <summary>The longest window of the pitch of a tap, in seconds: two reads of the sound that slide and cross-fade (sin squared, they add up to 1).</summary>
    internal const double TapWindowSeconds = 0.05;

    /// <summary>
    /// The taps section (laws L1-L3 of plan/flp-import/knowledge.md): exactly <see cref="DelayTaps.Count"/> echoes, each a copy of the sound. Echo k (1 to count)
    /// comes k x the time later at k x gain-step dB, sits at pan + k x pan-step (clamped to the sides, equal power: left sqrt2 cos t, right sqrt2 sin t,
    /// t = (pan + 1) / 2 x pi / 2) and k x pitch-step cents higher. The sound itself sits at pan. No feedback: what the echoes play does not go round again,
    /// and they go on after the sound ends, to the end of the block.
    /// </summary>
    /// <param name="taps">The taps section.</param>
    /// <param name="dry">The level of the sound itself.</param>
    /// <param name="left">The left side of the sound.</param>
    /// <param name="right">The right side.</param>
    /// <param name="mix">The level of the echoes per frame.</param>
    /// <param name="rate">The sample rate.</param>
    /// <param name="time">The time between two echoes in samples (a whole number).</param>
    /// <param name="songStart">The frame of the song where the block's first frame is (the pitch windows run on the song clock).</param>
    /// <param name="follows">The time between two echoes in a song whose tempo changes, or null.</param>
    /// <returns>Both sides.</returns>
    internal static (double[] Left, double[] Right) Taps(
        DelayTaps taps, double dry, double[] left, double[] right, Func<int, double> mix, int rate, double time, long songStart, SyncedDelay? follows = null)
    {
        int length = left.Length;
        double[] outL = new double[length], outR = new double[length];
        TapsCore core = new(taps, dry, mix, rate, time, songStart, follows);
        for (int i = 0; i < length; i++)
        {
            (outL[i], outR[i]) = core.Next(i, left[i], right[i]);
        }

        return (outL, outR);
    }

    /// <summary>The taps one frame at a time, with the sound they read kept in a ring: the build and the live twin run the same frames.</summary>
    internal sealed class TapsCore
    {
        private readonly DelayTaps taps;
        private readonly double dry, dryL, dryR, window, time;
        private readonly Func<int, double> mix;
        private readonly long songStart;
        private readonly SyncedDelay? follows;
        private readonly int size;
        private readonly double[] ringL, ringR, gainL, gainR, slide;
        private long written = -1;

        /// <summary>Initializes a new instance of the <see cref="TapsCore"/> class.</summary>
        /// <param name="taps">The taps section.</param>
        /// <param name="dry">The level of the sound itself.</param>
        /// <param name="mix">The level of the echoes per frame of the take.</param>
        /// <param name="rate">The sample rate.</param>
        /// <param name="time">The time between two echoes in samples (a whole number).</param>
        /// <param name="songStart">The frame of the song where the take starts.</param>
        /// <param name="follows">The time between two echoes in a song whose tempo changes, or null: each echo is as many of these behind as it counts.</param>
        public TapsCore(DelayTaps taps, double dry, Func<int, double> mix, int rate, double time, long songStart, SyncedDelay? follows = null)
        {
            this.taps = taps;
            this.dry = dry;
            this.mix = mix;
            this.time = time;
            this.songStart = songStart;
            this.follows = follows;
            (dryL, dryR) = Place(taps.Pan);
            window = Math.Max(1, Math.Min(Math.Round(TapWindowSeconds * rate), time));
            size = (int)Math.Ceiling((taps.Count * Math.Max(time, follows?.Longest ?? 0)) + window) + 4;
            ringL = new double[size];
            ringR = new double[size];
            int count = taps.Count;
            gainL = new double[count + 1];
            gainR = new double[count + 1];
            slide = new double[count + 1];
            for (int k = 1; k <= count; k++)
            {
                double gain = EngineMath.Exp10(k * taps.GainStepDb / 20);
                (double l, double r) = Place(taps.Pan + (k * taps.PanStep));
                gainL[k] = l * gain;
                gainR[k] = r * gain;
                double cents = k * taps.PitchStepCents;
                slide[k] = cents == 0 ? 0 : (1 - EngineMath.Exp2(cents / 1200)) / window;
            }
        }

        private static (double L, double R) Place(double pan)
        {
            if (pan == 0) return (1, 1);
            double t = (Math.Clamp(pan, -1, 1) + 1) / 2 * (Math.PI / 2);
            return (Math.Sqrt(2) * EngineMath.Cos(t), Math.Sqrt(2) * EngineMath.Sin(t));
        }

        // the sound before the take's first frame is silence (as in a full build whose earlier bars are silent), also between it and frame 0
        private double Read(double[] ring, double at)
        {
            if (at <= -1) return 0;
            long whole = (long)Math.Floor(at);
            double part = at - whole, a = whole < 0 ? 0 : ring[whole % size];
            return part == 0 ? a : a + ((ring[(whole + 1) % size] - a) * part);
        }

        /// <summary>One frame.</summary>
        /// <param name="i">The frame of the take (frames must come in order).</param>
        /// <param name="inL">The left sample.</param>
        /// <param name="inR">The right sample.</param>
        /// <returns>The two sides.</returns>
        public (double Left, double Right) Next(long i, double inL, double inR)
        {
            if (written >= 0 && i != written + 1)
            {
                // a jump: what the ring holds is not the sound before this frame
                Array.Clear(ringL);
                Array.Clear(ringR);
            }

            written = i;
            ringL[i % size] = inL;
            ringR[i % size] = inR;
            double outL = inL * dry * dryL, outR = inR * dry * dryR;
            double level = mix((int)Math.Min(int.MaxValue, i));
            double each = follows?.At(i) ?? time;
            for (int k = 1; k <= taps.Count; k++)
            {
                double lag = k * each;
                if (slide[k] == 0 && lag != Math.Floor(lag))
                {
                    // the time is on its way to another tempo: the echo lies between two samples
                    outL += Read(ringL, i - lag) * gainL[k] * level;
                    outR += Read(ringR, i - lag) * gainR[k] * level;
                    continue;
                }

                if (slide[k] == 0)
                {
                    // a plain echo: the sound k x the time later, sample for sample
                    int shift = (int)lag;
                    if (i < shift) continue;
                    long from = (i - shift) % size;
                    outL += ringL[from] * gainL[k] * level;
                    outR += ringR[from] * gainR[k] * level;
                    continue;
                }

                // a pitched echo: two reads whose delay slides by 1 - ratio per sample across one window around k x the time, faded by sin squared
                double phase = (songStart + i) * slide[k];
                phase -= Math.Floor(phase);
                double other = phase + 0.5;
                if (other >= 1) other -= 1;
                double first = EngineMath.Sin(Math.PI * phase), second = EngineMath.Sin(Math.PI * other);
                double at1 = i - Math.Max(1, lag - (window / 2) + (window * phase)), at2 = i - Math.Max(1, lag - (window / 2) + (window * other));
                double w1 = first * first, w2 = second * second;
                outL += ((Read(ringL, at1) * w1) + (Read(ringL, at2) * w2)) * gainL[k] * level;
                outR += ((Read(ringR, at1) * w1) + (Read(ringR, at2) * w2)) * gainR[k] * level;
            }

            return (outL, outR);
        }

        /// <summary>Forgets the sound it holds (a seek).</summary>
        public void Reset()
        {
            Array.Clear(ringL);
            Array.Clear(ringR);
            written = -1;
        }
    }

    internal static (double[] Left, double[] Right) Process(DelayPatch s, double[] left, double[] right, Lanes lanes, int rate, double maxSamples, long songStart = 0)
    {
        int length = left.Length;
        double[] outL = new double[length], outR = new double[length];
        Core core = new(s, lanes, rate, maxSamples, songStart);
        for (int i = 0; i < length; i++)
        {
            (outL[i], outR[i]) = core.Next(i, left[i], right[i]);
        }

        return (outL, outR);
    }

    /// <summary>
    /// The delay one frame at a time, with its lines, filters and ducking kept between frames: the build runs it over the take, the live twin
    /// (<c>StreamingEffects</c>, Fuse) per buffer, so the two give the same samples.
    /// </summary>
    internal sealed class Core
    {
        private readonly DelayPatch s;
        private readonly Lanes lanes;
        private readonly int rate, stages, size;
        private readonly long songStart;
        private readonly double wobble, lowCut, highCut, panL, panR;
        private readonly double[][] lineL, lineR;
        private readonly OnePole[][] low, high;
        private readonly EnvelopeFollower? follower;
        private readonly bool mono, swaps;
        private readonly double[] readL, readR;

        /// <summary>Initializes a new instance of the <see cref="Core"/> class.</summary>
        /// <param name="s">The sections.</param>
        /// <param name="lanes">The values that can move, by the frame of the take.</param>
        /// <param name="rate">Samples per second.</param>
        /// <param name="maxSamples">The longest echo time in samples.</param>
        /// <param name="songStart">The frame of the song the take starts at (the wobble follows the song).</param>
        public Core(DelayPatch s, Lanes lanes, int rate, double maxSamples, long songStart)
        {
            this.s = s;
            this.lanes = lanes;
            this.rate = rate;
            this.songStart = songStart;
            stages = Math.Max(1, s.Count);
            wobble = s.WobbleHz > 0 ? s.WobbleMs * rate / 1000.0 : 0;
            size = (int)Math.Ceiling(maxSamples + wobble) + 2;
            int n = size;
            lineL = [.. Enumerable.Range(0, stages).Select(_ => new double[n])];
            lineR = [.. Enumerable.Range(0, stages).Select(_ => new double[n])];
            low = [.. Enumerable.Range(0, stages).Select(_ => new[] { new OnePole(), new OnePole() })];
            high = [.. Enumerable.Range(0, stages).Select(_ => new[] { new OnePole(), new OnePole() })];
            lowCut = s.LowCutHz > 0 ? 1 - EngineMath.Exp(-2 * Math.PI * Math.Min(s.LowCutHz, rate * 0.49) / rate) : 0;
            highCut = s.HighCutHz > 0 ? 1 - EngineMath.Exp(-2 * Math.PI * Math.Min(s.HighCutHz, rate * 0.49) / rate) : 0;
            follower = s.Duck > 0 ? new EnvelopeFollower(5, s.DuckReleaseMs, rate) : null;
            mono = s.Mode == "mono";
            swaps = s.Mode is "pingpong" or "cross" or "alternate";
            panL = s.Pan > 0 ? 1 - s.Pan : 1;
            panR = s.Pan < 0 ? 1 + s.Pan : 1;
            readL = new double[stages];
            readR = new double[stages];
        }

        private double Read(double[] ring, long i, double time)
        {
            double at = i - time;
            if (at < 0) return 0;
            long whole = (long)at;
            double part = at - whole;
            double a = ring[whole % size];
            return part == 0 ? a : a + ((ring[(whole + 1) % size] - a) * part);
        }

        // what goes round again: filtered, saturated and scaled by the feedback; a frozen loop (freeze 1) takes none of it and holds the sound as it is
        private double Again(double v, int stage, int side, double feedback, double freeze)
        {
            double kept = v;
            if (lowCut > 0) v -= low[stage][side].Low(v, lowCut);
            if (highCut > 0) v = high[stage][side].Low(v, highCut);
            if (s.Saturation > 0)
            {
                double u = v / 32768;
                v += s.Saturation * ((32768 * u / Math.Sqrt(1 + (u * u))) - v);
            }

            return (freeze > 0 ? (v * (1 - freeze)) + (kept * freeze) : v) * feedback;
        }

        /// <summary>One frame.</summary>
        /// <param name="i">The frame of the take (frames must come in order).</param>
        /// <param name="inL">The left sample.</param>
        /// <param name="inR">The right sample.</param>
        /// <returns>The two sides.</returns>
        public (double Left, double Right) Next(long i, double inL, double inR)
        {
            int at = (int)Math.Min(int.MaxValue, i);
            double freeze = lanes.Freeze?.Invoke(at) ?? 0;
            double move = wobble > 0 ? wobble * EngineMath.Sin(2 * Math.PI * s.WobbleHz * ((songStart + i) / (double)rate)) : 0;
            if (freeze > 0) move *= 1 - freeze;   // a frozen loop does not wobble
            double timeL = Math.Max(1, lanes.Left(at) + move), timeR = Math.Max(1, lanes.Right(at) + move), feedback = lanes.Feedback(at);
            if (freeze > 0)
            {
                // a whole number of samples reads without interpolation, which is a loss each time round (a high note fades, an impulse spreads): a frozen loop reads whole samples
                timeL += (Math.Floor(timeL + 0.5) - timeL) * freeze;
                timeR += (Math.Floor(timeR + 0.5) - timeR) * freeze;
            }

            // freeze: no new sound goes in and the feedback rises to 1, so what is in the lines keeps going round
            if (freeze > 0) feedback = freeze >= 1 ? 1 : feedback + ((1 - feedback) * freeze);
            double wetL = 0, wetR = 0;
            for (int g = 0; g < stages; g++)
            {
                readL[g] = Read(lineL[g], i, timeL);
                readR[g] = mono ? 0 : Read(lineR[g], i, timeR);
                wetL += readL[g];
                wetR += readR[g];
            }

            if (mono) wetR = wetL;
            (double firstL, double firstR) = s.Mode switch
            {
                "mono" or "pingpong" => ((inL + inR) / 2, 0.0),
                "inverted" or "alternate" => (inR, inL),
                _ => (inL, inR),
            };
            for (int g = 0; g < stages; g++)
            {
                double entry = s.Input * (1 - freeze), toL = g == 0 ? firstL * entry : 0, toR = g == 0 ? firstR * entry : 0;
                int from = s.Count == 0 ? g : g - 1;   // without a count the one stage feeds itself
                double closing = 1;
                if (s.Count > 0 && g == 0 && freeze > 0)
                {
                    from = stages - 1;   // frozen: the last stage feeds the first, so the echoes go round in a ring and nothing leaves it
                    closing = freeze;
                }

                if (from >= 0)
                {
                    double backL = swaps ? readR[from] : readL[from], backR = swaps ? readL[from] : readR[from];
                    toL += closing * Again(backL, g, 0, feedback, freeze);
                    if (!mono) toR += closing * Again(backR, g, 1, feedback, freeze);
                }

                lineL[g][i % size] = toL;
                lineR[g][i % size] = toR;
            }

            double level = lanes.Mix(at);
            if (follower is not null) level *= 1 - (s.Duck * Math.Min(1, follower.Process(Math.Max(Math.Abs(inL), Math.Abs(inR)) / 32768)));
            return ((inL * s.Dry) + (wetL * level * panL), (inR * s.Dry) + (wetR * level * panR));
        }
    }
}
