using Ample.Audio.Streaming;
using Ample.Language;

namespace Ample.Serendipity.Playback;

/// <summary>
/// A live chain on the output (J2): the take of the source plays through the streaming twins of the live blocks, buffer by buffer. A new set of effects (a knob moved, a
/// value dragged) is handed over as a whole array and taken at the next buffer; an effect of the same block keeps playing until then. Samples go through the engine's
/// integers at the song's rate, so a twin marked exact gives Build's samples; at another device rate one resampler after the last block converts the result (W62).
/// </summary>
public sealed partial class FuseChainVoice : IAudioVoice
{
    private IFuseInput input;   // set when the chain is made, and once more by LastUntil before it plays
    private readonly int channels;
    private readonly int[] ints;
    private readonly int[] outInts;
    private readonly int[] keyInts;
    private readonly float[] keyFloats;   // the key of a keyed float block: its 16-bit steps over 32768
    private readonly int[] fadeInts;   // P1c: the old twin's sound while a twin that was made again fades in
    private readonly int[] dryInts;   // what went into a block whose running counts are behind after a jump (LiveNotReady)
    private long jumps;   // counts the jumps (a seek on any thread, a lap on the playing thread): Stage.CleanAt is held against it
    private readonly int fadeFrames;   // 10 ms
    private readonly bool inputFloat;   // ample 2: the input gives float bit patterns (a float take, a float sum, a chain that ends in a float block)
    private readonly int[] meterInts;   // the 16-bit steps of a float run for the meters; empty when the chain never carries floats
    private bool givesFloat;   // the reader above asked for floats (GiveFloat)
    private Stage[] stages;
    private int playing = 1;
    private double load;
    private long latencyChange;   // a change of latency handed over by Replace (W9)
    private long pad;   // silence still to give after the latency went down (W9)
    private long behind;   // the frames its input gave and this chain did not: how far what comes out is behind the input's own place
    private long lapTo, lapSpan;   // where the input went at the end of its last lap, and how long that lap is; 0: it did not lap since the last seek
    private bool coming;   // a jump on the audio thread: the look-ahead fills within the budget of the warm-up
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
        dryInts = new int[maxFrames * channels];
        fadeFrames = Math.Max(64, input.SampleRate / 100);
        inputFloat = input.GiveFloat();
        meterInts = inputFloat || stages.Any(s => s.Effect is IFloatStreamingEffect f && f.TakesFloat(true)) ? new int[maxFrames * channels] : [];
        this.stages = WithKeyDelays([.. stages.Select(s => keys?.GetValueOrDefault(s.Block) is { } k
            ? MakeKeyed(s, k, workers)
            : new Stage(s.Block, s.Effect, s.Meter, null, null, null))], channels);
        cutFrames = (Branched as CutSource)?.TotalFrames ?? 0;
        ReadUnder();
    }

    // the frames of an effect that plays only its own bars of a sound (the lowest block of the chain): what rings on in it after them is not in its take, and not heard here
    private readonly long cutFrames;

    // where the sound under the chain ends when silence follows it, for an echo further on: the take of a block is as long as what it reads (an echo rings on for whole bars), so
    // what it still gives after that (a filter that rings on, the rest of a look-ahead) is not in the build
    private long SoundEnd => input switch
    {
        PlacedInput placed => placed.End,
        TailedInput tailed => tailed.TotalFrames - tailed.TailFrames,
        _ => LoopFrames is var lap and > 0 ? lap : long.MaxValue,   // as long as the lap: an echo that the build cuts there is over where the song goes round
    };

    // where the take of the last block ends when it is longer than what it reads: the silence after the sound is there for that, whatever type the block is. 0: as long as the sound
    private long LastEnd => input switch
    {
        TailedInput tailed => tailed.TotalFrames,
        PlacedInput placed => placed.RingsTo,
        _ => 0,
    };

    // a run ends where the own time of a block begins. A block behind a look-ahead gets frames of before its start first: in one run with those that follow, its curves began too early
    private int ToOwnStart(Stage[] now, long takeFrame, int frames)
    {
        long ahead = 0;   // the latency of the stages before, as in Pull
        foreach (Stage stage in now)
        {
            long own = PlacedAt + ahead;
            if (takeFrame >= 0 && takeFrame < own) frames = (int)Math.Min(frames, own - takeFrame);
            ahead += stage.Effect.LatencyFrames;
            // and where a block behind a look-ahead comes to the lap that the sound under it is in already: in the time of the take, as wrapTo is, so the
            // place of the chain is not in it. The same line as `takeFrame - ahead < wrapTo` in Pull
            long lap = wrapTo + ahead;
            if (wrapSpan > 0 && takeFrame >= 0 && takeFrame < lap) frames = (int)Math.Min(frames, lap - takeFrame);
        }

        return frames;
    }

    // the last time the sound under the chain went round: to which frame, and how many frames it went back (0: not since the last jump by hand). The audio thread
    private long wrapTo;
    private long wrapSpan;
    private bool byHand;   // the next run comes after a jump by hand, not after a lap

    // whether an effect that looks ahead has frames of a next lap in it, when it has given up to this frame
    private bool HoldsNextLap(Stage stage, long given) =>
        wrapSpan > 0 && stage.Effect.LatencyFrames > 0 && given <= wrapTo && given + stage.Effect.LatencyFrames > wrapTo;

    // silences the part of a run after the last frame a block has; from: the frame of its own time the run starts at
    private void EndCut(Span<int> s, int got, long last, long from)
    {
        long keep = last - from;
        if (keep < got) s[((int)Math.Max(0, keep) * channels)..].Clear();
    }

    private static Stage MakeKeyed((string Block, IStreamingEffect Effect, BlockMeter Meter) s, FuseChainVoice k, FuseWorkers? workers)
    {
        bool keyFloat = KeyGivesFloat(s.Effect, k);   // before the ring fills
        FuseBranch? ahead = FuseBranch.For(k, workers);
        if (ahead is null) k.PlaysBeside();   // the sound goes on beside its key, so a key that is read late stays in time only when it counts what it missed
        return new Stage(s.Block, s.Effect, s.Meter, k, null, ahead) { KeyFloat = keyFloat };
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

    /// <summary>Gets the sources and the live blocks of this chain and of every chain under it, as they are now (off the audio thread; it allocates).</summary>
    /// <returns>The blocks, each once.</returns>
    internal IReadOnlyList<string> AllBlocks()
    {
        HashSet<string> all = new(StringComparer.Ordinal);
        foreach (FuseChainVoice v in Everything())
        {
            if (v.SourceBlock is { } source) all.Add(source);
            foreach (Stage s in Volatile.Read(ref v.stages)) all.Add(s.Block);
        }

        return [.. all];
    }

    /// <summary>Whether a branch under this chain can still be replaced by another one (Pulse), with other blocks in it.</summary>
    /// <returns>True when one can.</returns>
    internal bool HoldsLater() => Everything().Any(v => ((v.input as PlacedInput)?.Inner ?? v.input) is SwapInput);

    // this chain and every chain under it, each once
    private List<FuseChainVoice> Everything()
    {
        List<FuseChainVoice> all = [];
        HashSet<FuseChainVoice> seen = [];
        void Walk(FuseChainVoice v)
        {
            if (!seen.Add(v)) return;
            all.Add(v);
            IReadOnlyList<FuseChainVoice> under = v.Branched?.Voices ?? (((v.input as PlacedInput)?.Inner ?? v.input) is SwapInput w ? [w.Current] : []);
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

    /// <summary>Gets how many frames the echoes of the chain ring on after what they read (<see cref="TimeLength.Echoes"/>): their takes end there, for the blocks behind them.
    /// Null: nobody said how long the takes of its blocks are, so nothing is cut (a block that rings and is not known as such would lose its sound without a word).</summary>
    public IReadOnlyDictionary<string, long>? Echoes { get; init; }

    // the frame of the chain's own time for its effects: a placed chain is silent before its place, and its effects see frame 0 there (a ring slot of a
    // negative frame does not exist), so they start at their place as the build's do
    private long Own(long frame) => PlacedAt > 0 ? Math.Max(0, frame - PlacedAt) : frame;

    // the live instrument at the bottom of this chain, also a placed one
    private InstrumentInput? Bottom => ((input as PlacedInput)?.Inner ?? input) as InstrumentInput;

    // the sum or the cut sound at the bottom of this chain, also a placed one: what walks the tree goes on through it
    private IBranched? Branched => ((input as PlacedInput)?.Inner ?? input) as IBranched;

    /// <summary>Gets whether the audio thread must never pull this chain itself: a tracker shares its player with other chains and saves states while it plays.</summary>
    internal bool WorkerOnly => Bottom is { Instrument.BlockType: "tracker" };

    /// <summary>Ends a walk of the instrument at the bottom to a far place (any thread, before the chain is retired).</summary>
    internal void LetGo() => Bottom?.LetGo();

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
            IReadOnlyList<FuseBranch?> rings = v.Branched?.Rings ?? [];
            IReadOnlyList<FuseChainVoice> under = v.Branched?.Voices ?? [];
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

    // a key plays beside the sound and cannot come back for frames
    private static int InTime(FuseBranch ring, Span<int> key, int frames)
    {
        ring.ReadInTime(key, frames);
        return frames;
    }

    /// <summary>What this chain gives is kept or counted: the rings under it wait for each other (<see cref="FuseBranch.KeepWhole"/>), also those of a branch that comes in later.</summary>
    internal void KeepWholeUnder()
    {
        List<FuseBranch> rings = [];
        Nearest(rings, [], whole: true);
        foreach (FuseBranch ring in rings) ring.KeepWhole();
    }

    // the rings that nobody but the thread that pulls this chain reads: not those under another ring, nor those of a branch that several places read
    private void ReadHere(HashSet<FuseBranch> rings)
    {
        IReadOnlyList<FuseBranch?> ahead = Branched?.Rings ?? [];
        IReadOnlyList<FuseChainVoice> under = Branched?.Voices ?? [];
        for (int i = 0; i < under.Count; i++)
        {
            if (i < ahead.Count && ahead[i] is { } ring) rings.Add(ring);
            else under[i].ReadHere(rings);
        }

        foreach (Stage s in Volatile.Read(ref stages))
        {
            if (s.KeyAhead is { } key) rings.Add(key);
            else s.Key?.ReadHere(rings);
        }
    }

    /// <summary>Finds what the thread that pulls this chain reads by itself: the rings nearest to it, not those under them, and the swaps before such a ring.</summary>
    /// <param name="rings">Gets the rings.</param>
    /// <param name="swaps">Gets the swaps, each with the branch it played when it was looked at.</param>
    /// <param name="whole">Whether each swap is told that its frames are kept, before its branch is read.</param>
    internal void Nearest(List<FuseBranch> rings, List<(SwapInput Swap, FuseChainVoice Plays)> swaps, bool whole = false)
    {
        IReadOnlyList<FuseBranch?> ahead = Branched?.Rings ?? [];
        IReadOnlyList<FuseChainVoice> under = Branched?.Voices ?? [];
        for (int i = 0; i < under.Count; i++)
        {
            if (i < ahead.Count && ahead[i] is { } ring) rings.Add(ring);
            else under[i].Nearest(rings, swaps, whole);
        }

        // a branch read in several places: another tap may pull it, so its rings are waited for, and its swaps are left to its own pulls
        if (SharedBranch.Under(this) is { } shared) shared.Branch.Nearest(rings, []);
        if ((input is PlacedInput placed ? placed.Inner : input) is SwapInput swap)
        {
            if (whole) swap.Whole = true;   // first: a pull after this leaves a branch that waits to the writer of the ring above
            FuseChainVoice plays = swap.Current;
            swaps.Add((swap, plays));
            plays.Nearest(rings, swaps, whole);
        }

        foreach (Stage s in Volatile.Read(ref stages))
        {
            if (s.KeyAhead is { } key) rings.Add(key);
            else s.Key?.Nearest(rings, swaps, whole);
        }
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
            IReadOnlyList<FuseBranch?> rings = v.Branched?.Rings ?? [];
            IReadOnlyList<FuseChainVoice> under = v.Branched?.Voices ?? [];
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
            IReadOnlyList<FuseChainVoice> under = v.Branched?.Voices ?? [];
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
            IReadOnlyList<FuseBranch?> rings = Branched?.Rings ?? [];
            IReadOnlyList<FuseChainVoice> under = Branched?.Voices ?? [];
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
        // only the rings this thread reads by itself: one under another ring is read by whoever fills that one, and a ring has one reader
        HashSet<FuseBranch> own = [];
        ReadHere(own);
        while (true)
        {
            // the deepest first; a ring above pulls from the rings under it, so another pass fills those again until a pass finds every ring full
            // (#2570: it was content with half, so with a late worker a ring was heard half empty after "full")
            bool full = true;
            for (int i = all.Count - 1; i >= 0; i--) full &= all[i].FillUp((int)Math.Max(1, timeoutMs - clock.ElapsedMilliseconds), own.Contains(all[i]));
            bool still = false;
            for (int i = 0; i < all.Count; i++) still |= !all[i].IsFull(own.Contains(all[i]));
            if (!full || !still) return full;
            if (clock.ElapsedMilliseconds >= timeoutMs) return false;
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
        if (input.Contiguous() <= 0 || (input is IBranched sums && !sums.Ready())) return false;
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

    private bool RenderOn(Span<float> interleaved, int frames)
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

    /// <summary>Gets the frame of the next sample that comes out of the chain, or -1 when it is not known: its input runs ahead of that by the look-ahead of its blocks.</summary>
    /// <remarks>What reads the chain (a sum with a fader that moves, an effect with a curve after that sum) asks this place, never that of the input.</remarks>
    /// <returns>The frame.</returns>
    public long NextFrame() => OutPlace().At;

    /// <summary>Gets how many frames come out of the chain in one run: up to the next chunk of its input, and never over the end of a lap.</summary>
    /// <returns>The frames.</returns>
    public int Contiguous() => (int)Math.Min(input.Contiguous(), OutPlace().Left);

    // where the next frame comes from, and how many follow it before the lap ends. The input may be in its next lap while the end of this one still comes out.
    private (long At, long Left) OutPlace()
    {
        long at = input.NextFrame();
        if (at < 0 || behind == 0) return (at, long.MaxValue);
        (long to, long span) = at < expected ? (at, expected - at) : (lapTo, lapSpan);
        long place = at - behind;
        if (span <= 0 || place >= to) return (Math.Max(0, place), long.MaxValue);
        place = InLap(place, to, span);
        return (place, to + span - place);
    }

    private static long InLap(long place, long to, long span) => to + ((((place - to) % span) + span) % span);

    /// <summary>The next frames of the chain as the engine's integers (the audio thread; a key voice is pulled this way by its keyed block).</summary>
    /// <param name="into">The samples, interleaved.</param>
    /// <param name="frames">How many frames are wanted.</param>
    /// <returns>The frames written; the rest is left as it was.</returns>
    internal int Pull(Span<int> into, int frames)
    {
        // a chain that is moved while this thread pulls it (a jump of its take, a branch at its place) wishes for its counts and asks nothing: no lock here
        bool outer = PlacesAhead.Quiet;
        PlacesAhead.Quiet = true;
        try
        {
            return PullQuiet(into, frames);
        }
        finally
        {
            PlacesAhead.Quiet = outer;
        }
    }

    private int PullQuiet(Span<int> into, int frames)
    {
        Interlocked.Exchange(ref seekedTo, -1);
        input.ReadyNow();
        int done = 0;
        Stage[] now = Volatile.Read(ref stages);
        warmBudget = (long)frames * Math.Max(1, WarmUpSpeed);
        long change = Interlocked.Exchange(ref latencyChange, 0);
        if (change > 0 && discard >= 0) discard += change;   // more latency: the new frames come later, so as many are dropped
        else if (change < 0) pad -= change;   // less latency: the gap is filled with silence, so what is heard does not jump
        if (priming && discard < 0) discard = Latency(now);
        if (underLeft && !priming)
        {
            if (!FillUnder(frames)) return 0;   // silence: a chain under this one still makes its look-ahead
            underLeft = false;
        }

        while (pad > 0 && done < frames)
        {
            int gap = (int)Math.Min(pad, frames - done);
            into.Slice(done * channels, gap * channels).Clear();
            pad -= gap;
            behind -= gap;
            done += gap;
        }

        while (done < frames)
        {
            // one run between chunk boundaries at a time: a loop or a seek jumps only there, so the take frame of the run is that of its first frame (W59)
            int n = Math.Min(Math.Min(frames - done, ints.Length / channels), Math.Max(1, input.Contiguous()));
            long takeFrame = input.NextFrame();
            if (OwnClock && takeFrame >= 0 && expected >= 0 && takeFrame != expected && Jumped(takeFrame, now)) break;   // a warm-up starts: silence for now
            if (!OwnClock && takeFrame >= 0 && takeFrame != expected) Interlocked.Increment(ref jumps);   // what is above a mixer is watched again too
            if (warmUntil >= 0 && takeFrame >= 0) n = (int)Math.Max(1, Math.Min(n, warmUntil - takeFrame));
            if (takeFrame >= 0 && takeFrame < expected && !byHand) (wrapTo, wrapSpan) = (takeFrame, expected - takeFrame);
            byHand = false;
            n = ToOwnStart(now, takeFrame, n);
            if (priming && warmUntil < 0) n = (int)Math.Max(1, Math.Min(n, discard));   // the rest of the look-ahead, nothing that is heard
            int got = input.Pull(ints.AsSpan(0, n * channels), n);
            if (got <= 0) break;
            if (behind > 0 && takeFrame >= 0 && takeFrame < expected)
            {
                Interlocked.Exchange(ref lapTo, takeFrame);
                Interlocked.Exchange(ref lapSpan, expected - takeFrame);
            }

            expected = takeFrame >= 0 ? takeFrame + got : -1;
            if (discard < 0) discard = Latency(now);
            // while the look-ahead fills nothing is heard: the place stays the one that will be heard first
            if (takeFrame >= 0 && warmUntil < 0 && discard < got) Interlocked.Exchange(ref lastFrame, takeFrame + got);
            Span<int> s = ints.AsSpan(0, got * channels);
            long ahead = 0;   // the latency of the stages before this one: their output is that much behind the take
            long end = takeFrame >= 0 && Echoes is not null ? SoundEnd : long.MaxValue;   // for as long as the takes of the blocks are as long as that sound
            bool isFloat = inputFloat;   // ample 2: the run holds float bit patterns (FloatBits) until a block that reads 16 bits reads it
            float peak = now.Length > 0 ? Peak(Steps(s, isFloat)) : 0;   // what goes into a stage is what came out of the one before it: measured once
            foreach (Stage held in now)
            {
                Stage stage = Turned(held, isFloat);
                float inPeak = peak;
                long began = System.Diagnostics.Stopwatch.GetTimestamp();
                // after a jump the running counts of a block can be behind (LiveNotReady): what went in is kept, to give it back when
                // the block ran on counts that are not the build's and its project says dry (the count itself knows what its project says)
                // (jumps is read before the block runs: a seek that lands while it runs is another number, so the block stays watched)
                long jump = Interlocked.Read(ref jumps);
                bool watched = held.CleanAt != jump || held.GlideLeft > 0, wasFloat = isFloat;
                // a chain that is pulled inside another one's block on this thread (a key) must not wipe what that one saw: kept, and given back
                (bool outerSeen, bool outerDry) = (PlacesAhead.NotReadySeen, PlacesAhead.NotReadyDry);
                (PlacesAhead.NotReadySeen, PlacesAhead.NotReadyDry) = (false, false);
                if (watched) s.CopyTo(dryInts.AsSpan(0, s.Length));

                if (stage.Effect is IFloatStreamingEffect floating && floating.TakesFloat(isFloat))
                {
                    // a block that reads floats in the build (a volume of ample 2, a master of a float mix): a 16-bit run becomes the floats the build decodes
                    if (!isFloat) FloatBits.Widen(s);
                    if (stage.Key is { } keyVoice && floating is IFloatKeyedStreamingEffect keyedFloat)
                    {
                        // the key plays the same frames beside it (16-bit steps from its chain), as the floats the build reads
                        Span<int> key = keyInts.AsSpan(0, got * channels);
                        int keyGot = stage.KeyAhead is { } ring ? InTime(ring, key, got) : keyVoice.Pull(key, got);
                        key[(Math.Max(0, keyGot) * channels)..].Clear();
                        stage.KeyDelay?.Process(key, got, (int)ahead);
                        Span<float> keys = keyFloats.AsSpan(0, got * channels);
                        if (stage.KeyFloat) FloatBits.As(key).CopyTo(keys);
                        else for (int k = 0; k < keys.Length; k++) keys[k] = key[k] / 32768f;
                        keyedFloat.ProcessFloat(FloatBits.As(s), keys, got, Math.Max(0, Own(takeFrame - ahead)));
                    }
                    else
                    {
                        floating.ProcessFloat(FloatBits.As(s), got, takeFrame >= ahead ? Own(takeFrame - ahead) : -1);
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

                held.Ran = true;

                (bool seen, bool sawDry) = (PlacesAhead.NotReadySeen, PlacesAhead.NotReadyDry);
                (PlacesAhead.NotReadySeen, PlacesAhead.NotReadyDry) = (outerSeen || seen, outerDry || sawDry);
                held.CleanAt = seen ? -1 : jump;   // its counts are there: from here it is the build again, until the next jump
                // the block ran (its other state stays warm) and is not heard; one that looks ahead would come out of line, so it is heard inexact, and so is
                // one whose counts fall behind where nobody watched: what went in was not kept
                bool dry = watched && sawDry && stage.Effect.LatencyFrames == 0;
                if (seen)
                {
                    Interlocked.Increment(ref notTheBuild);
                    if (dry)
                    {
                        dryInts.AsSpan(0, s.Length).CopyTo(s);
                        isFloat = wasFloat;
                    }
                }

                if (seen || held.GlideLeft > 0) GoOver(held, s, seen, dry, wasFloat, isFloat);
                ahead += stage.Effect.LatencyFrames;
                if (cutFrames > 0 && ReferenceEquals(held, now[0]) && takeFrame >= 0) EndCut(s, got, cutFrames, takeFrame - PlacedAt - ahead);
                if (stage.Key is not null) end = long.MaxValue;
                else if (end < long.MaxValue && EchoRing.Types.Contains(stage.Effect.BlockType)) end = Echoes!.TryGetValue(stage.Block, out long rings) ? end + rings : long.MaxValue;
                if (end < long.MaxValue && ReferenceEquals(held, now[^1])) end = Math.Max(end, LastEnd);
                if (end < long.MaxValue)
                {
                    long from = takeFrame - ahead;
                    if (wrapSpan > 0 && from < wrapTo) from += wrapSpan;   // behind a look-ahead: still the end of the lap before
                    EndCut(s, got, end, from);
                    if (from < end) stage.Over = false;
                    // What an echo still holds after its take is not heard in the next lap of the song either. In the run that gets to its end: when that is where the song goes round,
                    // no run comes after it. One that looks ahead itself has the start of the next lap in it by then, and keeps it.
                    if (from + got >= end && !stage.Over && Echoes!.ContainsKey(stage.Block) && !HoldsNextLap(stage, takeFrame + got - ahead))
                    {
                        stage.Effect.Reset();
                        stage.Over = true;
                    }
                }

                stage.Meter.Spent(System.Diagnostics.Stopwatch.GetTimestamp() - began, got);
                Span<int> heard = Steps(s, isFloat);
                peak = Peak(heard);
                stage.Meter.Set(inPeak, peak);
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
                    if (priming && discard <= 0) break;   // Prime: the warm-up is done, the place is heard when the voice plays
                }

                warmBudget -= got;
                if (warmBudget <= 0 && warmUntil >= 0) break;
                continue;
            }

            int drop = (int)Math.Min(discard, got);   // the first frames of a chain with a look-ahead are what came before the take: dropped, so the take plays from its start
            discard -= drop;
            behind += drop;
            if (discard == 0) coming = false;
            if (drop == got)
            {
                if (priming && discard <= 0) break;
                warmBudget -= got;
                if (coming && warmBudget <= 0) break;   // a long look-ahead after a jump: over more than one buffer, as the warm-up is
                continue;
            }

            s[(drop * channels)..].CopyTo(into[(done * channels)..]);
            done += got - drop;
        }

        return done;
    }

    // P1c: what a block gave while its counts were behind goes over into the build in 10 ms, without a step; after them it is the build, bit for bit. What went
    // in is there beside it (dry); an inexact count is gone the moment the right one is there, so only the step it leaves is taken out there
    private void GoOver(Stage held, Span<int> s, bool seen, bool dry, bool wasFloat, bool isFloat)
    {
        if (seen)
        {
            (held.GlideLeft, held.GlideDry) = (fadeFrames, dry);
            for (int c = 0; c < channels; c++) held.Glide[c] = Value(s[s.Length - channels + c], isFloat);
            held.GlideStarts = true;
            return;
        }

        if (held.GlideStarts)
        {
            for (int c = 0; c < channels; c++) held.Glide[c] -= Value(s[c], isFloat);   // the step
            held.GlideStarts = false;
        }

        int run = Math.Min(held.GlideLeft, s.Length / channels);
        for (int f = 0; f < run; f++)
        {
            double old = (held.GlideLeft - f) / (fadeFrames + 1.0);
            for (int c = 0; c < channels; c++)
            {
                int i = (f * channels) + c;
                double now = Value(s[i], isFloat), more = held.GlideDry ? Value(dryInts[i], wasFloat) - now : held.Glide[c];
                s[i] = isFloat ? BitConverter.SingleToInt32Bits((float)((now + (more * old)) / 32768.0)) : (int)Math.Round(now + (more * old));
            }
        }

        held.GlideLeft -= run;
    }

    // a sample on the 16-bit scale
    private static double Value(int sample, bool isFloat) => isFloat ? BitConverter.Int32BitsToSingle(sample) * 32768.0 : sample;

    private long notTheBuild;

    /// <summary>
    /// Gets how many pieces a block of this chain gave that are not the build's, because its running counts were behind (<see cref="LiveNotReady"/>):
    /// who keeps what the chain gave (<see cref="PagedChain"/>) sees here that it is to be made again.
    /// </summary>
    public long NotTheBuild => Interlocked.Read(ref notTheBuild);

    private long warmBudget;

    // whether a jump of the input's frame is a seek: only a take counts its own frames that way. A live sum reads the frame of its first input, which runs
    // ahead of the sum by that input's look-ahead (the voices under it see the jump); a live instrument only laps (it reports 0 for the first frame of a
    // lap since Z57) and is never sought on the audio thread (its seek plays up to the place, too slow there)
    private bool OwnClock => PlainTake is not null;

    // the take the chain reads itself: a take input, also one with a tail of silence after it (Z99)
    private TakeInput? PlainTake => input as TakeInput ?? (input as TailedInput)?.Inner;

    /// <summary>
    /// A sum or a keyed block pulls this chain itself, with others beside it, and never waits for it: a take without effects counts the frames it misses, or it stays behind the others until the next
    /// jump. Not for one with effects: a look-ahead has to be filled with what the take really holds. Before it plays.
    /// </summary>
    internal void PlaysBeside()
    {
        IFuseInput bottom = (input as PlacedInput)?.Inner ?? input;
        if (StageCount == 0 && (bottom as TakeInput ?? (bottom as TailedInput)?.Inner) is { } bare) bare.Beside = true;
    }

    // how long a warm-up waits at most for the takes this chain pulls itself, after a jump; a disk that is later makes them come in while it plays
    private const int TakePatienceMs = 250, TakePieces = 4;

    // After a jump the ring of a take is full of the old place, and it is read again only once a reader drops that. Without a warm-up nothing did before the first buffer, which
    // was then silent. Before the chain is on the output only, on the calling thread
    private bool TakesRead(int patienceMs)
    {
        List<TakeStream> takes = [];
        PulledTakes(takes);
        System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
        while (true)
        {
            bool all = true;
            foreach (TakeStream take in takes) all &= take.IsReadAhead(TakePieces);   // each one is asked: asking drops its old pieces
            if (all) return true;
            if (clock.ElapsedMilliseconds >= patienceMs) return false;
            TakeFeeder.Shared.Wake();
            Thread.Sleep(1);
        }
    }

    // the takes this chain pulls itself, also under its sums and keys: not those under a ring, whose worker is their one reader
    private void PulledTakes(List<TakeStream> into)
    {
        IFuseInput bottom = (input as PlacedInput)?.Inner ?? input;
        if ((bottom as TakeInput ?? (bottom as TailedInput)?.Inner)?.FirstTake is { } take) into.Add(take);
        if (bottom is SwapInput swap) swap.Current.PulledTakes(into);
        if (Branched is { } sum)
        {
            for (int k = 0; k < sum.Voices.Count; k++)
            {
                if (sum.Rings[k] is null) sum.Voices[k].PulledTakes(into);
            }
        }

        foreach (Stage s in Volatile.Read(ref stages))
        {
            if (s.KeyAhead is null) s.Key?.PulledTakes(into);
        }
    }

    private bool priming;

    /// <summary>
    /// Moves the chain to a take frame before it plays and warms its state up there (W66): it runs from up to <see cref="WarmUpFrames"/> before the frame,
    /// unheard, on the calling thread (not the audio thread), so the first buffer that is heard is already warm. Call it before the voice is on the output.
    /// </summary>
    /// <param name="frame">The take frame.</param>
    /// <param name="timeoutMs">How long to wait for the takes to read ahead.</param>
    /// <param name="takesMs">How long to wait at the end for the takes this chain pulls itself: a caller that has a line to make gives less than it leaves before it.</param>
    /// <returns>
    /// False when the takes did not give the frames in time. When the warm-up was not done the chain starts at the frame, cold; when only the look-ahead was not full it is
    /// warm. In both cases the rest of the look-ahead is made while it plays, a bounded part in each buffer: silence until then, and the place stands still.
    /// </returns>
    public bool Prime(long frame, int timeoutMs = 3000, int takesMs = TakePatienceMs)
    {
        ForgetSeek();
        // Z67: the song frame goes down to every input (each takes it modulo its own loop); this voice counts in the loop of its first input, and the warm-up
        // does not reach back over the start of that loop
        bool was = FuseWorkers.BeginWait(timeoutMs);   // W10: off the audio thread a ring is waited for, so the warm-up hears every branch
        try
        {
            bool warm = PrimeAt(frame, timeoutMs);
            FuseChainHost.Trace?.Invoke("prime: warm " + (warm ? "done" : "timed out"));
            bool filled = FillAhead(Math.Max(timeoutMs, FuseBranch.BackgroundMs * 3));   // a deeper ring (the start buffer) gets the time to fill
            FuseChainHost.Trace?.Invoke("prime: filled " + filled);
            bool read = TakesRead(Math.Min(timeoutMs, takesMs));
            FuseChainHost.Trace?.Invoke("prime: takes " + (read ? "read" : "late"));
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
        bool under = !LooksAheadUnder();   // whether the chains this one pulls itself have their look-ahead
        if (back <= 0 && LatencyFrames == 0 && under) return true;
        expected = here - back;
        warmUntil = back > 0 ? here : -1;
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
            // also the look-ahead of the chain, so the first buffer that is heard does not have to make up to seconds of sound at once
            while ((!under || warmUntil >= 0 || (discard != 0 && LatencyFrames > 0)) && clock.ElapsedMilliseconds < timeoutMs && all.ElapsedMilliseconds < SeekPatienceMs)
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

                if (!under)
                {
                    under = FillUnder(4096);
                    continue;   // the clock is asked again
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
            Interlocked.Exchange(ref lastFrame, here + LatencyFrames);
            // the time was up between the warm-up and the end of the look-ahead: what is there stays, the audio thread does the rest within its budget
            coming = discard != 0 && LatencyFrames > 0;
            underLeft = !under;
            return !coming && under;
        }

        warmUntil = -1;
        SeekTo(frame);
        coming = LatencyFrames > 0;   // cold, and its look-ahead still has to be made: not all of it in one buffer
        underLeft = LooksAheadUnder();
        return false;
    }

    private bool underLeft;   // a chain that this one pulls itself still has to make its look-ahead: a part in each buffer, before anything here moves
    private long stalled;   // the frames asked for while such a chain gave nothing

    // whether a chain that this one pulls itself (not one a worker plays ahead) reads ahead. No allocation: a jump asks it on the audio thread
    private bool LooksAheadUnder()
    {
        if (Branched is (MixSource or SendSource or AheadInput) and { } sum)
        {
            for (int k = 0; k < sum.Voices.Count; k++)
            {
                if (sum.Rings[k] is null && Reads(sum.Voices[k])) return true;
            }
        }

        if (input is SwapInput swap && Reads(swap.Current)) return true;
        foreach (Stage s in Volatile.Read(ref stages))
        {
            if (s.KeyAhead is null && s.Key is { } key && Reads(key)) return true;
        }

        return false;

        static bool Reads(FuseChainVoice v) => v.LatencyFrames > 0 || v.LooksAheadUnder();
    }

    // makes a part of the look-ahead of those chains, the lowest first. Each drops only what is never heard, so all of them stay at the same place. True when it is there
    private bool FillUnder(int frames)
    {
        bool done = true;
        if (Branched is (MixSource or SendSource or AheadInput) and { } sum)
        {
            for (int k = 0; k < sum.Voices.Count; k++)
            {
                if (sum.Rings[k] is null) done &= sum.Voices[k].FillOwn(frames);
            }
        }

        if (input is SwapInput swap) done &= swap.Current.FillOwn(frames);
        foreach (Stage s in Volatile.Read(ref stages))
        {
            if (s.KeyAhead is null && s.Key is { } key) done &= key.FillOwn(frames);
        }

        return done;
    }

    private bool FillOwn(int frames)
    {
        if (!FillUnder(frames)) return false;
        if (discard == 0 || pad > 0 || LatencyFrames == 0) return true;
        long before = discard;
        if (Ready())
        {
            priming = coming = true;
            try
            {
                Pull([], frames);
            }
            finally
            {
                priming = coming = false;
            }
        }

        // one that gives nothing (its take is gone) does not keep the others silent for ever
        stalled = discard == before ? stalled + frames : 0;
        return discard == 0 || stalled > 2L * input.SampleRate;
    }

    // a jump of the take (W66). To the start of the loop (the whole take, or a loop that starts in the song: Z60) the chain rings on into the next lap. To another place every effect
    // starts empty; a voice under another one stops there (the frames keep their count, so the branches of a mix stay in line, and the voice above warms
    // them up through its pulls); a voice that warms up goes back up to WarmUpFrames before the place and runs from there unheard. True when that seek was
    // asked (the rest of this buffer is silence).
    private bool Jumped(long to, Stage[] now)
    {
        warmUntil = -1;
        Interlocked.Increment(ref jumps);   // every block is watched again, also at the start of a loop that starts late in the song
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
            stage.Ran = false;
            stage.GlideLeft = 0;
            stage.Old = null;
        }

        long back = Math.Min(WarmUpFrames, to);
        if (back <= 0) return false;
        warmUntil = to;
        expected = to - back;
        SeekTo(to - back);   // also empties the effects and lets the look-ahead fill again
        coming = true;
        underLeft = LooksAheadUnder();
        Interlocked.Exchange(ref lastFrame, to + LatencyFrames);   // the place that will be heard
        return true;
    }

    /// <summary>Gets the take frame that is heard now (the frame pulled last, less the latency).</summary>
    /// <remarks>The resampler before the output (W62) reads ahead too, so its look-ahead comes off as well.</remarks>
    public long Position
    {
        get
        {
            long at = Interlocked.Read(ref lastFrame) - LatencyFrames - OutputLatencyFrames, span = Interlocked.Read(ref lapSpan), to = Interlocked.Read(ref lapTo);
            return span > 0 && at < to ? InLap(at, to, span) : Math.Max(0, at);   // the end of a lap is heard while the chain reads the next one
        }
    }

    /// <summary>
    /// Asks for the places of the running counts at the start of the loop, when the loop starts later than the song: the first lap jumps there on
    /// the playing thread, which asks nothing itself. For this chain and every one under it. Called when the chain is made to play; not for the audio thread.
    /// </summary>
    public void AskLap()
    {
        foreach (long lap in Tree().Where(v => v.input.LapStart > 0).Select(v => v.Own(v.input.LapStart)).Distinct()) PlacesAhead.AskAll(lap);
    }

    /// <summary>Moves the chain to a take frame before it plays (the UI thread, W13): the input seeks, the effects and the keys start again from there.</summary>
    /// <param name="frame">The take frame.</param>
    public void SeekTo(long frame)
    {
        // already there: put there ahead of time, nothing pulled or changed since
        if (frame >= 0 && Interlocked.Read(ref seekedTo) == frame && ReferenceEquals(Volatile.Read(ref seekedSource), SourceNow())) return;
        ForgetSeek();   // a seek that throws half way is at no place: the next one to the place of before has work to do
        input.SeekTo(frame);
        if (frame >= 0) PlacesAhead.AskAll(Own(frame));   // P1c of the audio review: the places of the running counts are asked when the jump is set
        if (input.LapStart > 0) PlacesAhead.AskAll(Own(input.LapStart));
        Interlocked.Increment(ref jumps);
        foreach (Stage s in Volatile.Read(ref stages))
        {
            if (s.Effect is IPlaceAwareEffect placed) placed.SetPlace(frame);
            s.Effect.Reset();
            s.KeyDelay?.Clear();
            s.FadeLeft = 0;
            s.Ran = false;
            s.GlideLeft = 0;
            s.Old = null;
            if (s.KeyAhead is { } ring) ring.SeekTo(frame);   // W10: the worker moves the key; the audio thread does not wait for it
            else s.Key?.SeekTo(frame);
        }

        discard = -1;
        pad = 0;
        behind = 0;
        Interlocked.Exchange(ref lapSpan, 0);
        wrapSpan = 0;
        byHand = true;
        coming = false;
        underLeft = false;
        stalled = 0;
        resampler?.Reset();   // W62: the history of the old place is not heard at the new one
        Interlocked.Exchange(ref lastFrame, Loop(frame) + LatencyFrames);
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
            _ when Branched is { } sum => sum.Voices,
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

    /// <summary>Gets the length of the loop the chain plays (the take's length; a live instrument's; the longest of a sum's inputs), for a recording (Z46).</summary>
    public long LoopFrames => input switch
    {
        TakeInput t => t.FirstTake?.LengthFrames ?? 0,
        TailedInput t => t.TotalFrames,   // Z99: the lap is the target's length, its tail included
        InstrumentInput i => i.Instrument.LengthFrames,
        MixSource m => m.LoopFrames,   // the target's length when it rings on past the sum (the master's tail)
        SendSource s => LongestLap(s.Voices),
        AheadInput a => a.Voices[0].LoopFrames,
        PlacedInput p => p.Lap,   // the song's
        JoinSource j => j.TotalFrames,   // every part and the gaps: longer than the song
        CutSource c => c.TotalFrames,
        TimeSource t => t.TotalFrames,
        _ => 0,
    };

    /// <summary>
    /// Lets a chain that is shorter than the sum it goes into be silent after its end, until the sum begins again. Called before the chain is in a ring or plays.
    /// </summary>
    /// <param name="lap">The frames of the longest input of the sum.</param>
    internal void LastUntil(long lap)
    {
        if (LoopFrames is not (var own and > 0) || own >= lap) return;
        if (input is MixSource sum) sum.RingOn(lap);
        else if (input is PlacedInput placed) input = placed.Until(lap);
        else if (input is TakeInput or TailedInput or InstrumentInput or CutSource or TimeSource) input = new PlacedInput(input, 0, own, lap);
    }

    /// <summary>
    /// The lap of a sum: the longest of its inputs. A short sound does not set the length of the song, whichever input it is on. A plain loop: a jump asks for it on
    /// the audio thread.
    /// </summary>
    /// <param name="voices">The chains of the inputs.</param>
    /// <returns>The frames, 0 when no input knows its lap.</returns>
    internal static long LongestLap(IReadOnlyList<FuseChainVoice> voices)
    {
        long most = 0;
        for (int k = 0; k < voices.Count; k++) most = Math.Max(most, voices[k].LoopFrames);
        return most;
    }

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
            int heard = stage.KeyAhead is { } ring ? InTime(ring, key, got) : keyVoice.Pull(key, got);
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

    private static float Peak(Span<int> s) => Math.Min(1f, LineSum.Peak(s));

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
            IReadOnlyList<FuseChainVoice> under = Branched?.Voices ?? [];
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
            if (stage.Effect is IRetunableEffect twin && twin.TryRetune(fresh))
            {
                // Before its first frame there is no sound the value could go over from: a branch that comes in began at its old level. A plugin takes its parameters itself
                if (!stage.Ran && twin is not ILiveParameters) twin.Reset();
            }
            else
            {
                Interlocked.Add(ref latencyChange, fresh.LatencyFrames - stage.Effect.LatencyFrames);
                // P1c: the old twin fades out beside the new one when both are heard at the same place (same latency, no key, 16-bit samples). A twin that
                // has a float path but runs on 16-bit samples here (a delay in a 16-bit song) fades too
                bool fade = stage.Ran && fresh.LatencyFrames == stage.Effect.LatencyFrames && stage.Key is null && !RunsFloat(stage.Effect, runFloat) && !RunsFloat(fresh, runFloat);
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

        // whether it gave a frame since it was made or moved
        public bool Ran { get; set; }

        // the jump (FuseChainVoice.jumps) at which its running counts were seen to be there; another number: they are looked at again
        // (LiveNotReady). Written by the playing thread only: a seek on another thread raises the number of the voice, never this
        public long CleanAt { get; set; } = -1;

        // P1c: the frames left of the way from what it gave while its counts were behind to the build (GoOver), and what it goes over from
        public int GlideLeft { get; set; }

        public bool GlideDry { get; set; }

        public bool GlideStarts { get; set; }

        public double[] Glide { get; } = new double[2];

        // whether the take of this echo is over in this lap, and what it held is gone
        public bool Over { get; set; }
    }
}
