using Ample.Audio.Streaming;

namespace Ample.Serendipity.Playback;

/// <summary>The level of a block in a live chain (Z6): the peak of its input and of its output in the last buffer, written by the audio thread, read by a panel.</summary>
public sealed class BlockMeter
{
    private float peakIn;
    private float peakOut;

    /// <summary>Gets the peak (0..1) going in.</summary>
    public float PeakIn => Volatile.Read(ref peakIn);

    /// <summary>Gets the peak (0..1) coming out.</summary>
    public float PeakOut => Volatile.Read(ref peakOut);

    private long ticks;
    private long frames;

    /// <summary>Gets the time the block's twin took per frame, in seconds, since the chain began (W10: which blocks cost the most).</summary>
    public double SecondsPerFrame => Interlocked.Read(ref frames) is var f and > 0 ? Interlocked.Read(ref ticks) / (double)System.Diagnostics.Stopwatch.Frequency / f : 0;

    /// <summary>Gets the frames the block ran since the chain began: a reader that sees it stand still knows the chain no longer runs (F5.1: no stale level on a card).</summary>
    public long Frames => Interlocked.Read(ref frames);

    internal void Set(float inPeak, float outPeak)
    {
        Volatile.Write(ref peakIn, inPeak);
        Volatile.Write(ref peakOut, outPeak);
    }

    /// <summary>The frames of the recent output kept for the live spectrum (a power of two).</summary>
    public const int SpectrumFrames = 2048;

    private readonly float[] recent = new float[SpectrumFrames];   // made once: the audio thread writes into it without allocating
    private int recentAt;
    private int gainQ15 = -1;

    /// <summary>Gets the rate of the frames kept for the spectrum (0 before the first buffer).</summary>
    public int Rate { get; private set; }

    /// <summary>Gets the true reduction of the block in the last buffer, in dB (a compressor or duck twin), or null when the twin does not say.</summary>
    public double? ReductionDb => Volatile.Read(ref gainQ15) is var g and >= 0 ? -20 * Math.Log10(Math.Max(1, g) / 32768.0) : null;

    // the audio thread, after the twin ran: the output as mono into the ring, and the twin's own reduction
    internal void Capture(ReadOnlySpan<int> interleaved, int frames, int channels, int rate, int lowestGainQ15)
    {
        Rate = rate;
        Volatile.Write(ref gainQ15, lowestGainQ15);
        int at = recentAt;
        for (int f = 0; f < frames; f++)
        {
            int sum = 0;
            for (int c = 0; c < channels; c++) sum += interleaved[(f * channels) + c];
            recent[at] = sum / (channels * 32768f);
            at = (at + 1) & (SpectrumFrames - 1);
        }

        Volatile.Write(ref recentAt, at);
    }

    /// <summary>Copies the recent output, oldest first (off the audio thread; a frame being written may be mixed in, which a meter does not mind).</summary>
    /// <returns>The frames.</returns>
    public float[] Recent()
    {
        float[] copy = new float[SpectrumFrames];
        int at = Volatile.Read(ref recentAt);
        for (int i = 0; i < SpectrumFrames; i++) copy[i] = recent[(at + i) & (SpectrumFrames - 1)];
        return copy;
    }

    // one writer (the thread that pulls the chain); a reader may see the two a run apart, which does not matter for a cost
    internal void Spent(long took, int count)
    {
        Volatile.Write(ref ticks, ticks + took);
        Volatile.Write(ref frames, frames + count);
    }
}

/// <summary>
/// A live chain on the output (J2): the take of the source plays through the streaming twins of the live blocks, buffer by buffer. A new set of effects (a knob moved, a
/// value dragged) is handed over as a whole array and taken at the next buffer; an effect of the same block keeps playing until then. Samples go through the engine's
/// integers at the song's rate, so a twin marked exact gives Build's samples; at another device rate one resampler after the last block converts the result (W62).
/// </summary>
public sealed partial class FuseChainVoice : IAudioVoice
{
    private readonly IFuseInput input;
    private readonly int channels;
    private readonly int[] ints;
    private readonly int[] outInts;
    private readonly int[] keyInts;
    private readonly float[] keyFloats;   // the key of a keyed float block: its 16-bit steps over 32768
    private readonly int[] fadeInts;   // P1c: the old twin's sound while a twin that was made again fades in
    private readonly int fadeFrames;   // 10 ms
    private readonly bool inputFloat;   // ample 2: the input gives float bit patterns (a float take, a float sum, a chain that ends in a float block)
    private readonly int[] meterInts;   // the 16-bit steps of a float run for the meters; empty when the chain never carries floats
    private bool givesFloat;   // the reader above asked for floats (GiveFloat)
    private Stage[] stages;
    private int playing = 1;
    private double load;
    private long latencyChange;   // a change of latency handed over by Replace (W9)
    private long pad;   // silence still to give after the latency went down (W9)
    private long discard = -1;   // the frames of the chain's latency still to drop at the start (W10); -1 until the first buffer
    private long lastFrame;   // the take frame after the last run pulled (W13: where the chain is)
    private long seekedTo = -1;   // the place of the last seek while nothing was pulled or changed since: a second seek to the same place has nothing to do (a far seek of a live instrument is slow)
    private object? seekedSource;   // what the input was playing then (a Pulse branch that was swapped in since needs the seek again)

    // what the memo of the last seek is valid for: the input, or the branch that a swap input plays now
    private object SourceNow() => (input is PlacedInput placed ? placed.Inner : input) is SwapInput swap ? swap.Current : input;

    // every change that moves or resets what feeds the chain forgets the memo (a retire, an effect replaced, a new output rate, a prime)
    private void ForgetSeek() => Interlocked.Exchange(ref seekedTo, -1);
    private long expected = -1;   // the take frame the next run should start at; another one is a jump (a seek, a loop), W66
    private long warmUntil = -1;   // during a warm-up: the take frame where it ends; the chain runs but is not heard until then (W66)

