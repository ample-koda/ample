using System.Collections;
using System.Collections.Concurrent;
using Ample.Audio.Streaming;

namespace Ample.Engine.Segments;

/// <summary>
/// A table that works each value out once, also when several threads ask at once (plan/pulse/parallel-planner.md 1.2). The thread that gets the key's gate works the value out,
/// the others wait on the gate and then find it. A failure is never kept: a cancelled or refused computation leaves the slot empty, so the next caller (with its own token and
/// its own wish to be refused) works it out again, exactly as the planner did before the table was shared. A waiter looks at <c>poll</c> every few milliseconds, so a
/// request that became obsolete does not queue behind a long computation.
/// </summary>
/// <typeparam name="TKey">The key.</typeparam>
/// <typeparam name="TValue">The value.</typeparam>
internal sealed class Memo<TKey, TValue>(IEqualityComparer<TKey>? comparer = null)
    where TKey : notnull
{
    private sealed class Box(TValue value)
    {
        public TValue Value { get; } = value;
    }

    private sealed class Slot
    {
        public object Gate { get; } = new();   // guards: the computation of this one key

        public volatile Box? Done;
    }

    private readonly ConcurrentDictionary<TKey, Slot> slots = new(comparer ?? EqualityComparer<TKey>.Default);

    /// <summary>Gets how many values are held.</summary>
    public int Count => slots.Count(s => s.Value.Done is not null);

    /// <summary>Gets whether a key's value is worked out (asking does not wait for one being worked out).</summary>
    /// <param name="key">The key.</param>
    /// <returns>True when held.</returns>
    public bool Has(TKey key) => slots.TryGetValue(key, out Slot? slot) && slot.Done is not null;

    /// <summary>Gets the value of a key, working it out once.</summary>
    /// <param name="key">The key.</param>
    /// <param name="compute">Works the value out; runs under the key's gate, on one thread at a time.</param>
    /// <param name="poll">Called while waiting for the gate (it throws when the caller does not want to wait any more).</param>
    /// <param name="valid">When given, a held value that it refuses is worked out again and replaces the held one.</param>
    /// <returns>The value.</returns>
    public TValue GetOrCompute(TKey key, Func<TValue> compute, Action? poll = null, Func<TValue, bool>? valid = null)
    {
        Slot slot = slots.GetOrAdd(key, static _ => new Slot());
        if (slot.Done is { } held && (valid is null || valid(held.Value))) return held.Value;
        if (poll is null) Monitor.Enter(slot.Gate);
        else
        {
            while (!Monitor.TryEnter(slot.Gate, 5)) poll();
        }

        try
        {
            if (slot.Done is { } again && (valid is null || valid(again.Value))) return again.Value;
            TValue value = compute();
            slot.Done = new Box(value);
            return value;
        }
        finally
        {
            Monitor.Exit(slot.Gate);
        }
    }

    /// <summary>Gets a value that was worked out already.</summary>
    /// <param name="key">The key.</param>
    /// <param name="value">The value.</param>
    /// <returns>True when held.</returns>
    public bool TryGet(TKey key, out TValue value)
    {
        if (slots.TryGetValue(key, out Slot? slot) && slot.Done is { } box)
        {
            value = box.Value;
            return true;
        }

        value = default!;
        return false;
    }
}

/// <summary>
/// One block's chain of hashes (the state at every bar line, or the key chain of a block that saves no state): append-only and published by count. A bar that is finished is read
/// without a lock; the one thread that holds <see cref="Gate"/> adds the next bar, so a chain moves one bar at a time and two requests for the same block never both work out the
/// same bar. The lock order is the song's: a chain's gate is held while the bars of blocks UPSTREAM of it are asked for, never the other way (parallel-planner.md 2.4).
/// </summary>
internal sealed class HashChain
{
    private string[] items = new string[16];
    private int count;

    /// <summary>Gets the gate of the block's chain; guards: <see cref="Append"/> and every step that works out the next bar.</summary>
    public object Gate { get; } = new();

    /// <summary>Gets how many hashes are published.</summary>
    public int Count => Volatile.Read(ref count);

    /// <summary>Gets a published hash (the index must be below a <see cref="Count"/> read before).</summary>
    /// <param name="index">The bar.</param>
    public string this[int index] => Volatile.Read(ref items)[index];

