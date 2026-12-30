using Ample.Audio.Engine;

namespace Ample.Audio.Streaming;

/// <summary>
/// Pulse only (plan/pulse/README.md 4.1, PlaybackCapabilities strategy 4, "a windowed real-time algorithm; disclosed"): the blocks whose Build reads their
/// whole input get a real-time approximation from a window of the recent input, so Pulse plays them at once and shows APPROX. Fuse keeps their takes.
/// </summary>
public static partial class StreamingEffects
{
    /// <summary>Gets the block types that have a Pulse approximation (autotune, granular, stretch at another speed or along a speed curve).</summary>
    public static IReadOnlyCollection<string> PulseTypes { get; } = ["autotune", "granular", "stretch"];

    /// <summary>
    /// The Pulse approximation of a block that Fuse plays from its take, or null when there is none for these values (a curve that Build does not read, another type, a
    /// key that cannot be read). Never exact (off passes the input on and is exact).
    /// </summary>
    /// <param name="blockType">The block type.</param>
    /// <param name="text">The block's parameters.</param>
    /// <param name="sampleRate">The rate.</param>
    /// <param name="channels">The channels (1 or 2).</param>
    /// <param name="timing">Where the block sits in the song (a stretch's bars and its speed curve), or null.</param>
    /// <returns>The approximation, or null.</returns>
    public static IStreamingEffect? PulseApproximation(string blockType, Func<string, string> text, int sampleRate, int channels, StreamTiming? timing = null)
    {
        ArgumentNullException.ThrowIfNull(text);
        string T(string name) => (text(name) ?? string.Empty).Trim().Trim('"');
        if (!PulseTypes.Contains(blockType) || Automation.Is(T("enabled"))) return null;
        if (T("enabled") == "off") return Pass(blockType, timing);
        int c = Math.Clamp(channels, 1, 2);
        if (blockType == "stretch")
        {
            if (!Automation.Is(T("speed")))
            {
                return new StretchApproxStream(Math.Clamp(AudioEffects.Read(T("speed"), 100), 25, 400), null, timing, sampleRate, c)
                {
                    Floats = FloatsOf("stretch", timing),
                };
            }

            if (timing is null) return null;   // a curve needs the song's bars
            return LiveCurve.Of(T("speed"), timing, v => Math.Clamp(v, 25, 400), fades: false) is { } speeds
                ? new StretchApproxStream(100, speeds, timing, sampleRate, c) { Floats = FloatsOf("stretch", timing) }
                : null;
        }

        double Num(string name, double fallback) =>
            double.TryParse(T(name).Replace("%", string.Empty, StringComparison.Ordinal).Replace("ms", string.Empty, StringComparison.Ordinal).Trim(),
                System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double v) ? v : fallback;
        if (blockType == "granular")
        {
            if (Automation.Is(T("pitch"))) return null;   // Build reads no curve there
            if (!Curve("grain", 10, 1000, out FollowedValue? grains) || !Curve("density", 1, 400, out FollowedValue? densities)
                || !Curve("scatter", 0, 100, out FollowedValue? scatters)) return null;
            return new GranularApproxStream(
                Math.Clamp(Num("grain", 120), 10, 1000), Math.Clamp(Num("density", 40), 1, 400), Math.Clamp(Num("scatter", 60), 0, 100) / 100,
                Math.Clamp(Num("pitch", 0), 0, 12), sampleRate, c)
            {
                Floats = FloatsOf("granular", timing),
                Timing = timing,
                GrainCurve = grains,
                DensityCurve = densities,
                ScatterCurve = scatters,
            };
        }

        if (Automation.Is(T("speed")) || Automation.Is(T("key"))) return null;   // Build reads no curve there
        if (!Curve("amount", 0, 100, out FollowedValue? amounts)) return null;
        string key = T("key");
        bool auto = key.Length == 0 || key.Equals("auto", StringComparison.OrdinalIgnoreCase);
        bool[] scale;
        try
        {
            scale = auto ? [.. Enumerable.Repeat(true, 12)] : Autotune.Scale(key, new Autotune.Track(1, [])).Scale;
        }
        catch (Ample.Core.Abstractions.AmpleException)
        {
            return null;   // a key the build refuses: the build says why
        }

        return new AutotuneApproxStream(scale, auto, Math.Clamp(Num("speed", 20), 0, 1000), Math.Clamp(Num("amount", 100), 0, 100) / 100, sampleRate, c)
        {
            Floats = FloatsOf("autotune", timing),
            Timing = timing,
            AmountCurve = amounts,
        };

        // the curve of a parameter; false when its text is a curve that cannot be followed (no place in the song, a text Build refuses)
        bool Curve(string name, int min, int max, out FollowedValue? followed)
        {
            followed = null;
            if (!Automation.Is(T(name))) return true;
            if (LiveCurve.Of(T(name), timing, v => v, fades: false, scale: 100) is not { } curve) return false;
            followed = new FollowedValue(curve, min, max);
            return true;
        }
    }

