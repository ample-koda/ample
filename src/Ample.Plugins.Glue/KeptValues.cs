namespace Ample.Plugins.Glue;

/// <summary>
/// The values of a plugin that are kept for when it is made again: they go over its state, so none may be older than that state. The one place that says which is which, compiled
/// into the program that hosts the plugin and into the Studio, which both make a plugin again. Safe from any thread.
/// <list type="bullet">
/// <item>A value that no block has taken yet is newer than what the plugin says.</item>
/// <item>One it took is as new as the state it gives, while it still says that value or says nothing of it; when it says another one, the state is newer (a preset was chosen).</item>
/// <item>One of before a state that was given to it stays only while the plugin still says that value: its state does not carry it.</item>
/// <item>One of before that state and that still waited somewhere never reaches the plugin: whoever keeps a queue drops what is not newer than <see cref="StateGiven"/> says.</item>
/// </list>
/// </summary>
internal sealed class KeptValues
{
    private readonly object gate = new();
    private readonly Dictionary<string, Kept> all = new(StringComparer.Ordinal);
    private static long places;   // one order for all of a process, so a value that waits outside a session has its place too
    private long stateAt;   // the place of the last state that was given

    // Came is its place in the order; Set is when it was given to the plugin last, which is later when the plugin gets it again
    private readonly record struct Kept(double Value, long Came, long Set, bool Taken, bool Older);

    /// <summary>Gets the values for a plugin that is made again, over its state.</summary>
    public IReadOnlyList<(string Key, double Value)> Now
    {
        get
        {
            lock (gate) return [.. all.Where(v => !v.Value.Older).Select(v => (v.Key, v.Value.Value))];
        }
    }

    /// <summary>Gets the values that no block has taken: the plugin may still say another one.</summary>
    public IReadOnlyList<string> Untaken
    {
        get
        {
            lock (gate) return [.. all.Where(v => !v.Value.Taken && !v.Value.Older).Select(v => v.Key)];
        }
    }

    /// <summary>A value was set.</summary>
    /// <param name="key">The key.</param>
    /// <param name="value">The value.</param>
    /// <param name="taken">Whether the plugin has it already: it moved in its own window, or was scheduled in a block that ran.</param>
    /// <returns>Its place in the order in which values and states came.</returns>
    public long Set(string key, double value, bool taken = false)
    {
        lock (gate)
        {
            long place = Next();
            all[key] = new Kept(value, place, place, taken, false);
            return place;
        }
    }

    /// <summary>A value comes in that was set earlier and waited somewhere else.</summary>
    /// <param name="key">The key.</param>
    /// <param name="value">The value.</param>
    /// <param name="place">What <see cref="Next"/> gave when it was set.</param>
    /// <returns>False when a newer value or a newer state came meanwhile: it is not kept, and does not go to the plugin.</returns>
    public bool SetEarlier(string key, double value, long place)
    {
        lock (gate)
        {
            if (place <= stateAt || (all.TryGetValue(key, out Kept now) && now.Came > place)) return false;
            all[key] = new Kept(value, place, Next(), false, false);
            return true;
        }
    }

    /// <summary>Takes the next place in the order, for a value that waits until its session is known.</summary>
    /// <returns>The place.</returns>
    public static long Next() => Interlocked.Increment(ref places);

    /// <summary>The place in that order now: when a block begins (<see cref="BlockRan"/>), or right before a state is sent (<see cref="StateGiven"/>).</summary>
    /// <returns>The place.</returns>
    public long Mark()
    {
        lock (gate) return Interlocked.Read(ref places);
    }

    /// <summary>The block ran: the plugin took what was set before it began.</summary>
    /// <param name="begun">What <see cref="Mark"/> gave.</param>
    public void BlockRan(long begun)
    {
        lock (gate) foreach ((string key, Kept v) in all.ToList()) if (!v.Taken && v.Set <= begun) all[key] = v with { Taken = true };
    }

    /// <summary>The plugin has to get every value again: it was made again, or a state went over what it had.</summary>
    public void Again()
    {
        lock (gate) foreach ((string key, Kept v) in all.ToList()) if (!v.Older) all[key] = v with { Set = Next(), Taken = false };
    }

    /// <summary>Forgets everything.</summary>
    public void Clear()
    {
        lock (gate) all.Clear();
    }

    /// <summary>A state was given to the plugin: what was set before it is older. Said once it is on its way, so that one that could not be sent changes nothing.</summary>
    /// <param name="before">What <see cref="Mark"/> gave right before it was sent.</param>
    public void StateGiven(long before)
    {
        lock (gate)
        {
            stateAt = Math.Max(stateAt, before);
            foreach ((string key, Kept v) in all.ToList()) if (v.Came <= before) all[key] = v with { Older = true };
        }
    }

    /// <summary>Whether two values are the same place of a knob: a value goes through the plugin, so a hair of difference is none.</summary>
    /// <param name="said">What the plugin says.</param>
    /// <param name="set">What was set.</param>
    /// <returns>True when they are.</returns>
    public static bool Same(double said, double set) => Math.Abs(said - set) <= 1e-4 * Math.Max(1, Math.Abs(set));

    /// <summary>The plugin gave its state, or has the one it was given, and said its values.</summary>
    /// <param name="says">What the plugin says of a value, or null when it says nothing.</param>
    /// <param name="waits">Whether a value still waits outside the plugin.</param>
    public void Said(Func<string, double?> says, Func<string, bool>? waits = null)
    {
        lock (gate)
        {
            foreach ((string key, Kept v) in all.ToList())
            {
                if (!v.Older && (!v.Taken || waits?.Invoke(key) == true)) continue;
                double? now = says(key);
                bool same = now is { } value && Same(value, v.Value);
                if (same || (now is null && !v.Older)) all[key] = v with { Older = false, Taken = true };
                else all.Remove(key);
            }
        }
    }
}
