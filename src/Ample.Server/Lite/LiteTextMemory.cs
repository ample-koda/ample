namespace Ample.Server.Lite;

/// <summary>
/// The memory that the project texts of the open language connections hold (finding 230). Every connection keeps a copy of the text files of its page, so three totals are kept: what one
/// connection holds, what one client holds (a cookie and an address each count, as for the connections themselves) and what the server holds. They are counted and decided under one lock, before
/// a text is kept.
/// </summary>
/// <param name="limits">The limits.</param>
internal sealed class LiteTextMemory(LiteLimits limits)
{
    // what an entry costs beside its characters (the two strings and the place in the table)
    private const long Entry = 200;
    private readonly Lock sync = new();
    private readonly Dictionary<string, long> clients = new(StringComparer.Ordinal);
    private long total;

    /// <summary>Gets what the server holds now.</summary>
    internal long Total { get { lock (sync) return total; } }

    /// <summary>What a text costs: .NET keeps two bytes a character.</summary>
    internal static long CostOf(string path, string text) => Entry + (2L * (path.Length + text.Length));

    /// <summary>The share of one connection; everything it holds is given back when it is disposed.</summary>
    internal Share Open(IReadOnlyList<string> keys) => new(this, keys);

    /// <summary>What one connection holds.</summary>
    internal sealed class Share(LiteTextMemory memory, IReadOnlyList<string> keys) : IDisposable
    {
        private readonly Dictionary<string, long> files = new(StringComparer.Ordinal);
        private long held;
        private bool closed;

        /// <summary>Counts a text that is new or takes the place of the one with the same path; false when it does not fit, and then nothing changed.</summary>
        internal bool Put(string path, string text)
        {
            long cost = CostOf(path, text);
            lock (memory.sync)
            {
                long more = cost - files.GetValueOrDefault(path);
                if (closed || !memory.Fits(held, more, keys)) return false;
                files[path] = cost;
                Change(more);
                return true;
            }
        }

        /// <summary>Gives back the text of a path (nothing when it is not held).</summary>
        internal void Remove(string path)
        {
            lock (memory.sync)
            {
                if (files.Remove(path, out long cost)) Change(-cost);
            }
        }

        /// <summary>Gives everything back.</summary>
        internal void Clear()
        {
            lock (memory.sync)
            {
                files.Clear();
                Change(-held);
            }
        }

        public void Dispose()
        {
            lock (memory.sync)
            {
                closed = true;   // a message that is still being read counts nothing any more
                files.Clear();
                Change(-held);
            }
        }

        private void Change(long more)
        {
            held += more;
            memory.total += more;
            foreach (string key in keys)
            {
                long now = memory.clients.GetValueOrDefault(key) + more;
                if (now <= 0) memory.clients.Remove(key); else memory.clients[key] = now;
            }
        }
    }

    // a text that becomes shorter always fits
    private bool Fits(long held, long more, IReadOnlyList<string> keys) => more <= 0
        || (held + more <= limits.BytesAccepted
            && total + more <= limits.LanguageServerMegabytes * 1024L * 1024
            && keys.All(key => clients.GetValueOrDefault(key) + more <= limits.LanguageClientMegabytes * 1024L * 1024));
}