    // a value that follows a curve of the song, in hundredths, held inside the limits of its block
    private sealed record FollowedValue(LiveCurve Curve, int Min, int Max)
    {
        public double At(long songFrame) => Math.Clamp(Curve.At(songFrame) / 100.0, Min, Max);
    }

    /// <summary>
    /// The real-time autotune of Pulse: the pitch of the last 23 ms (YIN on a copy at about 11 kHz, every 10 ms, 65 to 1000 Hz), the nearest note of the
    /// scale (the note before stays within 0.65 semitone, as Build), the correction followed at the block's speed and amount, and a two-head delay-line
    /// shifter (40 ms) that moves the sound by it. With key auto the scale is chromatic until 50 voiced steps are heard, then the key that fits the notes
    /// heard so far (the profiles Build uses). Build follows the whole input, keeps vibrato and slides as asked and shifts spectrally: this is close in
    /// pitch, not in samples. Allocates nothing after it is made.
    /// </summary>
    private sealed class AutotuneApproxStream : IRetunableEffect, IFloatStreamingEffect
    {
        private const int Low = 65;
        private const int High = 1000;
        private static readonly int[] Major = [0, 2, 4, 5, 7, 9, 11];
        private static readonly int[] Minor = [0, 2, 3, 5, 7, 8, 10];
        private static readonly double[] MajorProfile = [6.35, 2.23, 3.48, 2.33, 4.38, 4.09, 2.52, 5.19, 2.39, 3.66, 2.29, 2.88];
        private static readonly double[] MinorProfile = [6.33, 2.68, 3.52, 5.38, 2.60, 3.53, 2.54, 4.75, 3.98, 2.69, 3.34, 3.17];
        private readonly bool[] scale;
        private bool auto;
        private double follow;
        private double amount;
        private long at;   // the frame of the take that comes in
        private readonly int channels;
        private readonly int factor;
        private readonly int small;
        private readonly int hop;
        private readonly int window;
        private readonly int minLag;
        private readonly int maxLag;
        private readonly double[] low;
        private readonly double[] diff;
        private readonly double[] weight = new double[12];
        private readonly double[][] ring;
        private readonly int size;
        private readonly int shiftWindow;
        private int lowAt;
        private int lowCount;
        private double sum;
        private int summed;
        private int sinceHop;
        private int voiced;
        private double previous = double.NaN;
        private double correction;
        private double target;
        private long written;
        private double delay;

