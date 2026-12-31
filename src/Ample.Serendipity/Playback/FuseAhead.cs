using System.Diagnostics;
using Ample.Audio.Streaming;

namespace Ample.Serendipity.Playback;

/// <summary>
/// The fixed pool of workers that render the heavy branches of a live tree ahead (W1, W10): the inputs of a mixer, a bus or a send, and the key of a keyed
/// block, are independent chains, so each one is pulled ahead on a worker into its own ring (<see cref="FuseBranch"/>), and the audio thread only copies and
/// sums. The threads are made once and live as long as the process; nothing is allocated per buffer. A worker always fills the emptiest ring first (the one
/// whose deadline is nearest), so a costly branch gets more of the pool. One more thread, at a higher priority, serves only the interactive branches (a
/// live instrument), whose rings are short.
/// </summary>
public sealed class FuseWorkers : IDisposable
{
    private static readonly Lazy<FuseWorkers> SharedInstance = new(() => new FuseWorkers(Math.Max(1, Environment.ProcessorCount - 1)));

    [ThreadStatic]
    private static bool mayWait;

    private readonly object gate = new();
    private readonly AutoResetEvent wake = new(false);
    private readonly AutoResetEvent wakeInteractive = new(false);
    private readonly List<Thread> threads = [];
    private int asked;   // 1 when a worker was woken that did not look yet
    private int askedInteractive;   // the same for the interactive worker
    private int turn;   // where the workers start to look for the emptiest ring, one further each turn
    private FuseBranch[] branches = [];
    private int stopped;
    private long fills;
    private long waits;
    private long spins;
    private long waitTicks;

    /// <summary>Initializes a new instance of the <see cref="FuseWorkers"/> class and starts its threads.</summary>
    /// <param name="count">The workers for the background branches; 0 starts none (a test fills the rings itself).</param>
    /// <param name="interactive">Whether a worker at a higher priority serves the interactive branches.</param>
    public FuseWorkers(int count, bool interactive = true)
    {
        Count = Math.Max(0, count);
        for (int i = 0; i < Count; i++) Start(false, ThreadPriority.AboveNormal, "Fuse worker " + (i + 1));
        if (interactive && Count > 0) Start(true, ThreadPriority.Highest, "Fuse worker (interactive)");
    }

    /// <summary>Gets the pool of the Studio: one worker per core but one (the audio thread has that one), started on first use.</summary>
    public static FuseWorkers Shared => SharedInstance.Value;

    /// <summary>Gets or sets whether the Studio's live trees render their heavy branches on the workers (W10; off: one thread, as before).</summary>
    public static bool Enabled { get; set; } = true;

    /// <summary>Gets or sets whether a worker sleeps with a high-resolution timer between turns (Z105; off: the timed waits from before, which spin).</summary>
    public static bool PreciseWaits { get; set; } = true;

    /// <summary>Gets the longest sleep of a worker with nothing to do, in microseconds (a ring that empties wakes it before).</summary>
    public static int IdleMicroseconds { get; set; } = 2000;

    /// <summary>Gets the sleep of a worker whose ring could not be filled yet (its takes not read ahead, another worker on it), in microseconds.</summary>
    public static int RetryMicroseconds { get; set; } = 250;

    /// <summary>Gets the pool the Studio's live trees use: <see cref="Shared"/>, or null when <see cref="Enabled"/> is off.</summary>
    public static FuseWorkers? ForStudio => Enabled && !Inlined.Value ? Shared : null;

    private static readonly AsyncLocal<bool> Inlined = new();

    /// <summary>A tree that is made until this is let go has no branch on a worker: the tree of a live note, where a ring would add its own delay (plan M25).</summary>
    /// <returns>What ends it.</returns>
    public static IDisposable Inline()
    {
        Inlined.Value = true;
        return new InlineEnd();
    }

    private sealed class InlineEnd : IDisposable
    {
        public void Dispose() => Inlined.Value = false;
    }

    /// <summary>Gets the workers for the background branches.</summary>
    public int Count { get; }

    /// <summary>Gets the measurement of the workers (Z104, Z105): chunks filled, idle waits, turns that found work they could not do, seconds waited.</summary>
    public (long Fills, long Waits, long Spins, double WaitSeconds) Stats =>
        (Interlocked.Read(ref fills), Interlocked.Read(ref waits), Interlocked.Read(ref spins), Interlocked.Read(ref waitTicks) / (double)Stopwatch.Frequency);

    /// <summary>Starts the measurement of <see cref="Stats"/> again.</summary>
    public void ResetStats()
    {
        Interlocked.Exchange(ref fills, 0);
        Interlocked.Exchange(ref waits, 0);
        Interlocked.Exchange(ref spins, 0);
        Interlocked.Exchange(ref waitTicks, 0);
    }

    private static int pressed;

    /// <summary>Gets or sets whether a ring of a live tree missed its reader a moment ago: Pulse's background builds make room (one at a time, on one core)
    /// while it is set (owner, 2026-12-17). The main window sets it with the red of the time display.</summary>
    public static bool Pressed
    {
        get => Volatile.Read(ref pressed) == 1;
        set => Volatile.Write(ref pressed, value ? 1 : 0);
    }

    /// <summary>Gets how often the rings of the pool missed their reader so far (underruns and stutters, all rings): a count that grows while the PC is too slow
    /// for the live tree. It walks the array the pool holds (no allocation), for a display that reads it on a timer.</summary>
    public long Misses
    {
        get
        {
            long sum = 0;
            foreach (FuseBranch branch in Volatile.Read(ref branches)) sum += branch.Underruns + branch.Resyncs;
            return sum;
        }
    }

    /// <summary>Gets the rings the pool fills now, every tree and every branch that came in later (the live rings window, the take setting).</summary>
    public IReadOnlyList<FuseBranch> All => Volatile.Read(ref branches);

    /// <summary>Gets how often the rings of the pool stuttered so far (no allocation; read on a timer).</summary>
    public long Stutters
    {
        get
        {
            long sum = 0;
            foreach (FuseBranch branch in Volatile.Read(ref branches)) sum += branch.Resyncs;
            return sum;
        }
    }

    /// <summary>Gets the branches the pool fills now.</summary>
    public int Branches => Volatile.Read(ref branches).Length;

    /// <summary>Gets whether the calling thread may wait for a ring (a worker, or a warm-up off the audio thread); the audio thread never waits.</summary>
    internal static bool MayWait => mayWait;