    /// <summary>Initializes a new instance of the <see cref="FuseChainVoice"/> class.</summary>
    /// <param name="source">The take of the source (looping is set on it).</param>
    /// <param name="stages">The live blocks in order, with their effect and meter.</param>
    /// <param name="maxFrames">The largest buffer.</param>
    /// <param name="keys">The voice of the key (sidechain) of a keyed live block (W52), by block; it runs at the same take frames.</param>
    public FuseChainVoice(
        TakeStream source, IReadOnlyList<(string Block, IStreamingEffect Effect, BlockMeter Meter)> stages, int maxFrames = 16384,
        IReadOnlyDictionary<string, FuseChainVoice>? keys = null)
        : this(new TakeInput(source ?? throw new ArgumentNullException(nameof(source)), maxFrames), stages, maxFrames, keys, null)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="FuseChainVoice"/> class over any input (a take or a live mix, W60).</summary>
    /// <param name="input">What feeds the chain.</param>
    /// <param name="stages">The live blocks in order, with their effect and meter.</param>
    /// <param name="maxFrames">The largest buffer.</param>
    /// <param name="keys">The voice of the key (sidechain) of a keyed live block, by block.</param>
    /// <param name="workers">The pool that renders a heavy key ahead in a ring (W10), or null: the key is pulled beside the chain.</param>
    public FuseChainVoice(
        IFuseInput input, IReadOnlyList<(string Block, IStreamingEffect Effect, BlockMeter Meter)> stages, int maxFrames = 16384,
        IReadOnlyDictionary<string, FuseChainVoice>? keys = null, FuseWorkers? workers = null)
    {
        this.input = input ?? throw new ArgumentNullException(nameof(input));
        ArgumentNullException.ThrowIfNull(stages);
        channels = input.Channels;
        ints = new int[maxFrames * channels];
        outInts = new int[maxFrames * channels];
        keyInts = keys is { Count: > 0 } ? new int[maxFrames * channels] : [];
        keyFloats = keys is { Count: > 0 } ? new float[maxFrames * channels] : [];
        fadeInts = new int[maxFrames * channels];
        fadeFrames = Math.Max(64, input.SampleRate / 100);
        inputFloat = input.GiveFloat();
        meterInts = inputFloat || stages.Any(s => s.Effect is IFloatStreamingEffect f && f.TakesFloat(true)) ? new int[maxFrames * channels] : [];
        this.stages = WithKeyDelays([.. stages.Select(s => keys?.GetValueOrDefault(s.Block) is { } k
            ? MakeKeyed(s, k, workers)
            : new Stage(s.Block, s.Effect, s.Meter, null, null, null))], channels);
    }

    private static Stage MakeKeyed((string Block, IStreamingEffect Effect, BlockMeter Meter) s, FuseChainVoice k, FuseWorkers? workers)
    {
        bool keyFloat = KeyGivesFloat(s.Effect, k);   // before the ring fills
        return new Stage(s.Block, s.Effect, s.Meter, k, null, FuseBranch.For(k, workers)) { KeyFloat = keyFloat };
    }

    // ample 3: a keyed float block hears its key as floats: the key chain is asked for floats before its ring fills (a ring carries what its chain gives)
    private static bool KeyGivesFloat(IStreamingEffect effect, FuseChainVoice key) =>
        effect is IFloatKeyedStreamingEffect floating && floating.TakesFloat(true) && key.GiveFloat();

    // W33: a keyed stage hears its main sound behind the take by the look-ahead of the stages before it, so its key gets a delay line of that length (made
    // here, off the audio thread; a line that is long enough is kept with what it holds)
    private static Stage[] WithKeyDelays(Stage[] stages, int channels)
    {
        int ahead = 0;
        for (int i = 0; i < stages.Length; i++)
        {
            if (stages[i].Key is { } keyVoice && stages[i].Effect is IKeyedStreamingEffect keyed)
            {
                // Build reads the key as long as the sound: a shorter key is 0 after its end and its filter does not ring on (the twin must know where it ends)
                keyed.KeyFrames = keyVoice.LoopFrames > 0 ? keyVoice.LoopFrames : -1;
            }

            if (stages[i].Key is not null && (stages[i].KeyDelay is not { } line || line.Capacity < ahead))
            {
                stages[i] = stages[i] with { KeyDelay = new FrameDelay(ahead, channels) };
            }

            ahead += stages[i].Effect.LatencyFrames;
        }

        return stages;
    }

    /// <summary>
    /// Gets the longest warm-up after a seek, in frames (W66): the chain jumps to that far before the new place, runs its effects there without being heard,
    /// at most <see cref="WarmUpSpeed"/> times the frames of a buffer per buffer, and is heard from the place on, so a delay or a reverb rings as in the build
    /// (close to it: the state before the warm-up is not there). 0: a jump only clears the state (a voice under another one, which warms it up).
    /// </summary>
    public int WarmUpFrames { get; init; }

    /// <summary>Gets or sets what is done once this chain is heard in place of another one (Pulse: its meters go to the panels then); off the audio thread.</summary>
    public Action? Heard { get; set; }

    /// <summary>Gets the block whose take or twin feeds this chain (its source), or null when it is not known; a ring marks itself hot for it too (Z111).</summary>
    public string? SourceBlock { get; init; }

    /// <summary>Gets the sources of this chain and of every chain under it (off the audio thread; it allocates).</summary>
    /// <returns>The blocks.</returns>
    public IReadOnlyList<string> AllSources()
    {
        List<string> all = [];
        HashSet<FuseChainVoice> seen = [];
        void Walk(FuseChainVoice v)
        {
            if (!seen.Add(v)) return;
            if (v.SourceBlock is { } source) all.Add(source);
            IReadOnlyList<FuseChainVoice> under = v.input switch { MixSource m => m.Voices, SendSource s => s.Voices, JoinSource j => j.Voices, SwapInput w => [w.Current], _ => [] };
            foreach (FuseChainVoice u in under) Walk(u);
            if (SharedBranch.Under(v) is { } shared) Walk(shared.Branch);
            foreach (Stage s in Volatile.Read(ref v.stages))
            {
                if (s.Key is { } key) Walk(key);
            }
        }

        Walk(this);
        return all;
    }

    /// <summary>
    /// Gets the song frame this chain is placed at (an input of a live mixer that the build places at a bar, <see cref="PlacedInput"/>): its effects see
    /// the frames of its own time (a curve inside a placed block is local), so the take frame less this; 0 when it is not placed.
    /// </summary>
    public long PlacedAt { get; init; }

    // the frame of the chain's own time for its effects: a placed chain is silent before its place, and its effects see frame 0 there (a ring slot of a
    // negative frame does not exist), so they start at their place as the build's do
    private long Own(long frame) => PlacedAt > 0 ? Math.Max(0, frame - PlacedAt) : frame;