    /// <summary>Adds the next hash; the caller holds <see cref="Gate"/>.</summary>
    /// <param name="hash">The hash.</param>
    public void Append(string hash)
    {
        int n = count;
        string[] now = items;
        if (n == now.Length)
        {
            string[] bigger = new string[n * 2];
            Array.Copy(now, bigger, n);
            Volatile.Write(ref items, bigger);
            now = bigger;
        }

        now[n] = hash;
        Volatile.Write(ref count, n + 1);
    }

    /// <summary>Puts a hash that is known to be right in place of one that was published; the caller holds <see cref="Gate"/> (a repair of a chain that came from disk).</summary>
    /// <param name="index">The bar (below <see cref="Count"/>).</param>
    /// <param name="hash">The hash.</param>
    public void Replace(int index, string hash) => Volatile.Read(ref items)[index] = hash;

    /// <summary>Drops the hashes from <paramref name="newCount"/> on; the caller holds <see cref="Gate"/>.</summary>
    /// <param name="newCount">How many stay.</param>
    public void Truncate(int newCount)
    {
        if (newCount < count) Volatile.Write(ref count, newCount);
    }
}

/// <summary>A list that many threads may add to and read (a statistic of the planner that a test lists): reads see a copy.</summary>
/// <typeparam name="T">The item.</typeparam>
public sealed class SafeList<T> : IReadOnlyList<T>
{
    private readonly object sync = new();
    private readonly List<T> items = [];

    /// <inheritdoc/>
    public int Count
    {
        get
        {
            lock (sync) return items.Count;
        }
    }

    /// <inheritdoc/>
    public T this[int index]
    {
        get
        {
            lock (sync) return items[index];
        }
    }

    internal void Add(T item)
    {
        lock (sync) items.Add(item);
    }

    /// <inheritdoc/>
    public IEnumerator<T> GetEnumerator()
    {
        T[] copy;
        lock (sync) copy = [.. items];
        return ((IEnumerable<T>)copy).GetEnumerator();
    }

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

/// <summary>
/// The statistics of a planner and all its fronts: how much was made, restored, rendered. Every number goes up with an <see cref="Interlocked"/> add and is read with a volatile
/// read. Nothing here decides anything: what a request needs to know about itself (exact or not, what it cost) is in its <see cref="PlanContext"/>.
/// </summary>
internal sealed class PlannerStats
{
    private long restored, approximate, effectsApproximate, effectsRestored, instrumentFrames, effectFrames, instrumentTicks, effectTicks;
    private long keyEvaluations, coarsenedGroups, convolutionWarmups, followRuns, walkedBars, diskTransitions, diskStates, chainRepairs, diskFacts, warmTasks;
    private long vocoderFilteredFrames, vocoderFilterTicks, vocoderReplayedFrames, vocoderReplayTicks;

    public ConcurrentDictionary<string, int> Computed { get; } = new(StringComparer.Ordinal);

    public SafeList<(string Block, int Bar)> AdvancedBars { get; } = new();

    public SafeList<(string Block, int Bar)> MadeSegments { get; } = new();

    public SafeList<int> VocoderSegmentsMade { get; } = new();

    public int Restored => (int)Volatile.Read(ref restored);

    public int Approximate => (int)Volatile.Read(ref approximate);

    public int EffectsApproximate => (int)Volatile.Read(ref effectsApproximate);

    public int EffectsRestored => (int)Volatile.Read(ref effectsRestored);

    public long InstrumentFrames => Volatile.Read(ref instrumentFrames);

    public long EffectFrames => Volatile.Read(ref effectFrames);

    public TimeSpan InstrumentTime => TimeSpan.FromTicks(Volatile.Read(ref instrumentTicks));

    public TimeSpan EffectTime => TimeSpan.FromTicks(Volatile.Read(ref effectTicks));

    public int KeyEvaluations => (int)Volatile.Read(ref keyEvaluations);

    public int CoarsenedGroups => (int)Volatile.Read(ref coarsenedGroups);

    public int ConvolutionWarmups => (int)Volatile.Read(ref convolutionWarmups);

    public int FollowRuns => (int)Volatile.Read(ref followRuns);

    public int WalkedBars => (int)Volatile.Read(ref walkedBars);