    // a worker waits a quarter of a second for a ring below it: longer, and the other parts of its own ring would be late too
    private static readonly long WorkerPatience = Stopwatch.Frequency / 4;

    [ThreadStatic]
    private static long patience;   // how long the calling thread waits for a chunk that another thread is making, in ticks (0: as a worker)

    /// <summary>Gets how long the calling thread waits for a chunk that another thread is making, in ticks of <see cref="Stopwatch"/>.</summary>
    internal static long Patience => patience > 0 ? patience : WorkerPatience;

    /// <summary>Gets whether the calling thread asked to wait (<see cref="BeginWait"/>): it is not a worker, and nobody hears it late.</summary>
    internal static bool IsPatient => mayWait && patience > 0;

    /// <summary>Lets the calling thread wait for rings (not the audio thread): it fills an empty ring itself instead of hearing silence.</summary>
    /// <param name="patienceMs">
    /// How long it waits for a chunk that another thread is making (a worker without a core, a file on a slow disk) before it takes silence. Within another wait that one's time counts.
    /// </param>
    /// <returns>What it was, for <see cref="EndWait"/>.</returns>
    internal static bool BeginWait(int patienceMs = 10_000)
    {
        bool was = mayWait;
        if (!was) patience = Math.Max(1, (long)patienceMs * Stopwatch.Frequency / 1000);
        mayWait = true;
        return was;
    }

    /// <summary>Ends <see cref="BeginWait"/>.</summary>
    /// <param name="was">What it returned.</param>
    internal static void EndWait(bool was)
    {
        mayWait = was;
        if (!was) patience = 0;
    }

    /// <summary>Stops the threads (a pool of a test; the shared pool lives as long as the process).</summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref stopped, 1) == 1) return;
        wake.Set();
        wakeInteractive.Set();
        foreach (Thread t in threads) t.Join(2000);
        wake.Dispose();
        wakeInteractive.Dispose();
    }

    /// <summary>Wakes a worker (the audio thread may call it: no allocation, no lock).</summary>
    /// <param name="interactive">Whether the ring is an interactive one.</param>
    internal void Wake(bool interactive)
    {
        if (Volatile.Read(ref stopped) == 1) return;
        bool own = interactive && Count > 0;
        // asked once until a worker wakes: every ring calls this in every buffer, and a mixer can have hundreds of them
        if (Interlocked.Exchange(ref own ? ref askedInteractive : ref asked, 1) == 0) (own ? wakeInteractive : wake).Set();
    }

    internal void Register(FuseBranch branch)
    {
        lock (gate) Volatile.Write(ref branches, [.. branches, branch]);
        Wake(branch.Interactive);
    }

    internal void Unregister(FuseBranch branch, bool first)
    {
        lock (gate) Volatile.Write(ref branches, [.. branches.Where(b => !ReferenceEquals(b, branch))]);
        if (first && branch.Underruns > 0 && gone.Count < MostGone) gone.Enqueue(RingGaps.RowOf(branch));   // out of the list first: who takes the gone ones and then the list sees none twice
    }

    private const int MostGone = 256;   // nobody takes them without the main window
    private readonly System.Collections.Concurrent.ConcurrentQueue<RingGapRow> gone = new();

    /// <summary>Gets whether a ring with gaps went since <see cref="TakeGone"/>.</summary>
    internal bool AnyGone => !gone.IsEmpty;

    /// <summary>Takes the rings with gaps that went, as they were then: for the log of the gaps. No ring is held for it.</summary>
    /// <returns>Their rows.</returns>
    internal IReadOnlyList<RingGapRow> TakeGone()
    {
        List<RingGapRow> rows = [];
        while (gone.TryDequeue(out RingGapRow row)) rows.Add(row);
        return rows;
    }

    private void Start(bool interactive, ThreadPriority priority, string name)
    {
        Thread t = new(() => Loop(interactive)) { IsBackground = true, Priority = priority, Name = name };
        threads.Add(t);
        t.Start();
    }

    // the emptiest ring that wants frames first; a chunk at a time, so the next chunk goes to whichever ring is emptiest then
    private void Loop(bool interactive)
    {
        mayWait = true;
        Ample.Audio.Streaming.VoiceSplit.MayOnThisThread = true;   // a worker may wait for helpers: a heavy SoundFont part sums its voices on several threads
        AutoResetEvent signal = interactive ? wakeInteractive : wake;
        using PreciseWait pause = new(signal);
        while (Volatile.Read(ref stopped) == 0)
        {
            Interlocked.Exchange(ref interactive ? ref askedInteractive : ref asked, 0);   // before the rings are looked at: who asks from here on wakes one again
            FuseBranch[] now = Volatile.Read(ref branches);
            FuseBranch? best = null;
            double least = double.MaxValue;
            // the first of equals moves on every turn: an empty ring that cannot fill yet (its takes not read) is not taken again and again before one
            // that can (found while the music bus of Forever Electric went silent under load, 2026-12-17)
            int from = now.Length > 0 ? (int)((uint)Interlocked.Increment(ref turn) % (uint)now.Length) : 0;
            for (int j = 0; j < now.Length; j++)
            {
                FuseBranch b = now[(from + j) % now.Length];
                // Z106: the interactive worker serves only the short rings; the others serve every ring, the one with the least time left first
                if ((interactive && !b.Interactive) || !b.Wants()) continue;
                double share = b.HeldFrames;
                if (share < least)
                {
                    least = share;
                    best = b;
                }
            }

            if (best is not null && best.TryFill())
            {
                Interlocked.Increment(ref fills);
                signal.Set();   // more may want frames: one more worker looks
                continue;
            }

            try
            {
                long began = Stopwatch.GetTimestamp();
                if (!PreciseWaits) signal.WaitOne(best is null ? 2 : 0);   // as before Z105: a turn that found work it could not do spun at once
                else pause.Wait(best is null ? IdleMicroseconds : RetryMicroseconds);   // Z105: a real sleep, on time, or the signal
                Interlocked.Add(ref waitTicks, Stopwatch.GetTimestamp() - began);
                Interlocked.Increment(ref best is null ? ref waits : ref spins);
            }
            catch (ObjectDisposedException)
            {
                return;
            }
        }
    }
}

