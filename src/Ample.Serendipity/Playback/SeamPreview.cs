using System.IO;
using Ample.Language;
using NAudio.Wave;

namespace Ample.Serendipity.Playback;

/// <summary>
/// Listening to the joins of a loop (J3.1, the web's <c>port-preview.js</c> with <c>seam-windows.mjs</c> and <c>region-chain.mjs</c>): the region output of a block
/// is silent except at the joins, so each stretch that is not silent is one join. The preview loops one join at a time, alone or with 1.5 s of the sound around it
/// (the loop's body plus the region), and steps from join to join. Pure apart from making the WAV of a slice.
/// </summary>
public sealed class SeamPreview
{
    /// <summary>How much sound around a join is played on each side, in seconds (as the web).</summary>
    public const double AroundSeconds = 1.5;

    private readonly float[][] own;
    private readonly float[][]? around;

    /// <summary>Initializes a new instance of the <see cref="SeamPreview"/> class.</summary>
    /// <param name="own">The region's channels.</param>
    /// <param name="around">The body of the loop plus the region (null when the body is not known: only the join can be played).</param>
    /// <param name="rate">The rate of both.</param>
    public SeamPreview(float[][] own, float[][]? around, int rate)
    {
        ArgumentNullException.ThrowIfNull(own);
        this.own = own;
        this.around = around;
        Rate = Math.Max(1, rate);
        Windows = Find(own, Rate);
    }

    /// <summary>Gets the rate.</summary>
    public int Rate { get; }

    /// <summary>Gets the joins, as sample ranges of the region.</summary>
    public IReadOnlyList<(int From, int To)> Windows { get; }

    /// <summary>Gets whether the sound around a join can be played.</summary>
    public bool HasAround => around is not null;

    /// <summary>The samples of one join, alone or with the sound around it (the whole region when there is no join).</summary>
    /// <param name="index">The join.</param>
    /// <param name="withAround">Whether to play the sound around it.</param>
    /// <returns>The source and the sample range.</returns>
    public (float[][] Source, int From, int To) Slice(int index, bool withAround)
    {
        int length = own.Length == 0 ? 0 : own[0].Length;
        (int from, int to) = Windows.Count == 0 ? (0, length) : Windows[Math.Clamp(index, 0, Windows.Count - 1)];
        if (!withAround || around is null) return (own, from, to);
        int pad = (int)Math.Round(Rate * AroundSeconds);
        int aroundLength = around.Length == 0 ? 0 : around[0].Length;
        return (around, Math.Max(0, from - pad), Math.Min(aroundLength, to + pad));
    }

    /// <summary>A WAV of one slice (32-bit float), to play in the preview window.</summary>
    /// <param name="index">The join.</param>
    /// <param name="withAround">Whether to play the sound around it.</param>
    /// <returns>The stream.</returns>
    public WaveStream Open(int index, bool withAround)
    {
        (float[][] src, int from, int to) = Slice(index, withAround);
        int channels = Math.Max(1, src.Length);
        MemoryStream bytes = new();
        using (WaveFileWriter writer = new(new NAudio.Utils.IgnoreDisposeStream(bytes), WaveFormat.CreateIeeeFloatWaveFormat(Rate, channels)))
        {
            float[] frame = new float[channels];
            for (int i = from; i < to; i++)
            {
                for (int c = 0; c < channels; c++) frame[c] = src.Length == 0 ? 0f : src[c][i];
                writer.WriteSamples(frame, 0, channels);
            }
        }

        bytes.Position = 0;
        return new WaveFileReader(bytes);
    }