    public int DiskTransitions => (int)Volatile.Read(ref diskTransitions);

    public int DiskStates => (int)Volatile.Read(ref diskStates);

    public int DiskFacts => (int)Volatile.Read(ref diskFacts);

    public void AddDiskFact() => Interlocked.Increment(ref diskFacts);

    public int ChainRepairs => (int)Volatile.Read(ref chainRepairs);

    public void AddChainRepair() => Interlocked.Increment(ref chainRepairs);

    public int WarmTasks => (int)Volatile.Read(ref warmTasks);

    public long VocoderFilteredFrames => Volatile.Read(ref vocoderFilteredFrames);

    public TimeSpan VocoderFilterTime => TimeSpan.FromTicks(Volatile.Read(ref vocoderFilterTicks));

    public long VocoderReplayedFrames => Volatile.Read(ref vocoderReplayedFrames);

    public TimeSpan VocoderReplayTime => TimeSpan.FromTicks(Volatile.Read(ref vocoderReplayTicks));

    public void AddRestored() => Interlocked.Increment(ref restored);

    public void AddApproximate() => Interlocked.Increment(ref approximate);

    public void AddEffectsApproximate() => Interlocked.Increment(ref effectsApproximate);

    public void AddEffectsRestored() => Interlocked.Increment(ref effectsRestored);

    public void AddInstrument(long frames, TimeSpan time)
    {
        Interlocked.Add(ref instrumentFrames, frames);
        Interlocked.Add(ref instrumentTicks, time.Ticks);
    }

    public void AddEffect(long frames, TimeSpan time)
    {
        Interlocked.Add(ref effectFrames, frames);
        Interlocked.Add(ref effectTicks, time.Ticks);
    }

    // a test helper that measures by hand sets the totals (PlannerMeasurement); nothing in the planner does
    public void SetInstrumentFrames(long value) => Interlocked.Exchange(ref instrumentFrames, value);

    public void SetEffectFrames(long value) => Interlocked.Exchange(ref effectFrames, value);

    public void SetInstrumentTime(TimeSpan value) => Interlocked.Exchange(ref instrumentTicks, value.Ticks);

    public void SetEffectTime(TimeSpan value) => Interlocked.Exchange(ref effectTicks, value.Ticks);

    public void AddKeyEvaluation() => Interlocked.Increment(ref keyEvaluations);

    public void AddCoarsenedGroup() => Interlocked.Increment(ref coarsenedGroups);

    public void AddConvolutionWarmup() => Interlocked.Increment(ref convolutionWarmups);

    public void AddFollowRun() => Interlocked.Increment(ref followRuns);

    public void AddWalkedBar() => Interlocked.Increment(ref walkedBars);

    public void AddDiskTransition() => Interlocked.Increment(ref diskTransitions);

    public void AddDiskState() => Interlocked.Increment(ref diskStates);

    public void AddWarm(int tasks) => Interlocked.Add(ref warmTasks, tasks);

    public void AddVocoderFiltered(long frames, TimeSpan time)
    {
        Interlocked.Add(ref vocoderFilteredFrames, frames);
        Interlocked.Add(ref vocoderFilterTicks, time.Ticks);
    }

    public void AddVocoderReplayed(long frames, TimeSpan time)
    {
        Interlocked.Add(ref vocoderReplayedFrames, frames);
        Interlocked.Add(ref vocoderReplayTicks, time.Ticks);
    }
}

/// <summary>
/// Everything one request asks of the planner and nothing that outlives it: whom it works for (token, obsolete), whether it is the background walk, how deep it is in the
/// recursion and what the fan-out blocks made so far within it, and the two numbers that decide what is stored: how many of its warm-ups were approximate (an exact result is
/// stored, an approximate one is not) and how many frames it computed (the eviction cost of the segment it makes). They used to be the differences of counters that lived on the
/// planner, so two requests at the same time would have read each other's. One context belongs to one request on one thread (plan/pulse/parallel-planner.md D1).
/// </summary>
/// <summary>A follow measured by another planner: the key it was measured under (<see cref="SegmentPlanner.FollowKey"/>) and its two outputs.</summary>
/// <param name="Key">The key.</param>
/// <param name="Level">The level, encoded.</param>
/// <param name="Gate">The gate, encoded.</param>
internal sealed record GivenFollow(string Key, byte[] Level, byte[] Gate);

internal sealed class PlanContext(Func<bool>? obsolete = null, bool walking = false, CancellationToken token = default)
{
    /// <summary>Gets the caller's token.</summary>
    public CancellationToken Token { get; } = token;