/// <summary>
/// One branch of a live tree rendered ahead (W1, W10): a worker pulls its chain into a ring of a fixed length, one chunk at a time, with the take frame of
/// each chunk's first frame, and the reader (the chain above it: the audio thread, or a worker one level up) copies from the ring. The take frames, the laps
/// and the order of the samples are those of the chain pulled directly, so a tree with rings gives the same samples (W59). A seek (or a hand-over's warm-up)
/// asks the worker to move the chain; the frames of before are dropped by the reader, never written over by the worker. When the ring is empty the reader
/// hears silence for that branch, counts an underrun (a deadline miss), and drops as many frames when they come, so the branch stays at the take frames of
/// the others; it never waits on the audio thread.
/// <para>Single writer (the one worker that holds <c>busy</c>), single reader (the chain above it). The chain under it is touched only by its writer.</para>
/// </summary>
public sealed class FuseBranch
{
    /// <summary>The frames a worker pulls at once (a chunk of a take).</summary>
    public const int ChunkFrames = TakeStream.ChunkFrames;

    private readonly FuseChainVoice voice;
    private readonly FuseWorkers workers;
    private readonly int channels;
    private readonly int capacity;
    private readonly int[] ring;
    private readonly int[] scratch;
    private readonly long[] segFrames;
    private readonly int[] segCounts;
    private readonly long[] segGens;
    private readonly TakeStream[] takes;   // the takes the chain pulls itself: this branch's worker reads ahead for them (Z104)
    private readonly bool live;   // a live instrument under it: always interactive
    private int hot;   // a block of the hot set (the one being edited) is in it: interactive while it is (Z106)
    private long written;   // frames written (the writer)
    private long read;   // frames read (the reader)
    private long segWritten;   // chunks published (the writer)
    private long segRead;   // chunks read (the reader)
    private int segOffset;   // frames read of the chunk at segRead (the reader)
    private long debt;   // frames heard as silence that are dropped when they come (the reader)
    private long expect = -1;   // the take frame after the last one read (the reader)
    private long wantedGen;   // seeks asked (the reader)
    private long doneGen;   // seeks done (the writer)
    private long faultedGen = -1;   // the seek after which the chain threw (the writer): silent until the next one
    private readonly FaultsTold faults = new();   // once for this ring: a loop that jumps at every lap would tell it at every lap
    private long faultCount;
    private long seekFrame;
    private int busy;
    private int retired;
    private long underruns;
    private long resyncs;
    private long heardAt = -1;   // the take frame the reader hears next, -1 when not known (the reader)
    private bool align;   // a resync is on its way: its first chunk is put at the reader's frame (the reader)
    private long costTicks;
    private string? blockName;   // Block, kept (the worker: SlowOnPurpose)
    private long costFrames;
    private long lowest = long.MaxValue;   // the fewest frames the reader found in the ring (the reader; a measurement, Z104)
    private long shortPulls;   // pulls the chain gave fewer frames for than asked (a take not read ahead far enough)
    private long starved;   // fills that found the takes under the chain not read ahead (Z104)

    /// <summary>Initializes a new instance of the <see cref="FuseBranch"/> class and hands it to the workers.</summary>
    /// <param name="voice">The chain of the branch (from now on only its worker pulls it).</param>
    /// <param name="workers">The pool.</param>
    /// <param name="capacityFrames">The length of the ring, in frames (at least one chunk).</param>
    /// <param name="interactive">Whether it is on the interactive path (a short ring, the worker at the higher priority).</param>
    public FuseBranch(FuseChainVoice voice, FuseWorkers workers, int capacityFrames, bool interactive = false)
    {
        this.voice = voice ?? throw new ArgumentNullException(nameof(voice));
        this.workers = workers ?? throw new ArgumentNullException(nameof(workers));
        channels = voice.Channels;
        capacity = Math.Max(ChunkFrames, capacityFrames);
        ring = new int[capacity * channels];
        scratch = new int[ChunkFrames * channels];
        segFrames = new long[capacity];   // a chunk has one frame at least, so there are never more chunks in the ring than frames
        segCounts = new int[capacity];
        segGens = new long[capacity];
        live = interactive;
        blocks = voice.AllBlocks();   // Z111: its sources too
        changes = voice.HoldsLater();
        takes = FeedsTakes ? [.. voice.OwnTakes()] : [];
        foreach (TakeStream take in takes) take.FedByBranch = true;
        workers.Register(this);
    }

    /// <summary>Gets the length of a background ring in milliseconds (a deep ring: a short delay after Play, no miss for a costly branch).</summary>
    public static int BackgroundMs { get; set; } = 200;

    /// <summary>Gets or sets whether a branch's worker reads ahead for the takes under it (Z104; off: the one feeder thread does, as before).</summary>
    public static bool FeedsTakes { get; set; } = true;

    /// <summary>Gets the length of an interactive ring in milliseconds, when the output asks for less at once (<see cref="ShortMs"/>).</summary>
    public static int InteractiveMs { get; set; } = 30;

    /// <summary>Gets or sets what gives the latency of the output in milliseconds, or null (<see cref="InteractiveMs"/> holds).</summary>
    public static Func<double>? OutputMs { get; set; }

    /// <summary>What a short ring holds above the most the output can ask at once.</summary>
    internal const int AboveOutputMs = 10;

    /// <summary>
    /// Gets the length of a short ring with the output of now, in milliseconds: never less than the output can ask at once and a margin. The output asks for all the room in its buffer
    /// (WasapiOut), so when its thread wakes late it asks for up to its whole latency, and a ring of 30 ms cannot give the 40 ms of the safe output.
    /// </summary>
    public static int ShortMs => ShortFor(OutputMs);

    /// <summary>Gets or sets what gives the latency of the output for plain playback in milliseconds, or null: what a small one goes back to.</summary>
    public static Func<double>? NormalOutputMs { get; set; }

    // what a ring that is always short has room for: the output of now, and the one it may go back to
    private static int ShortRoomMs => Math.Max(ShortMs, ShortFor(NormalOutputMs));

    // asked by the thread that plays too: no allocation, no lock
    private static int ShortFor(Func<double>? output) =>
        output?.Invoke() is { } ms && double.IsFinite(ms) ? Math.Max(InteractiveMs, (int)Math.Ceiling(Math.Clamp(ms, 0, 500)) + AboveOutputMs) : InteractiveMs;

    /// <summary>Gets the length of a ring in a mixer with many inputs (<see cref="CrowdInputs"/>), in milliseconds: deep enough for a late worker, and half the memory.</summary>
    public static int CrowdMs { get; set; } = 100;

    /// <summary>Gets the chain of the branch.</summary>
    public FuseChainVoice Voice => voice;

    /// <summary>Gets whether it is on the interactive path: a live instrument under it, or a block of the hot set (Z106).</summary>
    public bool Interactive => live || Volatile.Read(ref hot) == 1;

