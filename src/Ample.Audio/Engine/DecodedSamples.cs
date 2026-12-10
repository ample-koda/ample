using System.Security.Cryptography;

namespace Ample.Audio.Engine;

/// <summary>
/// The samples of a WAV file as <see cref="SampleSet.ReadWav(ReadOnlySpan{byte},int,int)"/> makes them (mono mix or one channel, at the build rate), kept by the
/// sha256 of the file's bytes, the rate and the channel, so a sampler twin that is made again for every segment does not decode its file again. The cache is
/// bounded by the samples it holds (the oldest go first). The arrays are shared and never written.
/// </summary>
internal sealed class DecodedSamples(long maxSamples)
{
    private readonly object gate = new();
    private readonly Dictionary<string, short[]> held = new(StringComparer.Ordinal);
    private readonly Queue<string> order = new();
    private readonly Dictionary<string, int> decodesOf = new(StringComparer.Ordinal);
    private long samples;
    private long decodes;

    /// <summary>Gets the cache the renderers share (128 Mi samples, 256 MB).</summary>
    public static DecodedSamples Shared { get; } = new(128L << 20);

    /// <summary>Gets how many times a file was really decoded.</summary>
    public long Decodes => Interlocked.Read(ref decodes);

    /// <summary>Gets how many samples are held.</summary>
    public long Held
    {
        get
        {
            lock (gate) return samples;
        }
    }

    /// <summary>Gets how many times this content was decoded (any rate and channel); decodes of other files by other threads do not count.</summary>
    /// <param name="wav">The bytes of the WAV file.</param>
    /// <returns>The number of decodes.</returns>
    public int DecodesOf(byte[] wav)
    {
        ArgumentNullException.ThrowIfNull(wav);
        string content = Convert.ToHexString(SHA256.HashData(wav));
        lock (gate) return decodesOf.GetValueOrDefault(content);
    }

    /// <summary>Gets the samples of a WAV, decoding it only when this content, rate and channel are not held.</summary>
    /// <param name="wav">The bytes of the WAV file.</param>
    /// <param name="rate">The build rate.</param>
    /// <param name="channel">0 the mono mix, 1 left, 2 right.</param>
    /// <returns>The samples, shared with other callers: never written.</returns>
    public short[] Get(byte[] wav, int rate, int channel)
    {
        ArgumentNullException.ThrowIfNull(wav);
        string content = Convert.ToHexString(SHA256.HashData(wav));
        string key = content + "|" + rate + "|" + channel;
        lock (gate)
        {
            if (held.TryGetValue(key, out short[]? known)) return known;
        }

        short[] made = SampleSet.ReadWav(wav, rate, channel);
        Interlocked.Increment(ref decodes);
        lock (gate)
        {
            decodesOf[content] = decodesOf.GetValueOrDefault(content) + 1;
            if (held.TryGetValue(key, out short[]? other)) return other;   // another thread decoded the same bytes meanwhile
            if (made.LongLength > maxSamples) return made;   // larger than the whole budget: used once, not kept
            while (samples + made.LongLength > maxSamples && order.TryDequeue(out string? oldest))
            {
                samples -= held[oldest].LongLength;
                held.Remove(oldest);
            }

            held[key] = made;
            order.Enqueue(key);
            samples += made.LongLength;
        }

        return made;
    }
}