    /// <summary>Gets how many frames of warm-up are run per frame a buffer asks for (the budget on the audio thread).</summary>
    public int WarmUpSpeed { get; init; } = 4;

    /// <summary>Gets whether the chain is warming up after a seek (it is silent meanwhile).</summary>
    public bool WarmingUp => Volatile.Read(ref warmUntil) >= 0;

    /// <summary>Retires the take of this voice and of every key voice under it (the feeder lets go of them).</summary>
    public void RetireAll()
    {
        ForgetSeek();
        input.RetireAll();
        foreach (Stage s in Volatile.Read(ref stages))
        {
            if (s.KeyAhead is { } ring) ring.RetireAll();
            else s.Key?.RetireAll();
        }
    }

    /// <summary>Gets the live blocks of the chain.</summary>
    public int StageCount => Volatile.Read(ref stages).Length;

    /// <summary>Gets the rings under the chain, all the way down (W10; off the audio thread, it allocates).</summary>
    /// <returns>The branches rendered ahead.</returns>
    public IReadOnlyList<FuseBranch> Branches() => Branches(throughSwaps: false);

    /// <summary>Gets the rings under the chain, all the way down, and with <paramref name="throughSwaps"/> also under the branch each Pulse swap plays now.</summary>
    /// <param name="throughSwaps">Whether to look into the branch a swap plays (it changes on a bar line: for a look, not for filling).</param>
    /// <returns>The branches rendered ahead.</returns>
    public IReadOnlyList<FuseBranch> Branches(bool throughSwaps)
    {
        List<FuseBranch> all = [];
        void Walk(FuseChainVoice v)
        {
            IReadOnlyList<FuseBranch?> rings = v.input switch { MixSource m => m.Rings, SendSource s => s.Rings, JoinSource j => j.Rings, _ => [] };
            IReadOnlyList<FuseChainVoice> under = v.input switch { MixSource m => m.Voices, SendSource s => s.Voices, JoinSource j => j.Voices, _ => [] };
            for (int i = 0; i < under.Count; i++)
            {
                if (i < rings.Count && rings[i] is { } r) all.Add(r);
                Walk(under[i]);
            }

            if (SharedBranch.Under(v) is { First: true } shared) Walk(shared.Branch);   // PULSE2: a branch read in several places, once
            if (throughSwaps && v.input is SwapInput swap) Walk(swap.Current);

            foreach (Stage s in Volatile.Read(ref v.stages))
            {
                if (s.KeyAhead is { } k) all.Add(k);
                if (s.Key is { } key) Walk(key);
            }
        }

        Walk(this);
        return all;
    }

    /// <summary>
    /// Gets the takes the chain pulls itself (Z104): its own, those of the inputs and keys it pulls beside it, down to the next ring (a ring's worker feeds
    /// the takes under it). Off the audio thread; it allocates.
    /// </summary>
    /// <returns>The takes.</returns>
    public IReadOnlyList<TakeStream> OwnTakes()
    {
        List<TakeStream> all = [];
        void Walk(FuseChainVoice v)
        {
            if (v.PlainTake is { FirstTake: { } take }) all.Add(take);
            IReadOnlyList<FuseBranch?> rings = v.input switch { MixSource m => m.Rings, SendSource s => s.Rings, JoinSource j => j.Rings, _ => [] };
            IReadOnlyList<FuseChainVoice> under = v.input switch { MixSource m => m.Voices, SendSource s => s.Voices, JoinSource j => j.Voices, _ => [] };
            for (int i = 0; i < under.Count; i++)
            {
                if (i >= rings.Count || rings[i] is null) Walk(under[i]);
            }

            if (SharedBranch.Under(v) is { First: true } shared) Walk(shared.Branch);   // the first tap's ring feeds the takes of a shared branch

            foreach (Stage s in Volatile.Read(ref v.stages))
            {
                if (s.KeyAhead is null && s.Key is { } key) Walk(key);
            }
        }

        Walk(this);
        return all;
    }

    /// <summary>Gets the meter of every live block under the chain, all the way down (its peaks and its cost; off the audio thread, it allocates).</summary>
    /// <returns>The blocks and their meters.</returns>
    public IReadOnlyList<(string Block, BlockMeter Meter)> AllMeters()
    {
        List<(string, BlockMeter)> all = [];
        void Walk(FuseChainVoice v)
        {
            IReadOnlyList<FuseChainVoice> under = v.input switch { MixSource m => m.Voices, SendSource s => s.Voices, JoinSource j => j.Voices, _ => [] };
            foreach (FuseChainVoice u in under) Walk(u);
            if (SharedBranch.Under(v) is { First: true } shared) Walk(shared.Branch);
            foreach (Stage s in Volatile.Read(ref v.stages))
            {
                all.Add((s.Block, s.Meter));
                if (s.Key is { } key) Walk(key);
            }
        }

        Walk(this);
        return all;
    }

    /// <summary>
    /// Gets the deepest path of rings under the chain, in frames (W10): how far the deepest take is rendered ahead of what the chain reads. The rings do not move
    /// what is heard against the take (every frame keeps its take frame); they are the short delay after Play or a change of a block inside a ring.
    /// </summary>
    public int AheadFrames
    {
        get
        {
            int most = 0;
            IReadOnlyList<FuseBranch?> rings = input switch { MixSource m => m.Rings, SendSource s => s.Rings, JoinSource j => j.Rings, _ => [] };
            IReadOnlyList<FuseChainVoice> under = input switch { MixSource m => m.Voices, SendSource s => s.Voices, JoinSource j => j.Voices, _ => [] };
            for (int i = 0; i < under.Count; i++) most = Math.Max(most, (i < rings.Count && rings[i] is { } r ? r.CapacityFrames : 0) + under[i].AheadFrames);
            if (SharedBranch.Under(this) is { } shared) most = Math.Max(most, shared.Branch.AheadFrames);
            foreach (Stage s in Volatile.Read(ref stages))
            {
                if (s.Key is { } key) most = Math.Max(most, (s.KeyAhead?.CapacityFrames ?? 0) + key.AheadFrames);
            }

            return most;
        }
    }