    /// <summary>Gets whether a block of the hot set is in the branch (Z106: what is being edited is heard after a short ring, not a deep one).</summary>
    public bool Hot => Volatile.Read(ref hot) == 1;

    /// <summary>
    /// Gets the live blocks and the sources under the branch, all the way down (the board says RENDER for them while the ring fills). A branch that was not made in time
    /// has a stand-in without a name; what came in for it is in here (Pulse).
    /// </summary>
    public IReadOnlyList<string> Blocks => changes ? voice.AllBlocks() : blocks;

    private readonly IReadOnlyList<string> blocks;
    private readonly bool changes;

    /// <summary>Gets the depth of the ring in use, in frames: the short one while it is interactive (Z106), else all of it.</summary>
    public int CapacityFrames => Interactive ? ShortFrames : capacity;

    // the depth of the ring while it is interactive (Z106), for the output of now: one with small buffers that misses goes back to the normal one while the song plays
    private int ShortFrames =>
        Math.Clamp((int)Math.Min(int.MaxValue, (long)voice.Input.SampleRate * ShortMs / 1000), Math.Min(ChunkFrames, capacity), capacity);

    /// <summary>
    /// Gets the free frames from which on a worker fills the ring up. A short ring does not wait for a whole chunk: it stood at 812 of its 1323 frames for good, and had 8 ms left
    /// after a buffer of 10 ms.
    /// </summary>
    private int FillFrom => Math.Min(Interactive ? ShortPiece : ChunkFrames, CapacityFrames);

    /// <summary>The free frames from which on a short ring is filled up.</summary>
    internal const int ShortPiece = 128;

    /// <summary>Gets the frames that are rendered ahead now.</summary>
    public long HeldFrames
    {
        get
        {
            // read first: written only grows, so the frames are never below 0 however long another thread waits between the two (a worker picks the
            // emptiest ring by them; the other order read -163 % on a ring that stuttered, 2026-12-17)
            long taken = Volatile.Read(ref read);
            BetweenHeldReads?.Invoke();
            return Volatile.Read(ref written) - taken;
        }
    }

    /// <summary>Gets or sets a test seam that runs between the two reads of <see cref="HeldFrames"/> (another thread moving the ring in between).</summary>
    internal Action? BetweenHeldReads { get; set; }

    /// <summary>Gets or sets a test seam that runs when a chunk of before a seek was found and is not dropped yet (another thread at the ring in between).</summary>
    internal Action? BeforeDrop { get; set; }

    /// <summary>
    /// Gets whether the ring is filling (Z106): a seek it has not done yet, or less than half of its depth rendered ahead (after Play, a seek, an underrun),
    /// so what is under it is not heard as it should be yet; the board says RENDER for its blocks.
    /// </summary>
    // the block of the branch, or the blocks under it (a sum), for the trace of a slow seek
    private string BranchName() =>
        voice.SourceBlock ?? string.Join(" ", voice.Tree().Select(v => v.SourceBlock).Where(b => b is not null).Distinct().Take(12));

    /// <summary>Gets whether a seek that was asked is not done yet (the worker still moves the chain to the place).</summary>
    public bool Seeking => Volatile.Read(ref doneGen) != Volatile.Read(ref wantedGen);

    /// <summary>Gets how many times the chain threw. No miss of the machine, but what is kept of the ring since then is silence (<see cref="PagedChain"/>).</summary>
    public long Faults => Interlocked.Read(ref faultCount);

    /// <summary>
    /// Gets whether the chain threw since the last seek. What it holds is then not at one place any more, so it is silent and not pulled again; a seek puts it
    /// at a place and it plays again.
    /// </summary>
    public bool Faulted => Volatile.Read(ref faultedGen) == Volatile.Read(ref wantedGen);

    /// <summary>
    /// Gets how often the reader got silence because a seek was still on its way. That is no underrun (what is heard live goes on in time), but whoever keeps the sound must know it.
    /// </summary>
    public long SeekGaps => Interlocked.Read(ref seekGaps);

    private long seekGaps;

    // What a ring that is kept whole waits for: the rings under it, the swaps its writer plays, and the branch each swap played when they were looked up. One object, made whole and
    // then shown: the thread that asks for it and the writer are not the same one, and three fields were seen half set
    private sealed record Kept(FuseBranch[] Under, SwapInput[] Swaps, FuseChainVoice[] Playing);

    private Kept? kept;   // null until KeepWhole has looked
    private int asked;   // 1: KeepWhole was asked

    /// <summary>
    /// What this ring gives is kept (a page), or its frames are counted (a cut), so it takes nothing from a ring under it that is still on its way to a place: it would be silence, and
    /// all that comes after it would be late. What is only heard does not wait: there the other sounds go on. The rings under it do the same, all the way down, and so do those of a
    /// Pulse branch that comes in later.
    /// </summary>
    internal void KeepWhole()
    {
        if (Interlocked.Exchange(ref asked, 1) == 0) LookUnder();
    }

    /// <summary>Gets a value indicating whether it was asked to keep its frames whole (<see cref="KeepWhole"/>).</summary>
    internal bool KeepsWhole => Volatile.Read(ref asked) == 1;

    // the rings this ring's writer reads, each one kept whole too, and the swaps it plays (off the audio thread, it allocates)
    private void LookUnder()
    {
        // one look: each swap is marked before its branch is read, and that one read is what is remembered. A branch that its puller takes in meanwhile is
        // then another one than the remembered one, so the writer looks again
        List<FuseBranch> rings = [];
        List<(SwapInput Swap, FuseChainVoice Plays)> found = [];
        voice.Nearest(rings, found, whole: true);
        foreach (FuseBranch ring in rings) ring.KeepWhole();
        Volatile.Write(ref kept, new Kept([.. rings], [.. found.Select(f => f.Swap)], [.. found.Select(f => f.Plays)]));
    }

    // the writer, before it pulls: a branch that waits comes in here and not in the middle of a pull, so that its rings are waited for before its first frame
    private void LetComeIn()
    {
        if (Volatile.Read(ref kept) is not { } now) return;
        bool other = false;
        for (int i = 0; i < now.Swaps.Length; i++)
        {
            now.Swaps[i].TakeIn();
            other |= !ReferenceEquals(now.Swaps[i].Current, now.Playing[i]);
        }

        if (other) LookUnder();
    }

    // whether this ring, or one it waits for, is still being moved: it has nothing to give yet
    private bool OnItsWay() => Seeking || Held();

