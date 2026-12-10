namespace Ample.Serendipity.Playback;

/// <summary>
/// A bounded queue from one writer thread (the UI or a MIDI thread) to the audio thread, without locks and without allocation after it is made. A full queue drops
/// the new item and counts it (<see cref="Dropped"/>), so the writer never waits for the audio thread.
/// </summary>
/// <typeparam name="T">The message (a small struct: a note, a parameter id and a value).</typeparam>
public sealed class RealtimeQueue<T>
    where T : struct
{
    private readonly T[] items;
    private long written;
    private long read;
    private long dropped;

    /// <summary>Initializes a new instance of the <see cref="RealtimeQueue{T}"/> class.</summary>
    /// <param name="capacity">How many items fit (at least 2).</param>
    public RealtimeQueue(int capacity = 256) => items = new T[Math.Max(2, capacity)];

    /// <summary>Gets how many items were dropped because the queue was full.</summary>
    public long Dropped => Interlocked.Read(ref dropped);

    /// <summary>Adds an item (the writer thread only).</summary>
    /// <param name="item">The item.</param>
    /// <returns>False when the queue was full and the item was dropped.</returns>
    public bool TryWrite(T item)
    {
        long w = Volatile.Read(ref written);
        if (w - Volatile.Read(ref read) >= items.Length)
        {
            Interlocked.Increment(ref dropped);
            return false;
        }

        items[w % items.Length] = item;
        Volatile.Write(ref written, w + 1);
        return true;
    }

    /// <summary>Takes the oldest item (the audio thread only).</summary>
    /// <param name="item">The item.</param>
    /// <returns>False when the queue is empty.</returns>
    public bool TryRead(out T item)
    {
        long r = Volatile.Read(ref read);
        if (r >= Volatile.Read(ref written))
        {
            item = default;
            return false;
        }

        item = items[r % items.Length];
        Volatile.Write(ref read, r + 1);
        return true;
    }
}
