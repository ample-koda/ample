namespace Ample.Plugins.Standard;

/// <summary>
/// A bounded queue of parameter changes (wire key and value) from any number of writer threads (the UI, a MIDI thread) to the one pump thread of a live plugin.
/// A full queue drops the new change and counts it (<see cref="Dropped"/>); the order of the accepted changes is kept. Reading takes no lock and allocates nothing.
/// </summary>
public sealed class PluginParamChanges
{
    private readonly string[] keys;
    private readonly double[] values;
    private readonly object writers = new();
    private long written;
    private long read;
    private long dropped;

    /// <summary>Initializes a new instance of the <see cref="PluginParamChanges"/> class.</summary>
    /// <param name="capacity">How many changes fit (at least 2).</param>
    public PluginParamChanges(int capacity = 256)
    {
        int size = Math.Max(2, capacity);
        keys = new string[size];
        values = new double[size];
    }

    /// <summary>Gets how many changes were dropped because the queue was full.</summary>
    public long Dropped => Interlocked.Read(ref dropped);

    /// <summary>Gets a value indicating whether nothing waits.</summary>
    public bool IsEmpty => Volatile.Read(ref read) >= Volatile.Read(ref written);

    /// <summary>Adds a change (any thread; the writers wait for each other, never for the reader).</summary>
    /// <param name="key">The key the plugin knows the parameter by.</param>
    /// <param name="value">The value.</param>
    /// <returns>False when the queue was full and the change was dropped.</returns>
    public bool TryWrite(string key, double value)
    {
        ArgumentNullException.ThrowIfNull(key);
        lock (writers)
        {
            long w = Volatile.Read(ref written);
            if (w - Volatile.Read(ref read) >= keys.Length)
            {
                Interlocked.Increment(ref dropped);
                return false;
            }

            int at = (int)(w % keys.Length);
            keys[at] = key;
            values[at] = value;
            Volatile.Write(ref written, w + 1);
            return true;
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
            key = string.Empty;
            value = 0;
            return false;
        }

        int at = (int)(r % keys.Length);
        key = keys[at];
        value = values[at];
        Volatile.Write(ref read, r + 1);
        return true;
    }
}