    /// <summary>Gets the function that turns true when nobody waits for the answer any more.</summary>
    public Func<bool>? Obsolete { get; } = obsolete;

    /// <summary>Gets a value indicating whether this is the background walk: what it asks for is not a place somebody waits for (the playhead stays where it is).</summary>
    public bool Walking { get; } = walking;

    /// <summary>Gets or sets the run of an Adaptive Live request (SegmentPlanner.Adaptive.cs), or null for an exact one: it decides that nothing of this request is stored or kept.</summary>
    public AdaptiveRun? Adaptive { get; init; }

    /// <summary>Gets a value indicating whether this request stays on its own thread (a follow measured behind a song that plays): its input is not streamed over a thread per block.</summary>
    public bool OneThread { get; init; }

    /// <summary>Gets or sets how deep this request is in <c>Compute</c> (the fan-out memo lives for the top-level one).</summary>
    public int Depth { get; set; }

    /// <summary>Gets the ranges the fan-out blocks made within this request.</summary>
    public Dictionary<(string Name, long A, long B), short[][]> FanMemo { get; } = [];

    /// <summary>Gets or sets how many instrument ranges of this request started from a warm-up.</summary>
    public int Approximate { get; set; }

    /// <summary>Gets or sets how many effect ranges of this request started from a warm-up.</summary>
    public int EffectsApproximate { get; set; }

    /// <summary>Gets or sets the instrument frames this request computed.</summary>
    public long InstrumentFrames { get; set; }

    /// <summary>Gets or sets the effect frames this request computed.</summary>
    public long EffectFrames { get; set; }

    /// <summary>Gets the frames this request computed (instrument and effect).</summary>
    public long Frames => InstrumentFrames + EffectFrames;

    /// <summary>Gets how many warm-ups of this request were approximate.</summary>
    public int Approximations => Approximate + EffectsApproximate;

    /// <summary>The one check of every chunk loop and of every bar of a state pass: the caller's token, and whether the work has become obsolete (a seek moved the place).</summary>
    public void Check()
    {
        Token.ThrowIfCancellationRequested();
        if (Obsolete is not null && Obsolete()) throw new OperationCanceledException("the work is obsolete: nothing waits for it any more");
    }

    /// <summary>Takes a gate, looking at <see cref="Check"/> while it waits (a request that became obsolete does not queue behind another one's bar).</summary>
    /// <param name="gate">The object to lock.</param>
    public void Enter(object gate)
    {
        while (!Monitor.TryEnter(gate, 5)) Check();
    }
}

/// <summary>
/// What every front of one planner shares: the tables that are pure functions of the song (each worked out once), the chains of hashes of the blocks, the statistics, the twins'
/// dry-pass measures, and the progress of the background walk. It is made with the first <see cref="SegmentPlanner"/> and handed to every <see cref="SegmentPlanner.Fork"/>.
/// Classification of everything the planner holds is in the pull request that made it (plan/pulse/parallel-planner.md S1).
/// </summary>
internal sealed class PlannerShared
{
    private volatile int quickTailBars = 4;

    // the most bars an echo or a reverb starts earlier than the rest of a quick start
    public int QuickTailBars
    {
        get => quickTailBars;
        set => quickTailBars = value;
    }

    private FloatSegmentStore? floats;

    /// <summary>The float segments every front of the planner reads and writes: made on the first use, with the folder and the limit every fork carries.</summary>
    /// <param name="folder">The folder, or null for memory only.</param>
    /// <param name="maxDiskBytes">The most bytes in the folder.</param>
    /// <returns>The store.</returns>
    public FloatSegmentStore FloatStoreOf(string? folder, long maxDiskBytes)
    {
        if (Volatile.Read(ref floats) is { } made) return made;
        Interlocked.CompareExchange(ref floats, new FloatSegmentStore(folder, maxDiskBytes: maxDiskBytes), null);
        return floats;
    }