    /// <summary>Fills every ring under the chain before it is heard (W10: the short delay after Play), off the audio thread.</summary>
    /// <param name="timeoutMs">The longest wait.</param>
    /// <returns>True when every ring is full.</returns>
    public bool FillAhead(int timeoutMs = 3000)
    {
        System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
        IReadOnlyList<FuseBranch> all = Branches();
        while (true)
        {
            // the deepest first; a ring above pulls from the rings under it, so a second pass fills those again (Z106: none says RENDER once it plays)
            bool full = true;
            for (int i = all.Count - 1; i >= 0; i--) full &= all[i].FillUp((int)Math.Max(1, timeoutMs - clock.ElapsedMilliseconds));
            bool still = false;
            for (int i = 0; i < all.Count; i++) still |= all[i].Filling;
            if (!full || !still || clock.ElapsedMilliseconds >= timeoutMs) return full;
        }
    }

    /// <inheritdoc/>
    public string Name => "fuse chain";

    /// <summary>Gets or sets whether it plays.</summary>
    public bool Playing
    {
        get => Volatile.Read(ref playing) == 1;
        set => Volatile.Write(ref playing, value ? 1 : 0);
    }

    /// <summary>Gets the source take.</summary>
    public TakeStream? Source => input.FirstTake;

    /// <summary>Gets or sets whether the engine sees the chain's output as mono (a mono take and no block that widens it), for a mix above it.</summary>
    public bool MonoOut { get; set; }

    /// <summary>Gets whether every take under the chain (its input, its mix's inputs, its keys) has frames ready.</summary>
    /// <returns>True when a pull would find frames everywhere.</returns>
    public bool Ready()
    {
        bool sums = (input is not MixSource m || m.Ready()) && (input is not SendSource sent || sent.Ready()) && (input is not JoinSource joined || joined.Ready());
        if (input.Contiguous() <= 0 || !sums) return false;
        foreach (Stage s in Volatile.Read(ref stages))
        {
            if (!(s.KeyAhead?.Ready() ?? s.Key?.Ready() ?? true)) return false;   // a loop: a worker asks it (no LINQ)
        }

        return true;
    }

    /// <summary>Gets what feeds the chain.</summary>
    public IFuseInput Input => input;

    /// <summary>Gets the channels.</summary>
    public int Channels => channels;

    /// <summary>
    /// Gives a live block new values while it keeps what rings (a knob that turns, any thread): the audio thread retunes the twin at its next buffer, and
    /// takes <paramref name="fresh"/> in its place when the twin cannot take the values (a delay length, on or off). Of several turns between two buffers the
    /// newest counts.
    /// </summary>
    /// <param name="block">The block.</param>
    /// <param name="fresh">A twin made from the new values.</param>
    /// <returns>False when the block is not in this chain.</returns>
    public bool Retune(string block, IStreamingEffect fresh)
    {
        ArgumentNullException.ThrowIfNull(fresh);
        Stage[] now = Volatile.Read(ref stages);
        int i = Array.FindIndex(now, s => s.Block == block);
        if (i < 0) return false;
        ForgetSeek();
        Interlocked.Exchange(ref now[i].Turn.Next, fresh);
        return true;
    }

    /// <summary>Hands a new effect to a live block (any thread); the audio thread takes it at its next buffer.</summary>
    /// <param name="block">The block.</param>
    /// <param name="effect">Its new effect (its state starts empty).</param>
    /// <returns>False when the block is not in this chain.</returns>
    public bool Replace(string block, IStreamingEffect effect)
    {
        ForgetSeek();
        Stage[] now = Volatile.Read(ref stages);
        int i = Array.FindIndex(now, s => s.Block == block);
        if (i < 0) return false;
        Stage[] next = [.. now];
        next[i] = now[i] with { Effect = effect, Turn = new() };
        Interlocked.Add(ref latencyChange, effect.LatencyFrames - now[i].Effect.LatencyFrames);   // W9: taken by the audio thread at its next buffer
        Volatile.Write(ref stages, WithKeyDelays(next, channels));
        return true;
    }

    /// <summary>
    /// Lets the voice play to a device at another rate than its own (W62): the chain keeps running at the song's rate, and one resampler after its last block
    /// turns the result into the device's rate in <see cref="Render"/>. Its look-ahead counts in <see cref="TreeLatencyFrames"/> and <see cref="Position"/>.
    /// Call it before the voice is on the output (it allocates); the rate of the input, or 0, plays without a resampler.
    /// </summary>
    /// <param name="deviceRate">The device's rate.</param>
    public void SetOutputRate(int deviceRate)
    {
        ForgetSeek();
        resampler = deviceRate > 0 && deviceRate != input.SampleRate ? new SongRateResampler(input.SampleRate, deviceRate, channels, outInts.Length / channels) : null;
    }

    /// <summary>Gets the rate <see cref="Render"/> gives: the device's when a resampler is set, else the input's.</summary>
    public int OutputRate => resampler?.OutRate ?? input.SampleRate;

    /// <summary>Gets the look-ahead of the resampler before the output, in frames of the chain (0 without one).</summary>
    public int OutputLatencyFrames => resampler?.LatencyFrames ?? 0;

    private SongRateResampler? resampler;

    /// <inheritdoc/>
    public bool Render(Span<float> interleaved, int frames)
    {
        if (!Playing)
        {
            input.ReadyNow();
            return true;
        }

        long began = System.Diagnostics.Stopwatch.GetTimestamp();
        if (resampler is { } r) Resample(r, interleaved, frames);
        else
        {
            int done = 0;
            while (done < frames)
            {
                int want = Math.Min(frames - done, outInts.Length / channels);
                int got = Pull(outInts.AsSpan(0, want * channels), want);
                if (got <= 0) break;
                Span<float> dst = interleaved.Slice(done * channels, got * channels);
                for (int i = 0; i < dst.Length; i++) dst[i] += outInts[i] / 32768f;
                done += got;
            }
        }

        // W42: the share of the buffer's time the chain took to make it, smoothed over a few buffers (no allocation, no lock)
        double took = (System.Diagnostics.Stopwatch.GetTimestamp() - began) / (double)System.Diagnostics.Stopwatch.Frequency;
        double share = frames > 0 && OutputRate > 0 ? took * OutputRate / frames : 0;
        Volatile.Write(ref load, (Volatile.Read(ref load) * 0.8) + (share * 0.2));
        RecordBuffer(share);
        return true;
    }