    private bool Held()
    {
        if (Volatile.Read(ref kept) is not { } now) return false;
        foreach (FuseBranch ring in now.Under)
        {
            if (Volatile.Read(ref ring.retired) == 0 && ring.OnItsWay()) return true;
        }

        return false;
    }

    /// <summary>
    /// Waits for the seek that was asked, and does it when no worker does. Only for a thread that may wait (<see cref="FuseWorkers.MayWait"/>), and no longer than that thread waits
    /// for a chunk; what is read before the seek is done is silence.
    /// </summary>
    /// <returns>True when no seek is on its way.</returns>
    internal bool Settle()
    {
        long end = Stopwatch.GetTimestamp() + FuseWorkers.Patience;
        while (Seeking && Volatile.Read(ref retired) == 0)
        {
            if (Faulted) return false;
            if (!FuseWorkers.MayWait || Stopwatch.GetTimestamp() >= end) return false;
            if (!TryFill()) Thread.Yield();
        }

        return true;
    }

    /// <summary>Gets whether the ring is being filled: a seek is on its way or it holds less than half.</summary>
    public bool Filling => !Faulted && (Volatile.Read(ref doneGen) != Volatile.Read(ref wantedGen) || FreshFrames() * 2 < CapacityFrames);

    // Z111: the frames rendered ahead for the place asked for last; the chunks of before a seek that the reader has not dropped yet do not count
    private long FreshFrames()
    {
        long gen = Volatile.Read(ref wantedGen), sum = 0;
        long from = Volatile.Read(ref segRead), to = Volatile.Read(ref segWritten);
        for (long i = from; i < to && i - from < capacity; i++)
        {
            int slot = (int)(i % capacity);
            if (segGens[slot] >= gen) sum += segCounts[slot];
        }

        return Math.Max(0, sum - (from < to ? segOffset : 0));
    }

    /// <summary>Marks every ring that holds a block of the hot set as hot, and the others not (Z106), off the audio thread.</summary>
    /// <param name="branches">The rings of a tree.</param>
    /// <param name="hot">The hot set (the blocks being edited), or null when there is none.</param>
    /// <returns>How many rings are hot.</returns>
    public static int MarkHot(IReadOnlyList<FuseBranch> branches, IReadOnlyCollection<string>? hot)
    {
        ArgumentNullException.ThrowIfNull(branches);
        int count = 0;
        foreach (FuseBranch ring in branches)
        {
            bool on = hot is { Count: > 0 } && ring.Blocks.Any(hot.Contains);
            ring.SetHot(on);
            if (on) count++;
        }

        return count;
    }

    /// <summary>Marks the branch as holding a block of the hot set (any thread): its ring becomes the short, interactive one, or deep again.</summary>
    /// <param name="on">Whether a hot block is in it.</param>
    public void SetHot(bool on)
    {
        if (Interlocked.Exchange(ref hot, on ? 1 : 0) == (on ? 1 : 0)) return;
        workers.Wake(true);
        workers.Wake(false);
    }

    /// <summary>Gets how many times the reader found the ring empty (each is a deadline miss of the branch).</summary>
    public long Underruns => Interlocked.Read(ref underruns);

    /// <summary>Gets what the last read that found too little had and asked, in frames, and when that was (<see cref="Stopwatch"/>): for the log, read beside the thread that plays.</summary>
    internal (int Had, int Asked, long At) LastGap => (gapHad, gapAsked, Volatile.Read(ref gapAt));

    /// <summary>Gets the number of the ring: no two have the same.</summary>
    internal long Id { get; } = Interlocked.Increment(ref lastId);

    private static long lastId;
    private int gapHad;
    private int gapAsked;
    private long gapAt;

    /// <summary>Gets or sets a block whose ring is made slow on purpose, and how slow (seconds of work per second of audio): a slow PC, to hear and test what
    /// Pulse does then (debug; null: none).</summary>
    public static (string Block, double SecondsPerSecond)? SlowOnPurpose { get; set; }

    // the worker spins until the chunk took as long as SlowOnPurpose says
    private static void WasteUntil(long began, int frames, int rate, double secondsPerSecond)
    {
        long until = began + (long)(frames * secondsPerSecond * Stopwatch.Frequency / Math.Max(1, rate));
        while (Stopwatch.GetTimestamp() < until) Thread.SpinWait(64);
    }

    /// <summary>Gets the block the ring renders: the block at the bottom of its chain, or else the last block of the chain (the live rings window).</summary>
    public string Block => voice.SourceBlock ?? (voice.AllMeters() is { Count: > 0 } meters ? BlockOf(meters[^1].Block) : string.Empty);

    /// <summary>The stage Pulse puts on a branch it swaps (<c>pulse lead</c>).</summary>
    public const string PulseStage = "pulse ";

    /// <summary>The stage of a tap of a branch Pulse shares (<c>pulse share stab_reverb</c>).</summary>
    public const string ShareStage = "pulse share ";

    /// <summary>The block a stage stands for: the name of a Pulse stage without its prefix, any other stage as it is.</summary>
    /// <param name="stage">The stage name.</param>
    /// <returns>The block.</returns>
    public static string BlockOf(string stage)
    {
        ArgumentNullException.ThrowIfNull(stage);
        if (stage.StartsWith(ShareStage, StringComparison.Ordinal)) return stage[ShareStage.Length..];
        return stage.StartsWith(PulseStage, StringComparison.Ordinal) ? stage[PulseStage.Length..] : stage;
    }

    /// <summary>Gets whether no ring fills below this one, so its cost is its own work and not a wait for another ring.</summary>
    public bool Leaf => voice.Branches(throughSwaps: true).Count == 0;

    /// <summary>Gets the time the worker took per second of the branch's audio, in seconds (above 1 it cannot keep real time on one thread).</summary>
    public double CostPerSecond => SecondsPerFrame * voice.Input.SampleRate;

    /// <summary>Gets how often the branch fell so far behind its reader that it was moved to the reader's frame (a stutter).</summary>
    public long Resyncs => Interlocked.Read(ref resyncs);

    /// <summary>Gets the time the worker took per frame of the branch, in seconds (its cost, measured while it plays).</summary>
    public double SecondsPerFrame => Interlocked.Read(ref costFrames) is var f and > 0 ? Interlocked.Read(ref costTicks) / (double)Stopwatch.Frequency / f : 0;

    /// <summary>Gets the fewest frames a read found in the ring since <see cref="ResetStats"/> (Z104: how close it came to an underrun).</summary>
    public long LowestFrames => Interlocked.Read(ref lowest) is var l && l == long.MaxValue ? CapacityFrames : l;

