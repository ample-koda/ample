namespace Ample.Serendipity.MidiLive;

/// <summary>
/// What was played, handed from the threads of the MIDI drivers to the window's thread: any number of writers, one reader, no lock and no allocation. A
/// reader that stays away too long loses the oldest messages, never the newest, and <see cref="Lost"/> counts them.
/// </summary>
internal sealed class LiveEventRing
{
    /// <summary>How many messages fit between two reads.</summary>
    public const int Size = 16384;

    private readonly RoutedMidi[] items = new RoutedMidi[Size];
    private readonly long[] stamps = new long[Size];   // the number of the message in the place, from 1; 0 while it is written
    private long head;
    private long tail;

    /// <summary>Gets how many messages were overwritten before they were read.</summary>
    public long Lost { get; private set; }

    /// <summary>Adds a message (any thread): returns at once.</summary>
    /// <param name="message">The message.</param>
    public void Add(RoutedMidi message)
    {
        long n = Interlocked.Increment(ref head);
        int at = (int)((n - 1) & (Size - 1));
        Interlocked.Exchange(ref stamps[at], 0);
        items[at] = message;
        Volatile.Write(ref stamps[at], n);
    }

    /// <summary>Takes the messages that are ready, in the order they came in (one thread).</summary>
    /// <param name="into">The list they are added to.</param>
    public void Drain(List<RoutedMidi> into)
    {
        long end = Volatile.Read(ref head);
        if (end - tail > Size)
        {
            Lost += end - Size - tail;
            tail = end - Size;
        }

        while (tail < end)
        {
            int at = (int)(tail & (Size - 1));
            long stamp = Volatile.Read(ref stamps[at]);
            if (stamp < tail + 1) return;   // still being written: the next read takes it
            RoutedMidi message = items[at];
            Interlocked.MemoryBarrier();
            if (stamp == tail + 1 && Volatile.Read(ref stamps[at]) == stamp) into.Add(message);
            else Lost++;   // overwritten while it was read
            tail++;
        }
    }
}