    private const int BufferRingSize = 1024;
    private readonly double[] bufferShares = new double[BufferRingSize];   // Z74: the share of the last buffers, a fixed ring written by the audio thread
    private long buffersRecorded;
    private long deadlineMisses;

    // Z74: no allocation, no lock; a reader may see a slot being written (one buffer off), which does not matter for a percentile
    private void RecordBuffer(double share)
    {
        long n = Volatile.Read(ref buffersRecorded);
        bufferShares[(int)(n % BufferRingSize)] = share;
        Volatile.Write(ref buffersRecorded, n + 1);
        if (share > 1.0) Interlocked.Increment(ref deadlineMisses);
    }

    /// <summary>Gets how many buffers took longer to render than their own audio time (Z74), since the voice began.</summary>
    public long DeadlineMisses => Interlocked.Read(ref deadlineMisses);

    /// <summary>
    /// The per-buffer load of the last buffers (Z74), as shares of the buffer's audio time (1 is the whole deadline), nearest rank; read from another thread,
    /// it allocates (never call it on the audio thread).
    /// </summary>
    /// <returns>The buffers counted, p50, p95, p99 and the worst, and the misses since the start.</returns>
    public (int Buffers, double P50, double P95, double P99, double Worst, long Misses) BufferStats()
    {
        int n = (int)Math.Min(Volatile.Read(ref buffersRecorded), BufferRingSize);
        if (n == 0) return (0, 0, 0, 0, 0, DeadlineMisses);
        double[] copy = new double[n];
        Array.Copy(bufferShares, copy, n);
        Array.Sort(copy);
        double At(double p) => copy[Math.Clamp((int)Math.Ceiling(p * n) - 1, 0, n - 1)];
        return (n, At(0.5), At(0.95), At(0.99), copy[n - 1], DeadlineMisses);
    }

    // W62: the chain's frames at the song's rate through the one resampler into the device's buffer; what the chain cannot give in time stays silent, as without it
    private void Resample(SongRateResampler r, Span<float> interleaved, int frames)
    {
        int done = 0;
        while (done < frames)
        {
            int want = Math.Min(r.Wanted(frames - done), outInts.Length / channels);
            int got = want > 0 ? Pull(outInts.AsSpan(0, want * channels), want) : 0;
            if (got > 0) r.Append(outInts.AsSpan(0, got * channels), got);
            int made = r.Render(interleaved[(done * channels)..], frames - done);
            done += made;
            if (made == 0 && got <= 0) break;
        }
    }

    /// <summary>Gets the share of the audio time the chain takes to make its buffers (W42), smoothed; 1 is all of it (the tail is in <see cref="BufferStats"/>).</summary>
    public double Load => Volatile.Read(ref load);

    /// <summary>The next frames of the chain as the engine's integers (the audio thread; a key voice is pulled this way by its keyed block).</summary>
    /// <param name="into">The samples, interleaved.</param>
    /// <param name="frames">How many frames are wanted.</param>
    /// <returns>The frames written; the rest is left as it was.</returns>
    internal int Pull(Span<int> into, int frames)
    {
        Interlocked.Exchange(ref seekedTo, -1);
        input.ReadyNow();
        int done = 0;
        Stage[] now = Volatile.Read(ref stages);
        warmBudget = (long)frames * Math.Max(1, WarmUpSpeed);
        long change = Interlocked.Exchange(ref latencyChange, 0);
        if (change > 0 && discard >= 0) discard += change;   // more latency: the new frames come later, so as many are dropped
        else if (change < 0) pad -= change;   // less latency: the gap is filled with silence, so what is heard does not jump
        while (pad > 0 && done < frames)
        {
            int gap = (int)Math.Min(pad, frames - done);
            into.Slice(done * channels, gap * channels).Clear();
            pad -= gap;
            done += gap;
        }

        while (done < frames)
        {
            // one run between chunk boundaries at a time: a loop or a seek jumps only there, so the take frame of the run is that of its first frame (W59)
            int n = Math.Min(Math.Min(frames - done, ints.Length / channels), Math.Max(1, input.Contiguous()));
            long takeFrame = input.NextFrame();
            if (OwnClock && takeFrame >= 0 && expected >= 0 && takeFrame != expected && Jumped(takeFrame, now)) break;   // a warm-up starts: silence for now
            if (warmUntil >= 0 && takeFrame >= 0) n = (int)Math.Max(1, Math.Min(n, warmUntil - takeFrame));
            int got = input.Pull(ints.AsSpan(0, n * channels), n);
            if (got <= 0) break;
            expected = takeFrame >= 0 ? takeFrame + got : -1;
            if (takeFrame >= 0 && warmUntil < 0) Interlocked.Exchange(ref lastFrame, takeFrame + got);
            if (discard < 0) discard = Latency(now);
            Span<int> s = ints.AsSpan(0, got * channels);
            long ahead = 0;   // the latency of the stages before this one: their output is that much behind the take
            bool isFloat = inputFloat;   // ample 2: the run holds float bit patterns (FloatBits) until a block that reads 16 bits reads it
            foreach (Stage held in now)
            {
                Stage stage = Turned(held, isFloat);
                float inPeak = Peak(Steps(s, isFloat));
                long began = System.Diagnostics.Stopwatch.GetTimestamp();
                if (stage.Effect is IFloatStreamingEffect floating && floating.TakesFloat(isFloat))
                {
                    // a block that reads floats in the build (a volume of ample 2, a master of a float mix): a 16-bit run becomes the floats the build decodes
                    if (!isFloat) FloatBits.Widen(s);
                    if (stage.Key is { } keyVoice && floating is IFloatKeyedStreamingEffect keyedFloat)
                    {
                        // the key plays the same frames beside it (16-bit steps from its chain), as the floats the build reads
                        Span<int> key = keyInts.AsSpan(0, got * channels);
                        int keyGot = stage.KeyAhead is { } ring ? ring.Read(key, got) : keyVoice.Pull(key, got);
                        key[(Math.Max(0, keyGot) * channels)..].Clear();
                        stage.KeyDelay?.Process(key, got, (int)ahead);
                        Span<float> keys = keyFloats.AsSpan(0, got * channels);
                        if (stage.KeyFloat) FloatBits.As(key).CopyTo(keys);
                        else for (int k = 0; k < keys.Length; k++) keys[k] = key[k] / 32768f;
                        keyedFloat.ProcessFloat(FloatBits.As(s), keys, got, Math.Max(0, Own(takeFrame - ahead)));
                    }
                    else
                    {
                        floating.ProcessFloat(FloatBits.As(s), got, takeFrame >= 0 ? Own(takeFrame - ahead) : -1);
                    }

                    isFloat = floating.GivesFloat;
                    if (!isFloat) FloatBits.Round(s);   // a master gives 16-bit steps: exact
                }
                else
                {
                    if (isFloat)
                    {
                        // a block that reads 16 bits reads a float take as its nearest step, as in the build
                        FloatBits.Round(s);
                        isFloat = false;
                    }

                    Run(stage, s, got, takeFrame, ahead);
                }

                ahead += stage.Effect.LatencyFrames;
                stage.Meter.Spent(System.Diagnostics.Stopwatch.GetTimestamp() - began, got);
                Span<int> heard = Steps(s, isFloat);
                stage.Meter.Set(inPeak, Peak(heard));
                stage.Meter.Capture(heard, got, Channels, Input.SampleRate, stage.Effect is IGainReductionMeter cut ? cut.LastGainQ15 : -1);   // the panel's live row (F4)
            }

            // what the reader above asked for: float bit patterns, or 16-bit samples
            if (givesFloat && !isFloat) FloatBits.Widen(s);
            else if (!givesFloat && isFloat) FloatBits.Round(s);

            if (warmUntil >= 0)
            {
                // the warm-up: the effects ran, nothing is heard; the budget keeps the audio thread's work bounded
                if (expected >= warmUntil)
                {
                    warmUntil = -1;
                    if (priming) break;   // Prime: the warm-up is done, the place is heard when the voice plays
                }

                warmBudget -= got;
                if (warmBudget <= 0 && warmUntil >= 0) break;
                continue;
            }

            int drop = (int)Math.Min(discard, got);   // the first frames of a chain with a look-ahead are what came before the take: dropped, so the take plays from its start
            discard -= drop;
            if (drop == got) continue;
            s[(drop * channels)..].CopyTo(into[(done * channels)..]);
            done += got - drop;
        }

        return done;
    }