    /// <summary>Gets how many pulls of the chain gave fewer frames than asked (Z104: before the fix each one put the branch out of time).</summary>
    public long ShortPulls => Interlocked.Read(ref shortPulls);

    /// <summary>Gets how many times a fill found the takes under the chain not read ahead (the take feeder was behind).</summary>
    public long Starved => Interlocked.Read(ref starved);

    /// <summary>Starts the measurement of <see cref="LowestFrames"/> and <see cref="Starved"/> again.</summary>
    public void ResetStats()
    {
        Interlocked.Exchange(ref lowest, long.MaxValue);
        Interlocked.Exchange(ref starved, 0);
    }

    /// <summary>Gets the share of the ring that is filled (0 to 1).</summary>
    public double FillShare => HeldFrames / (double)CapacityFrames;

    /// <summary>Gets whether a ring should be made for a chain: one with live blocks, a live sum, a tracker or a sound in another order under it (a bare take is only copied).</summary>
    /// <param name="voice">The chain.</param>
    /// <returns>True when it is worth a worker.</returns>
    public static bool Heavy(FuseChainVoice voice) => voice is not null && (voice.StageCount > 0 || voice.Input is IBranched or PlacedInput { Inner: TimeSource } || voice.WorkerOnly);

    /// <summary>
    /// The inputs of one mixer from which a live instrument without blocks gets a ring too. One instrument is cheap enough for the audio thread; hundreds of
    /// them are not, and the workers have the other cores.
    /// </summary>
    public const int CrowdInputs = 32;

    /// <summary>Makes the ring of a heavy branch, or null for a light one or without a pool.</summary>
    /// <param name="voice">The chain.</param>
    /// <param name="workers">The pool, or null (no rings).</param>
    /// <param name="beside">How many inputs the sum above it has (<see cref="CrowdInputs"/>).</param>
    /// <returns>The branch, or null.</returns>
    public static FuseBranch? For(FuseChainVoice voice, FuseWorkers? workers, int beside = 1)
    {
        if (workers is null || !(Heavy(voice) || (beside >= CrowdInputs && voice?.Input is InstrumentInput))) return null;
        bool crowd = beside >= CrowdInputs;
        // a live instrument takes live notes: a short ring. Not in a crowd: hundreds of short rings all wait for the one interactive worker, and a short ring has
        // no room for a late one; there the block that is edited gets the short ring (MarkHot), as every other branch does,
        // and a plugin keeps it: the keys can play the plugin of the song
        bool interactive = voice.Instruments().Any() && (!crowd || voice.WorkerOnly);
        int ms = interactive ? ShortRoomMs : crowd ? CrowdMs : BackgroundMs;
        return new FuseBranch(voice, workers, (int)Math.Min(int.MaxValue, (long)voice.Input.SampleRate * ms / 1000), interactive);
    }

    /// <summary>Gets whether a pull would find frames (the reader; a thread that may wait always does).</summary>
    /// <returns>True when frames are there.</returns>
    /// <remarks>A chain that threw is ready: its silence is what it gives, and what reads it goes on.</remarks>
    public bool Ready() => FuseWorkers.MayWait || Volatile.Read(ref segWritten) > Volatile.Read(ref segRead) || Faulted;

    /// <summary>Gets the frames that can be read before the next possible jump (the reader); the whole ring when it is empty.</summary>
    /// <returns>The frames.</returns>
    public int Contiguous()
    {
        WaitData();
        if (debt > 0 || segRead >= Volatile.Read(ref segWritten)) return capacity;
        return segCounts[(int)(segRead % capacity)] - segOffset;
    }

    /// <summary>Gets the take frame the next read starts at (the reader), or -1 when it is not known.</summary>
    /// <returns>The frame.</returns>
    public long NextFrame()
    {
        WaitData();
        if (debt > 0 || segRead >= Volatile.Read(ref segWritten)) return expect;
        long first = segFrames[(int)(segRead % capacity)];
        return first >= 0 ? first + segOffset : -1;
    }

    /// <summary>Copies the next frames (the reader): what the ring does not have is silence and an underrun, and is dropped when it comes.</summary>
    /// <param name="into">The samples, interleaved.</param>
    /// <param name="frames">How many frames.</param>
    /// <returns>The frames: all of them, or fewer when they are kept (<see cref="KeepWhole"/>) and the ring is still being moved.</returns>
    public int Read(Span<int> into, int frames)
    {
        int got = ReadQuietly(into, frames, fewer: true);
        AskForMore();
        return got;
    }

    /// <summary>
    /// Reads for a reader that cannot come back for frames (a sum, a key): what is not there is silence, and is dropped when it comes, so that the reader stays in time
    /// with what it plays beside it. Also for a ring that is kept whole.
    /// </summary>
    /// <param name="into">The samples, interleaved.</param>
    /// <param name="frames">How many frames: all of them are given.</param>
    public void ReadInTime(Span<int> into, int frames)
    {
        ReadQuietly(into, frames);
        AskForMore();
    }

    /// <summary>Wakes a worker when the ring has room for a chunk (the reader, after its read).</summary>
    /// <returns>True when it did: one worker that looks finds every ring that wants frames, so a sum with many rings asks once.</returns>
    internal bool AskForMore()
    {
        if (CapacityFrames - HeldFrames < FillFrom) return false;
        workers.Wake(Interactive);
        return true;
    }

