using System.Text.Json;
using System.Text.Json.Serialization;
using Ample.Audio.Voice;
using Ample.Language;

namespace Ample.Audio.Engine;

/// <summary>
/// A drum voice as 16-bit samples that were halved a number of times, so that a voice louder than full scale fits without a cut. Up to full scale it is halved no times: then its samples
/// are the ones a cut voice has. A gain gives the halvings back (<see cref="SampleFile.Headroom"/>), so every place that plays a hit plays it at its own level.
/// </summary>
/// <param name="Samples">The samples; shared, nobody writes into them.</param>
/// <param name="Headroom">How many times they were halved.</param>
internal readonly record struct VoiceSound(short[] Samples, int Headroom)
{
    /// <summary>The most halvings: 48 dB over full scale, more than a level and a gain together give.</summary>
    public const int MostHeadroom = 8;

    /// <summary>Gets what a sample is multiplied by.</summary>
    public double Scale => 1 << Headroom;

    /// <summary>The samples of a rendered voice.</summary>
    /// <param name="made">The voice (1 is full scale).</param>
    /// <param name="keep">Whether peaks above full scale are kept; else they are cut.</param>
    /// <returns>The sound.</returns>
    public static VoiceSound Of(double[] made, bool keep)
    {
        int headroom = 0;
        if (keep)
        {
            double peak = 0;
            foreach (double x in made) peak = Math.Max(peak, Math.Abs(x));
            while (headroom < MostHeadroom && peak > 1 << headroom) headroom++;
        }

        double scale = 1 << headroom;
        return new([.. made.Select(x => FixedAudio.Clip((int)Math.Round(Math.Clamp(x / scale, -1, 1) * 32767)))], headroom);
    }
}

/// <summary>
/// The made sounds of drum voices, kept for the next build and for a live kit whose parameters move: the same voice, rate and seed is the same sound, so a kit in which one voice changed
/// makes that voice only. The arrays are shared: nobody writes into them. The ones that were not used longest go first.
/// </summary>
/// <param name="mostBytes">The most bytes that are kept.</param>
internal sealed class DrumVoiceSounds(long mostBytes)
{
    private static readonly JsonSerializerOptions Plain = new() { NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals };

    private readonly Dictionary<(string Voice, int Rate, ulong Seed, bool Keep), LinkedListNode<Entry>> known = [];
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
    /// <param name="keep">Whether its peaks above full scale are kept (<see cref="VoicePeaks"/>).</param>
    /// <param name="make">Makes it.</param>
    /// <returns>The sound; do not write into its samples.</returns>
    public VoiceSound Get(DrumVoiceSpec voice, int rate, ulong seed, bool keep, Func<VoiceSound> make)
    {
        // as text: a record compares its lists (the modes, the ratios of the metal) by reference
        (string, int, ulong, bool) key = (JsonSerializer.Serialize(voice, Plain), rate, seed, keep);
        lock (order)
        {
            if (known.TryGetValue(key, out LinkedListNode<Entry>? found))
            {
                order.Remove(found);
                order.AddFirst(found);
                return found.Value.Sound;
            }
        }

        VoiceSound made = make();   // outside the lock: two builds that need the same voice at once make it twice and keep one
        long bytes = made.Samples.Length * 2L;
        lock (order)
        {
            if (bytes > mostBytes || known.ContainsKey(key)) return made;
            known[key] = order.AddFirst(new Entry(key, made));
            held += bytes;
            while (held > mostBytes && order.Last is { } oldest)
            {
                order.RemoveLast();
                known.Remove(oldest.Value.Key);
                held -= oldest.Value.Sound.Samples.Length * 2L;
            }
        }

        return made;
    }

    private sealed record Entry((string Voice, int Rate, ulong Seed, bool Keep) Key, VoiceSound Sound);
}