        public AutotuneApproxStream(bool[] scale, bool auto, double speedMs, double amount, int rate, int channels)
        {
            this.scale = scale;
            this.auto = auto;
            this.amount = amount;
            this.channels = channels;
            factor = Math.Max(1, rate / 11025);
            small = rate / factor;
            hop = Math.Max(1, small / 100);
            window = Math.Max(32, small * 23 / 1000);
            minLag = Math.Max(2, small / High);
            maxLag = Math.Max(minLag + 2, small / Low);
            low = new double[window + maxLag + 1];
            diff = new double[maxLag + 1];
            follow = speedMs <= 0 ? 1 : 1 - EngineMath.Exp(-10.0 / speedMs);   // per 10 ms step
            shiftWindow = Math.Max(64, rate * 40 / 1000);
            size = shiftWindow + 4;
            ring = [new double[size], new double[size]];
            delay = shiftWindow / 2.0;
        }

        public string BlockType => "autotune";

        public StreamTiming? Timing { get; init; }

        public FollowedValue? AmountCurve { get; set; }

        // new values on the pitch that is being followed: the correction glides to them at the speed of the block, so nothing clicks
        public bool TryRetune(IStreamingEffect fresh)
        {
            if (fresh is not AutotuneApproxStream o || o.channels != channels || o.size != size || o.Floats != Floats) return false;
            if (o.auto && !auto)
            {
                Array.Clear(weight);   // the key is learnt from here
                voiced = 0;
            }

            if (!o.auto || !auto) o.scale.CopyTo(scale, 0);
            (auto, follow, amount, AmountCurve) = (o.auto, o.follow, o.amount, o.AmountCurve);
            return true;
        }

        /// <summary>Gets a value indicating whether the twin reads and gives floats (ample 3): the same approximation, no 16-bit step on the way in or out.</summary>
        public bool Floats { get; init; }

        public bool GivesFloat => Floats;

        public bool TakesFloat(bool inputFloat) => Floats;

        public void ProcessFloat(Span<float> interleaved, int frames, long takeFrame)
        {
            if (takeFrame >= 0) at = takeFrame;
            for (int f = 0; f < frames; f++)
            {
                double mono = 0;
                for (int ch = 0; ch < channels; ch++) mono += interleaved[(f * channels) + ch] * 32768.0;
                Listen(mono / channels);
                int slot = (int)(written % size);
                for (int ch = 0; ch < channels; ch++) ring[ch][slot] = interleaved[(f * channels) + ch] * 32768.0;
                double d1 = delay, d2 = (delay + (shiftWindow / 2.0)) % shiftWindow;
                double g1 = 1 - Math.Abs((2 * d1 / shiftWindow) - 1), g2 = 1 - Math.Abs((2 * d2 / shiftWindow) - 1);
                for (int ch = 0; ch < channels; ch++)
                {
                    double y = (Tap(ring[ch], d1) * g1) + (Tap(ring[ch], d2) * g2);
                    interleaved[(f * channels) + ch] = (float)(y / 32768.0);
                }

                written++;
                at++;
                delay += 1 - EngineMath.Exp2(correction / 12);
                if (delay < 0) delay += shiftWindow;
                else if (delay >= shiftWindow) delay -= shiftWindow;
            }
        }

        public bool Exact => false;

        public int LatencyFrames => shiftWindow / 2;

        public void Process(Span<int> interleaved, int frames, long takeFrame)
        {
            if (takeFrame >= 0) at = takeFrame;
            Process(interleaved, frames);
        }

        public void Process(Span<int> interleaved, int frames)
        {
            for (int f = 0; f < frames; f++)
            {
                double mono = 0;
                for (int ch = 0; ch < channels; ch++) mono += interleaved[(f * channels) + ch];
                Listen(mono / channels);
                int slot = (int)(written % size);
                for (int ch = 0; ch < channels; ch++) ring[ch][slot] = interleaved[(f * channels) + ch];
                double d1 = delay, d2 = (delay + (shiftWindow / 2.0)) % shiftWindow;
                double g1 = 1 - Math.Abs((2 * d1 / shiftWindow) - 1), g2 = 1 - Math.Abs((2 * d2 / shiftWindow) - 1);
                for (int ch = 0; ch < channels; ch++)
                {
                    double y = (Tap(ring[ch], d1) * g1) + (Tap(ring[ch], d2) * g2);
                    interleaved[(f * channels) + ch] = FixedAudio.Clip((long)Math.Round(y));
                }

                written++;
                at++;
                delay += 1 - EngineMath.Exp2(correction / 12);   // a higher pitch reads faster, so the delay shrinks
                if (delay < 0) delay += shiftWindow;
                else if (delay >= shiftWindow) delay -= shiftWindow;
            }
        }

