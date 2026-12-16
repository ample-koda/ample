namespace Ample.Engine.Segments;

/// <summary>A range of absolute frames, start inclusive and end exclusive.</summary>
/// <param name="Start">The first frame.</param>
/// <param name="End">The frame after the last one.</param>
public readonly record struct SegmentRange(long Start, long End)
{
    /// <summary>Gets the number of frames.</summary>
    public long Length => End - Start;
}

/// <summary>What a producer made for a segment: the samples, the work it took, and whether they are exactly the bytes of the take.</summary>
/// <param name="Samples">One array per channel, <c>end - start</c> samples each (16 bit values, the layout of a take).</param>
/// <param name="CostFrames">The frames computed to make this (a later policy evicts by recomputation cost per byte).</param>
/// <param name="Exact">True when every sample is what Build would have made; a result that is not exact is returned to the caller but never stored.</param>
public readonly record struct SegmentMade(short[][] Samples, long CostFrames, bool Exact);

/// <summary>Which segment a <see cref="SegmentStore"/> drops first when it needs room.</summary>
public enum SegmentEviction
{
    /// <summary>The segment that was used longest ago.</summary>
    LeastRecentlyUsed,

    /// <summary>
    /// The segment that is cheapest to make again for the room it takes: the lowest of <c>(CostFrames / bytes) / (1 + age / segments)</c>, where age is the number of store
    /// operations since the segment was last read or published and <c>segments</c> the number held. A segment that has not been used for about as many operations as there are
    /// segments counts half as much; so an old expensive segment does not stay for ever, and among equal costs per byte the oldest goes first (ties: the oldest).
    /// </summary>
    CostAware,
}

/// <summary>A snapshot of the counters of a <see cref="SegmentStore"/>.</summary>
public sealed record SegmentStoreStats
{
    /// <summary>Gets the requests that were served completely from held segments.</summary>
    public long Hits { get; init; }

    /// <summary>Gets the requests that some held segment covered in part (nothing was copied).</summary>
    public long PartialHits { get; init; }

    /// <summary>Gets the requests that no held segment touched.</summary>
    public long Misses { get; init; }

    /// <summary>Gets the frames (per channel) served by hits.</summary>
    public long FramesServed { get; init; }

    /// <summary>Gets the frames (per channel) that were published and stored.</summary>
    public long FramesPublished { get; init; }

    /// <summary>Gets the sum of the recorded cost of what was published (frames computed to make it).</summary>
    public long CostFramesPublished { get; init; }

    /// <summary>Gets the bytes held now.</summary>
    public long BytesHeld { get; init; }

    /// <summary>Gets the most bytes held at one time.</summary>
    public long PeakBytes { get; init; }

    /// <summary>Gets the segments held now.</summary>
    public int Segments { get; init; }

    /// <summary>Gets the segments removed to stay in the budget.</summary>
    public long Evictions { get; init; }

    /// <summary>Gets the sum of the recorded cost (frames computed) of the segments that were evicted: what making them again would take.</summary>
    public long EvictedCostFrames { get; init; }

    /// <summary>Gets the segments removed by <see cref="SegmentStore.Invalidate"/>.</summary>
    public long Invalidated { get; init; }

    /// <summary>Gets the publishes that were skipped because a held segment already contained the range.</summary>
    public long Duplicates { get; init; }

    /// <summary>Gets the publishes refused because the segment alone is larger than the budget.</summary>
    public long TooLarge { get; init; }

    /// <summary>Gets the results of <see cref="SegmentStore.GetOrMake(string,long,long,Func{SegmentMade},CancellationToken)"/> that were not exact and so not stored.</summary>
    public long NotExact { get; init; }

    /// <summary>Gets the callers that waited on a claim and then found the segment made by another producer.</summary>
    public long SharedWaits { get; init; }

    /// <summary>Gets the coarse segments made by <see cref="SegmentStore.Coarsen"/> (each replaced several stable one-bar segments).</summary>
    public long Coarsened { get; init; }

    /// <summary>Gets the counters of the disk tier (<c>cache.disk.*</c>), or null when the store has none.</summary>
    public SegmentDiskStats? Disk { get; init; }
}