    /// <summary>The same read without waking a worker: a sum reads all its rings first and then asks for more (<see cref="AskForMore"/>).</summary>
    /// <param name="into">The samples, interleaved.</param>
    /// <param name="frames">How many frames.</param>
    /// <param name="fewer">Whether it may give fewer frames than asked.</param>
    /// <returns>The frames.</returns>
    internal int ReadQuietly(Span<int> into, int frames, bool fewer = false)
    {
        int done = 0;
        Waiting wait = default;
        DropStale();
        long there = Volatile.Read(ref written) - read;
        if (there < lowest) Volatile.Write(ref lowest, there);
        while (done < frames)
        {
            DropStale();
            if (segRead < Volatile.Read(ref segWritten))
            {
                int slot = (int)(segRead % capacity);
                int left = segCounts[slot] - segOffset;
                long at = segFrames[slot] >= 0 ? segFrames[slot] + segOffset : -1;
                if (align && at >= 0 && heardAt >= 0)
                {
                    // the first chunk after a resync: silence up to it when it is ahead of the reader, else its frames before the reader are dropped
                    if (at > heardAt)
                    {
                        int gap = (int)Math.Min(at - heardAt, frames - done);
                        into.Slice(done * channels, gap * channels).Clear();
                        done += gap;
                        heardAt += gap;
                        continue;
                    }

                    debt = heardAt - at;
                    align = false;
                    continue;
                }

                align = false;
                if (debt > 0)
                {
                    if (heardAt < 0 && at >= 0) heardAt = at + debt;
                    int skip = (int)Math.Min(debt, left);
                    Advance(slot, skip);
                    debt -= skip;
                    continue;
                }

                int k = Math.Min(left, frames - done);
                CopyOut(into.Slice(done * channels, k * channels), k);
                heardAt = at >= 0 ? at + k : -1;
                Advance(slot, k);
                done += k;
                continue;
            }

            if (FuseWorkers.MayWait && Volatile.Read(ref retired) == 0 && !Faulted)
            {
                // off the audio thread: fill it here when no worker does, else let the worker finish its chunk
                if (wait.GoesOn(this))
                {
                    if (!TryFill()) Thread.Yield();
                    continue;
                }
            }

            // no silence for frames that are kept: the reader comes back for them
            bool broken = Faulted;   // nothing comes any more: its silence is no miss of the machine, and there is nothing to catch up with
            if (fewer && !broken && Volatile.Read(ref kept) is not null && Volatile.Read(ref retired) == 0 && OnItsWay()) return done;
            into[(done * channels)..(frames * channels)].Clear();
            if (broken) debt = 0;
            else if (Volatile.Read(ref doneGen) == wantedGen && !align)
            {
                debt += frames - done;   // a seek still on its way is silence by design; an empty ring is a miss
                (gapHad, gapAsked) = (done, frames);
                Volatile.Write(ref gapAt, Stopwatch.GetTimestamp());
                Interlocked.Increment(ref underruns);
            }
            else Interlocked.Increment(ref seekGaps);

            if (expect >= 0) expect += frames - done;
            if (heardAt >= 0) heardAt += frames - done;
            done = frames;
        }

        // a branch that fell behind by more than twice its ring and fills at real time would pay the debt with every chunk for good (a silent bus, Forever
        // Electric 2026-12-17): it stutters instead (the owner's default): it moves to a ring ahead of the reader, a short gap, and is heard in time again
        if (debt > 2L * CapacityFrames && heardAt >= 0 && !align) Resync();
        return frames;
    }

    /// <summary>Asks the branch to play from a take frame (the reader's thread, or before anything reads): the worker moves the chain, the old frames are dropped.</summary>
    /// <param name="frame">The take frame.</param>
    public void SeekTo(long frame)
    {
        Interlocked.Exchange(ref seekFrame, frame);
        debt = 0;
        expect = -1;
        heardAt = -1;
        align = false;
        Interlocked.Increment(ref wantedGen);
        DropStale();
        workers.Wake(Interactive);
    }

    // the reader: the branch moves to a ring ahead of what the reader hears; the silence until it is there is no debt
    private void Resync()
    {
        Interlocked.Exchange(ref seekFrame, heardAt + CapacityFrames);
        debt = 0;
        align = true;
        Interlocked.Increment(ref resyncs);
        Interlocked.Increment(ref wantedGen);
        DropStale();
        workers.Wake(Interactive);
    }

    /// <summary>Lets go of the branch: the workers stop filling it and its takes are retired (not the audio thread).</summary>
    public void RetireAll()
    {
        workers.Unregister(this, first: Interlocked.Exchange(ref retired, 1) == 0);   // a tree and the hand-over may both let a branch go
        voice.LetGo();   // a tracker that walks to a far place stops there
        SpinWait spin = default;
        while (Volatile.Read(ref busy) == 1) spin.SpinOnce();
        voice.RetireAll();
    }

    /// <summary>Fills the ring until it is full or the time is up (off the audio thread: before Play, the short delay).</summary>
    /// <param name="timeoutMs">The longest wait.</param>
    /// <param name="reads">
    /// Whether the calling thread is what reads this ring. A ring under another one is read by whoever fills the ring above, also now: two threads that drop chunks at the same time
    /// drop a fresh one too, and all that follows is heard too early.
    /// </param>
    /// <returns>True when it is full.</returns>
    public bool FillUp(int timeoutMs, bool reads)
    {
        bool was = FuseWorkers.BeginWait(timeoutMs);
        try
        {
            Stopwatch clock = Stopwatch.StartNew();
            while (clock.ElapsedMilliseconds < timeoutMs)
            {
                if (Volatile.Read(ref retired) == 1) return false;
                if (reads) DropStale();   // Z111: before Play this thread is the reader: the chunks of before a seek make room
                if (IsFull(reads)) return true;
                if (!TryFill()) Thread.Yield();
            }

            return IsFull(reads);
        }
        finally
        {
            FuseWorkers.EndWait(was);
        }
    }

    /// <summary>Gets whether the ring has no room for another chunk and stands at the place asked for last, or gets nothing more (its chain threw).</summary>
    /// <param name="reads">Whether the calling thread reads it. If not, chunks of before a seek may stay until its reader drops them: they take room, so it gets no fuller.</param>
    /// <returns>True when it is full.</returns>
    internal bool IsFull(bool reads) =>
        Faulted || (CapacityFrames - (reads ? FreshFrames() : HeldFrames) < FillFrom && Volatile.Read(ref doneGen) == Volatile.Read(ref wantedGen));

    /// <summary>Gets whether the ring wants frames now and no worker fills it.</summary>
    /// <returns>True when a worker should take it.</returns>
    internal bool Wants() =>
        Volatile.Read(ref retired) == 0 && Volatile.Read(ref busy) == 0 && !Faulted
        && (Volatile.Read(ref doneGen) != Volatile.Read(ref wantedGen) || !Held())
        && (Volatile.Read(ref doneGen) != Volatile.Read(ref wantedGen) || CapacityFrames - HeldFrames >= FillFrom);