        public void Reset()
        {
            Array.Clear(low);
            Array.Clear(weight);
            foreach (double[] r in ring) Array.Clear(r);
            lowAt = lowCount = summed = sinceHop = voiced = 0;
            sum = correction = target = 0;
            previous = double.NaN;
            written = at = 0;
            delay = shiftWindow / 2.0;
        }

        // the copy at about 11 kHz (a mean of each factor samples), and every 10 ms a new pitch and a new correction
        private void Listen(double sample)
        {
            sum += sample;
            if (++summed < factor) return;
            low[lowAt] = sum / factor;
            lowAt = (lowAt + 1) % low.Length;
            lowCount = Math.Min(lowCount + 1, low.Length);
            sum = 0;
            summed = 0;
            if (++sinceHop < hop || lowCount < low.Length) return;
            sinceHop = 0;
            double midi = Pitch();
            if (double.IsNaN(midi))
            {
                target *= 1 - follow;   // unvoiced: the correction lets go
            }
            else
            {
                if (auto) Learn(midi);
                double note = Nearest(midi);
                previous = note;
                target = (note - midi) * AmountNow();
            }

            correction += (target - correction) * follow;
        }

        // the amount at the place that is heard now
        private double AmountNow() =>
            AmountCurve is { } curve && Timing is { } timing ? curve.At(timing.SongSample(Math.Max(0, at - LatencyFrames))) / 100 : amount;

        // YIN over the last window (the cumulative mean normalised difference, a threshold of 0.15, a parabola through the minimum); NaN when not voiced
        private double Pitch()
        {
            int start = lowAt;   // the oldest sample
            double energy = 0;
            for (int j = 0; j < window; j++)
            {
                double v = low[(start + j) % low.Length];
                energy += v * v;
            }

            if (energy / window < 400) return double.NaN;   // about -78 dB of full scale: quiet
            double running = 0;
            diff[0] = 1;
            int best = -1;
            for (int tau = 1; tau <= maxLag; tau++)
            {
                double d = 0;
                for (int j = 0; j < window; j++)
                {
                    double a = low[(start + j) % low.Length] - low[(start + j + tau) % low.Length];
                    d += a * a;
                }

                running += d;
                diff[tau] = running > 0 ? d * tau / running : 1;
                if (tau > minLag && best < 0 && diff[tau - 1] < 0.15 && diff[tau - 1] <= diff[tau]) best = tau - 1;
            }

            if (best < 0) return double.NaN;
            double s0 = diff[best - 1], s1 = diff[best], s2 = diff[Math.Min(maxLag, best + 1)];
            double bend = s0 - (2 * s1) + s2;
            double lag = best + (bend != 0 ? 0.5 * (s0 - s2) / bend : 0);
            return lag <= 0 ? double.NaN : 69 + (12 * EngineMath.Log2(small / lag / 440.0));
        }