/// <summary>
/// A store of EXACT audio segments in memory, a small engine-level capability (phase 4 of plan/pulse/segments-on-demand.md; nothing here knows Pulse). A segment is the
/// bytes of a block's take for the frames <c>[start, end)</c> under a content key (the identity of everything the bytes depend on, made by the caller). Boundaries lie on the
/// canonical dyadic grid of bars (11.1): a segment of 2^j bars starts at a multiple of 2^j bars, so two segments nest or do not overlap, and any request that held segments cover
/// is served by slicing a larger one or concatenating smaller ones. Only exact segments exist: there is no way to publish an approximate one (<see cref="Publish"/> has no flag
/// for it; <see cref="GetOrMake(string,long,long,Func{SegmentMade},CancellationToken)"/> drops a result whose <see cref="SegmentMade.Exact"/> is false). Different content keys are never mixed.
/// </summary>
/// <remarks>
/// Thread safe. One lock guards only the index (lookups, counters, eviction decisions); copying samples happens outside it (a held segment is never changed, eviction only drops the
/// reference). Producers of the same <c>(key, start, end)</c> are serialised by a keyed claim, never by a global lock. This is not on the audio thread: it allocates freely
/// (a copy on publish, the arrays of a result). The eviction policy is chosen at construction: least recently used (the default), or by recomputation cost per byte with recency.
/// </remarks>
public sealed class SegmentStore
{
    private readonly object index = new();
    private readonly Dictionary<string, List<Entry>> byKey = new(StringComparer.Ordinal);
    private readonly long budgetBytes;
    private readonly long barFrames;
    private readonly int maxBars;
    private readonly SegmentEviction eviction;
    private readonly ISegmentDisk? disk;
    private long tick;
    private long evictedCost;
    private long hits, partial, misses, framesServed, framesPublished, costPublished, bytes, peak, evictions, invalidated, duplicates, tooLarge, notExact, sharedWaits, coarsened;
    private int count;

    private readonly object claimLock = new();
    private readonly Dictionary<(string Key, long Start, long End), ClaimGate> claims = [];

    /// <summary>Initializes a new instance of the <see cref="SegmentStore"/> class.</summary>
    /// <param name="budgetBytes">The most bytes of samples held (2 bytes per sample); a segment larger than this is not stored.</param>
    /// <param name="barFrames">Frames in a bar (an integer in AMPLE); the unit of the dyadic grid.</param>
    /// <param name="maxSegmentBars">The largest segment in bars, a power of two (the plan bounds a segment to 1 s to 16 s; 8 bars is 16 s at 120 BPM).</param>
    /// <param name="eviction">Which segment goes first when the budget is full.</param>
    /// <param name="disk">The optional persistent tier: exact segments that a new store over the same bank finds again (null: memory only).</param>
    public SegmentStore(long budgetBytes, long barFrames, int maxSegmentBars = 8, SegmentEviction eviction = SegmentEviction.LeastRecentlyUsed, ISegmentDisk? disk = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(budgetBytes);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(barFrames, 0);
        if (maxSegmentBars < 1 || (maxSegmentBars & (maxSegmentBars - 1)) != 0) throw new ArgumentOutOfRangeException(nameof(maxSegmentBars), "a power of two");
        this.budgetBytes = budgetBytes;
        this.barFrames = barFrames;
        maxBars = maxSegmentBars;
        this.eviction = eviction;
        this.disk = disk;
    }

    /// <summary>Makes a small store of the same grid and policy and no disk tier, for work whose segments must not push out what a person plays (the background walk).</summary>
    /// <param name="budget">The most bytes of samples it holds.</param>
    /// <returns>The new store.</returns>
    public SegmentStore Scratch(long budget) => new(budget, barFrames, maxBars, eviction, null);

    /// <summary>Gets the frames in a bar.</summary>
    public long BarFrames => barFrames;

