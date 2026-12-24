using System.Text.Json;
using System.Text.Json.Serialization;
using Ample.Audio.Voice;

namespace Ample.Audio.Engine;

/// <summary>
/// The made sounds of drum voices, kept for the next build and for a live kit whose parameters move: the same voice, rate and seed is the same sound, so a kit in which one voice changed
/// makes that voice only. The arrays are shared: nobody writes into them. The ones that were not used longest go first.
/// </summary>
/// <param name="mostBytes">The most bytes that are kept.</param>
internal sealed class DrumVoiceSounds(long mostBytes)
{
    private static readonly JsonSerializerOptions Plain = new() { NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals };

    private readonly Dictionary<(string Voice, int Rate, ulong Seed), LinkedListNode<Entry>> known = [];
    private readonly LinkedList<Entry> order = new();   // the last used first
    private long held;

    /// <summary>Gets the one of the process.</summary>
    public static DrumVoiceSounds Shared { get; } = new(32L * 1024 * 1024);

    /// <summary>Gets the bytes that are kept.</summary>
    public long HeldBytes
    {
        get
        {
            lock (order) return held;
        }
    }

    /// <summary>The sound of a voice, made when it is not known.</summary>
    /// <param name="voice">The voice; every value of it counts.</param>
    /// <param name="rate">The rate.</param>
    /// <param name="seed">The seed of its noise.</param>
    /// <param name="make">Makes it.</param>
    /// <returns>The samples; do not write into them.</returns>
    public short[] Get(DrumVoiceSpec voice, int rate, ulong seed, Func<short[]> make)
    {
        // as text: a record compares its lists (the modes, the ratios of the metal) by reference
        (string, int, ulong) key = (JsonSerializer.Serialize(voice, Plain), rate, seed);
        lock (order)
        {
            if (known.TryGetValue(key, out LinkedListNode<Entry>? found))
            {
                order.Remove(found);
                order.AddFirst(found);
                return found.Value.Sound;
            }
        }

        short[] made = make();   // outside the lock: two builds that need the same voice at once make it twice and keep one
        long bytes = made.Length * 2L;
        lock (order)
        {
            if (bytes > mostBytes || known.ContainsKey(key)) return made;
            known[key] = order.AddFirst(new Entry(key, made));
            held += bytes;
            while (held > mostBytes && order.Last is { } oldest)
            {
                order.RemoveLast();
                known.Remove(oldest.Value.Key);
                held -= oldest.Value.Sound.Length * 2L;
            }
        }

        return made;
    }

    private sealed record Entry((string Voice, int Rate, ulong Seed) Key, short[] Sound);
}