        // key auto: the notes heard so far choose the key with the profiles Build uses, once 50 voiced steps were heard (chromatic before)
        private void Learn(double midi)
        {
            weight[(((int)Math.Round(midi) % 12) + 12) % 12]++;
            if (++voiced < 50 || voiced % 25 != 0) return;
            double bestScore = double.MinValue;
            int bestRoot = 0;
            bool bestMinor = false;
            for (int root = 0; root < 12; root++)
            {
                for (int m = 0; m < 2; m++)
                {
                    double[] profile = m == 1 ? MinorProfile : MajorProfile;
                    double score = 0;
                    for (int pc = 0; pc < 12; pc++) score += weight[pc] * profile[(((pc - root) % 12) + 12) % 12];
                    if (score > bestScore)
                    {
                        bestScore = score;
                        bestRoot = root;
                        bestMinor = m == 1;
                    }
                }
            }

            Array.Clear(scale);
            foreach (int step in bestMinor ? Minor : Major) scale[(bestRoot + step) % 12] = true;
        }

        // the closest note of the scale; the note before stays while the voice is within 0.65 semitone of it (as Build, so it does not flip)
        private double Nearest(double m)
        {
            if (!double.IsNaN(previous) && Math.Abs(m - previous) < 0.65 && scale[(((int)previous % 12) + 12) % 12]) return previous;
            int center = (int)Math.Round(m);
            for (int distance = 0; distance <= 6; distance++)
            {
                int below = center - distance, above = center + distance;
                bool okBelow = scale[((below % 12) + 12) % 12], okAbove = scale[((above % 12) + 12) % 12];
                if (okBelow && okAbove) return Math.Abs(m - below) <= Math.Abs(m - above) ? below : above;
                if (okBelow) return below;
                if (okAbove) return above;
            }

            return center;
        }

        private double Tap(double[] r, double d)
        {
            double at = written - d;
            if (at < 0) return 0;
            long whole = (long)at;
            double frac = at - whole;
            double a = r[(int)(whole % size)];
            double b = whole + 1 <= written ? r[(int)((whole + 1) % size)] : a;
            return a + ((b - a) * frac);
        }
    }

    /// <summary>
    /// The real-time granular of Pulse: Hann grains of the block's length at its density, each taken from the last four seconds of the input (scatter is a
    /// share of that window instead of the whole input), with the same random pitch spread and the gain of Build (one over the root of the overlap). Build
    /// places its grains anywhere in the whole input with the song's seed: this is the same texture, never the same samples. It reads half a grain ahead
    /// (at most 50 ms of look-ahead), so a grain can be centred on the moment it plays. Allocates nothing after it is made.
    /// </summary>
    private sealed class GranularApproxStream : IRetunableEffect, IFloatStreamingEffect
    {
        private const int MaxGrains = 64;
        private const int WindowSteps = 4096;
        private static readonly float[] Hann = [.. Enumerable.Range(0, WindowSteps + 2).Select(i => (float)(0.5 - (0.5 * EngineMath.Cos(2 * Math.PI * i / WindowSteps))))];
        private readonly int rate;
        private double grainMs;
        private double density;
        private double scatter;
        private double pitch;
        private readonly int channels;
        private readonly int span;
        private readonly int ahead;
        private readonly double[][] ring;
        private readonly double[] from = new double[MaxGrains];
        private readonly double[] speed = new double[MaxGrains];
        private readonly int[] age = new int[MaxGrains];
        private readonly int[] length = new int[MaxGrains];
        private readonly double[] gain = new double[MaxGrains];
        private readonly bool[] on = new bool[MaxGrains];
        private long written;
        private long at;   // the frame of the take that comes in
        private int sinceGrain;
        private ulong state = 0x9E3779B97F4A7C15UL;

        public GranularApproxStream(double grainMs, double density, double scatter, double pitch, int rate, int channels)
        {
            this.rate = rate;
            this.grainMs = grainMs;
            this.density = density;
            this.scatter = scatter;
            this.pitch = pitch;
            this.channels = channels;
            ahead = rate / 20;
            span = (rate * 6) + 4;   // four seconds to scatter in and the longest grain twice
            ring = [new double[span], new double[span]];
        }

        /// <summary>Gets a value indicating whether the twin reads and gives floats (ample 3): the same approximation, no 16-bit step on the way in or out.</summary>
        public bool Floats { get; init; }