    // pure memos: a function of (song, spec, notes, files), worked out once
    public Memo<string, string> ChainIdentities { get; } = new(StringComparer.Ordinal);
    public Memo<string, string> Identities { get; } = new(StringComparer.Ordinal);
    public Memo<string, string> Fingerprints { get; } = new(StringComparer.Ordinal);

    /// <summary>Gets the gain a talkbox with level matched gives its whole voice (the take of its modulator), per block, or null for a silent voice.</summary>
    public Memo<string, float?> TalkBoxGains { get; } = new(StringComparer.Ordinal);

    /// <summary>Gets the analysis of the whole input of a normalize (its peak and loudness), per block.</summary>
    public Memo<string, Ample.Audio.Streaming.NormalizeAnalysis> Analyses { get; } = new(StringComparer.Ordinal);

    /// <summary>Gets the input a denoise learns its noise floor from (the whole take of its input), per block.</summary>
    public Memo<string, Ample.Audio.Streaming.DenoiseInput> Floors { get; } = new(StringComparer.Ordinal);

    public Memo<string, bool> Stateful { get; } = new(StringComparer.Ordinal);

    /// <summary>Gets the volume, expression and pan of the clip each instrument plays, or null (#3152).</summary>
    public Memo<string, Ample.Audio.Engine.ClipLevelCurve?> Levels { get; } = new(StringComparer.Ordinal);

    /// <summary>Gets the hits of the drum blocks that cut a choke group, by block and output (null: they cannot be read).</summary>
    public Memo<string, byte[]?> Cuts { get; } = new(StringComparer.Ordinal);

    public Memo<string, bool> StateFree { get; } = new(StringComparer.Ordinal);

    // the bars Build gives each block (SegmentPlanner.BuiltBars)
    public Memo<string, int> Bars { get; } = new(StringComparer.Ordinal);

    /// <summary>Gets the bars an echo rings on after its input ends, per block.</summary>
    public Memo<string, int> Rings { get; } = new(StringComparer.Ordinal);

    public Memo<string, int> Latencies { get; } = new(StringComparer.Ordinal);

    public Memo<string, long> LongestHits { get; } = new(StringComparer.Ordinal);


    public Memo<string, string> SampleFiles { get; } = new(StringComparer.Ordinal);

    // the first twin made of an instrument block, never played: the ones that add hits give further twins on the same sounds (StreamingInstruments.Again)
    public Memo<string, Ample.Audio.Streaming.IStreamingInstrument> FirstTwins { get; } = new(StringComparer.Ordinal);

    // whether the sound of a block is mono (SegmentPlanner.MonoOf): its effects' twins are made for it
    public Memo<string, bool> Mono { get; } = new(StringComparer.Ordinal);

    // takes a quick start plays from frame 0 (an instrument that cannot start inside its take), kept as far as they were made
    public Memo<string, TakePrefix<short>> Prefixes { get; } = new(StringComparer.Ordinal);

    /// <summary>Gets the same as floats, for a quick start of a song that is float everywhere.</summary>
    public Memo<string, TakePrefix<float>> FloatPrefixes { get; } = new(StringComparer.Ordinal);

    public Memo<string, List<SegmentPlanner.VoiceWindow>> SynthVoices { get; } = new(StringComparer.Ordinal);

    // the notes of a notes output, read once: per note its bar start, whether it is tied, and its JSON text as the keys hash it
    public Memo<string, SegmentPlanner.NoteLine[]> NoteLines { get; } = new(StringComparer.Ordinal);

    // the window of a gm block: the hash of the identity of its whole take, the same for every bar
    public Memo<string, string> GmWindows { get; } = new(StringComparer.Ordinal);

    public Memo<string, Ample.Language.BlockNode> UnitBlocks { get; } = new(StringComparer.Ordinal);

    public Memo<string, (Ample.Language.BlockNode Block, IReadOnlyDictionary<string, IReadOnlyList<(long Sample, int Value)>> Points)> Controlled { get; } = new(StringComparer.Ordinal);

    public Memo<string, string> ControlIdentities { get; } = new(StringComparer.Ordinal);

    public Memo<string, (byte[] Level, byte[] Gate)> FollowTakes { get; } = new(StringComparer.Ordinal);

