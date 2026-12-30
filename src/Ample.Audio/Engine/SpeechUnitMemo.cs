using Ample.Speech;

namespace Ample.Audio.Engine;

/// <summary>
/// One word of words mode as the engine made it (before its place, its amplitude and the mix): its samples at the
/// song's rate, the warnings it raised and the working samples it used.
/// </summary>
/// <param name="Samples">The samples; never changed after they are stored.</param>
/// <param name="Warnings">The kinds of the warnings the word raised (fit-accelerated, pitch-folded).</param>
/// <param name="Working">The working samples of the flite budget the word used.</param>
internal sealed record SpeechUnit(short[] Samples, string[] Warnings, long Working)
{
    /// <summary>Gets the utterance of text mode this unit is (the whole text, or one phrase of it), or null for a word of words mode.</summary>
    public SpeechResult? Utterance { get; init; }
}

/// <summary>
/// The words and utterances of the speech block that were made before (A4 of plan/live-all): a key that names every input of a word gives its samples again, so an edit of one word of a
/// text makes that word only. The memory is bounded (oldest first out). A key is a text, never a hash, so two words cannot meet by chance. Safe from several threads.
/// </summary>
internal sealed class SpeechUnitMemo(long maxBytes = 96L * 1024 * 1024)
{
    /// <summary>Gets a memo that every twin of the program shares (the new twin of a knob finds the words of the old one).</summary>
    public static SpeechUnitMemo Shared { get; } = new();

    private readonly object gate = new();
    private readonly Dictionary<string, SpeechUnit> units = new(StringComparer.Ordinal);
    private readonly Queue<string> order = new();
    private long bytes;
    private long renders;
    private long hits;

    /// <summary>Gets how many words were stored (each one was made once).</summary>
    public long Renders => Interlocked.Read(ref renders);

    /// <summary>Gets how many words were found.</summary>
    public long Hits => Interlocked.Read(ref hits);

    /// <summary>Gets the bytes the memo holds.</summary>
    public long Bytes
    {
        get
        {
            lock (gate) return bytes;
        }
    }

    /// <summary>Finds a word.</summary>
    /// <param name="key">The key.</param>
    /// <param name="unit">The word.</param>
    /// <returns>True when it was made before.</returns>
    public bool TryGet(string key, out SpeechUnit unit)
    {
        lock (gate)
        {
            if (units.TryGetValue(key, out SpeechUnit? found))
            {
                unit = found;
                Interlocked.Increment(ref hits);
                return true;
            }
        }

        unit = null!;
        return false;
    }

    /// <summary>Keeps a word that was just made.</summary>
    /// <param name="key">The key.</param>
    /// <param name="unit">The word.</param>
    public void Put(string key, SpeechUnit unit)
    {
        lock (gate)
        {
            Interlocked.Increment(ref renders);
            long size = (unit.Samples.LongLength * 2) + key.Length;
            if (size > maxBytes || units.ContainsKey(key)) return;
            while (bytes + size > maxBytes && order.Count > 0)
            {
                string oldest = order.Dequeue();
                if (units.Remove(oldest, out SpeechUnit? gone)) bytes -= (gone.Samples.LongLength * 2) + oldest.Length;
            }

            units[key] = unit;
            order.Enqueue(key);
            bytes += size;
        }
    }
}