        public bool GivesFloat => Floats;

        public bool TakesFloat(bool inputFloat) => Floats;

        public void ProcessFloat(Span<float> interleaved, int frames, long takeFrame)
        {
            if (takeFrame >= 0) at = takeFrame;
            for (int f = 0; f < frames; f++)
            {
                int slot = (int)(written % span);
                for (int ch = 0; ch < channels; ch++) ring[ch][slot] = interleaved[(f * channels) + ch] * 32768.0;
                written++;
                at++;
                if (sinceGrain-- <= 0)
                {
                    Start();
                }

                for (int ch = 0; ch < channels; ch++)
                {
                    double y = 0;
                    for (int g = 0; g < MaxGrains; g++)
                    {
                        if (!on[g]) continue;
                        y += Read(ring[ch], from[g] + (age[g] * speed[g])) * Window(g);
                    }

                    interleaved[(f * channels) + ch] = (float)(y / 32768.0);
                }

                for (int g = 0; g < MaxGrains; g++)
                {
                    if (on[g] && ++age[g] >= length[g]) on[g] = false;
                }
            }
        }

        public string BlockType => "granular";

        public StreamTiming? Timing { get; init; }

        public FollowedValue? GrainCurve { get; set; }

        public FollowedValue? DensityCurve { get; set; }

        public FollowedValue? ScatterCurve { get; set; }

        // new values from the next grain on: the grains that sound finish as they were, so nothing clicks and the window of the input stays
        public bool TryRetune(IStreamingEffect fresh)
        {
            if (fresh is not GranularApproxStream o || o.channels != channels || o.rate != rate || o.Floats != Floats) return false;
            (grainMs, density, scatter, pitch) = (o.grainMs, o.density, o.scatter, o.pitch);
            (GrainCurve, DensityCurve, ScatterCurve) = (o.GrainCurve, o.DensityCurve, o.ScatterCurve);
            sinceGrain = Math.Min(sinceGrain, Math.Max(1, (int)(rate / density)));   // a denser cloud does not wait for the thin one
            return true;
        }

        public bool Exact => false;

        public int LatencyFrames => ahead;

        public void Process(Span<int> interleaved, int frames, long takeFrame)
        {
            if (takeFrame >= 0) at = takeFrame;
            Process(interleaved, frames);
        }

        public void Process(Span<int> interleaved, int frames)
        {
            for (int f = 0; f < frames; f++)
            {
                int slot = (int)(written % span);
                for (int ch = 0; ch < channels; ch++) ring[ch][slot] = interleaved[(f * channels) + ch];
                written++;
                at++;
                if (sinceGrain-- <= 0)
                {
                    Start();
                }

                for (int ch = 0; ch < channels; ch++)
                {
                    double y = 0;
                    for (int g = 0; g < MaxGrains; g++)
                    {
                        if (!on[g]) continue;
                        y += Read(ring[ch], from[g] + (age[g] * speed[g])) * Window(g);
                    }

                    interleaved[(f * channels) + ch] = FixedAudio.Clip((long)Math.Round(y));
                }

                for (int g = 0; g < MaxGrains; g++)
                {
                    if (on[g] && ++age[g] >= length[g]) on[g] = false;
                }
            }
        }

        public void Reset()
        {
            foreach (double[] r in ring) Array.Clear(r);
            Array.Clear(on);
            written = at = 0;
            sinceGrain = 0;
            state = 0x9E3779B97F4A7C15UL;
        }

