using System.Collections.Concurrent;

namespace Ample.Engine.Engine;

/// <summary>
/// The bytes of the takes that blocks of one build read as input, kept for a short while so that several blocks that read the same take at the same time
/// (one stem into three effects) open and expand it once (issue 295). A take is identified by its data id, which is its content: nothing can be stale.
/// Loads that run at the same time are coalesced and the bytes kept are bounded. The readers share the one array: a renderer only reads its inputs (checked by a test that hashes them before and after a render), so no copy is made (issue 295).
/// </summary>
internal sealed class InputBlobs(long budgetBytes)
{
    /// <summary>Gets or sets the bytes that are kept at most; what is kept already goes out as new bytes come in.</summary>
    public long BudgetBytes
    {
        get => Interlocked.Read(ref budgetBytes);
        set => Interlocked.Exchange(ref budgetBytes, Math.Max(0, value));
    }

    private readonly ConcurrentDictionary<string, Lazy<Task<byte[]>>> loads = new(StringComparer.Ordinal);
    private long held;
    private long peakHeld;
    private readonly Queue<(string Id, long Length)> order = new();   // oldest first, under its own lock

    /// <summary>Gets the bytes kept now (a measuring counter).</summary>
    public long HeldBytes { get { lock (order) return held; } }

    /// <summary>Gets the most bytes kept at one time since the last <see cref="ResetPeak"/> (a measuring counter; a blob over the budget is never kept and never counted).</summary>
    public long PeakHeldBytes { get { lock (order) return peakHeld; } }

    /// <summary>Starts the peak again from what is kept now.</summary>
    public void ResetPeak()
    {
        lock (order) peakHeld = held;
    }

    /// <summary>How many loads were really made (the rest were served from the bytes already read).</summary>
    public int LoadsMade { get; private set; }

    /// <summary>
    /// The bytes of a take, read with <paramref name="load"/> when no other block is reading or has just read them. The array is shared: read it, never write into it.
    /// The load does not take a caller's token (several callers may wait for it); a caller whose token is cancelled stops waiting, the others still get the bytes.
    /// </summary>
    /// <param name="key">What the bytes are (the project and the data id).</param>
    /// <param name="load">Reads the bytes.</param>
    /// <param name="cancellationToken">Stops this caller's wait.</param>
    /// <returns>The bytes.</returns>
    public async Task<byte[]> GetAsync(string key, Func<Task<byte[]>> load, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(load);
        Lazy<Task<byte[]>> entry = loads.GetOrAdd(key, _ => new Lazy<Task<byte[]>>(() => Remember(key, load), LazyThreadSafetyMode.ExecutionAndPublication));
        try
        {
            return await entry.Value.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch when (entry.Value.IsFaulted || entry.Value.IsCanceled)
        {
            loads.TryRemove(new KeyValuePair<string, Lazy<Task<byte[]>>>(key, entry));   // a failed load is not kept; a caller that only stopped waiting leaves it
            throw;
        }
    }

    private async Task<byte[]> Remember(string dataId, Func<Task<byte[]>> load)
    {
        LoadsMade++;
        byte[] bytes = await load().ConfigureAwait(false);
        if (bytes.Length > BudgetBytes)
        {
            // too big to keep: the readers that are waiting still get these bytes, a later block reads them again
            loads.TryRemove(dataId, out _);
            return bytes;
        }

        lock (order)
        {
            // the oldest bytes go first, so the cache of a long session keeps the takes the blocks read last
            order.Enqueue((dataId, bytes.Length));
            held += bytes.Length;
            peakHeld = Math.Max(peakHeld, held);
            while (held > BudgetBytes && order.Count > 1)
            {
                (string oldId, long oldLength) = order.Dequeue();
                loads.TryRemove(oldId, out _);
                held -= oldLength;
            }
        }

        return bytes;
    }

    /// <summary>
    /// Lets go of the bytes of one project (its keys start with <c>root|</c>) when it is closed. Keys are content hashes, so dropping can only cost a reload; a
    /// load that is still running finishes for its readers and is then kept or evicted like any other.
    /// </summary>
    /// <param name="root">The project folder as the build gives it.</param>
    /// <returns>The bytes that were let go.</returns>
    public long DropProject(string root)
    {
        ArgumentNullException.ThrowIfNull(root);
        string prefix = root + "|";
        long freed = 0;
        lock (order)
        {
            Queue<(string Id, long Length)> keep = new();
            foreach ((string id, long length) in order)
            {
                if (id.StartsWith(prefix, StringComparison.Ordinal))
                {
                    freed += length;
                }
                else
                {
                    keep.Enqueue((id, length));
                }
            }

            order.Clear();
            foreach ((string, long) entry in keep) order.Enqueue(entry);
            held -= freed;
            foreach (string key in loads.Keys.Where(k => k.StartsWith(prefix, StringComparison.Ordinal))) loads.TryRemove(key, out _);
        }

        return freed;
    }

    /// <summary>
    /// Lets go of every take that was read, while the program goes on. Only the reference goes: a block that reads one of these arrays now keeps it until it is done, and a load
    /// that still runs is left alone, so its readers get their bytes. A later build reads what it needs again.
    /// </summary>
    /// <returns>The bytes that were let go.</returns>
    public long Release()
    {
        lock (order)
        {
            long freed = 0;
            foreach ((string id, long length) in order)
            {
                freed += length;
                if (loads.TryGetValue(id, out Lazy<Task<byte[]>>? entry) && entry.IsValueCreated && entry.Value.IsCompleted)
                {
                    loads.TryRemove(new KeyValuePair<string, Lazy<Task<byte[]>>>(id, entry));
                }
            }

            order.Clear();
            held = 0;
            return freed;
        }
    }

    /// <summary>Lets go of everything (the build is over).</summary>
    public void Clear()
    {
        lock (order)
        {
            loads.Clear();
            order.Clear();
            held = 0;
        }
    }
}