    /// <summary>
    /// The stretches that are not silent (the web's <c>seamWindows</c>): gaps shorter than <paramref name="minGap"/> seconds are bridged, stretches shorter than
    /// 10 ms dropped.
    /// </summary>
    /// <param name="channels">The channels.</param>
    /// <param name="rate">The rate.</param>
    /// <param name="minGap">The longest gap that is bridged, in seconds.</param>
    /// <param name="floor">The level under which a sample is silent.</param>
    /// <returns>The sample ranges.</returns>
    public static IReadOnlyList<(int From, int To)> Find(float[][] channels, int rate, double minGap = 0.2, double floor = 1e-4)
    {
        ArgumentNullException.ThrowIfNull(channels);
        int n = channels.Length == 0 ? 0 : channels[0].Length;
        List<(int, int)> found = [];
        int from = -1, last = -1, gap = (int)Math.Round(minGap * rate);
        for (int i = 0; i < n; i++)
        {
            bool loud = false;
            foreach (float[] c in channels)
            {
                if (Math.Abs(c[i]) > floor)
                {
                    loud = true;
                    break;
                }
            }

            if (!loud) continue;
            if (from < 0) from = i;
            else if (i - last > gap)
            {
                found.Add((from, last + 1));
                from = i;
            }

            last = i;
        }

        if (from >= 0) found.Add((from, last + 1));
        return [.. found.Where(w => w.Item2 - w.Item1 >= rate * 0.01)];
    }

    /// <summary>Two sets of channels added; the shorter is padded with silence and the result has as many channels as the larger set (the web's <c>sumChannels</c>).</summary>
    /// <param name="a">One set.</param>
    /// <param name="b">The other.</param>
    /// <returns>The sum.</returns>
    public static float[][] Sum(float[][] a, float[][] b)
    {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(b);
        int channels = Math.Max(a.Length, b.Length);
        int length = Math.Max(a.Length == 0 ? 0 : a[0].Length, b.Length == 0 ? 0 : b[0].Length);
        float[][] sum = new float[channels][];
        for (int c = 0; c < channels; c++)
        {
            float[]? x = a.Length == 0 ? null : a[Math.Min(c, a.Length - 1)];
            float[]? y = b.Length == 0 ? null : b[Math.Min(c, b.Length - 1)];
            sum[c] = new float[length];
            for (int i = 0; i < length; i++) sum[c][i] = (x is not null && i < x.Length ? x[i] : 0f) + (y is not null && i < y.Length ? y[i] : 0f);
        }

        return sum;
    }

    /// <summary>
    /// The block that gives the region a port carries (the web's <c>regionChain</c>): from the block down the chain of blocks that take it as <c>region_in</c>;
    /// null when it cannot be found.
    /// </summary>
    /// <param name="song">The song.</param>
    /// <param name="block">The block the port sits on.</param>
    /// <returns>The source block.</returns>
    public static string? RegionSource(AmpleDocument song, string block)
    {
        ArgumentNullException.ThrowIfNull(song);
        Dictionary<string, BlockNode> byName = song.Blocks.Where(b => !b.Skipped).GroupBy(b => b.Name).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        static FromLine? LinkOf(BlockNode b) => b.Froms.FirstOrDefault(f => !f.Disabled && f.Input == "region_in");
        HashSet<string> seen = new(StringComparer.Ordinal);
        if (!byName.TryGetValue(block, out BlockNode? cur)) return null;
        FromLine? link = LinkOf(cur);
        while (link is not null)
        {
            if (!seen.Add(cur.Name) || !byName.TryGetValue(link.Block, out BlockNode? up)) return null;
            cur = up;
            link = LinkOf(cur);
        }

        return cur.Name;
    }

    /// <summary>Reads a sound into channels of floats.</summary>
    /// <param name="sound">The sound.</param>
    /// <returns>The channels and the rate.</returns>
    public static (float[][] Channels, int Rate) Read(WaveStream sound)
    {
        ArgumentNullException.ThrowIfNull(sound);
        ISampleProvider samples = sound.ToSampleProvider();
        int channels = Math.Max(1, samples.WaveFormat.Channels);
        List<float>[] lists = [.. Enumerable.Range(0, channels).Select(_ => new List<float>())];
        float[] buffer = new float[4096 * channels];
        int read;
        while ((read = samples.Read(buffer, 0, buffer.Length)) > 0)
        {
            for (int i = 0; i < read; i++) lists[i % channels].Add(buffer[i]);
        }

        return ([.. lists.Select(l => l.ToArray())], samples.WaveFormat.SampleRate);
    }
}
