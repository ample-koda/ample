namespace Ample.Plugins.Standard;

/// <summary>
/// A bounded queue of parameter changes (wire key and value) from any number of writer threads (the UI, a MIDI thread) to the one pump thread of a live plugin.
/// The order of the changes is kept. When the queue is full the newest value of each parameter waits behind it: values in between are lost, where a knob ends is not.
/// Reading takes a lock only for those.
/// </summary>
public sealed class PluginParamChanges
{
    private readonly string[] keys;
    private readonly double[] values;
    private readonly long[] places;
    private readonly object writers = new();
    private long written;
    private long read;
    private readonly LinkedList<(string Key, double Value, long Place)> late = new();   // what came while the queue was full: one value per parameter
    private readonly Dictionary<string, LinkedListNode<(string Key, double Value, long Place)>> latePlaces = new(StringComparer.Ordinal);
    private int lateCount;
    private long dropped;
    private long older = long.MinValue;   // what is not after this place in the order came before a state that the plugin got

    /// <summary>Initializes a new instance of the <see cref="PluginParamChanges"/> class.</summary>
    /// <param name="capacity">How many changes fit (at least 2).</param>
    public PluginParamChanges(int capacity = 256)
    {
        int size = Math.Max(2, capacity);
        keys = new string[size];
        values = new double[size];
        places = new long[size];
    }

    /// <summary>Gets or sets what a test does after the reader saw the queue empty and before it looks behind it.</summary>
    internal Action? SeenEmpty { get; set; }

    /// <summary>Gets how many values were lost because the queue was full; a newer value of the same parameter came after each of them.</summary>
    public long Dropped => Interlocked.Read(ref dropped);

    /// <summary>Gets a value indicating whether nothing waits.</summary>
    public bool IsEmpty => Volatile.Read(ref read) >= Volatile.Read(ref written) && Volatile.Read(ref lateCount) == 0;

    /// <summary>Adds a change (any thread; the writers wait for each other, never for the reader).</summary>
    /// <param name="key">The key the plugin knows the parameter by.</param>
    /// <param name="value">The value.</param>
    /// <param name="place">Its place in the order of <see cref="Glue.KeptValues"/>.</param>
    public void Write(string key, double value, long place = long.MaxValue)
    {
        ArgumentNullException.ThrowIfNull(key);
        lock (writers)
        {
            long w = Volatile.Read(ref written);
            // once something waits behind the queue all that follows does too, or an older value would come out after a newer one
            if (lateCount > 0 || w - Volatile.Read(ref read) >= keys.Length)
            {
                if (latePlaces.Remove(key, out LinkedListNode<(string Key, double Value, long Place)>? before))
                {
                    late.Remove(before);
                    Interlocked.Increment(ref dropped);
                }

                latePlaces[key] = late.AddLast((key, value, place));
                Volatile.Write(ref lateCount, late.Count);
                return;
            }

            int at = (int)(w % keys.Length);
            keys[at] = key;
            values[at] = value;
            places[at] = place;
            Volatile.Write(ref written, w + 1);
        }
    }

    /// <summary>A state went to the plugin: a change that came before it does not come out any more, or it would go over that state.</summary>
    /// <param name="place">The place of the state in the order.</param>
    internal void DropBefore(long place)
    {
        long had = Volatile.Read(ref older);
        while (place > had)
        {
            long now = Interlocked.CompareExchange(ref older, place, had);
            if (now == had) return;
            had = now;   // another caller was first: its place stays when it is the later one
        }
    }

    /// <summary>The keys that wait, for whoever keeps the pump from reading meanwhile (the turn of the session).</summary>
    /// <returns>The keys.</returns>
    internal HashSet<string> Waiting()
    {
        lock (writers)
        {
            HashSet<string> waiting = new(StringComparer.Ordinal);
            for (long at = Volatile.Read(ref read); at < Volatile.Read(ref written); at++)
            {
                int slot = (int)(at % keys.Length);
                if (places[slot] > older) waiting.Add(keys[slot]);
            }

            foreach ((string key, _, long place) in late) if (place > older) waiting.Add(key);
            return waiting;
        }
    }

    /// <summary>Takes the oldest change (the pump thread only).</summary>
    /// <param name="key">The key.</param>
    /// <param name="value">The value.</param>
    /// <returns>False when the queue is empty.</returns>
    public bool TryRead(out string key, out double value)
    {
        while (TryReadAny(out key, out value, out long place)) if (place > Volatile.Read(ref older)) return true;
        return false;
    }

    /// <summary>Takes the next change with its place, also one that is older than a state.</summary>
    /// <param name="key">The key.</param>
    /// <param name="value">The value.</param>
    /// <param name="place">What was given with <see cref="Write"/>.</param>
    /// <returns>False when none waits.</returns>
    internal bool TryReadAny(out string key, out double value, out long place)
    {
        long r = Volatile.Read(ref read);
        if (r >= Volatile.Read(ref written))
        {
            SeenEmpty?.Invoke();
            return TryReadLate(out key, out value, out place);
        }

        Take(r, out key, out value, out place);
        return true;
    }

    private void Take(long r, out string key, out double value, out long place)
    {
        int at = (int)(r % keys.Length);
        key = keys[at];
        value = values[at];
        place = places[at];
        Volatile.Write(ref read, r + 1);
    }

    // the queue was empty a moment ago. Writers can have filled it since, and what is in it is older than what waits here: look again where no writer can add
    private bool TryReadLate(out string key, out double value, out long place)
    {
        key = string.Empty;
        value = 0;
        place = 0;
        if (Volatile.Read(ref lateCount) == 0) return false;
        lock (writers)
        {
            long r = Volatile.Read(ref read);
            if (r < Volatile.Read(ref written))
            {
                Take(r, out key, out value, out place);
                return true;
            }

            if (late.First is not { } first) return false;
            (key, value, place) = first.Value;
            late.RemoveFirst();
            latePlaces.Remove(key);
            Volatile.Write(ref lateCount, late.Count);
            return true;
        }
    }
}
