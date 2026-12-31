using System.Numerics;
using Ample.Audio.Engine;

namespace Ample.Audio.Streaming;

/// <summary>
/// The input take of a live denoise, measured once off the audio thread (Z63): the noise floor of the whole input (noise auto) is learnt here, as the build
/// learns it; a floor learnt from a marked stretch (noise start) is cheap and is learnt again when the stretch changes.
/// </summary>
public sealed class DenoiseInput
{
    private readonly short[][] take;
    private readonly float[][]? floatTake;   // ample 3: the input take as the floats the build reads (null for a 16-bit take)
    private readonly int rate;
    private readonly DenoiseProfile?[] whole;
    private readonly Lazy<DenoiseProfile?[]> wholeLegacy;   // math ample-legacy-v0.2.2: learnt with the platform's window, only when a block asks for it (#2515)
    private readonly Lazy<DenoiseProfile?[]>? wholeFloat, wholeFloatLegacy;   // learnt from the floats, only when a float twin asks for them

    /// <summary>Initializes a new instance of the <see cref="DenoiseInput"/> class and learns the floor of the whole input (a full pass: call it off the UI thread).</summary>
    /// <param name="take">The channels of the input take (one for a mono take).</param>
    /// <param name="rate">The rate of the take.</param>
    public DenoiseInput(short[][] take, int rate)
    {
        ArgumentNullException.ThrowIfNull(take);
        this.take = take;
        this.rate = rate;
        DenoiseSettings auto = DenoiseRenderer.SettingsOf(_ => string.Empty, rate) with { Optimize = "memory" };
        whole = [.. take.Select(c => DenoiseRenderer.ProfileOf(c, auto, CancellationToken.None))];
        wholeLegacy = new(() => [.. take.Select(c => DenoiseRenderer.ProfileOf(c, auto with { Exact = false }, CancellationToken.None))]);
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="DenoiseInput"/> class from a float take (ample 3): a float twin learns its floor from the floats, as the build
    /// does; a 16-bit twin learns it from the nearest 16-bit steps.
    /// </summary>
    /// <param name="take">The channels of the input take (one for a mono take), 1.0 is full scale.</param>
    /// <param name="rate">The rate of the take.</param>
    public DenoiseInput(float[][] take, int rate)
        : this(StepsOf(take), rate)
    {
        floatTake = take;
        DenoiseSettings auto = DenoiseRenderer.SettingsOf(_ => string.Empty, rate) with { Optimize = "memory" };
        wholeFloat = new(() => [.. take.Select(c => DenoiseRenderer.ProfileOf(c, auto, CancellationToken.None))]);
        wholeFloatLegacy = new(() => [.. take.Select(c => DenoiseRenderer.ProfileOf(c, auto with { Exact = false }, CancellationToken.None))]);
    }

    /// <summary>Gets a value indicating whether the input is a float take.</summary>
    public bool IsFloat => floatTake is not null;

    /// <summary>Gets the rate of the take.</summary>
    public int Rate => rate;

    private static short[][] StepsOf(float[][] take)
    {
        ArgumentNullException.ThrowIfNull(take);
        return [.. take.Select(c => c.Select(v => FloatTake.Round(v)).ToArray())];
    }

    /// <summary>
    /// Learns the noise floor a denoise with these values will ask for, now and on this thread: it goes over the whole take (seconds for a long song), so whoever measures
    /// calls it before a twin is made on the window.
    /// </summary>
    /// <param name="text">The block's parameters.</param>
    /// <param name="mode">How the song keeps its takes: it says whether the twin reads the floats.</param>
    public void Learn(Func<string, string> text, FloatMode mode)
    {
        ArgumentNullException.ThrowIfNull(text);
        _ = Profiles(DenoiseRenderer.SettingsOf(text, Rate), IsFloat && FloatTake.Makes("denoise", false, mode));
    }

    /// <summary>Whether the floor of the whole take is learnt for these (a test).</summary>
    /// <param name="floats">The floor of the floats.</param>
    /// <param name="exact">The exact one; false for math ample-legacy-v0.2.2.</param>
    /// <returns>True when a twin finds it made.</returns>
    internal bool IsLearnt(bool floats, bool exact) =>
        floats && floatTake is not null ? (exact ? wholeFloat! : wholeFloatLegacy!).IsValueCreated : exact || wholeLegacy.IsValueCreated;

    // the profile of each channel for these settings: the whole-input floor (with the build's choice of float or double levels), or the marked stretch
    internal DenoiseProfile?[] Profiles(DenoiseSettings s, bool fromFloats = false)
    {
        bool useFloats = fromFloats && floatTake is not null;
        if (s.FromStart)
        {
            return useFloats
                ? [.. floatTake!.Select(c => DenoiseRenderer.ProfileOf(c, s, CancellationToken.None))]
                : [.. take.Select(c => DenoiseRenderer.ProfileOf(c, s, CancellationToken.None))];
        }

        int frames = ((take[0].Length + DenoiseRenderer.N - 1) / DenoiseRenderer.Hop) + 1;
        bool floats = s.Optimize switch
        {
            "speed" => false,
            "memory" => true,
            _ => (long)frames * DenoiseRenderer.Bins * 16 > DenoiseRenderer.AutoSpectrumCacheBytes,
        };
        DenoiseProfile?[] chosen = useFloats ? (s.Exact ? wholeFloat! : wholeFloatLegacy!).Value : s.Exact ? whole : wholeLegacy.Value;
        return [.. chosen.Select(p => p is null ? null : p with { FloatMagnitudes = floats })];
    }
}

/// <summary>The twins of the blocks that move the sound in time (Z63): the scratch with a look-ahead, the shift later as a delay line, the denoise.</summary>
public static partial class StreamingEffects
{
    /// <summary>The longest shift later that runs live (as long as the longest warm-up, so a seek is exact again after it).</summary>
    public const double MaxShiftSeconds = 2;

