using System.Collections.Concurrent;
using System.Security.Cryptography;

namespace Ample.Engine.Segments;

/// <summary>
/// The state ledger of plan/pulse/segments-on-demand.md (steps 2 and T1b). Two things live here. The transitions are cheap and kept for good: (fingerprint of a block, hash of its
/// state, key of the bar) gives the hash of the state after the bar, so a planner that finds a transition never renders the bar. The payloads (the saved state itself, one
/// <c>long[]</c> per instrument or effect) are what costs memory, and they are checkpoints: a payload is kept at bar 0, at every <see cref="Spacing"/> bars, and for a few bars
/// around the place that was asked for last (<see cref="Dense"/>); the rest is dropped when the bytes go over <see cref="MaxStateBytes"/>, the farthest from the playhead first.
/// A payload that is not held is made again from the nearest earlier one by advancing bars (the planner does that and checks the hash it gets), so the bound costs time, never
/// exactness. One lock guards the payloads, the checkpoint slots and the counters. The transitions are a concurrent table with a claim per transition (a bar is rendered by the
/// one request that holds the claim, the others wait and then find it, and a second write of a transition must equal the first), and the progress of the background walk
/// (how far each block's chain has come, which blocks it gave up on) lives here too, so whatever walks reads the same numbers (plan/pulse/parallel-planner.md S1, S5).
/// </summary>
internal sealed class StateLedger
{
    private readonly object sync = new();   // guards: States, the slots, the reference counts and the byte counters; never held while a bar is rendered
    private readonly Dictionary<(string Block, int Bar), string> slots = [];
    private readonly Dictionary<string, int> refs = new(StringComparer.Ordinal);
    private long bytes, peak, evicted, recomputedBars;
    private int playhead;

    // the held payloads by their hash (a checkpoint is a payload that a slot of a block and a bar points at); every access is under sync
    private Dictionary<string, long[]> States { get; } = new(StringComparer.Ordinal);

    /// <summary>Gets how many payloads are held now.</summary>
    public int HeldStates
    {
        get
        {
            lock (sync) return States.Count;
        }
    }

    /// <summary>Gets the size in bytes of the largest payload held now (0 when none).</summary>
    public long LargestStateBytes
    {
        get
        {
            lock (sync) return States.Count == 0 ? 0 : States.Values.Max(s => 8L * s.Length);
        }
    }

    /// <summary>Gets the transitions: (fingerprint of a block, hash of its state, key of the bar) to the hash of the state after the bar. Write only through <see cref="Record"/>.</summary>
    public ConcurrentDictionary<string, string> Transitions { get; } = new(StringComparer.Ordinal);

    private readonly object claimLock = new();   // guards: claims and the users of each claim
    private readonly Dictionary<string, TransitionGate> claims = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, WalkProgress> walks = new(StringComparer.Ordinal);
    private int advanced, reused;

    /// <summary>Gets the transitions that had to be computed (a bar was rendered).</summary>
    public int Advanced => Volatile.Read(ref advanced);

    /// <summary>Gets the transitions that were found.</summary>
    public int Reused => Volatile.Read(ref reused);

    /// <summary>Counts a bar that was rendered.</summary>
    public void CountAdvanced() => Interlocked.Increment(ref advanced);

    /// <summary>Gets how many bar states a render wrote down on its way, so no state pass rendered the bar again.</summary>
    public long Learned => Interlocked.Read(ref learned);

    private long learned;

    /// <summary>Counts a state learned from a render.</summary>
    public void CountLearned() => Interlocked.Increment(ref learned);

    /// <summary>Counts a bar that was found.</summary>
    public void CountReused() => Interlocked.Increment(ref reused);

    /// <summary>
    /// Writes a transition. The first write wins; a second write of the same transition must say the same (a bar made from the same state and the same input gives the same state,
    /// or a twin is not deterministic and every exactness claim is void), else it throws.
    /// </summary>
    /// <param name="transition">The transition.</param>
    /// <param name="next">The hash of the state after the bar.</param>
    public void Record(string transition, string next)
    {
        string existing = Transitions.GetOrAdd(transition, next);
        if (existing != next) throw new CheckpointMismatchException($"the transition {transition} made two different states ({existing} and {next})");
    }