    /// <summary>Pulls one chunk of the chain into the ring (the writer: whoever holds it; a worker, or a reader that may wait).</summary>
    /// <returns>True when frames were written or a seek was done.</returns>
    internal bool TryFill()
    {
        if (Interlocked.CompareExchange(ref busy, 1, 0) != 0) return false;
        long gen = Interlocked.Read(ref wantedGen);
        try
        {
            if (Volatile.Read(ref retired) == 1 || faultedGen == gen) return false;
            bool sought = false;
            if (gen != doneGen)
            {
                long seekStart = Stopwatch.GetTimestamp();
                voice.SeekTo(Interlocked.Read(ref seekFrame));
                double seekMs = Stopwatch.GetElapsedTime(seekStart).TotalMilliseconds;
                if (seekMs > 50 && FuseChainHost.Trace is { } trace) trace($"seek of the branch of {BranchName()}: {seekMs:0} ms");
                Volatile.Write(ref doneGen, gen);
                sought = true;
            }

            LetComeIn();
            if (Held()) return sought;
            long free = CapacityFrames - (written - Volatile.Read(ref read));   // Z106: a hot ring holds only its short depth
            if (free <= 0) return sought;
            FeedTakes();
            voice.Input.ReadyNow();
            if (!voice.Ready())
            {
                Interlocked.Increment(ref starved);
                return sought;
            }

            // its takes are not read ahead yet: nothing is pulled, so it does not slip
            int n = (int)Math.Min(Math.Min(ChunkFrames, free), Math.Max(1, voice.Contiguous()));
            long first = voice.NextFrame();
            Span<int> s = scratch.AsSpan(0, n * channels);
            s.Clear();
            long began = Stopwatch.GetTimestamp();
            // only the frames the chain gave go into the ring (Z104): a take that was read ahead less far than the run gives fewer, and padding them with
            // silence would put this branch behind the others by as many frames for good (a stutter, then the parts out of time); the rest comes next time
            int got = Math.Min(n, voice.Pull(s, n));
            if (SlowOnPurpose is { } slow && got > 0 && slow.Block == (blockName ??= Block)) WasteUntil(began, got, voice.Input.SampleRate, slow.SecondsPerSecond);
            Interlocked.Add(ref costTicks, Stopwatch.GetTimestamp() - began);
            if (got < n) Interlocked.Increment(ref shortPulls);
            if (got <= 0) return sought;
            n = got;
            Interlocked.Add(ref costFrames, n);
            int at = (int)(written % capacity), first1 = Math.Min(n, capacity - at);
            s[..(first1 * channels)].CopyTo(ring.AsSpan(at * channels));
            if (first1 < n) s[(first1 * channels)..].CopyTo(ring.AsSpan(0));
            int slot = (int)(segWritten % capacity);
            segFrames[slot] = first;
            segCounts[slot] = n;
            segGens[slot] = gen;
            Volatile.Write(ref written, written + n);
            Volatile.Write(ref segWritten, segWritten + 1);   // last: the frames and the chunk are there before the reader sees it
            return true;
        }
#pragma warning disable CA1031 // on the thread of a worker nothing is above this: an exception that leaves it ends the program
        catch (Exception ex)
#pragma warning restore CA1031
        {
            Interlocked.Increment(ref faultCount);
            Volatile.Write(ref faultedGen, gen);
            Volatile.Write(ref doneGen, gen);   // also when the jump itself threw: what waits until this ring is at its place goes on without it
            // a chain that is taken away while a worker is in it may find its takes closed: nobody hears it any more
            if (Volatile.Read(ref retired) == 0) faults.Tell($"{BranchName()} is silent until the next jump or Play", ex);
            return false;
        }
        finally
        {
            Volatile.Write(ref busy, 0);
        }
    }

    /// <summary>Gets how many takes this branch's worker reads ahead for (Z104).</summary>
    public int Takes => takes.Length;

    // Z104: the takes under the chain are read ahead here, by the writer, so the work of a big tree is spread over the workers and not left to one
    // feeder thread; a take keeps its own ring, so this is the same reading ahead, on another thread
    private void FeedTakes()
    {
        for (int i = 0; i < takes.Length; i++)
        {
            try
            {
                if (FuseWorkers.IsPatient) takes[i].Pump();   // it waits for a feeder that reads now
                else takes[i].TryPump();
            }
#pragma warning disable CA1031 // as the feeder does: a take that cannot be read is silent, and the chain it plays in goes on
            catch (Exception ex)
#pragma warning restore CA1031
            {
                takes[i].Fail(ex);
            }
        }
    }

    /// <summary>
    /// How long a reader that may wait goes on for one chunk: a quarter of a second when nobody can make it (the sound is over), and as long as its patience while another thread is making it. A
    /// worker that got no core, or that read a file from a slow disk, took longer than the quarter, and the reader heard silence in the middle of a take.
    /// </summary>
    private struct Waiting
    {
        private static readonly long Nobody = Stopwatch.Frequency / 4;
        private long until;
        private long end;

        public bool GoesOn(FuseBranch ring)
        {
            long now = Stopwatch.GetTimestamp();
            if (end == 0) (until, end) = (now + Nobody, now + FuseWorkers.Patience);
            else if (Volatile.Read(ref ring.busy) == 1) until = now + Nobody;
            return now < Math.Min(until, end);
        }
    }

    // a reader that may wait (a worker, a warm-up) waits for the next chunk, so the take frame it asks for is that of the frames it will read
    private void WaitData()
    {
        DropStale();
        if (!FuseWorkers.MayWait || debt > 0) return;
        Waiting wait = default;
        while (segRead >= Volatile.Read(ref segWritten) && Volatile.Read(ref retired) == 0 && !Faulted && wait.GoesOn(this))
        {
            if (!TryFill()) Thread.Yield();
            DropStale();
        }
    }

    // the reader drops the chunks of a seek it has asked to leave
    private void DropStale()
    {
        long published = Volatile.Read(ref segWritten);
        while (segRead < published)
        {
            int slot = (int)(segRead % capacity);
            if (segGens[slot] >= wantedGen) return;
            BeforeDrop?.Invoke();
            int left = segCounts[slot] - segOffset;
            segOffset = 0;
            Volatile.Write(ref segRead, segRead + 1);
            Volatile.Write(ref read, read + left);
        }
    }

    private void Advance(int slot, int frames)
    {
        segOffset += frames;
        long first = segFrames[slot];
        expect = first >= 0 ? first + segOffset : -1;
        if (segOffset >= segCounts[slot])
        {
            segOffset = 0;
            Volatile.Write(ref segRead, segRead + 1);
        }

        Volatile.Write(ref read, read + frames);   // last: the writer may use the room once the frames are copied
    }

    private void CopyOut(Span<int> into, int frames)
    {
        int at = (int)(read % capacity), first = Math.Min(frames, capacity - at);
        ring.AsSpan(at * channels, first * channels).CopyTo(into);
        if (first < frames) ring.AsSpan(0, (frames - first) * channels).CopyTo(into[(first * channels)..]);
    }
}