    /// <summary>Gets whether an earlier session kept a follow, by name: looked up once, by the first quick start that needs it.</summary>
    public ConcurrentDictionary<string, Lazy<bool>> KeptFollows { get; } = new(StringComparer.Ordinal);

    /// <summary>Gets the work ahead started while the key of a range waited for a follow, by range (<c>SegmentPlanner.AheadBesideFollows</c>); under its own lock.</summary>
    public Dictionary<(string Block, long From, long To), Task> Beside { get; } = [];

    /// <summary>Gets what stops that work (closing the session).</summary>
    public CancellationTokenSource BesideStop { get; } = new();

    public Memo<string, Ample.Audio.Engine.ConvolutionImpulse> Impulses { get; } = new(StringComparer.Ordinal);

    public Memo<string, string> ImpulseIdentities { get; } = new(StringComparer.Ordinal);

    public Memo<string, SegmentPlanner.VocoderRun> VocoderRuns { get; } = new(StringComparer.Ordinal);

    // the sound of an instrument played from its first frame (the Sequential mode of the PoC), grown by the longest range asked
    /// <summary>Gets the instruments left standing where their last range ended.</summary>
    public RunningInstruments Running { get; } = new();

    public Memo<string, short[][]> Played { get; } = new(StringComparer.Ordinal);

    /// <summary>Gets or sets the running plugins of the trackers of <see cref="LiveTrackers"/>, or null. Its owner is the one that plays the song, not the planner.</summary>
    public Ample.Audio.Tracker.TrackerLiveRacks? LiveRacks { get; set; }

    /// <summary>Gets or sets the trackers whose plugins play live: only an approximate range may have them.</summary>
    public IReadOnlySet<string> LiveTrackers { get; set; } = new HashSet<string>(StringComparer.Ordinal);

    /// <summary>Whether a block, or the lane of one that is read as a block of its own, is a tracker whose plugins play live.</summary>
    /// <param name="block">The name (<c>t</c> or <c>t~lane1</c>).</param>
    /// <returns>True when nothing exact can be made of it.</returns>
    public bool PlaysPluginsLive(string block) => (LiveTrackers.Count > 0 && LiveTrackers.Contains(block.Split('~')[0])) || PluginNames.Contains(block);

    /// <summary>Gets or sets the plugin blocks that play live, by name: only an approximate range may have them.</summary>
    public IReadOnlyDictionary<string, PluginPlay> PluginPlays { get; set; } = new Dictionary<string, PluginPlay>(StringComparer.Ordinal);

    /// <summary>Gets or sets the names of <see cref="PluginPlays"/>, or of the blocks that would play so, in a planner that only answers questions about the song.</summary>
    public IReadOnlySet<string> PluginNames { get; set; } = new HashSet<string>(StringComparer.Ordinal);

    // the players of the trackers of the song: the lanes of one block are read a bar at a time, one after the other, so a player keeps a little more than a bar
    private Ample.Audio.Tracker.TrackerTileTable? trackers;

    /// <summary>The players of the trackers of the song, one table for every front.</summary>
    /// <param name="bar">The frames of a bar.</param>
    /// <returns>The table.</returns>
    public Ample.Audio.Tracker.TrackerTileTable TrackersOf(int bar)
    {
        if (Volatile.Read(ref trackers) is { } made) return made;
        Ample.Audio.Tracker.TrackerTileTable fresh = new(keepStates: false, keepFrames: bar + 4096, mostPlayers: 4) { Racks = LiveRacks };
        return Interlocked.CompareExchange(ref trackers, fresh, null) ?? fresh;
    }

    // pure memos that may be worked out twice (the work under them is claimed per block): the same answer, never two different ones
    public ConcurrentDictionary<string, string> SegmentKeys { get; } = new(StringComparer.Ordinal);

    public ConcurrentDictionary<(string, int), string> LocalKeys { get; } = new();

    // the chains: one object per block, grown one bar at a time under the chain's own gate
    public ConcurrentDictionary<string, HashChain> BarStates { get; } = new(StringComparer.Ordinal);

    public ConcurrentDictionary<string, HashChain> ChainKeys { get; } = new(StringComparer.Ordinal);