    /// <summary>
    /// Takes the claim on one transition: the request that holds it renders the bar, any other request for the same transition waits (in slices of 5 ms, calling
    /// <paramref name="poll"/>, which throws when the waiter is not wanted any more) and then finds the transition recorded. Held while one bar is rendered, never longer.
    /// </summary>
    /// <param name="transition">The transition.</param>
    /// <param name="poll">Called while waiting.</param>
    /// <returns>The claim; dispose it when the transition is recorded (or the attempt ended).</returns>
    public IDisposable Claim(string transition, Action? poll = null)
    {
        TransitionGate gate;
        lock (claimLock)
        {
            if (!claims.TryGetValue(transition, out TransitionGate? known)) claims[transition] = known = new TransitionGate();
            known.Users++;
            gate = known;
        }

        try
        {
            if (poll is null) Monitor.Enter(gate);
            else
            {
                while (!Monitor.TryEnter(gate, 5)) poll();
            }
        }
        catch
        {
            Leave(transition, gate);
            throw;
        }

        return new Held(this, transition, gate);
    }

    /// <summary>Gets how many transitions are claimed or waited for now (a test).</summary>
    public int ClaimCount
    {
        get
        {
            lock (claimLock) return claims.Count;
        }
    }

    /// <summary>Gets the progress of the background walk of one planner (its scope); many fronts of one planner share it.</summary>
    /// <param name="scope">What names the planner (two planners that share a ledger have a different song state, so a block of the same name is another chain).</param>
    /// <returns>The progress.</returns>
    public WalkProgress WalkOf(string scope) => walks.GetOrAdd(scope, static _ => new WalkProgress());

    private void Leave(string transition, TransitionGate gate)
    {
        lock (claimLock)
        {
            if (--gate.Users == 0) claims.Remove(transition);
        }
    }

    private sealed class TransitionGate
    {
        public int Users { get; set; }   // guarded by claimLock
    }

