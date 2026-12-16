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

    private static readonly string[] GranularValues = ["grain", "density", "scatter", "pitch"];
    private static readonly string[] AutotuneValues = ["speed", "amount", "key"];

    /// <summary>
    /// The Pulse approximation of a block that Fuse plays from its take, or null when there is none for these values (an automated value, another type, a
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
        if (T("enabled") == "off") return new PassStream(blockType);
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
            if (GranularValues.Any(p => Automation.Is(T(p)))) return null;
            return new GranularApproxStream(
                Math.Clamp(Num("grain", 120), 10, 1000), Math.Clamp(Num("density", 40), 1, 400), Math.Clamp(Num("scatter", 60), 0, 100) / 100,
                Math.Clamp(Num("pitch", 0), 0, 12), sampleRate, c)
            {
                Floats = FloatsOf("granular", timing),
            };
        }

        if (AutotuneValues.Any(p => Automation.Is(T(p)))) return null;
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
        };
    }

    /// <summary>
    /// The real-time autotune of Pulse: the pitch of the last 23 ms (YIN on a copy at about 11 kHz, every 10 ms, 65 to 1000 Hz), the nearest note of the
    /// scale (the note before stays within 0.65 semitone, as Build), the correction followed at the block's speed and amount, and a two-head delay-line
    /// shifter (40 ms) that moves the sound by it. With key auto the scale is chromatic until 50 voiced steps are heard, then the key that fits the notes
    /// heard so far (the profiles Build uses). Build follows the whole input, keeps vibrato and slides as asked and shifts spectrally: this is close in
    /// pitch, not in samples. Allocates nothing after it is made.
    /// </summary>
    private sealed class AutotuneApproxStream : IStreamingEffect, IFloatStreamingEffect
    {
        private const int Low = 65;
        private const int High = 1000;
        private static readonly int[] Major = [0, 2, 4, 5, 7, 9, 11];
        private static readonly int[] Minor = [0, 2, 3, 5, 7, 8, 10];
        private static readonly double[] MajorProfile = [6.35, 2.23, 3.48, 2.33, 4.38, 4.09, 2.52, 5.19, 2.39, 3.66, 2.29, 2.88];
        private static readonly double[] MinorProfile = [6.33, 2.68, 3.52, 5.38, 2.60, 3.53, 2.54, 4.75, 3.98, 2.69, 3.34, 3.17];
        private readonly bool[] scale;
        private readonly bool auto;
        private readonly double follow;
        private readonly double amount;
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

        /// <summary>Gets a value indicating whether the twin reads and gives floats (ample 3): the same approximation, no 16-bit step on the way in or out.</summary>
        public bool Floats { get; init; }

        public bool GivesFloat => Floats;

        public bool TakesFloat(bool inputFloat) => Floats;

        public void ProcessFloat(Span<float> interleaved, int frames, long takeFrame)
        {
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
                delay += 1 - EngineMath.Exp2(correction / 12);
                if (delay < 0) delay += shiftWindow;
                else if (delay >= shiftWindow) delay -= shiftWindow;
            }
        }

        public bool Exact => false;

        public int LatencyFrames => shiftWindow / 2;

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
            written = 0;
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
                target = (note - midi) * amount;
            }

            correction += (target - correction) * follow;
        }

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
    private sealed class GranularApproxStream : IStreamingEffect, IFloatStreamingEffect
    {
        private const int MaxGrains = 64;
        private readonly int grain;
        private readonly int spacing;
        private readonly double scatter;
        private readonly double pitch;
        private readonly double scale;
        private readonly int channels;
        private readonly int span;
        private readonly int ahead;
        private readonly float[] hann;
        private readonly double[][] ring;
        private readonly double[] from = new double[MaxGrains];
        private readonly double[] speed = new double[MaxGrains];
        private readonly int[] age = new int[MaxGrains];
        private readonly bool[] on = new bool[MaxGrains];
        private long written;
        private int sinceGrain;
        private ulong state = 0x9E3779B97F4A7C15UL;

        public GranularApproxStream(double grainMs, double density, double scatter, double pitch, int rate, int channels)
        {
            grain = Math.Max(64, (int)(grainMs * rate / 1000));
            spacing = Math.Max(1, (int)(rate / density));
            this.scatter = scatter;
            this.pitch = pitch;
            scale = 1 / Math.Sqrt(Math.Max(1, grain / (double)spacing));
            this.channels = channels;
            ahead = Math.Min(grain / 2, rate / 20);
            span = (rate * 4) + (grain * 2) + 4;
            hann = new float[grain];
            for (int i = 0; i < grain; i++) hann[i] = (float)(0.5 - (0.5 * EngineMath.Cos(2 * Math.PI * i / grain)));
            ring = [new double[span], new double[span]];
        }

        /// <summary>Gets a value indicating whether the twin reads and gives floats (ample 3): the same approximation, no 16-bit step on the way in or out.</summary>
        public bool Floats { get; init; }

        public bool GivesFloat => Floats;

        public bool TakesFloat(bool inputFloat) => Floats;

        public void ProcessFloat(Span<float> interleaved, int frames, long takeFrame)
        {
            for (int f = 0; f < frames; f++)
            {
                int slot = (int)(written % span);
                for (int ch = 0; ch < channels; ch++) ring[ch][slot] = interleaved[(f * channels) + ch] * 32768.0;
                written++;
                if (sinceGrain-- <= 0)
                {
                    sinceGrain = spacing - 1;
                    Start();
                }

                for (int ch = 0; ch < channels; ch++)
                {
                    double y = 0;
                    for (int g = 0; g < MaxGrains; g++)
                    {
                        if (!on[g]) continue;
                        y += Read(ring[ch], from[g] + (age[g] * speed[g])) * hann[age[g]];
                    }

                    interleaved[(f * channels) + ch] = (float)(y * scale / 32768.0);
                }

                for (int g = 0; g < MaxGrains; g++)
                {
                    if (on[g] && ++age[g] >= grain) on[g] = false;
                }
            }
        }

        public string BlockType => "granular";

        public bool Exact => false;

        public int LatencyFrames => ahead;

        public void Process(Span<int> interleaved, int frames)
        {
            for (int f = 0; f < frames; f++)
            {
                int slot = (int)(written % span);
                for (int ch = 0; ch < channels; ch++) ring[ch][slot] = interleaved[(f * channels) + ch];
                written++;
                if (sinceGrain-- <= 0)
                {
                    sinceGrain = spacing - 1;
                    Start();
                }

                for (int ch = 0; ch < channels; ch++)
                {
                    double y = 0;
                    for (int g = 0; g < MaxGrains; g++)
                    {
                        if (!on[g]) continue;
                        y += Read(ring[ch], from[g] + (age[g] * speed[g])) * hann[age[g]];
                    }

                    interleaved[(f * channels) + ch] = FixedAudio.Clip((long)Math.Round(y * scale));
                }

                for (int g = 0; g < MaxGrains; g++)
                {
                    if (on[g] && ++age[g] >= grain) on[g] = false;
                }
            }
        }

        public void Reset()
        {
            foreach (double[] r in ring) Array.Clear(r);
            Array.Clear(on);
            written = 0;
            sinceGrain = 0;
            state = 0x9E3779B97F4A7C15UL;
        }

        // a new grain: centred half a grain back from the newest frame (the one that plays now, as the block reads that far ahead), scattered further back
        // into the window; a grain at a faster speed starts early enough not to read past the newest frame
        private void Start()
        {
            int g = Array.IndexOf(on, false);
            if (g < 0) return;   // more grains at once than the most: the gain of the others keeps the level
            double s = pitch == 0 ? 1 : EngineMath.Exp2(((Next() * 2) - 1) * pitch / 12);
            double window = Math.Min(written, span - (grain * 2) - 4);
            double back = Next() * scatter * window;
            double first = written - 1 - (grain * s) - back;
            if (first < written - span + 2) first = written - span + 2;
            from[g] = Math.Max(0, first);
            speed[g] = s;
            age[g] = 0;
            on[g] = true;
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