    private long warmBudget;

    // whether a jump of the input's frame is a seek: only a take counts its own frames that way. A live sum reads the frame of its first input, which runs
    // ahead of the sum by that input's look-ahead (the voices under it see the jump); a live instrument only laps (it reports 0 for the first frame of a
    // lap since Z57) and is never sought on the audio thread (its seek plays up to the place, too slow there)
    private bool OwnClock => PlainTake is not null;

    // the take the chain reads itself: a take input, also one with a tail of silence after it (Z99)
    private TakeInput? PlainTake => input as TakeInput ?? (input as TailedInput)?.Inner;
    private bool priming;

    /// <summary>
    /// Moves the chain to a take frame before it plays and warms its state up there (W66): it runs from up to <see cref="WarmUpFrames"/> before the frame,
    /// unheard, on the calling thread (not the audio thread), so the first buffer that is heard is already warm. Call it before the voice is on the output.
    /// </summary>
    /// <param name="frame">The take frame.</param>
    /// <param name="timeoutMs">How long to wait for the takes to read ahead.</param>
    /// <returns>False when the takes did not give the frames in time (the chain then starts at the frame, cold).</returns>
    public bool Prime(long frame, int timeoutMs = 3000)
    {
        ForgetSeek();
        // Z67: the song frame goes down to every input (each takes it modulo its own loop); this voice counts in the loop of its first input, and the warm-up
        // does not reach back over the start of that loop
        bool was = FuseWorkers.BeginWait();   // W10: off the audio thread a ring is waited for, so the warm-up hears every branch
        try
        {
            bool warm = PrimeAt(frame, timeoutMs);
            FuseChainHost.Trace?.Invoke("prime: warm " + (warm ? "done" : "timed out"));
            bool filled = FillAhead(Math.Max(timeoutMs, FuseBranch.BackgroundMs * 3));   // a deeper ring (the start buffer) gets the time to fill
            FuseChainHost.Trace?.Invoke("prime: filled " + filled);
            return warm & filled;
        }
        finally
        {
            FuseWorkers.EndWait(was);
        }
    }

    // how long a warm-up waits at most for its branches to reach the place (the seek), apart from the warm-up's own time
    private const int SeekPatienceMs = 20000;

    private static bool AnySeeking(IReadOnlyList<FuseBranch> branches)
    {
        for (int i = 0; i < branches.Count; i++)
        {
            if (branches[i].Seeking) return true;
        }

        return false;
    }

    private bool PrimeAt(long frame, int timeoutMs)
    {
        long here = Loop(frame);
        long back = Math.Min(WarmUpFrames, Math.Max(0, here));
        SeekTo(frame - back);
        if (back <= 0) return true;
        expected = here - back;
        warmUntil = here;
        int[] scratch = new int[4096 * channels];
        System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew(), all = System.Diagnostics.Stopwatch.StartNew();
        IReadOnlyList<FuseBranch> branches = Branches();
        long pulled = 0, ringWait = 0, seekWait = 0;
        // the branches move to the place on the workers first (a pull would wait for them inside, on the warm-up's clock): the seek is not the warm-up
        long seekStart = System.Diagnostics.Stopwatch.GetTimestamp();
        while (AnySeeking(branches) && all.ElapsedMilliseconds < SeekPatienceMs) Thread.Sleep(1);
        seekWait = System.Diagnostics.Stopwatch.GetTimestamp() - seekStart;
        clock.Restart();
        priming = true;
        try
        {
            while (warmUntil >= 0 && clock.ElapsedMilliseconds < timeoutMs && all.ElapsedMilliseconds < SeekPatienceMs)
            {
                if (!Ready())
                {
                    // the time a branch still moves to the place is the seek, not a slow warm-up: given up there, the cold start below sought every
                    // branch again (Transcendence at 3:00: 1.7 s more, 2026-12-16)
                    long slept = System.Diagnostics.Stopwatch.GetTimestamp();
                    bool seeking = AnySeeking(branches);
                    if (seeking) clock.Restart();
                    Thread.Sleep(1);
                    long waited = System.Diagnostics.Stopwatch.GetTimestamp() - slept;
                    if (seeking) seekWait += waited;
                    else ringWait += waited;
                    continue;
                }

                pulled += Pull(scratch, 4096);
            }
        }
        finally
        {
            priming = false;
            double Ms(long ticks) => ticks * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            FuseChainHost.Trace?.Invoke($"prime: {pulled} of {back} frames in {all.ElapsedMilliseconds} ms; {Ms(seekWait):0} ms waiting for seeks, {Ms(ringWait):0} ms for rings");
        }

        if (warmUntil < 0)
        {
            Interlocked.Exchange(ref lastFrame, here);
            return true;
        }

        warmUntil = -1;
        SeekTo(frame);
        return false;
    }