    private sealed class Held(StateLedger owner, string transition, TransitionGate gate) : IDisposable
    {
        private int done;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref done, 1) != 0) return;
            Monitor.Exit(gate);
            owner.Leave(transition, gate);
        }
    }

    /// <summary>Gets how many bars apart the checkpoints are kept in the long run (at least 1).</summary>
    public int Spacing { get; init; } = 8;

    /// <summary>Gets how many of the newest bars of a block are held as well (0: none), so what reads a block a bar behind its front, or a small step back, does not advance.</summary>
    public int Dense { get; init; } = 3;

    /// <summary>Gets the bytes of payloads above which the farthest checkpoints are dropped (bar 0 and the one just made stay, so one state alone can pass it).</summary>
    public long MaxStateBytes { get; init; } = 512L << 20;

    /// <summary>Gets the bytes of the payloads held now.</summary>
    public long StateBytes => Interlocked.Read(ref bytes);

    /// <summary>Gets the most bytes of payloads held at any moment.</summary>
    public long PeakStateBytes => Interlocked.Read(ref peak);

    /// <summary>Gets how many checkpoint slots (a block at a bar) point at a payload.</summary>
    public int Checkpoints
    {
        get
        {
            lock (sync) return slots.Count;
        }
    }

    /// <summary>Gets how many checkpoints were dropped to stay under <see cref="MaxStateBytes"/>.</summary>
    public long Evicted => Interlocked.Read(ref evicted);

    /// <summary>Gets how many bars were rendered again to get a payload that had been dropped.</summary>
    public long RecomputedBars => Interlocked.Read(ref recomputedBars);

    /// <summary>Gets or sets the bar that was asked for last by a caller that waits for it (not by the background walk); eviction keeps what is near it.</summary>
    public int Playhead
    {
        get => Volatile.Read(ref playhead);
        set => Volatile.Write(ref playhead, value);
    }

    /// <summary>Gets a value indicating whether the state at a bar line is kept for good (bar 0 and every spacing-th bar).</summary>
    /// <param name="bar">The bar.</param>
    /// <returns>True for a long-run checkpoint.</returns>
    public bool Keeps(int bar) => bar == 0 || bar % Math.Max(1, Spacing) == 0;

    /// <summary>Gets the hash that names a state.</summary>
    /// <param name="state">The saved state.</param>
    /// <returns>The hash.</returns>
    public static string HashOf(long[] state)
    {
        byte[] data = new byte[8 * state.Length];
        for (int i = 0; i < state.Length; i++) BitConverter.TryWriteBytes(data.AsSpan(8 * i), state[i]);
        return Convert.ToHexString(SHA256.HashData(data))[..32];
    }

    /// <summary>Gets a held payload.</summary>
    /// <param name="hash">The hash of the state.</param>
    /// <param name="state">The payload, when held.</param>
    /// <returns>True when it is held.</returns>
    public bool TryGetState(string hash, out long[] state)
    {
        lock (sync) return States.TryGetValue(hash, out state!);
    }

    /// <summary>Gets a value indicating whether a block's state at a bar line is held as a checkpoint now.</summary>
    /// <param name="block">The block.</param>
    /// <param name="bar">The bar line.</param>
    /// <returns>True when held.</returns>
    public bool Holds(string block, int bar)
    {
        lock (sync) return slots.TryGetValue((block, bar), out string? hash) && States.ContainsKey(hash);
    }

    /// <summary>Counts bars that were rendered again for a dropped payload.</summary>
    /// <param name="bars">How many.</param>
    public void CountRecomputed(int bars) => Interlocked.Add(ref recomputedBars, bars);

    /// <summary>
    /// Keeps a payload as the checkpoint of a block at a bar. The newest <see cref="Dense"/> bars of a block are held next to the long-run checkpoints (a bar that is not a checkpoint
    /// lets go <see cref="Dense"/> bars later), and when the bytes are over the bound the farthest checkpoints from the playhead are dropped (never bar 0, never this one).
    /// </summary>
    /// <param name="block">The block.</param>
    /// <param name="bar">The bar line the state belongs to.</param>
    /// <param name="hash">The hash of the state.</param>
    /// <param name="state">The state.</param>
    public void Retain(string block, int bar, string hash, long[] state)
    {
        lock (sync)
        {
            (string, int) key = (block, bar);
            if (slots.TryGetValue(key, out string? old))
            {
                if (old == hash && States.ContainsKey(hash)) return;
                Unref(old);
            }

            slots[key] = hash;
            refs[hash] = refs.GetValueOrDefault(hash) + 1;
            if (States.TryAdd(hash, state))
            {
                bytes += 8L * state.Length;
                if (bytes > peak) peak = bytes;
            }

            int behind = bar - Math.Max(1, Dense);
            if (Dense > 0 && behind > 0 && !Keeps(behind)) DropSlot((block, behind));
            if (bytes > MaxStateBytes) Trim(key);
        }
    }

    private void DropSlot((string, int) key)
    {
        if (slots.Remove(key, out string? hash)) Unref(hash);
    }

    private void Unref(string hash)
    {
        if (!refs.TryGetValue(hash, out int n)) return;
        if (n > 1)
        {
            refs[hash] = n - 1;
            return;
        }

        refs.Remove(hash);
        if (States.Remove(hash, out long[]? gone)) bytes -= 8L * gone.Length;
    }

    // called under the lock: down to nine tenths of the bound at once, so the next put does not have to do it again; the long-run checkpoints go last, the far ones first
    private void Trim((string, int) protectedKey)
    {
        long goal = MaxStateBytes - (MaxStateBytes / 10);
        int head = Playhead;
        List<(string Block, int Bar)> order = [.. slots.Keys.Where(k => k.Bar != 0 && k != protectedKey)];
        order.Sort((x, y) =>
        {
            int byKind = Keeps(x.Bar).CompareTo(Keeps(y.Bar));
            return byKind != 0 ? byKind : Math.Abs(y.Bar - head).CompareTo(Math.Abs(x.Bar - head));
        });
        foreach ((string Block, int Bar) victim in order)
        {
            if (bytes <= goal) break;
            DropSlot(victim);
            evicted++;
        }
    }
}

/// <summary>
/// How far the background walk has come, per block of one planner: the bar the block's chain has reached (its frontier, the number the walk picks the block furthest behind by),
/// and the blocks the walk gave up on (a shape the twins cannot save). Made by <see cref="StateLedger.WalkOf"/>; every number is safe to read and write from many threads.
/// </summary>
internal sealed class WalkProgress
{
    private readonly ConcurrentDictionary<string, int> frontiers = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, byte> failed = new(StringComparer.Ordinal);
    private readonly HashSet<string> inFlight = new(StringComparer.Ordinal);   // guarded by PickLock: the blocks a lane advances now
    private WalkTarget target = WalkTarget.None;   // an immutable object swapped by reference
    private int epoch;

