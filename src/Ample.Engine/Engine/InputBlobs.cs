using System.Collections.Concurrent;

namespace Ample.Engine.Engine;

/// <summary>
/// The bytes of the takes that blocks of one build read as input, kept for a short while so that several blocks that read the same take at the same time
/// (one stem into three effects) open and expand it once (issue 295). A take is identified by its data id, which is its content: nothing can be stale.
/// Loads that run at the same time are coalesced and the bytes kept are bounded. The readers share the one array: a renderer only reads its inputs (checked by a test that hashes them before and after a render), so no copy is made (issue 295).
/// </summary>
internal sealed class InputBlobs(long budgetBytes)
{
    private readonly ConcurrentDictionary<string, Lazy<Task<byte[]>>> loads = new(StringComparer.Ordinal);
    private long held;
    // oldest first, under its own lock; each record names the entry it counts, so a record left by a cleared or replaced load removes nothing newer
    private readonly Queue<(string Id, long Length, Lazy<Task<byte[]>> Entry)> order = new();
    private int loadsMade;

    /// <summary>How many loads were really made (the rest were served from the bytes already read).</summary>
    public int LoadsMade => Volatile.Read(ref loadsMade);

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
        Lazy<Task<byte[]>> entry = loads.GetOrAdd(key, _ =>
        {
            Lazy<Task<byte[]>>? made = null;
            made = new Lazy<Task<byte[]>>(() => Remember(key, made!, load), LazyThreadSafetyMode.ExecutionAndPublication);
            return made;
        });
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

    private async Task<byte[]> Remember(string dataId, Lazy<Task<byte[]>> entry, Func<Task<byte[]>> load)
    {
        Interlocked.Increment(ref loadsMade);
        byte[] bytes = await load().ConfigureAwait(false);
        if (bytes.Length > budgetBytes)
        {
            // too big to keep: the readers that are waiting still get these bytes, a later block reads them again
            loads.TryRemove(new KeyValuePair<string, Lazy<Task<byte[]>>>(dataId, entry));   // only this load, not a newer one of the same key
            return bytes;
        }

        lock (order)
        {
            // the oldest bytes go first, so the cache of a long session keeps the takes the blocks read last
            // a load that ends after a Clear (or after its key was loaded again) is no longer the cache's entry: it is handed out but not counted
            if (!loads.TryGetValue(dataId, out Lazy<Task<byte[]>>? current) || !ReferenceEquals(current, entry)) return bytes;
            order.Enqueue((dataId, bytes.Length, entry));
            held += bytes.Length;
            while (held > budgetBytes && order.Count > 1)
            {
                (string oldId, long oldLength, Lazy<Task<byte[]>> oldEntry) = order.Dequeue();
                loads.TryRemove(new KeyValuePair<string, Lazy<Task<byte[]>>>(oldId, oldEntry));
                held -= oldLength;
            }
        }

        return bytes;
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