    // a jump of the take (W66). To the start of the loop (the whole take, or a loop that starts in the song: Z60) the chain rings on into the next lap. To another place every effect
    // starts empty; a voice under another one stops there (the frames keep their count, so the branches of a mix stay in line, and the voice above warms
    // them up through its pulls); a voice that warms up goes back up to WarmUpFrames before the place and runs from there unheard. True when that seek was
    // asked (the rest of this buffer is silence).
    private bool Jumped(long to, Stage[] now)
    {
        warmUntil = -1;
        if (to == 0 || to == input.LapStart)
        {
            // Z60: a lap of a loop that starts in the song rings on, as a lap from the start does; a plugin that syncs to the song is told the lap's first frame
            foreach (Stage lap in now)
            {
                if (lap.Effect is IPlaceAwareEffect wrapped) wrapped.Wrapped(to);
            }

            return false;
        }

        foreach (Stage stage in now)
        {
            if (stage.Effect is IPlaceAwareEffect placed) placed.SetPlace(to);   // a plugin that syncs to the song knows where it starts
            stage.Effect.Reset();
            stage.KeyDelay?.Clear();
            stage.FadeLeft = 0;   // what rang before the jump is gone, the old twin with it
            stage.Old = null;
        }

        long back = Math.Min(WarmUpFrames, to);
        if (back <= 0) return false;
        warmUntil = to;
        expected = to - back;
        SeekTo(to - back);   // also empties the effects and lets the look-ahead fill again
        Interlocked.Exchange(ref lastFrame, to);   // the place that will be heard
        return true;
    }

    /// <summary>Gets the take frame that is heard now (the frame pulled last, less the latency).</summary>
    /// <remarks>The resampler before the output (W62) reads ahead too, so its look-ahead comes off as well.</remarks>
    public long Position => Math.Max(0, Interlocked.Read(ref lastFrame) - LatencyFrames - OutputLatencyFrames);

    /// <summary>Moves the chain to a take frame before it plays (the UI thread, W13): the input seeks, the effects and the keys start again from there.</summary>
    /// <param name="frame">The take frame.</param>
    public void SeekTo(long frame)
    {
        // already there: put there ahead of time, nothing pulled or changed since
        if (frame >= 0 && Interlocked.Read(ref seekedTo) == frame && ReferenceEquals(Volatile.Read(ref seekedSource), SourceNow())) return;
        input.SeekTo(frame);
        foreach (Stage s in Volatile.Read(ref stages))
        {
            if (s.Effect is IPlaceAwareEffect placed) placed.SetPlace(frame);
            s.Effect.Reset();
            s.KeyDelay?.Clear();
            s.FadeLeft = 0;
            s.Old = null;
            if (s.KeyAhead is { } ring) ring.SeekTo(frame);   // W10: the worker moves the key; the audio thread does not wait for it
            else s.Key?.SeekTo(frame);
        }

        discard = -1;
        pad = 0;
        resampler?.Reset();   // W62: the history of the old place is not heard at the new one
        Interlocked.Exchange(ref lastFrame, Loop(frame));
        Volatile.Write(ref seekedSource, SourceNow());
        Interlocked.Exchange(ref seekedTo, frame);
    }

    /// <summary>Gets the live instruments under the chain (W36: a played note goes to them).</summary>
    /// <returns>The instruments.</returns>
    public IEnumerable<IStreamingInstrument> Instruments()
    {
        IReadOnlyList<FuseChainVoice> under = input switch
        {
            InstrumentInput played => [],
            MixSource mix => mix.Voices,
            SendSource send => send.Voices,
            JoinSource join => join.Voices,
            SwapInput swap => [swap.Current],   // PULSE2: a branch that came in on its own plays live notes too
            _ => [],
        };
        if (((input as PlacedInput)?.Inner ?? input) is InstrumentInput live) yield return live.Instrument;   // a placed one too (PULSE2)
        if (SharedBranch.Under(this) is { First: true } shared) under = [shared.Branch];
        foreach (FuseChainVoice v in under)
        {
            foreach (IStreamingInstrument i in v.Instruments()) yield return i;
        }
    }

    // a song frame as a frame of this voice's loop (Z67)
    private long Loop(long frame) => LoopFrames is var length and > 0 ? ((frame % length) + length) % length : Math.Max(0, frame);

    /// <summary>Gets the length of the loop the chain plays (the take's length; a live instrument's; a sum's first input's), for a recording (Z46).</summary>
    public long LoopFrames => input switch
    {
        TakeInput t => t.FirstTake?.LengthFrames ?? 0,
        TailedInput t => t.TotalFrames,   // Z99: the lap is the target's length, its tail included
        InstrumentInput i => i.Instrument.LengthFrames,
        MixSource m => m.LoopFrames,   // the target's length when it rings on past the sum (the master's tail)
        SendSource s => s.Voices.Count > 0 ? s.Voices[0].LoopFrames : 0,
        JoinSource j => j.TotalFrames,   // every part and the gaps: longer than the song
        _ => 0,
    };

    /// <summary>Gets the latency of the chain in frames: the take runs this far ahead of what is heard (W6).</summary>
    public int LatencyFrames => Latency(Volatile.Read(ref stages));

    // a plain loop: a jump asks for it on the audio thread, and LINQ's enumerator would allocate there (W66, found by the allocation test)
    private static int Latency(Stage[] now)
    {
        int sum = 0;
        foreach (Stage s in now) sum += s.Effect.LatencyFrames;
        return sum;
    }