    /// <summary>Gets the lock that guards the set of blocks in flight and the decision of which block a lane takes next; held for one scan of the blocks, never while a bar is rendered.</summary>
    public object PickLock { get; } = new();

    /// <summary>Gets the place the walk works towards first (the last seek), with the bar each block of it must reach.</summary>
    public WalkTarget Target => Volatile.Read(ref target);

    /// <summary>Takes the generation of a seek request; take it before the (slow) work out of what the seek needs, so that a request that began later is the newer one.</summary>
    /// <returns>The generation (rises with every call).</returns>
    public int NextTicket() => Interlocked.Increment(ref epoch);

    /// <summary>Makes a seek the walk's target unless a newer request (a higher ticket) already did; the bars already finished stay.</summary>
    /// <param name="ticket">The generation taken by <see cref="NextTicket"/> when the request began.</param>
    /// <param name="bar">The bar the seek asked for.</param>
    /// <param name="needed">For each block the bar its state must reach for the seek.</param>
    /// <returns>True when this request is the target now; false when a newer one was published first.</returns>
    public bool SetTarget(int ticket, int bar, IReadOnlyDictionary<string, int> needed)
    {
        WalkTarget mine = new(ticket, bar, needed);
        while (true)
        {
            WalkTarget current = Volatile.Read(ref target);
            if (current.Epoch >= ticket) return false;
            if (Interlocked.CompareExchange(ref target, mine, current) == current) return true;
        }
    }

    /// <summary>Gets a value indicating whether a lane advances the block now; call under <see cref="PickLock"/>.</summary>
    /// <param name="block">The block.</param>
    /// <returns>True when in flight.</returns>
    public bool IsInFlight(string block) => inFlight.Contains(block);

    /// <summary>Takes the block for a lane; call under <see cref="PickLock"/>.</summary>
    /// <param name="block">The block.</param>
    public void Claim(string block) => inFlight.Add(block);

    /// <summary>Lets go of a block a lane advanced (finished, failed or stopped).</summary>
    /// <param name="block">The block.</param>
    public void Release(string block)
    {
        lock (PickLock) inFlight.Remove(block);
    }

    /// <summary>Gets how many blocks lanes advance now.</summary>
    public int InFlightCount
    {
        get
        {
            lock (PickLock) return inFlight.Count;
        }
    }

    /// <summary>Gets the blocks given up on.</summary>
    public IReadOnlyCollection<string> Failed => [.. failed.Keys];

    /// <summary>Gets the bar a block's chain has reached (0 before its first step).</summary>
    /// <param name="block">The block.</param>
    /// <returns>The bar.</returns>
    public int Frontier(string block) => frontiers.GetValueOrDefault(block);

    /// <summary>Raises a block's frontier (never lowers it).</summary>
    /// <param name="block">The block.</param>
    /// <param name="bar">The bar the chain has reached.</param>
    public void Raise(string block, int bar) => frontiers.AddOrUpdate(block, bar, (_, old) => Math.Max(old, bar));

    /// <summary>Gets a value indicating whether the walk gave up on a block.</summary>
    /// <param name="block">The block.</param>
    /// <returns>True when given up.</returns>
    public bool HasFailed(string block) => failed.ContainsKey(block);

    /// <summary>Records that the walk gives up on a block.</summary>
    /// <param name="block">The block.</param>
    public void Fail(string block) => failed.TryAdd(block, 0);
}

/// <summary>Where the walk works first: the state each block needs at the bar of a seek (the blocks the seek reads and what they read), and which seek it was.</summary>
/// <param name="Epoch">Rises with every new target (0: none yet).</param>
/// <param name="Bar">The bar of the seek.</param>
/// <param name="Needed">Block to the bar its state must reach; a block that is not here is not needed by the seek.</param>
internal sealed record WalkTarget(int Epoch, int Bar, IReadOnlyDictionary<string, int> Needed)
{
    /// <summary>Gets the target before any seek: nothing is needed, every block is walked furthest behind first.</summary>
    public static WalkTarget None { get; } = new(0, 0, new Dictionary<string, int>());
}
