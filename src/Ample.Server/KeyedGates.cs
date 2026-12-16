namespace Ample.Server;

/// <summary>
/// One holder at a time per key (an upload per file), with no gate left behind (#2543): a gate is made when the first caller enters and dropped when the last one leaves,
/// so the table only holds the keys in use. Counted under one lock, so a caller that waits keeps the gate alive.
/// </summary>
internal sealed class KeyedGates
{
    private readonly Dictionary<string, Entry> gates = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Gets how many keys have a gate now (held or waited for).</summary>
    public int Count
    {
        get
        {
            lock (gates) return gates.Count;
        }
    }

    /// <summary>Waits until the key is free and holds it; dispose the result to let the next one in.</summary>
    /// <param name="key">The key (a full path).</param>
    /// <param name="cancel">Stops the wait.</param>
    public async Task<Held> EnterAsync(string key, CancellationToken cancel)
    {
        Entry entry;
        lock (gates)
        {
            if (!gates.TryGetValue(key, out entry!)) gates[key] = entry = new Entry();
            entry.Users++;
        }

        try
        {
            await entry.Gate.WaitAsync(cancel).ConfigureAwait(false);
        }
        catch
        {
            Leave(key, entry);
            throw;
        }

        return new Held(this, key, entry);
    }

    private void Leave(string key, Entry entry)
    {
        lock (gates)
        {
            if (--entry.Users == 0) gates.Remove(key);
        }
    }

    internal sealed class Entry
    {
        public SemaphoreSlim Gate { get; } = new(1, 1);

        public int Users { get; set; }
    }

    /// <summary>A key held; dispose it once to let the next caller in.</summary>
    public sealed class Held : IDisposable
    {
        private readonly KeyedGates owner;
        private readonly string key;
        private readonly Entry entry;
        private int done;

        internal Held(KeyedGates owner, string key, Entry entry) => (this.owner, this.key, this.entry) = (owner, key, entry);

        public void Dispose()
        {
            if (Interlocked.Exchange(ref done, 1) != 0) return;
            entry.Gate.Release();
            owner.Leave(key, entry);
        }
    }
}