    /// <summary>Gets the bar span of <c>[a, b)</c>: the smallest bar-aligned range that contains it.</summary>
    /// <param name="a">The first frame (not negative).</param>
    /// <param name="b">The frame after the last one.</param>
    /// <returns>The aligned range.</returns>
    public SegmentRange Aligned(long a, long b)
    {
        if (a < 0 || b < a) throw new ArgumentOutOfRangeException(nameof(a));
        return new SegmentRange(a / barFrames * barFrames, (b + barFrames - 1) / barFrames * barFrames);
    }

    /// <summary>Splits a bar-aligned range into the largest canonical dyadic segments (a segment of 2^j bars starts at a multiple of 2^j bars; at most the maximum size).</summary>
    /// <param name="start">A multiple of the bar.</param>
    /// <param name="end">A multiple of the bar.</param>
    /// <returns>The segments in order.</returns>
    public IReadOnlyList<SegmentRange> Cover(long start, long end)
    {
        if (start < 0 || end < start || start % barFrames != 0 || end % barFrames != 0) throw new ArgumentException("a range on bar lines");
        List<SegmentRange> list = [];
        long pos = start / barFrames, last = end / barFrames;
        while (pos < last)
        {
            long size = maxBars;
            while (size > 1 && (pos % size != 0 || pos + size > last)) size >>= 1;
            list.Add(new SegmentRange(pos * barFrames, (pos + size) * barFrames));
            pos += size;
        }

        return list;
    }

    /// <summary>Serves <c>[start, end)</c> completely from held segments, or copies nothing. Counts a hit, a partial hit (some frames are held) or a miss.</summary>
    /// <param name="key">The content key.</param>
    /// <param name="start">The first frame.</param>
    /// <param name="end">The frame after the last one.</param>
    /// <param name="destination">One array per channel; the frames go to <c>destOffset ..</c>.</param>
    /// <param name="destOffset">Where in each channel array the first frame goes.</param>
    /// <returns>True when every frame was copied.</returns>
    public bool TryRead(string key, long start, long end, short[][] destination, int destOffset = 0) => Read(key, start, end, destination, destOffset, true);

    /// <summary>Gets the parts of <c>[start, end)</c> that no held segment covers (no counters change).</summary>
    /// <param name="key">The content key.</param>
    /// <param name="start">The first frame.</param>
    /// <param name="end">The frame after the last one.</param>
    /// <returns>The gaps in order; empty when everything is held.</returns>
    public IReadOnlyList<SegmentRange> Missing(string key, long start, long end)
    {
        ArgumentNullException.ThrowIfNull(key);
        List<SegmentRange> gaps = [];
        lock (index)
        {
            byKey.TryGetValue(key, out List<Entry>? list);
            long pos = start;
            while (pos < end)
            {
                Entry? best = Best(list, pos);
                if (best is null)
                {
                    long next = end;
                    if (list is not null)
                    {
                        foreach (Entry e in list)
                        {
                            if (e.Start > pos && e.Start < next) next = e.Start;
                        }
                    }

                    gaps.Add(new SegmentRange(pos, next));
                    pos = next;
                }
                else
                {
                    pos = best.End;
                }
            }
        }

        return gaps;
    }

    /// <summary>
    /// Stores an EXACT segment (a copy of the samples). The caller guarantees the bytes are the take's; nothing here can tell, and there is deliberately no way to say otherwise.
    /// </summary>
    /// <param name="key">The content key.</param>
    /// <param name="start">The first frame (on the dyadic grid).</param>
    /// <param name="end">The frame after the last one (the size is 2^j bars, at most the maximum).</param>
    /// <param name="samples">One array per channel of <c>end - start</c> samples.</param>
    /// <param name="costFrames">The frames computed to make it.</param>
    /// <returns>True when it is held now; false when a held segment already contains it or it does not fit the budget.</returns>
    public bool Publish(string key, long start, long end, short[][] samples, long costFrames)
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(samples);
        CheckGrid(start, end);
        if (samples.Length == 0) throw new ArgumentException("no channels", nameof(samples));
        long length = end - start;
        foreach (short[] channel in samples)
        {
            if (channel.LongLength != length) throw new ArgumentException("every channel must hold exactly end - start samples", nameof(samples));
        }

