using Ample.Audio.Voice;

namespace Ample.Audio.Engine;

/// <summary>
/// The reverb 2.0 (plan instrument-depth M13): the combs and all-passes of the room of 1.x, with the feedback of every comb set from a decay time, so the tail
/// falls by 60 dB in that time from 0.1 s up. A pre-delay, cuts on what goes into the room, high damping and diffusion; a type (the size and the damping of the
/// room, and for a spring a chain of short all-passes), a colour that tilts the tail, early reflections next to the late tail, a slow movement of the comb
/// times and a freeze. Powers come from <see cref="EngineMath"/>.
/// </summary>
internal static class ReverbTwo
{
    private static readonly int[] Combs = [1116, 1188, 1277, 1356, 1422, 1491, 1557, 1617];
    private static readonly int[] AllPasses = [556, 441, 341, 225];
    private static readonly int[] SpringPasses = [37, 53, 71, 97, 131, 173];
    private const int Spread = 23;
    private const double ColourHz = 2000;

    // early reflections: the delay in ms at the size 50 and the gain of each tap (the right side is a little later)
    private static readonly (double Ms, double Gain)[] Taps = [(7, 0.7), (13, -0.55), (19, 0.45), (27, -0.4), (36, 0.3), (47, -0.25)];
    private const double RightTapMs = 1.3;

    /// <summary>The types: how long the combs are against the room, how much damping is added, how much the diffusion is scaled and whether a spring chain is added.</summary>
    internal static (double Length, double Damping, double Diffusion, bool Spring) Shape(string type) => type switch
    {
        "hall" => (1.8, -0.05, 1, false),
        "plate" => (0.55, -0.2, 1.3, false),
        "chamber" => (1.25, 0.1, 1, false),
        "spring" => (0.35, 0, 1, true),
        _ => (1, 0, 1, false),
    };

    /// <summary>The length of a comb in samples for a size in percent.</summary>
    internal static int CombLength(int index, int rate, double size, bool right, double scale = 1) =>
        (int)Math.Max(1, (long)Math.Floor((Combs[index] + (right ? Spread : 0)) * rate * (60 + size) * scale / (44100.0 * 110)));

    /// <summary>The length of an all-pass in samples.</summary>
    internal static int AllPassLength(int index, int rate, bool right) => (int)Math.Max(1, (long)(AllPasses[index] + (right ? Spread : 0)) * rate / 44100);

    /// <summary>The room's answer to one channel, without the dry sound.</summary>
    internal static double[] Wet(ReverbPatch s, double[] x, int rate, double size, bool right, Func<int, double>? freeze = null)
    {
        int length = x.Length;
        double[] wet = new double[length];
        Room room = new(s, rate, size, right, freeze);
        for (int i = 0; i < length; i++) wet[i] = room.Next(i, x[i]);
        return wet;
    }

    /// <summary>
    /// The room of one channel one frame at a time (pre-delay, filters, combs, all-passes, colour, early taps), its rings kept between frames: the build runs
    /// it over the take and the live twin (<c>StreamingEffects</c>, Fuse) per buffer, so both give the same samples.
    /// </summary>
    internal sealed class Room
    {
        private readonly ReverbPatch s;
        private readonly Func<int, double>? freeze;
        private readonly int rate, pre;
        private readonly double lowCut, highCut, damping, depth, spread, colourCoefficient, early, late;
        private readonly bool spring;
        private readonly int[] combLength;
        private readonly double[][] combRing;
        private readonly double[] combFeedback, combGain, combStore;
        private readonly double[][] passRing;
        private readonly int[] passAt;
        private readonly double[] passSpread;
        private readonly int[] tapDelay;
        private readonly double[] tapGain;
        private readonly double[] input, feed;
        private double low, high, lp;