    /// <summary>
    /// The denoise as a live twin from the measured input take (Z63): the engine's frames of 2048 with a hop of 512, the same profile, the same gain per band
    /// (<see cref="DenoiseRenderer.CleanFrame"/>), overlap-added in the same order; a latency of 2047 frames (a frame needs the samples after it).
    /// </summary>
    /// <param name="text">The block's parameters.</param>
    /// <param name="input">The measured input take.</param>
    /// <param name="channels">The channels.</param>
    /// <param name="timing">Where the take sits (for the rate rule of W62), or null.</param>
    /// <returns>The effect.</returns>
    public static IStreamingEffect Denoise(Func<string, string> text, DenoiseInput input, int channels, StreamTiming? timing = null)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(input);
        if ((text("enabled") ?? string.Empty).Trim().Trim('"') == "off") return Pass("denoise", timing);
        DenoiseSettings s = DenoiseRenderer.SettingsOf(text, input.Rate);
        bool floats = input.IsFloat && FloatsOf("denoise", timing);
        DenoiseProfile?[] profiles = input.Profiles(s, floats);
        if (profiles.Length == 0 || profiles.Any(p => p is null)) return Pass("denoise", timing);   // shorter than a frame: the build passes it on
        IStreamingEffect made = new DenoiseStream(profiles!, Dsp.DbToLinear(-s.Reduction, s.Maths), s.Alpha, Math.Clamp(channels, 1, 2), s.Exact)
        {
            Floats = floats,
        };
        return timing is not null && timing.DeviceRate != timing.SongRate ? new OffRateStream(made) : made;
    }