        // a new grain: centred half a grain back from the newest frame (the one that plays now, as the block reads that far ahead), scattered further back
        // into the window; a grain at a faster speed starts early enough not to read past the newest frame
        private void Start()
        {
            // the values at the place that is heard now, read at the start of each grain as Build does
            long song = Timing is { } timing ? timing.SongSample(Math.Max(0, at - ahead)) : 0;
            int grain = Math.Max(64, (int)((GrainCurve?.At(song) ?? grainMs) * rate / 1000));
            int spacing = Math.Max(1, (int)(rate / (DensityCurve?.At(song) ?? density)));
            double spread = ScatterCurve is { } follows ? follows.At(song) / 100 : scatter;
            sinceGrain = spacing - 1;
            int g = Array.IndexOf(on, false);
            if (g < 0) return;   // more grains at once than the most: the gain of the others keeps the level
            double s = pitch == 0 ? 1 : EngineMath.Exp2(((Next() * 2) - 1) * pitch / 12);
            double window = Math.Min(written, rate * 4);
            double back = Next() * spread * window;
            double first = written - 1 - (grain * s) - back - Math.Max(0, ahead - (grain / 2));   // a short grain waits in the look-ahead
            if (first < written - span + 2) first = written - span + 2;
            from[g] = Math.Max(0, first);
            speed[g] = s;
            age[g] = 0;
            length[g] = grain;
            gain[g] = 1 / Math.Sqrt(Math.Max(1, grain / (double)spacing));
            on[g] = true;
        }

        // the Hann window of a grain times its level
        private double Window(int g)
        {
            double place = age[g] * (double)WindowSteps / length[g];
            int step = (int)place;
            return (Hann[step] + ((Hann[step + 1] - Hann[step]) * (place - step))) * gain[g];
        }

        private double Next()
        {
            state ^= state << 13;
            state ^= state >> 7;
            state ^= state << 17;
            return (state >> 11) / (double)(1UL << 53);
        }

        private double Read(double[] r, double at)
        {
            if (at < 0 || at >= written - 1) return 0;
            long whole = (long)at;
            double frac = at - whole;
            double a = r[(int)(whole % span)], b = r[(int)((whole + 1) % span)];
            return a + ((b - a) * frac);
        }
    }

    /// <summary>
    /// The real-time stretch of Pulse (PULSE2): another speed, or a speed curve, as Build lays its grains (50 ms triangles, half a grain apart, each read at
    /// the speed of its place), but the reading is anchored to the song once per bar: slower reads from the bar's start (behind the song), faster ends on
    /// the bar's end (it catches up), so it never needs the future and never drifts further than a few bars. Build reads the whole input along the speed
    /// from the block's start: this sounds at that speed, not at those places. A latency of one grain; allocates nothing after it is made.
    /// </summary>
    private sealed class StretchApproxStream : IStreamingEffect, IFloatStreamingEffect
    {
        private readonly int grain;
        private readonly int hop;
        private readonly int channels;
        private readonly int span;
        private readonly long bar;
        private readonly int speed;
        private readonly int[] window;
        private readonly int[] history;   // the input by song frame, modulo span
        private readonly double[] historyF;   // ample 3: the same as doubles of the 16-bit scale (empty for 16 bits)
        private readonly double[] sumF;
        private readonly long[] sum;   // the grains laid down, by output frame modulo the grain
        private readonly LiveCurve? curve;
        private readonly StreamTiming? timing;
        private long expected = -1;
        private long first;   // the first input frame since a reset
        private long nextGrain = -1;

        public StretchApproxStream(int speed, LiveCurve? curve, StreamTiming? timing, int rate, int channels)
        {
            this.speed = speed;
            this.curve = curve;
            this.timing = timing;
            this.channels = channels;
            grain = Math.Max(64, rate / 20);
            hop = grain / 2;
            window = new int[grain];
            for (int i = 0; i < grain; i++) window[i] = (int)(32768L * Math.Min(i, grain - i) * 2 / grain);
            bar = timing is { SamplesPerBar: > 0 } t ? t.SamplesPerBar : rate * 2;
            span = (int)Math.Min(int.MaxValue / 4, (bar * 3) + (grain * 4));   // faster than 1 reads back up to three bars at 400 %
            history = new int[span * channels];
            sum = new long[grain * 2 * channels];
            historyF = new double[span * channels];
            sumF = new double[grain * 2 * channels];
        }