        /// <summary>Initializes a new instance of the <see cref="Room"/> class.</summary>
        /// <param name="s">The sections.</param>
        /// <param name="rate">The sample rate.</param>
        /// <param name="size">The size in percent.</param>
        /// <param name="right">Whether this is the right channel (its lengths are a little longer).</param>
        /// <param name="freeze">The freeze per frame of the take, or null.</param>
        public Room(ReverbPatch s, int rate, double size, bool right, Func<int, double>? freeze)
        {
            this.s = s;
            this.rate = rate;
            this.freeze = freeze;
            pre = (int)Math.Round(s.PreDelayMs * rate / 1000.0);
            (double lengthScale, double dampAdd, double diffusionScale, bool springy) = Shape(s.Type);
            spring = springy;
            lowCut = s.LowCutHz > 0 ? 1 - EngineMath.Exp(-2 * Math.PI * Math.Min(s.LowCutHz, rate * 0.49) / rate) : 0;
            highCut = s.HighCutHz > 0 ? 1 - EngineMath.Exp(-2 * Math.PI * Math.Min(s.HighCutHz, rate * 0.49) / rate) : 0;
            damping = 0.9 * Math.Clamp(s.Damping + dampAdd, 0, 1);
            depth = s.ModDepthMs > 0 && s.ModRateHz > 0 ? s.ModDepthMs * rate / 1000.0 : 0;
            combLength = new int[Combs.Length];
            combRing = new double[Combs.Length][];
            combFeedback = new double[Combs.Length];
            combGain = new double[Combs.Length];
            combStore = new double[Combs.Length];
            for (int c = 0; c < Combs.Length; c++)
            {
                int ringLength = CombLength(c, rate, size, right, lengthScale);
                combLength[c] = ringLength;
                combRing[c] = new double[ringLength + (depth > 0 ? (int)Math.Ceiling(depth) + 2 : 0)];
                double feedback = EngineMath.Exp10(-3.0 * ringLength / (s.Seconds * rate));
                combFeedback[c] = feedback;
                combGain[c] = Math.Sqrt(0.5 * (1 - (feedback * feedback)) / Combs.Length);
            }

            spread = Math.Min(0.95, 0.7 * s.Diffusion * diffusionScale);
            List<(int Length, double Spread)> passes = [.. Enumerable.Range(0, AllPasses.Length).Select(a => (AllPassLength(a, rate, right), spread))];
            if (spring)
            {
                // a spring rings through a chain of short all-passes: the highs arrive before the lows, which gives the chirp
                passes.AddRange(SpringPasses.Select(p => (Math.Max(1, (p + (right ? 3 : 0)) * rate / 44100), 0.6)));
            }

            passRing = [.. passes.Select(p => new double[p.Length])];
            passSpread = [.. passes.Select(p => p.Spread)];
            passAt = new int[passes.Count];
            colourCoefficient = 1 - EngineMath.Exp(-2 * Math.PI * ColourHz / rate);
            early = s.Early;
            late = s.Late;
            double scale = (60 + size) / 110.0;
            tapDelay = [.. Taps.Select(tap => Math.Max(1, (int)Math.Round((tap.Ms + (right ? RightTapMs : 0)) * scale * rate / 1000.0)))];
            tapGain = [.. Taps.Select(tap => tap.Gain)];
            input = new double[pre + 1];
            feed = new double[tapDelay.Max() + 1];
        }

        /// <summary>One frame.</summary>
        /// <param name="i">The frame of the take (frames must come in order from 0).</param>
        /// <param name="x">The sample.</param>
        /// <returns>The room's answer.</returns>
        public double Next(long i, double x)
        {
            int at32 = (int)Math.Min(int.MaxValue, i);
            input[i % input.Length] = x;
            double v = 0;
            if (i >= pre)
            {
                v = input[(i - pre) % input.Length];
                if (lowCut > 0) v -= low += lowCut * (v - low);
                if (highCut > 0) v = high += highCut * (v - high);
                v = freeze is null ? v : v * (1 - freeze(at32));
            }

            feed[i % feed.Length] = v;
            double wet = 0;
            for (int c = 0; c < combRing.Length; c++)
            {
                double[] ring = combRing[c];
                double feedback = combFeedback[c], gain = combGain[c];
                if (depth > 0)
                {
                    double move = depth * (1 + EngineMath.Sin((2 * Math.PI * s.ModRateHz * i / rate) + (c * 0.9))) / 2;
                    double at = i - (combLength[c] + move), delayed = 0;
                    if (at >= 0)
                    {
                        long whole = (long)at;
                        double part = at - whole, a = ring[whole % ring.Length];
                        delayed = part == 0 ? a : a + ((ring[(whole + 1) % ring.Length] - a) * part);
                    }

                    double f = freeze?.Invoke(at32) ?? 0, fb = feedback + ((1 - feedback) * f), d = damping * (1 - f);
                    combStore[c] = (delayed * (1 - d)) + (combStore[c] * d);
                    ring[i % ring.Length] = (v * gain) + (combStore[c] * fb);
                    wet += delayed;
                    continue;
                }

                long slot = i % ring.Length;
                double held = ring[slot];
                if (freeze is null)
                {
                    combStore[c] = (held * (1 - damping)) + (combStore[c] * damping);
                    ring[slot] = (v * gain) + (combStore[c] * feedback);
                }
                else
                {
                    double f = freeze(at32), fb = feedback + ((1 - feedback) * f), d = damping * (1 - f);
                    combStore[c] = (held * (1 - d)) + (combStore[c] * d);
                    ring[slot] = (v * gain) + (combStore[c] * fb);
                }

                wet += held;
            }

            for (int a = 0; a < passRing.Length; a++)
            {
                double[] ring = passRing[a];
                int at = passAt[a];
                double delayed = ring[at], into = wet + (passSpread[a] * delayed);
                wet = delayed - (passSpread[a] * into);
                ring[at] = into;
                passAt[a] = at + 1 == ring.Length ? 0 : at + 1;
            }

            if (s.Colour != 0)
            {
                lp += colourCoefficient * (wet - lp);
                wet += s.Colour * (wet - lp);
            }

            if (early == 0 && late == 1) return wet;
            double mixed = 0;
            for (int k = 0; k < tapDelay.Length; k++)
            {
                if (i >= tapDelay[k]) mixed += feed[(i - tapDelay[k]) % feed.Length] * tapGain[k];
            }

            return (mixed * early) + (wet * late);
        }

        /// <summary>Forgets every ring and filter (a seek).</summary>
        public void Reset()
        {
            foreach (double[] ring in combRing) Array.Clear(ring);
            foreach (double[] ring in passRing) Array.Clear(ring);
            Array.Clear(combStore);
            Array.Clear(passAt);
            Array.Clear(input);
            Array.Clear(feed);
            low = high = lp = 0;
        }
    }
}