    // one block of the chain on 16-bit samples: a keyed block with its key beside it, or a block at its take frame
    private void Run(Stage stage, Span<int> s, int got, long takeFrame, long ahead)
    {
        if (stage.Key is { } keyVoice && stage.Effect is IKeyedStreamingEffect keyed)
        {
            // the key plays the same frames beside it; what it cannot give in time is silence
            Span<int> key = keyInts.AsSpan(0, got * channels);
            int heard = stage.KeyAhead is { } ring ? ring.Read(key, got) : keyVoice.Pull(key, got);
            key[(Math.Max(0, heard) * channels)..].Clear();
            stage.KeyDelay?.Process(key, got, (int)ahead);   // W33: the key at the take frame of the sound that reaches this stage
            if (stage.KeyFloat) FloatBits.Round(key);   // a block that reads 16 bits reads the key as its nearest steps
            keyed.Process(s, key, got, Math.Max(0, Own(takeFrame - ahead)));
        }
        else if (stage.FadeLeft > 0 && stage.Old is { } old)
        {
            // P1c: a twin made again (a shape change) starts empty; the old one plays on beside it and fades out over fadeFrames
            Span<int> was = fadeInts.AsSpan(0, s.Length);
            s.CopyTo(was);
            Process(old, was, got, takeFrame, ahead);
            Process(stage.Effect, s, got, takeFrame, ahead);
            int left = stage.FadeLeft;
            for (int f = 0; f < got && left > 0; f++, left--)
            {
                long w = fadeFrames - left;   // the share of the new twin, in fadeFrames
                for (int c = 0; c < channels; c++)
                {
                    int i = (f * channels) + c;
                    s[i] = (int)(was[i] + ((s[i] - (long)was[i]) * w / fadeFrames));
                }
            }

            stage.FadeLeft = left;
            if (left == 0) stage.Old = null;
        }
        else
        {
            Process(stage.Effect, s, got, takeFrame, ahead);
        }
    }

    private void Process(IStreamingEffect effect, Span<int> s, int got, long takeFrame, long ahead)
    {
        if (takeFrame >= 0) effect.Process(s, got, Own(takeFrame - ahead));
        else effect.Process(s, got);
    }

    // the 16-bit steps of a run for the meters: the run itself, or for a float run a rounded copy
    private Span<int> Steps(Span<int> s, bool isFloat)
    {
        if (!isFloat) return s;
        if (meterInts.Length < s.Length) return [];
        Span<int> copy = meterInts.AsSpan(0, s.Length);
        s.CopyTo(copy);
        FloatBits.Round(copy);
        return copy;
    }

    /// <summary>
    /// Asks for float samples (ample 2): when the chain ends in float (its input gives floats and its blocks keep them, or its last float block makes them),
    /// <see cref="Pull"/> gives float bit patterns from now on (<see cref="FloatBits"/>). Ask before the first pull.
    /// </summary>
    /// <returns>Whether the chain gives floats.</returns>
    public bool GiveFloat()
    {
        bool kind = inputFloat;
        foreach (Stage stage in Volatile.Read(ref stages)) kind = stage.Effect is IFloatStreamingEffect f && f.TakesFloat(kind) && f.GivesFloat;
        return givesFloat = kind;
    }

    private static float Peak(Span<int> s)
    {
        int max = 0;
        foreach (int v in s) max = Math.Max(max, Math.Abs(v));
        return Math.Min(1f, max / 32768f);
    }

    /// <summary>
    /// Gets the look-ahead of the whole tree under this voice, in frames (W6): the chain's own latency plus the largest of the voices under it (the inputs
    /// of a live sum, the keys). The deepest take is read this far ahead of what is heard; every branch drops its own latency, so the branches of a sum and
    /// a key stay at the same take frame (W33). Called off the audio thread.
    /// </summary>
    public int TreeLatencyFrames
    {
        get
        {
            int below = 0;
            IReadOnlyList<FuseChainVoice> under = input switch
            {
                MixSource mix => mix.Voices,
                SendSource send => send.Voices,
                JoinSource join => join.Voices,
                _ => [],
            };
            foreach (FuseChainVoice v in under) below = Math.Max(below, v.TreeLatencyFrames);
            if (SharedBranch.Under(this) is { } shared) below = Math.Max(below, shared.Branch.TreeLatencyFrames);
            foreach (Stage s in Volatile.Read(ref stages))
            {
                if (s.Key is { } key) below = Math.Max(below, key.TreeLatencyFrames);
            }

            return LatencyFrames + below + OutputLatencyFrames;   // W62: the resampler before the output reads ahead of what is heard
        }
    }

    // the stage as it is heard now (the audio thread): a turn that waits is applied first; no allocation. runFloat: the run that reaches it holds floats
    private Stage Turned(Stage stage, bool runFloat)
    {
        Knob knob = stage.Turn;
        if (Volatile.Read(ref knob.Next) is not null && Interlocked.Exchange(ref knob.Next, null) is { } fresh)
        {
            if (stage.Effect is not IRetunableEffect twin || !twin.TryRetune(fresh))
            {
                Interlocked.Add(ref latencyChange, fresh.LatencyFrames - stage.Effect.LatencyFrames);
                // P1c: the old twin fades out beside the new one when both are heard at the same place (same latency, no key, 16-bit samples). A twin that
                // has a float path but runs on 16-bit samples here (a delay in a 16-bit song) fades too
                bool fade = fresh.LatencyFrames == stage.Effect.LatencyFrames && stage.Key is null && !RunsFloat(stage.Effect, runFloat) && !RunsFloat(fresh, runFloat);
                stage.Old = fade ? stage.Effect : null;
                stage.FadeLeft = fade ? fadeFrames : 0;
                stage.Effect = fresh;
            }
        }

        return stage;
    }

    // whether the render loop runs this twin on floats (the same test it makes)
    private static bool RunsFloat(IStreamingEffect effect, bool runFloat) => effect is IFloatStreamingEffect floating && floating.TakesFloat(runFloat);

    // a turn of a knob that waits for the audio thread
    private sealed class Knob
    {
        public IStreamingEffect? Next;
    }

    private sealed record Stage(string Block, IStreamingEffect Effect, BlockMeter Meter, FuseChainVoice? Key, FrameDelay? KeyDelay, FuseBranch? KeyAhead)
    {
        /// <summary>Gets a value indicating whether the key's samples are float bit patterns (<see cref="FloatBits"/>) rather than 16-bit steps.</summary>
        public bool KeyFloat { get; init; }

        public IStreamingEffect Effect { get; set; } = Effect;

        public Knob Turn { get; init; } = new();

        // P1c: the twin that fades out after a turn made the twin again, and the frames left
        public IStreamingEffect? Old { get; set; }

        public int FadeLeft { get; set; }
    }
}