        /// <summary>Gets a value indicating whether the twin reads and gives floats (ample 3): the same approximation, no 16-bit step on the way in or out.</summary>
        public bool Floats { get; init; }

        public bool GivesFloat => Floats;

        public bool TakesFloat(bool inputFloat) => Floats;

        public void ProcessFloat(Span<float> interleaved, int frames, long takeFrame)
        {
            if (takeFrame < 0) takeFrame = expected < 0 ? 0 : expected;
            if (takeFrame != expected) Start(takeFrame);
            for (int f = 0; f < frames; f++)
            {
                long t = takeFrame + f;
                int at = (int)(t % span) * channels;
                for (int c = 0; c < channels; c++) historyF[at + c] = interleaved[(f * channels) + c] * 32768.0;
                long o = t - grain;
                while (nextGrain <= o) Lay(nextGrain, true);
                int slot = Mod(o, grain * 2) * channels;
                for (int c = 0; c < channels; c++)
                {
                    interleaved[(f * channels) + c] = o < first ? 0 : (float)(sumF[slot + c] / 32768.0);
                    sumF[slot + c] = 0;
                }
            }

            expected = takeFrame + frames;
        }

        public string BlockType => "stretch";

        public bool Exact => false;

        public int LatencyFrames => grain;

        public void Process(Span<int> interleaved, int frames) => Process(interleaved, frames, expected < 0 ? 0 : expected);

        public void Process(Span<int> interleaved, int frames, long takeFrame)
        {
            if (takeFrame != expected) Start(takeFrame);
            for (int f = 0; f < frames; f++)
            {
                long t = takeFrame + f;
                int at = (int)(t % span) * channels;
                for (int c = 0; c < channels; c++) history[at + c] = interleaved[(f * channels) + c];
                long o = t - grain;   // the frame heard now (one grain behind its input)
                while (nextGrain <= o) Lay(nextGrain, false);
                int slot = Mod(o, grain * 2) * channels;
                for (int c = 0; c < channels; c++)
                {
                    interleaved[(f * channels) + c] = o < first ? 0 : FixedAudio.Limit(sum[slot + c], true);
                    sum[slot + c] = 0;
                }
            }

            expected = takeFrame + frames;
        }

        public void Reset() => expected = -1;

        private static int Mod(long x, int m) => (int)(((x % m) + m) % m);

        // a new place: nothing heard before it, the grains start on the hop grid from there
        private void Start(long frame)
        {
            Array.Clear(sum);
            Array.Clear(sumF);
            first = frame;
            nextGrain = frame - grain;
            expected = frame;
        }

        // one grain at an output frame: read where the speed of that bar puts it, never after the frame (the input is there up to a grain after it)
        private void Lay(long outPos, bool floats)
        {
            nextGrain = outPos + hop;
            if (outPos + grain <= first) return;
            long song = timing?.SongSample(outPos) ?? outPos;
            long s = curve is { } speeds ? Math.Clamp(speeds.At(song), 25, 400) : speed;
            long barStart = outPos - (((song % bar) + bar) % bar);
            long p = s <= 100 ? barStart + ((outPos - barStart) * s / 100) : barStart + bar - ((barStart + bar - outPos) * s / 100);
            for (int i = 0; i < grain; i++)
            {
                long from = p + i;
                if (from < first || from > outPos + grain) continue;
                int src = (int)(from % span) * channels, dst = Mod(outPos + i, grain * 2) * channels;
                if (floats) for (int c = 0; c < channels; c++) sumF[dst + c] += historyF[src + c] * window[i] / 32768.0;
                else for (int c = 0; c < channels; c++) sum[dst + c] += (long)history[src + c] * window[i] >> 15;
            }
        }
    }
}
