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
    private readonly object writers = new();
    private long written;
    private long read;
    private readonly LinkedList<(string Key, double Value)> late = new();   // what came while the queue was full: one value per parameter
    private readonly Dictionary<string, LinkedListNode<(string Key, double Value)>> latePlaces = new(StringComparer.Ordinal);
    private int lateCount;
    private long dropped;

    /// <summary>Initializes a new instance of the <see cref="PluginParamChanges"/> class.</summary>
    /// <param name="capacity">How many changes fit (at least 2).</param>
    public PluginParamChanges(int capacity = 256)
    {
        int size = Math.Max(2, capacity);
        keys = new string[size];
        values = new double[size];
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
    public void Write(string key, double value)
    {
        ArgumentNullException.ThrowIfNull(key);
        lock (writers)
        {
            long w = Volatile.Read(ref written);
            // once something waits behind the queue all that follows does too, or an older value would come out after a newer one
            if (lateCount > 0 || w - Volatile.Read(ref read) >= keys.Length)
            {
                if (latePlaces.Remove(key, out LinkedListNode<(string Key, double Value)>? older))
                {
                    late.Remove(older);
                    Interlocked.Increment(ref dropped);
                }

                latePlaces[key] = late.AddLast((key, value));
                Volatile.Write(ref lateCount, late.Count);
                return;
            }

            int at = (int)(w % keys.Length);
            keys[at] = key;
            values[at] = value;
            Volatile.Write(ref written, w + 1);
        }
    }

    /// <summary>The keys that wait, for whoever keeps the pump from reading meanwhile (the turn of the session).</summary>
    /// <returns>The keys.</returns>
    internal HashSet<string> Waiting()
    {
        lock (writers)
        {
            HashSet<string> waiting = new(StringComparer.Ordinal);
            for (long at = Volatile.Read(ref read); at < Volatile.Read(ref written); at++) waiting.Add(keys[(int)(at % keys.Length)]);
            waiting.UnionWith(latePlaces.Keys);
            return waiting;
        }
    }

    /// <summary>Takes the oldest change (the pump thread only).</summary>
    /// <param name="key">The key.</param>
    /// <param name="value">The value.</param>
    /// <returns>False when the queue is empty.</returns>
    public bool TryRead(out string key, out double value)
    {
        long r = Volatile.Read(ref read);
        if (r >= Volatile.Read(ref written))
        {
            SeenEmpty?.Invoke();
            return TryReadLate(out key, out value);
        }

        Take(r, out key, out value);
        return true;
    }

    private void Take(long r, out string key, out double value)
    {
        int at = (int)(r % keys.Length);
        key = keys[at];
        value = values[at];
        Volatile.Write(ref read, r + 1);
    }

    // the queue was empty a moment ago. Writers can have filled it since, and what is in it is older than what waits here: look again where no writer can add
    private bool TryReadLate(out string key, out double value)
    {
        key = string.Empty;
        value = 0;
        if (Volatile.Read(ref lateCount) == 0) return false;
        lock (writers)
        {
            long r = Volatile.Read(ref read);
            if (r < Volatile.Read(ref written))
            {
                Take(r, out key, out value);
                return true;
            }

            if (late.First is not { } first) return false;
            (key, value) = first.Value;
            late.RemoveFirst();
            latePlaces.Remove(key);
            Volatile.Write(ref lateCount, late.Count);
            return true;
        }
    }
}