    // per block the payload StatePayload made last (bar, hash, state): the next bar of a block read in order starts from it when the ledger let it go, so a ledger over its bound
    // makes a bar again once and not from bar 0 at every bar (#2967). One state per block, outside StateLedger.MaxStateBytes; written under the block's chain gate
    public ConcurrentDictionary<string, (int Bar, string Hash, long[] State)> LastMade { get; } = new(StringComparer.Ordinal);

    // the threads the inputs of summing blocks use beside their caller now (SegmentPlanner.EachInput), for every front and every depth together
    public int SideBySideThreads;

    // already safe for many callers (a ConcurrentDictionary of Lazy, never a static); one for all the fronts, and for the planner that measures their follows
    // (a dry pass under way is waited for, not run twice), except in quick (a guessed level must never reach a follow kept on disk)
    public TwinMeasures Measures { get; set; } = new();

    // the guessed gm levels of the approximate path of a mode that also plays exact frames (dynamic), or null; only an Adaptive Live run reads them
    public TwinMeasures? Guesses { get; set; }

    // follows measured before the planner was made (PulseSession: during the bake), by name: taken when their key is this planner's (FollowControl)
    public IReadOnlyDictionary<string, Task<GivenFollow>>? GivenFollows { get; set; }

    // whether Measures reads and writes the store (once), and which records it touched (a test)
    public int MeasuresPersisted;

    public ConcurrentDictionary<string, byte> MeasureIds { get; } = new(StringComparer.Ordinal);

    public PlannerStats Stats { get; } = new();

    /// <summary>Gets or sets a function a test sets to pause a thread at the points where the planner takes a gate, a claim or a step (null: nothing; one null check on each).</summary>
    public Action<string>? Probe { get; set; }

    // the blocks under the masters and those among them that save a state: worked out once; guarded by WalkGate
    public object WalkGate { get; } = new();

    public (List<string> Reads, List<string> Blocks)? Reach { get; set; }

    // the scope of the persistent checkpoint store (see SegmentPlanner.DiskScope); worked out once, a text that two threads would make the same
    public string? DiskScope { get; set; }

    // what an instrument's twin says about itself (channels, whether it seeks, its longest hit), worked out once per block
    public Memo<string, SegmentPlanner.InstrumentFacts> Facts { get; } = new(StringComparer.Ordinal);

    // the transitions this planner took from disk, by the block they belong to: what a repair of a block's chain takes out of the ledger again
    public ConcurrentDictionary<string, string> DiskSourced { get; } = new(StringComparer.Ordinal);

    // what the walk knows of the graph, worked out once with Reach: the last bar of each walked block and the stateful blocks it reads; guarded by WalkGate
    public SegmentPlanner.WalkGraph? Graph { get; set; }

    // where the background walk's segments go (made by the first walk bar, guarded by WalkGate): its own small store, so a walk that renders thousands of input bars never evicts the
    // segments a person is playing from the main store
    public SegmentStore? WalkStore { get; set; }

    /// <summary>Gets the progress of the background walk (on the ledger when the planner has one, so that whatever walks reads the same numbers).</summary>
    public WalkProgress Walk { get; set; } = new();
}

/// <summary>
/// At most one instrument per block, left where its last exact range ended. A request that starts on that very frame takes it (so two never share one) and
/// goes on; any other makes its own. A planner lives as long as the song text it was made for, so nothing here outlives an edit.
/// </summary>
internal sealed class RunningInstruments
{
    private readonly Dictionary<string, (long Next, Ample.Audio.Streaming.ISeekableInstrument Live)> standing = new(StringComparer.Ordinal);
    private long reused;

    /// <summary>Gets how often a standing instrument went on.</summary>
    public long Reused => Interlocked.Read(ref reused);

    /// <summary>Takes the block's instrument when it stands at the frame.</summary>
    public Ample.Audio.Streaming.ISeekableInstrument? Take(string block, long frame)
    {
        lock (standing)
        {
            if (!standing.TryGetValue(block, out var at) || at.Next != frame) return null;
            standing.Remove(block);
            Interlocked.Increment(ref reused);
            return at.Live;
        }
    }

    /// <summary>Leaves an instrument standing at the frame (the latest one of a block stays).</summary>
    public void Leave(string block, long next, Ample.Audio.Streaming.ISeekableInstrument live)
    {
        lock (standing) standing[block] = (next, live);
    }
}