    /// <summary>
    /// The denoise while the take of its input is still being made (Pulse): the sound passes with the look-ahead of the denoise, and once the noise floor is learnt the
    /// noise fades out over the frames that follow.
    /// </summary>
    /// <param name="text">The block's parameters.</param>
    /// <param name="later">Where the measured input lands.</param>
    /// <param name="rate">The rate of the input.</param>
    /// <param name="channels">The channels.</param>
    /// <param name="timing">Where the take sits, or null.</param>
    /// <returns>The effect.</returns>
    public static IStreamingEffect DenoiseLater(Func<string, string> text, NormalizeLater later, int rate, int channels, StreamTiming? timing = null)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(later);
        if ((text("enabled") ?? string.Empty).Trim().Trim('"') == "off") return Pass("denoise", timing);
        DenoiseSettings s = DenoiseRenderer.SettingsOf(text, rate);
        bool floats = FloatsOf("denoise", timing);
        DenoiseStream made = new(null, Dsp.DbToLinear(-s.Reduction, s.Maths), s.Alpha, Math.Clamp(channels, 1, 2), s.Exact) { Floats = floats };
        later.When(measured =>
        {
            if (measured.Denoise is not { } input) return;
            DenoiseProfile?[] profiles = input.Profiles(s, floats && input.IsFloat);
            if (profiles.Length > 0 && profiles.All(p => p is not null)) made.Learnt(profiles!);   // off the audio thread
        });
        return timing is not null && timing.DeviceRate != timing.SongRate ? new OffRateStream(made) : made;
    }

    // the scratch: the engine's steps on the take's bar grid; null without the song's clock
    private static ScratchStream? Scratch(Func<string, string> T, int sampleRate, int c, StreamTiming? timing)
    {
        if (timing is null) return null;
        // the mix is followed per sample, the depth is read at the start of each step
        if (!Following(T("mix"), timing, 0, 100, out LiveCurve? mixCurve) || !Following(T("depth"), timing, 10, 600, out LiveCurve? depthCurve)) return null;
        string[] groups = [.. T("pattern").Split('|').Select(g => g.Replace(" ", string.Empty, StringComparison.Ordinal)).Where(g => g.Length > 0)];
        if (groups.Length == 0) groups = ["x.x.b...x.x.r..."];
        HashSet<int> bars = [.. T("bars").Split([',', ' ', ';'], StringSplitOptions.RemoveEmptyEntries).Select(b => AudioEffects.Read(b, 0)).Where(b => b > 0)];
        int depth = Ample.Language.Fine.Samples(depthCurve?.Highest ?? Math.Clamp(Ample.Language.Decibels.Hundredths(T("depth"), 12000), 1000, 60000), sampleRate);
        int mix = Math.Clamp(Ample.Language.Decibels.Hundredths(T("mix"), 10000), 0, 10000);
        long spb = timing.DeviceRate == timing.SongRate ? timing.SamplesPerBar : (long)timing.SamplesPerBar * timing.DeviceRate / timing.SongRate;
        return new ScratchStream(groups, bars, depth, mix, Math.Max(1, spb), timing.FirstBar, Math.Max(1, sampleRate / 500), c)
        {
            Floats = FloatsOf("scratch", timing),
            MixCurve = mixCurve,
            DepthCurve = depthCurve,
            Timing = timing,
        };
    }

    // how far a live shift reads ahead: the largest look-ahead a live tree can be given; FuseBudget holds it under the limit of the settings
    private const double MaxEarlierSeconds = 4;

    // the shift: a delay line when it moves the sound later by at most MaxShiftSeconds, the sound read ahead when it moves it earlier by at most
    // MaxEarlierSeconds; further plays from its take
    private static IStreamingEffect? Shift(Func<string, string> T, int sampleRate, int c, StreamTiming? timing)
    {
        if (timing is null) return null;
        static double Signed(string text)
        {
            string value = text.Trim().Trim('"').TrimEnd('s', 'S').Trim();
            return double.TryParse(value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double number) ? number : 0;
        }

        double beats = Signed(T("beats"));
        double barFrames = timing.DeviceRate == timing.SongRate ? timing.SamplesPerBar : (double)timing.SamplesPerBar * timing.DeviceRate / timing.SongRate;
        long shift = (long)Math.Round((Signed(T("seconds")) * sampleRate) + (beats * barFrames / timing.BeatsPerBar));
        if (shift == 0) return Pass("shift", timing);
        // earlier: the sound as it is, read ahead
        if (shift < 0) return -shift <= MaxEarlierSeconds * sampleRate ? new EarlierStream((int)-shift) { Floats = FloatsOf("shift", timing) } : null;
        return shift > MaxShiftSeconds * sampleRate ? null : new ShiftStream((int)shift, c) { Floats = FloatsOf("shift", timing) };
    }

    // the frames the scratch reads ahead of the frame it makes: a spin back (r) starts at four times the depth, a pull back (b) at the depth, and a push and
    // pull (x, c) or a push (f) ahead of the step only when the depth is longer than the step; the depth plus one covers those
    private static int ScratchLook(string[] groups, int depth)
    {
        bool spin = groups.Any(g => g.Contains('r', StringComparison.Ordinal));
        bool moves = groups.Any(g => g.IndexOfAny(['x', 'c', 'b', 'f']) >= 0);
        return spin ? (4 * depth) + 1 : moves ? depth + 1 : 0;
    }

    /// <summary>
    /// The scratch (Z63) as the engine's integer read from a moving point: the input is kept in a ring with the take frame of each slot, the frame that comes out
    /// is the one the look-ahead behind the input, and a read finds its sample only when the slot holds that very take frame (else 0, as the engine reads past
    /// the end of its input), so a loop or a seek never mixes two places.
    /// </summary>
    private sealed class ScratchStream : IFloatStreamingEffect
    {
        private readonly string[] groups;
        private readonly HashSet<int> bars;
        private readonly int depth;
        private readonly int mix;
        private readonly long spb;
        private readonly int firstBar;
        private readonly int edge;
        private readonly int channels;
        private readonly int look;
        private readonly int size;
        private readonly int[] data;
        private readonly long[] frameOf;
        private float[]? floats;   // the ring of a float chain (ample 3), made at its first float buffer
        private long n;
        private long take;

        public ScratchStream(string[] groups, HashSet<int> bars, int depth, int mix, long spb, int firstBar, int edge, int channels)
        {
            this.groups = groups;
            this.bars = bars;
            this.depth = depth;
            this.mix = mix;
            this.spb = spb;
            this.firstBar = firstBar;
            this.edge = edge;
            this.channels = channels;
            look = ScratchLook(groups, depth);
            size = look + (int)Math.Min(int.MaxValue / 4, (spb / 12) + 4);   // the look-ahead and the longest step behind (12 steps a bar)
            data = new int[size * channels];
            frameOf = new long[size];
            Reset();
        }

        /// <summary>Gets the curve of the mix in hundredths of a percent, or null for a fixed one.</summary>
        public LiveCurve? MixCurve { get; init; }

        /// <summary>Gets the curve of the depth in hundredths of a millisecond, or null for a fixed one (the depth given is then the deepest it gets).</summary>
        public LiveCurve? DepthCurve { get; init; }

        /// <summary>Gets where the take sits in the song, for the curves.</summary>
        public StreamTiming? Timing { get; init; }

        public string BlockType => "scratch";

        /// <summary>Gets a value indicating whether the block writes a float take in its song (ample 3): the twin then moves floats as the build's float path does.</summary>
        public bool Floats { get; init; }

        public bool GivesFloat => Floats;

        public bool Exact => true;

        public int LatencyFrames => look;

        public bool TakesFloat(bool inputFloat) => Floats;

        public void ProcessFloat(Span<float> interleaved, int frames, long takeFrame)
        {
            floats ??= new float[size * channels];
            take = takeFrame;
            for (int f = 0; f < frames; f++, n++, take++)
            {
                int slot = (int)(n % size);
                frameOf[slot] = take;
                for (int ch = 0; ch < channels; ch++) floats[(slot * channels) + ch] = interleaved[(f * channels) + ch];
                long m = n - look;
                long o = m < 0 ? -1 : frameOf[(int)(m % size)];
                for (int ch = 0; ch < channels; ch++) interleaved[(f * channels) + ch] = o < 0 ? 0f : OutFloat(m, o, ch);
            }
        }

        public void Process(Span<int> interleaved, int frames, long takeFrame)
        {
            take = takeFrame;
            Process(interleaved, frames);
        }

        public void Process(Span<int> interleaved, int frames)
        {
            for (int f = 0; f < frames; f++, n++, take++)
            {
                int slot = (int)(n % size);
                frameOf[slot] = take;
                for (int ch = 0; ch < channels; ch++) data[(slot * channels) + ch] = interleaved[(f * channels) + ch];
                long m = n - look;
                long o = m < 0 ? -1 : frameOf[(int)(m % size)];
                for (int ch = 0; ch < channels; ch++) interleaved[(f * channels) + ch] = o < 0 ? 0 : Out(m, o, ch);
            }
        }

        public void Reset()
        {
            Array.Fill(frameOf, -1);
            Array.Clear(data);
            if (floats is not null) Array.Clear(floats);
            n = 0;
            take = 0;
        }

        // the input at a take frame, through the slot that is that far from the slot of the frame that comes out
        private int At(long m, long o, long frame, int ch)
        {
            long slotIndex = m + (frame - o);
            if (slotIndex < 0 || slotIndex > n) return 0;
            int slot = (int)(slotIndex % size);
            return frameOf[slot] == frame ? data[(slot * channels) + ch] : 0;
        }

        private float AtFloat(long m, long o, long frame, int ch)
        {
            long slotIndex = m + (frame - o);
            if (slotIndex < 0 || slotIndex > n) return 0f;
            int slot = (int)(slotIndex % size);
            return frameOf[slot] == frame ? floats![(slot * channels) + ch] : 0f;
        }

        // the build's float sample at take frame o (Effects.Scratch.ApplyFloat): the same moves in double, no integer step, no clip
        private float OutFloat(long m, long o, int ch)
        {
            float here = AtFloat(m, o, o, ch);
            if (!Step(o, out int length, out int i, out long start, out char move, out bool rampIn, out bool rampOut)) return here;
            (long read, bool open, int amount) = Read(move, length, i, start);
            long whole = read >> 8;
            int fraction = (int)(read & 255);
            double a = AtFloat(m, o, whole, ch), b = AtFloat(m, o, whole + 1, ch);
            double scratched = open ? (((a * (256 - fraction)) + (b * fraction)) / 256.0) * amount / 256.0 : 0;
            int ramp = Math.Min(256, Math.Min(rampIn ? i : edge, rampOut ? length - 1 - i : edge) * 256 / edge);
            double wet = ((scratched * ramp) + (here * (double)(256 - ramp))) / 256.0;
            int amountOfWet = MixAt(o);
            return (float)(((wet * amountOfWet) + (here * (double)(10000 - amountOfWet))) / 10000.0);
        }

        // the step of the pattern that take frame o falls in; false when the frame is not moved (a bar outside bars, a step that does not move)
        private bool Step(long o, out int length, out int i, out long start, out char move, out bool rampIn, out bool rampOut)
        {
            length = i = 0;
            start = 0;
            move = '.';
            rampIn = rampOut = false;
            long ob = o / spb;
            int songBar = firstBar + (int)ob;
            if (bars.Count > 0 && !bars.Contains(songBar)) return false;
            string grid = groups[(songBar - 1) % groups.Length];
            int steps = grid.Length is 12 or 24 or 32 ? grid.Length : 16;
            long barStart = ob * spb;
            int st = (int)Math.Clamp((o - barStart) * steps / spb, 0, steps - 1);
            while (st + 1 < steps && barStart + ((st + 1) * spb / steps) <= o) st++;
            while (st > 0 && barStart + (st * spb / steps) > o) st--;
            move = grid[st % grid.Length];
            if (!Moves(move)) return false;
            start = barStart + (st * spb / steps);
            length = (int)(barStart + ((st + 1) * spb / steps) - start);
            rampIn = st == 0 || !Moves(grid[(st - 1) % grid.Length]);
            rampOut = st == steps - 1 || !Moves(grid[(st + 1) % grid.Length]);
            i = (int)(o - start);
            return true;
        }

        // where the platter reads (in 1/256 of a frame), whether the fader is open and how much of the move sounds
        private (long Read, bool Open, int Amount) Read(char move, int length, int i, long start)
        {
            int deep = DepthCurve is { } curve ? Ample.Language.Fine.Samples(curve.At(Timing!.SongSample(start)), Timing.DeviceRate) : depth;
            int half = Math.Max(1, length / 2);
            long triangle = i < half ? (long)deep * 256 * i / half : (long)deep * 256 * (length - i) / Math.Max(1, length - half);
            long position = move switch
            {
                'x' or 'c' => triangle,
                'b' => (long)deep * 256 * (length - i) / Math.Max(1, length),
                'f' => (long)deep * 256 * i / Math.Max(1, length),
                'r' => (long)deep * 4 * 256 * ((long)(length - i) * (length - i)) / Math.Max(1L, (long)length * length),
                _ => 0,
            };
            bool open = move != '-' && (move != 'c' || Math.Abs(i - half) > length / 8);
            int amount = move == 'r' ? 256 * (length - i) / Math.Max(1, length) : 256;
            return ((start * 256) + position, open, amount);
        }

        private int MixAt(long o) => MixCurve is { } curve ? curve.At(Timing!.SongSample(o)) : mix;

        private static bool Moves(char c) => c is 'x' or 'c' or 'b' or 'f' or 'r' or '-';

        // the engine's sample at take frame o (Effects.Scratch.Apply), one channel
        private int Out(long m, long o, int ch)
        {
            int here = At(m, o, o, ch);
            if (!Step(o, out int length, out int i, out long start, out char move, out bool rampIn, out bool rampOut)) return here;
            (long read, bool open, int amount) = Read(move, length, i, start);
            long whole = read >> 8;
            int fraction = (int)(read & 255);
            int a = At(m, o, whole, ch);
            int b = At(m, o, whole + 1, ch);
            int scratched = open ? ((((a * (256 - fraction)) + (b * fraction)) >> 8) * amount) >> 8 : 0;
            int ramp = Math.Min(256, Math.Min(rampIn ? i : edge, rampOut ? length - 1 - i : edge) * 256 / edge);
            int wet = ((scratched * ramp) + (here * (256 - ramp))) >> 8;
            int amountOfWet = MixAt(o);
            return FixedAudio.Clip((int)((((long)wet * amountOfWet) + ((long)here * (10000 - amountOfWet))) / 10000));
        }
    }

    /// <summary>The shift later (Z63): a delay line of the shift's frames, silent until the input reaches it, as the engine's moved copy.</summary>
    private sealed class ShiftStream(int shift, int channels) : IStreamingEffect, IFloatStreamingEffect
    {
        private readonly int[] ring = new int[shift * channels];
        private float[]? floatRing;
        private int at;

        /// <summary>Gets a value indicating whether the twin reads and gives floats (ample 3): the build's float steps, nothing rounded or clipped.</summary>
        public bool Floats { get; init; }

        public bool GivesFloat => Floats;

        public bool TakesFloat(bool inputFloat) => Floats;

        // ample 3: the same delay line on floats (silent until the input reaches it)
        public void ProcessFloat(Span<float> interleaved, int frames, long takeFrame)
        {
            float[] line = floatRing ??= new float[shift * channels];
            for (int f = 0; f < frames; f++)
            {
                for (int ch = 0; ch < channels; ch++)
                {
                    int i = (at * channels) + ch;
                    (line[i], interleaved[(f * channels) + ch]) = (interleaved[(f * channels) + ch], line[i]);
                }

                at = at + 1 == shift ? 0 : at + 1;
            }
        }

        public string BlockType => "shift";

        public bool Exact => true;

        public int LatencyFrames => 0;

        public void Process(Span<int> interleaved, int frames)
        {
            for (int f = 0; f < frames; f++)
            {
                for (int ch = 0; ch < channels; ch++)
                {
                    int i = (at * channels) + ch;
                    (ring[i], interleaved[(f * channels) + ch]) = (interleaved[(f * channels) + ch], ring[i]);
                }

                at = at + 1 == shift ? 0 : at + 1;
            }
        }

        public void Reset()
        {
            Array.Clear(ring);
            if (floatRing is not null) Array.Clear(floatRing);
            at = 0;
        }
    }

    /// <summary>
    /// The denoise (Z63): the input in a ring with the take frame of each slot; at every hop boundary of the take (a frame ends there) the frame is windowed,
    /// transformed, cleaned with the build's gain (<see cref="DenoiseRenderer.CleanFrame"/>), transformed back and added into a ring of sums; the sample that
    /// comes out is the one 2047 frames behind, whose frames are all in by then.
    /// </summary>
    private sealed class DenoiseStream : IStreamingEffect, IFloatStreamingEffect
    {
        private readonly double[] inputD;
        private const int N = DenoiseRenderer.N, Hop = DenoiseRenderer.Hop;
        private DenoiseProfile[]? profiles;   // null while the input is not measured yet: the frames pass unchanged
        private readonly double floor;
        private readonly double alpha;
        private readonly bool exact;
        private readonly int channels;
        private readonly int[] input;
        private readonly long[] frameOf = new long[N];
        private readonly double[] sums;
        private readonly double[][] previous;
        private readonly Complex[] buffer = new Complex[N];
        private long n;
        private long take;

        public DenoiseStream(DenoiseProfile[]? profiles, double floor, double alpha, int channels, bool exact)
        {
            this.exact = exact;
            this.profiles = profiles;
            this.floor = floor;
            this.alpha = alpha;
            this.channels = channels;
            input = new int[N * channels];
            inputD = new double[N * channels];
            sums = new double[N * channels];
            previous = [.. Enumerable.Range(0, channels).Select(_ => new double[DenoiseRenderer.Bins])];
            Reset();
        }

        /// <summary>The noise floor is learnt (any thread): from the next frame on the noise goes down.</summary>
        public void Learnt(DenoiseProfile[] made) => Volatile.Write(ref profiles, made);

        public string BlockType => "denoise";

        /// <summary>Gets a value indicating whether the denoise reads and gives floats (ample 3): the build's sums over 1.5, nothing rounded or clipped.</summary>
        public bool Floats { get; init; }

        public bool GivesFloat => Floats;

        public bool TakesFloat(bool inputFloat) => Floats;

        public void ProcessFloat(Span<float> interleaved, int frames, long takeFrame)
        {
            if (takeFrame >= 0) take = takeFrame;
            double[] window = DenoiseRenderer.WindowOf(exact);
            DenoiseProfile[]? learnt = Volatile.Read(ref profiles);
            for (int f = 0; f < frames; f++, n++, take++)
            {
                int slot = (int)(n % N);
                frameOf[slot] = take;
                for (int ch = 0; ch < channels; ch++) inputD[(slot * channels) + ch] = interleaved[(f * channels) + ch] * 32768.0;
                if ((take + 1) % Hop == 0)
                {
                    for (int ch = 0; ch < channels; ch++)
                    {
                        for (int i = 0; i < N; i++)
                        {
                            int s = (int)((n + 1 + i) % N);
                            long p = take - N + 1 + i;
                            buffer[i] = p >= 0 && frameOf[s] == p ? inputD[(s * channels) + ch] * window[i] : 0;
                        }

                        Dsp.Fft(buffer, false, new SampleMath(exact));
                        if (learnt is not null) DenoiseRenderer.CleanFrame(buffer, learnt[Math.Min(ch, learnt.Length - 1)], floor, alpha, previous[ch]);
                        Dsp.Fft(buffer, true, new SampleMath(exact));
                        for (int i = 0; i < N; i++) sums[((int)((n + 1 + i) % N) * channels) + ch] += buffer[i].Real * window[i];
                    }
                }

                int oldest = (int)((n + 1) % N);
                for (int ch = 0; ch < channels; ch++)
                {
                    int i = (oldest * channels) + ch;
                    interleaved[(f * channels) + ch] = n + 1 >= N ? (float)(sums[i] / 1.5 / 32768.0) : 0;
                    sums[i] = 0;
                }
            }
        }

        public bool Exact => Volatile.Read(ref profiles) is not null;

        public int LatencyFrames => N - 1;

        public void Process(Span<int> interleaved, int frames, long takeFrame)
        {
            take = takeFrame;
            Process(interleaved, frames);
        }

        public void Process(Span<int> interleaved, int frames)
        {
            double[] window = DenoiseRenderer.WindowOf(exact);
            DenoiseProfile[]? learnt = Volatile.Read(ref profiles);
            for (int f = 0; f < frames; f++, n++, take++)
            {
                int slot = (int)(n % N);
                frameOf[slot] = take;
                for (int ch = 0; ch < channels; ch++) input[(slot * channels) + ch] = interleaved[(f * channels) + ch];
                if ((take + 1) % Hop == 0)
                {
                    // the frame that ends here starts at take - N + 1, which is the slot after this one
                    for (int ch = 0; ch < channels; ch++)
                    {
                        for (int i = 0; i < N; i++)
                        {
                            int s = (int)((n + 1 + i) % N);
                            long p = take - N + 1 + i;
                            buffer[i] = p >= 0 && frameOf[s] == p ? input[(s * channels) + ch] * window[i] : 0;
                        }

                        Dsp.Fft(buffer, false, new SampleMath(exact));   // the block's maths, as the build (#2707)
                        if (learnt is not null) DenoiseRenderer.CleanFrame(buffer, learnt[Math.Min(ch, learnt.Length - 1)], floor, alpha, previous[ch]);
                        Dsp.Fft(buffer, true, new SampleMath(exact));
                        for (int i = 0; i < N; i++) sums[((int)((n + 1 + i) % N) * channels) + ch] += buffer[i].Real * window[i];
                    }
                }

                // the slot after this one is the oldest: its sample has all its frames now
                int oldest = (int)((n + 1) % N);
                for (int ch = 0; ch < channels; ch++)
                {
                    int i = (oldest * channels) + ch;
                    interleaved[(f * channels) + ch] = n + 1 >= N ? DenoiseRenderer.Sample(sums[i]) : 0;
                    sums[i] = 0;
                }
            }
        }

        public void Reset()
        {
            Array.Fill(frameOf, -1);
            Array.Clear(input);
            Array.Clear(sums);
            foreach (double[] p in previous) Array.Fill(p, 1.0);
            n = 0;
            take = 0;
        }
    }
}