        long size = length * samples.Length * sizeof(short);
        lock (index)
        {
            if (size > budgetBytes)
            {
                tooLarge++;
                return false;
            }

            byKey.TryGetValue(key, out List<Entry>? list);
            if (list is not null)
            {
                foreach (Entry e in list)
                {
                    if (e.Start <= start && e.End >= end && e.Data.Length == samples.Length)
                    {
                        e.LastUsed = ++tick;
                        duplicates++;
                        return false;
                    }
                }
            }

            while (bytes + size > budgetBytes && EvictOne()) { }
            if (bytes + size > budgetBytes) return false;
            if (!byKey.TryGetValue(key, out list)) byKey[key] = list = [];
            short[][] copy = new short[samples.Length][];
            for (int c = 0; c < samples.Length; c++) copy[c] = (short[])samples[c].Clone();
            list.Add(new Entry(start, end, copy, costFrames, size) { LastUsed = ++tick });
            bytes += size;
            count++;
            peak = Math.Max(peak, bytes);
            framesPublished += length;
            costPublished += costFrames;
            return true;
        }
    }

    /// <summary>
    /// Returns the exact segment <c>[start, end)</c>: from the store when held (also by slicing or concatenating), else made once by <paramref name="make"/> under a keyed claim
    /// (a second caller of the same range waits and then finds it). A result that is not exact is returned but not stored.
    /// </summary>
    /// <param name="key">The content key.</param>
    /// <param name="start">The first frame.</param>
    /// <param name="end">The frame after the last one.</param>
    /// <param name="make">Makes the segment; runs under the claim of this exact range only.</param>
    /// <param name="cancellationToken">Stops the wait for a claim.</param>
    /// <returns>New arrays (the caller may change them) of <c>end - start</c> samples per channel.</returns>
    public short[][] GetOrMake(string key, long start, long end, Func<SegmentMade> make, CancellationToken cancellationToken = default) =>
        GetOrMake(key, start, end, make, null, cancellationToken);

    /// <summary>The same, and the wait for a claim also stops when <paramref name="obsolete"/> turns true (checked every few milliseconds).</summary>
    /// <param name="key">The content key.</param>
    /// <param name="start">The first frame.</param>
    /// <param name="end">The frame after the last one.</param>
    /// <param name="make">Makes the segment; runs under the claim of this exact range only.</param>
    /// <param name="obsolete">True when nobody wants the segment any more (null: never).</param>
    /// <param name="cancellationToken">Stops the wait for a claim.</param>
    /// <returns>New arrays of <c>end - start</c> samples per channel.</returns>
    public short[][] GetOrMake(string key, long start, long end, Func<SegmentMade> make, Func<bool>? obsolete, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(make);
        CheckGrid(start, end);
        int channels = ChannelsOf(key);
        if (channels > 0)
        {
            short[][] fresh = NewArrays(channels, end - start);
            if (Read(key, start, end, fresh, 0, true)) return fresh;
        }
        else
        {
            lock (index) misses++;
        }

        using IDisposable claim = Claim(key, start, end, obsolete, cancellationToken);
        channels = ChannelsOf(key);
        if (channels > 0)
        {
            short[][] again = NewArrays(channels, end - start);
            if (Read(key, start, end, again, 0, false))
            {
                lock (index)
                {
                    sharedWaits++;
                    hits++;
                    framesServed += end - start;
                }

                return again;
            }
        }

        // the second tier, still under the claim: one disk read per segment however many ask, and nobody makes what is on disk
        if (disk is not null && disk.TryLoad(key, start, end, out short[][] stored))
        {
            Publish(key, start, end, stored, 0);
            return stored;
        }

        // not that exact range: whatever segments of this key, in memory and on disk together, cover it (a larger one is sliced, several smaller ones are joined)
        if (disk is not null && LoadCover(key, start, end))
        {
            channels = ChannelsOf(key);
            short[][] joined = NewArrays(channels, end - start);
            if (channels > 0 && Read(key, start, end, joined, 0, false))
            {
                lock (index)
                {
                    hits++;
                    framesServed += end - start;
                }

                return joined;
            }
        }

        SegmentMade made = make();
        long length = end - start;
        if (made.Samples is null || made.Samples.Length == 0 || made.Samples.Any(s => s.LongLength != length)) throw new InvalidOperationException("a producer made a segment of the wrong shape");
        if (!made.Exact)
        {
            lock (index) notExact++;
            return made.Samples;
        }

        Publish(key, start, end, made.Samples, made.CostFrames);
        disk?.Store(key, start, end, made.Samples);   // a worker thread, never the audio thread: GetOrMake is the make path
        return made.Samples;
    }

    /// <summary>
    /// Replaces consecutive one-bar segments by one segment of 2^j bars when each of them has been served at least <paramref name="minHits"/> times. The caller names the coarse key; the
    /// rule it must follow is that the key changes whenever the bytes of any of the bars can change (the planner's key of the whole range does: it hashes the state the block starts from
    /// and the local key of every bar), so an edit inside the range makes a new coarse key and leaves every other coarse segment alone. The bytes are the parts joined, so they stay exact.
    /// </summary>
    /// <param name="coarseKey">The content key of the whole range.</param>
    /// <param name="start">The first frame (on the dyadic grid).</param>
    /// <param name="end">The frame after the last one (2 to the j bars, at most the maximum).</param>
    /// <param name="barKeys">The key of the one-bar segment of each bar of the range, in order.</param>
    /// <param name="minHits">The least number of times each bar must have been read from the store.</param>
    /// <returns>True when the coarse segment was made and the one-bar segments dropped (memory and disk); false when a bar is missing, not yet stable, or the range is held already.</returns>
    public bool Coarsen(string coarseKey, long start, long end, IReadOnlyList<string> barKeys, long minHits)
    {
        ArgumentNullException.ThrowIfNull(coarseKey);
        ArgumentNullException.ThrowIfNull(barKeys);
        CheckGrid(start, end);
        long bars = (end - start) / barFrames;
        if (bars < 2 || barKeys.Count != bars) throw new ArgumentException("one key for each of at least two bars", nameof(barKeys));
        Entry[] parts = new Entry[bars];
        using IDisposable claim = Claim(coarseKey, start, end);
        lock (index)
        {
            for (int i = 0; i < bars; i++)
            {
                long a = start + (i * barFrames);
                Entry? e = byKey.TryGetValue(barKeys[i], out List<Entry>? list) ? list.Find(x => x.Start == a && x.End == a + barFrames) : null;
                if (e is null || e.Hits < minHits) return false;
                parts[i] = e;
            }

            if (byKey.TryGetValue(coarseKey, out List<Entry>? held) && held.Exists(x => x.Start <= start && x.End >= end)) return false;
        }

        int channels = parts[0].Data.Length;
        if (parts.Any(p => p.Data.Length != channels)) return false;
        short[][] joined = NewArrays(channels, end - start);
        long cost = 0;
        for (int i = 0; i < bars; i++)
        {
            for (int c = 0; c < channels; c++) Array.Copy(parts[i].Data[c], 0, joined[c], i * barFrames, barFrames);
            cost += parts[i].Cost;
        }

        if (!Publish(coarseKey, start, end, joined, cost)) return false;
        disk?.Store(coarseKey, start, end, joined);
        for (int i = 0; i < bars; i++) Remove(barKeys[i], start + (i * barFrames), start + ((i + 1) * barFrames));
        lock (index) coarsened++;
        return true;
    }

    /// <summary>Reads the exact range when held in memory, or when the disk tier and memory together cover it (loading what it needs), and never makes anything.</summary>
    /// <param name="key">The content key.</param>
    /// <param name="start">The first frame.</param>
    /// <param name="end">The frame after the last one.</param>
    /// <param name="samples">New arrays of <c>end - start</c> samples per channel.</param>
    /// <returns>True when the range was served.</returns>
    public bool TryGet(string key, long start, long end, out short[][] samples)
    {
        ArgumentNullException.ThrowIfNull(key);
        samples = [];
        int channels = ChannelsOf(key);
        if (channels > 0)
        {
            short[][] fresh = NewArrays(channels, end - start);
            if (Read(key, start, end, fresh, 0, true))
            {
                samples = fresh;
                return true;
            }
        }

        if (disk is null) return false;
        using IDisposable claim = Claim(key, start, end);
        if (!LoadCover(key, start, end)) return false;
        channels = ChannelsOf(key);
        short[][] joined = NewArrays(channels, end - start);
        if (channels == 0 || !Read(key, start, end, joined, 0, true)) return false;
        samples = joined;
        return true;
    }

    /// <summary>Drops one exact segment from memory and from disk (nothing else of its key).</summary>
    /// <param name="key">The content key.</param>
    /// <param name="start">The first frame.</param>
    /// <param name="end">The frame after the last one.</param>
    /// <returns>True when a segment in memory was dropped.</returns>
    public bool Remove(string key, long start, long end)
    {
        ArgumentNullException.ThrowIfNull(key);
        disk?.Drop(key, start, end);
        lock (index)
        {
            if (!byKey.TryGetValue(key, out List<Entry>? list)) return false;
            Entry? e = list.Find(x => x.Start == start && x.End == end);
            if (e is null) return false;
            list.Remove(e);
            if (list.Count == 0) byKey.Remove(key);
            bytes -= e.Bytes;
            count--;
            invalidated++;
            return true;
        }
    }

    /// <summary>Gets how often the exact segment was served by a read (0 when it is not held).</summary>
    /// <param name="key">The content key.</param>
    /// <param name="start">The first frame.</param>
    /// <param name="end">The frame after the last one.</param>
    /// <returns>The read count.</returns>
    public long HitsOf(string key, long start, long end)
    {
        lock (index) return byKey.TryGetValue(key, out List<Entry>? list) ? list.Find(x => x.Start == start && x.End == end)?.Hits ?? 0 : 0;
    }

    /// <summary>Takes the claim on one range of one content key; waits while another producer holds the same one. Other ranges and keys are not affected.</summary>
    /// <param name="key">The content key.</param>
    /// <param name="start">The first frame.</param>
    /// <param name="end">The frame after the last one.</param>
    /// <param name="cancellationToken">Stops the wait.</param>
    /// <returns>The claim; dispose it when the segment is published (or the attempt ended).</returns>
    public IDisposable Claim(string key, long start, long end, CancellationToken cancellationToken = default) => Claim(key, start, end, null, cancellationToken);

    /// <summary>The same, and the wait also stops when <paramref name="obsolete"/> turns true (checked every few milliseconds).</summary>
    /// <param name="key">The content key.</param>
    /// <param name="start">The first frame.</param>
    /// <param name="end">The frame after the last one.</param>
    /// <param name="obsolete">True when nobody wants the claim any more (null: never).</param>
    /// <param name="cancellationToken">Stops the wait.</param>
    /// <returns>The claim; dispose it when the segment is published (or the attempt ended).</returns>
    public IDisposable Claim(string key, long start, long end, Func<bool>? obsolete, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(key);
        (string, long, long) id = (key, start, end);
        ClaimGate gate;
        lock (claimLock)
        {
            if (!claims.TryGetValue(id, out ClaimGate? known)) claims[id] = known = new ClaimGate();
            known.Users++;
            gate = known;
        }

        try
        {
            if (obsolete is null) gate.Semaphore.Wait(cancellationToken);
            else
            {
                while (!gate.Semaphore.Wait(5, cancellationToken))
                {
                    if (obsolete()) throw new OperationCanceledException("nobody waits for this segment any more");
                }
            }
        }
        catch
        {
            Leave(id, gate);
            throw;
        }

        return new Held(this, id, gate);
    }

    /// <summary>For tests: how many callers hold or wait for the claim of this range now (0 when nobody does).</summary>
    /// <param name="key">The content key.</param>
    /// <param name="start">The first frame.</param>
    /// <param name="end">The frame after the last one.</param>
    /// <returns>The holder and the waiters together.</returns>
    internal int ClaimUsers(string key, long start, long end)
    {
        lock (claimLock) return claims.TryGetValue((key, start, end), out ClaimGate? gate) ? gate.Users : 0;
    }

    /// <summary>Gets how many ranges are claimed or waited for now (a test).</summary>
    public int ClaimCount
    {
        get
        {
            lock (claimLock) return claims.Count;
        }
    }

    /// <summary>Drops every segment of one content key (an edit made it stale; nothing else is touched).</summary>
    /// <param name="key">The content key.</param>
    /// <returns>The bytes freed.</returns>
    public long Invalidate(string key)
    {
        ArgumentNullException.ThrowIfNull(key);
        disk?.Drop(key);
        lock (index)
        {
            if (!byKey.Remove(key, out List<Entry>? list)) return 0;
            long freed = 0;
            foreach (Entry e in list) freed += e.Bytes;
            bytes -= freed;
            count -= list.Count;
            invalidated += list.Count;
            return freed;
        }
    }

    /// <summary>Gets a snapshot of the counters.</summary>
    /// <returns>The counters now.</returns>
    public SegmentStoreStats Stats()
    {
        SegmentDiskStats? diskStats = disk?.Stats();   // a query: outside the index lock
        lock (index)
        {
            return new SegmentStoreStats
            {
                Hits = hits,
                PartialHits = partial,
                Misses = misses,
                FramesServed = framesServed,
                FramesPublished = framesPublished,
                CostFramesPublished = costPublished,
                BytesHeld = bytes,
                PeakBytes = peak,
                Segments = count,
                Evictions = evictions,
                EvictedCostFrames = evictedCost,
                Invalidated = invalidated,
                Duplicates = duplicates,
                TooLarge = tooLarge,
                NotExact = notExact,
                SharedWaits = sharedWaits,
                Coarsened = coarsened,
                Disk = diskStats,
            };
        }
    }

    // loads the disk segments that, together with the held ones, cover [start, end); nothing is loaded unless the whole range is covered (a partial cover saves no making)
    private bool LoadCover(string key, long start, long end)
    {
        IReadOnlyList<SegmentRange> onDisk = disk!.Ranges(key, start, end);
        if (onDisk.Count == 0) return false;
        List<(SegmentRange Range, bool Held)> candidates = [];
        lock (index)
        {
            if (byKey.TryGetValue(key, out List<Entry>? list)) candidates.AddRange(list.Select(e => (new SegmentRange(e.Start, e.End), true)));
        }

        candidates.AddRange(onDisk.Select(r => (r, false)));
        List<SegmentRange> toLoad = [];
        long pos = start;
        while (pos < end)
        {
            (SegmentRange Range, bool Held) best = default;
            foreach ((SegmentRange r, bool held) in candidates)
            {
                if (r.Start <= pos && r.End > pos && (best.Range.End == 0 || r.End > best.Range.End || (r.End == best.Range.End && held && !best.Held))) best = (r, held);
            }

            if (best.Range.End == 0) return false;
            if (!best.Held) toLoad.Add(best.Range);
            pos = best.Range.End;
        }

        foreach (SegmentRange r in toLoad)
        {
            if (!disk.TryLoad(key, r.Start, r.End, out short[][] stored)) return false;
            Publish(key, r.Start, r.End, stored, 0);
        }

        return true;
    }

    private static short[][] NewArrays(int channels, long length)
    {
        short[][] x = new short[channels][];
        for (int c = 0; c < channels; c++) x[c] = new short[length];
        return x;
    }

    private int ChannelsOf(string key)
    {
        lock (index) return byKey.TryGetValue(key, out List<Entry>? list) && list.Count > 0 ? list[0].Data.Length : 0;
    }

    private void CheckGrid(long start, long end)
    {
        long length = end - start;
        if (start < 0 || length <= 0 || length % barFrames != 0) throw new ArgumentException("a segment is whole bars");
        long bars = length / barFrames;
        if (bars > maxBars || (bars & (bars - 1)) != 0 || start % length != 0) throw new ArgumentException($"[{start}, {end}) is not on the dyadic grid of bars");
    }

    // the held segment that covers pos and reaches furthest (exact segments, so any of them gives the same bytes)
    private static Entry? Best(List<Entry>? list, long pos)
    {
        Entry? best = null;
        if (list is null) return null;
        foreach (Entry e in list)
        {
            if (e.Start <= pos && e.End > pos && (best is null || e.End > best.End)) best = e;
        }

        return best;
    }

    private bool Read(string key, long start, long end, short[][] destination, int destOffset, bool count)
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(destination);
        long length = end - start;
        if (start < 0 || length < 0) throw new ArgumentOutOfRangeException(nameof(start));
        List<(Entry Entry, long From, long To)> plan = [];
        bool full = true, any = false;
        lock (index)
        {
            byKey.TryGetValue(key, out List<Entry>? list);
            long pos = start;
            while (pos < end)
            {
                Entry? best = Best(list, pos);
                if (best is null)
                {
                    full = false;
                    break;
                }

                if (best.Data.Length != destination.Length) throw new ArgumentException("the channel count of the destination differs from the held segment", nameof(destination));
                plan.Add((best, pos, Math.Min(end, best.End)));
                any = true;
                pos = best.End;
            }

            if (!full)
            {
                // some frames may be covered further on (a gap in front): a partial hit when anything lies inside the range
                any = any || (list is not null && list.Exists(e => e.Start < end && e.End > start));
                if (count)
                {
                    if (any) partial++;
                    else misses++;
                }

                return false;
            }

            if (count)
            {
                hits++;
                framesServed += length;
            }

            foreach ((Entry e, _, _) in plan)
            {
                e.LastUsed = ++tick;
                if (count) e.Hits++;
            }
        }

        // the copy needs no lock: a held segment is never changed
        foreach ((Entry e, long from, long to) in plan)
        {
            for (int c = 0; c < destination.Length; c++) Array.Copy(e.Data[c], from - e.Start, destination[c], destOffset + (from - start), to - from);
        }

        return true;
    }

    // called with the index lock held: the least recently used segment, or the one with the lowest cost per byte weighted by recency (see SegmentEviction.CostAware)
    private bool EvictOne()
    {
        Entry? victim = null;
        string? victimKey = null;
        double lowest = double.MaxValue;
        double turn = Math.Max(1, count);
        foreach ((string k, List<Entry> list) in byKey)
        {
            foreach (Entry e in list)
            {
                double score = eviction == SegmentEviction.CostAware ? (double)e.Cost / e.Bytes / (1.0 + ((tick - e.LastUsed) / turn)) : e.LastUsed;
                if (victim is null || score < lowest || (score == lowest && e.LastUsed < victim.LastUsed))
                {
                    victim = e;
                    victimKey = k;
                    lowest = score;
                }
            }
        }

        if (victim is null || victimKey is null) return false;
        List<Entry> from = byKey[victimKey];
        from.Remove(victim);
        if (from.Count == 0) byKey.Remove(victimKey);
        bytes -= victim.Bytes;
        count--;
        evictions++;
        evictedCost += victim.Cost;
        return true;
    }

    private void Leave((string, long, long) id, ClaimGate gate)
    {
        lock (claimLock)
        {
            if (--gate.Users > 0) return;
            claims.Remove(id);
        }

        gate.Semaphore.Dispose();
    }

    private sealed class Entry(long start, long end, short[][] data, long cost, long size)
    {
        public long Start { get; } = start;

        public long End { get; } = end;

        public short[][] Data { get; } = data;

        public long Cost { get; } = cost;

        public long Bytes { get; } = size;

        public long LastUsed { get; set; }

        public long Hits { get; set; }
    }

    private sealed class ClaimGate
    {
        public SemaphoreSlim Semaphore { get; } = new(1, 1);

        public int Users { get; set; }
    }

    private sealed class Held(SegmentStore owner, (string, long, long) id, ClaimGate gate) : IDisposable
    {
        private int done;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref done, 1) != 0) return;
            gate.Semaphore.Release();   // first: a waiter still counts as a user, so the gate is not disposed under it
            owner.Leave(id, gate);
        }
    }
}
