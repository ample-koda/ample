namespace Ample.Audio.Live;

/// <summary>
/// A bounded queue from any number of threads (the drivers of the MIDI ports, the window) to the audio thread, without locks and without allocation after it is
/// made. A full queue refuses the item and counts it, so a writer never waits.
/// </summary>
/// <typeparam name="T">The message.</typeparam>
public sealed class LiveMessages<T>
    where T : struct
{
    // each cell says which turn it is ready for: a writer owns it when the number is its place, the reader when it is one more
    private readonly Cell[] cells;
    private readonly int mask;
    private long tail;
    private long head;
    private long refused;

    /// <summary>Initializes a new instance of the <see cref="LiveMessages{T}"/> class.</summary>
    /// <param name="capacity">How many items fit; rounded up to a power of two (at least 2).</param>
    public LiveMessages(int capacity)
    {
        int size = (int)System.Numerics.BitOperations.RoundUpToPowerOf2((uint)Math.Clamp(capacity, 2, 1 << 20));
        cells = new Cell[size];
        mask = size - 1;
        for (int i = 0; i < size; i++) cells[i].Turn = i;
    }

    /// <summary>Gets how many items were refused because the queue was full.</summary>
    public long Refused => Interlocked.Read(ref refused);

    /// <summary>Adds an item (any thread).</summary>
    /// <param name="item">The item.</param>
    /// <returns>False when the queue is full.</returns>
    public bool TryWrite(in T item) => TryWrite(item, 0);

    /// <summary>Adds an item only while room stays for others (any thread): a stream of less important items then never fills the queue.</summary>
    /// <param name="item">The item.</param>
    /// <param name="leave">The places that must stay free.</param>
    /// <returns>False when the queue has no more than that room.</returns>
    public bool TryWrite(in T item, int leave)
    {
        if (leave > 0 && Volatile.Read(ref tail) - Volatile.Read(ref head) >= cells.Length - leave)
        {
            Interlocked.Increment(ref refused);
            return false;
        }

        long at = Volatile.Read(ref tail);
        while (true)
        {
            ref Cell cell = ref cells[at & mask];
            long ready = Volatile.Read(ref cell.Turn) - at;
            if (ready == 0)
            {
                long seen = Interlocked.CompareExchange(ref tail, at + 1, at);
                if (seen == at)
                {
                    cell.Item = item;
                    Volatile.Write(ref cell.Turn, at + 1);
                    return true;
                }

                at = seen;
            }
            else if (ready < 0)
            {
                Interlocked.Increment(ref refused);
                return false;
            }
            else
            {
                at = Volatile.Read(ref tail);
            }
        }
    }

    /// <summary>Looks at the oldest item without taking it (the audio thread only).</summary>
    /// <param name="item">The item.</param>
    /// <returns>False when the queue is empty.</returns>
    public bool TryPeek(out T item)
    {
        ref Cell cell = ref cells[head & mask];
        if (Volatile.Read(ref cell.Turn) != head + 1)
        {
            item = default;
            return false;
        }

        item = cell.Item;
        return true;
    }

    /// <summary>Takes away the item <see cref="TryPeek"/> just gave (the audio thread only).</summary>
    public void Skip()
    {
        ref Cell cell = ref cells[head & mask];
        if (Volatile.Read(ref cell.Turn) != head + 1) return;
        Volatile.Write(ref cell.Turn, head + cells.Length);
        Volatile.Write(ref head, head + 1);
    }

    private struct Cell
    {
        public long Turn;
        public T Item;
    }
}
