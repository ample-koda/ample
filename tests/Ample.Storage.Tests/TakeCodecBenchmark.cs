using System.Buffers.Binary;
using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using System.Text;
using Ample.Storage.Takes;

namespace Ample.Core.Tests;

/// <summary>Runs only when AMPLE_CODEC_BENCH names folders of takes; otherwise it is Skipped with that reason (plan/takebank step 4a).</summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class CodecBenchFactAttribute : FactAttribute
{
    /// <summary>The environment variable: <c>label=folder;label=folder</c>, optionally AMPLE_CODEC_BENCH_OUT for the report file.</summary>
    public const string Variable = "AMPLE_CODEC_BENCH";

    /// <summary>Initializes the attribute.</summary>
    public CodecBenchFactAttribute()
    {
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable(Variable))) Skip = $"manual: set {Variable}=label=folder;label=folder to run";
    }
}

/// <summary>
/// The measuring ground of plan/takebank step 4a: candidate containers for float takes, run over folders of WAV takes by hand. Writes no format into
/// the product; the candidates live here. Every candidate must decode to the same bytes, or the run fails.
/// </summary>
[Trait("Category", "Manual")]
public sealed class TakeCodecBenchmark
{
    private const int Header = 44;
    private const int ChunkBytes = 1 << 20;

    private sealed record Codec(string Name, Func<byte[], byte[]> Encode, Func<byte[], byte[]> Decode);

    private static int Width(byte[] wav) => wav.Length >= Header && BinaryPrimitives.ReadInt16LittleEndian(wav.AsSpan(20)) == 3 ? 4 : 2;

    // The sample bytes by byte plane: plane p holds byte p of every sample. The header and a partial last sample stay as they are.
    internal static byte[] Shuffle(byte[] wav, int width)
    {
        int count = (wav.Length - Header) / width;
        byte[] planes = new byte[wav.Length];
        Array.Copy(wav, planes, Header);
        for (int p = 0; p < width; p++)
        {
            for (int i = 0; i < count; i++) planes[Header + (p * count) + i] = wav[Header + (i * width) + p];
        }

        Array.Copy(wav, Header + (count * width), planes, Header + (count * width), wav.Length - Header - (count * width));
        return planes;
    }

    internal static byte[] Unshuffle(byte[] planes, int width)
    {
        int count = (planes.Length - Header) / width;
        byte[] wav = new byte[planes.Length];
        Array.Copy(planes, wav, Header);
        for (int p = 0; p < width; p++)
        {
            for (int i = 0; i < count; i++) wav[Header + (i * width) + p] = planes[Header + (p * count) + i];
        }

        Array.Copy(planes, Header + (count * width), wav, Header + (count * width), planes.Length - Header - (count * width));
        return wav;
    }

    private static byte[] Compress(ReadOnlySpan<byte> data, bool deflate, int quality)
    {
        using MemoryStream ms = new();
        if (deflate)
        {
            using DeflateStream d = new(ms, CompressionLevel.Fastest, leaveOpen: true);
            d.Write(data);
        }
        else
        {
            using BrotliStream b = new(ms, new BrotliCompressionOptions { Quality = quality }, leaveOpen: true);
            b.Write(data);
        }

        return ms.ToArray();
    }

    private static void Decompress(byte[] packed, bool deflate, Span<byte> into)
    {
        using MemoryStream ms = new(packed);
        using Stream s = deflate ? new DeflateStream(ms, CompressionMode.Decompress) : new BrotliStream(ms, CompressionMode.Decompress);
        s.ReadExactly(into);
    }

    private static void Put(MemoryStream ms, ReadOnlySpan<byte> bytes)
    {
        Span<byte> n = stackalloc byte[8];
        BinaryPrimitives.WriteInt64LittleEndian(n, bytes.Length);
        ms.Write(n);
        ms.Write(bytes);
    }

    private static byte[] Get(MemoryStream ms)
    {
        Span<byte> n = stackalloc byte[8];
        ms.ReadExactly(n);
        byte[] bytes = new byte[BinaryPrimitives.ReadInt64LittleEndian(n)];
        ms.ReadExactly(bytes);
        return bytes;
    }

    // Byte planes; the planes from `packedFrom` up (the high bytes: sign and exponent first) are compressed, the lower ones stored raw (-1: the top half).
    private static Codec Planes(string name, bool deflate, int quality, int packedFrom)
    {
        byte[] Encode(byte[] wav)
        {
            int width = Width(wav);
            byte[] planes = Shuffle(wav, width);
            int count = (wav.Length - Header) / width;
            using MemoryStream ms = new();
            Put(ms, [.. BitConverter.GetBytes((long)wav.Length), .. planes.AsSpan(0, Header)]);
            for (int p = 0; p < width; p++)
            {
                ReadOnlySpan<byte> plane = planes.AsSpan(Header + (p * count), count);
                bool packed = packedFrom < 0 ? p >= width / 2 : p >= packedFrom;
                ms.WriteByte(packed ? (byte)1 : (byte)0);
                Put(ms, packed ? Compress(plane, deflate, quality) : plane);
            }

            Put(ms, planes.AsSpan(Header + (count * width)));
            return ms.ToArray();
        }

        byte[] Decode(byte[] container)
        {
            using MemoryStream ms = new(container);
            byte[] head = Get(ms);
            long total = BitConverter.ToInt64(head, 0);
            byte[] planes = new byte[total];
            Array.Copy(head, 8, planes, 0, Header);
            int width = BinaryPrimitives.ReadInt16LittleEndian(head.AsSpan(8 + 20)) == 3 ? 4 : 2;
            int count = (int)((total - Header) / width);
            for (int p = 0; p < width; p++)
            {
                bool packed = ms.ReadByte() == 1;
                byte[] body = Get(ms);
                Span<byte> into = planes.AsSpan(Header + (p * count), count);
                if (packed) Decompress(body, deflate, into);
                else body.CopyTo(into);
            }

            Get(ms).CopyTo(planes.AsSpan(Header + (count * width)));
            return Unshuffle(planes, width);
        }

        return new Codec(name, Encode, Decode);
    }

    // Chunks of 1 MiB; a chunk that is all zero bytes costs one flag byte, any other is stored as it is.
    private static Codec ZeroElision() => new("zero-chunks only", wav =>
    {
        using MemoryStream ms = new();
        ms.Write(BitConverter.GetBytes((long)wav.Length));
        for (int at = 0; at < wav.Length; at += ChunkBytes)
        {
            ReadOnlySpan<byte> chunk = wav.AsSpan(at, Math.Min(ChunkBytes, wav.Length - at));
            bool zero = !chunk.ContainsAnyExcept((byte)0);
            ms.WriteByte(zero ? (byte)0 : (byte)1);
            if (!zero) ms.Write(chunk);
        }

        return ms.ToArray();
    }, container =>
    {
        long total = BitConverter.ToInt64(container, 0);
        byte[] wav = new byte[total];
        int from = 8;
        for (int at = 0; at < total; at += ChunkBytes)
        {
            int n = (int)Math.Min(ChunkBytes, total - at);
            if (container[from++] == 1)
            {
                container.AsSpan(from, n).CopyTo(wav.AsSpan(at));
                from += n;
            }
        }

        return wav;
    });

    // Chunks of 1 MiB; an all-zero chunk costs one flag byte, any other chunk is split in byte planes (the sample width of the take) and every plane is brotli.
    private static Codec ZeroChunksWithPlanes(string name, int quality) => new(name, wav =>
    {
        int width = Width(wav);
        using MemoryStream ms = new();
        ms.Write(BitConverter.GetBytes((long)wav.Length));
        ms.WriteByte((byte)width);
        for (int at = 0; at < wav.Length; at += ChunkBytes)
        {
            ReadOnlySpan<byte> chunk = wav.AsSpan(at, Math.Min(ChunkBytes, wav.Length - at));
            if (!chunk.ContainsAnyExcept((byte)0))
            {
                ms.WriteByte(0);
                continue;
            }

            ms.WriteByte(1);
            int count = chunk.Length / width;
            byte[] plane = new byte[count];
            for (int p = 0; p < width; p++)
            {
                for (int i = 0; i < count; i++) plane[i] = chunk[(i * width) + p];
                Put(ms, Compress(plane, false, quality));
            }

            Put(ms, chunk[(count * width)..]);
        }

        return ms.ToArray();
    }, container =>
    {
        using MemoryStream ms = new(container);
        Span<byte> head = stackalloc byte[9];
        ms.ReadExactly(head);
        long total = BinaryPrimitives.ReadInt64LittleEndian(head);
        int width = head[8];
        byte[] wav = new byte[total];
        for (int at = 0; at < total; at += ChunkBytes)
        {
            int n = (int)Math.Min(ChunkBytes, total - at);
            if (ms.ReadByte() == 0) continue;
            int count = n / width;
            byte[] plane = new byte[count];
            for (int p = 0; p < width; p++)
            {
                Decompress(Get(ms), false, plane);
                for (int i = 0; i < count; i++) wav[at + (i * width) + p] = plane[i];
            }

            Get(ms).CopyTo(wav.AsSpan(at + (count * width)));
        }

        return wav;
    });

    private static IReadOnlyList<Codec> Codecs() =>
    [
        new("plain (copy)", w => (byte[])w.Clone(), w => (byte[])w.Clone()),
        ZeroElision(),
        new("v1 today: 2-plane + brotli q4", w =>
        {
            using MemoryStream ms = new();
            TakeCodec.Encode(w, ms);
            return ms.ToArray();
        }, c => TakeCodec.Decode(new MemoryStream(c))),
        Planes("4-plane + brotli q1", false, 1, 0),
        Planes("4-plane + brotli q4", false, 4, 0),
        ZeroChunksWithPlanes("zero-chunks + 4-plane brotli q1", 1),
        ZeroChunksWithPlanes("zero-chunks + 4-plane brotli q4", 4),
        Planes("4-plane + deflate fastest", true, 0, 0),
        Planes("hybrid: top half of the planes brotli q1, rest raw", false, 1, -1),
        Planes("hybrid: top half of the planes deflate fastest, rest raw", true, 0, -1),
    ];

    private static (double Seconds, long Alloc) Time(Func<byte[]> run, out byte[] result)
    {
        result = run();   // one run that is not timed: the JIT and the first allocations
        double best = double.MaxValue;
        long alloc = 0;
        for (int i = 0; i < 2; i++)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            Stopwatch sw = Stopwatch.StartNew();
            result = run();
            double s = sw.Elapsed.TotalSeconds;
            if (s < best)
            {
                best = s;
                alloc = GC.GetAllocatedBytesForCurrentThread() - before;
            }
        }

        return (best, alloc);
    }

    private sealed record Row(string Source, string Take, string Kind, double ZeroPercent, string Codec, long Plain, long Stored,
        double EncodeSeconds, double DecodeSeconds, long EncodeAlloc, long DecodeAlloc);

    [CodecBenchFact]
    public void Candidate_containers_over_the_takes_of_the_folders()
    {
        List<Row> rows = [];
        foreach (string pair in Environment.GetEnvironmentVariable(CodecBenchFactAttribute.Variable)!.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            int eq = pair.IndexOf('=', StringComparison.Ordinal);
            string label = pair[..eq];
            foreach (string file in Directory.EnumerateFiles(pair[(eq + 1)..], "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
            {
                byte[] first = File.ReadAllBytes(file);
                byte[] wav = TakeCodec.IsContainer(first) ? TakeCodec.Decode(new MemoryStream(first)) : first;
                if (!TakeCodec.IsWav(wav) || wav.Length < Header) continue;
                (long frames, long zero) = ZeroRuns(wav);
                string kind = Width(wav) == 4 ? "f32" : "pcm16";
                foreach (Codec c in Codecs())
                {
                    (double enc, long encAlloc) = Time(() => c.Encode(wav), out byte[] packed);
                    (double dec, long decAlloc) = Time(() => c.Decode(packed), out byte[] back);
                    Assert.True(back.AsSpan().SequenceEqual(wav), $"{c.Name} does not give the bytes back for {Path.GetFileName(file)}");
                    rows.Add(new Row(label, Path.GetFileName(file)[..8], kind, frames == 0 ? 0 : 100.0 * zero / frames, c.Name, wav.Length,
                        packed.Length, enc, dec, encAlloc, decAlloc));
                }
            }
        }

        string report = Describe(rows);
        string? output = Environment.GetEnvironmentVariable("AMPLE_CODEC_BENCH_OUT");
        if (output is not null) File.WriteAllText(output, report);
        Assert.NotEmpty(rows);
    }

    private static string Describe(List<Row> rows)
    {
        StringBuilder sb = new();
        CultureInfo c = CultureInfo.InvariantCulture;
        sb.AppendLine("source take kind zero% codec plainMB storedMB ratio encMB/s decMB/s encAllocMB decAllocMB");
        foreach (Row r in rows)
        {
            sb.AppendLine(string.Create(c, $"{r.Source} {r.Take} {r.Kind} {r.ZeroPercent:0.0} | {r.Codec} | {Mb(r.Plain):0.0} {Mb(r.Stored):0.0} "
                + $"{(double)r.Stored / r.Plain:0.000} {Mb(r.Plain) / r.EncodeSeconds:0} {Mb(r.Plain) / r.DecodeSeconds:0} {Mb(r.EncodeAlloc):0} {Mb(r.DecodeAlloc):0}"));
        }

        sb.AppendLine();
        sb.AppendLine("per source and codec (sums over the takes; MB/s is plain MB over the summed seconds)");
        foreach (IGrouping<string, Row> g in rows.GroupBy(r => r.Source + " | " + r.Codec))
        {
            double plain = g.Sum(r => Mb(r.Plain));
            sb.AppendLine(string.Create(c, $"{g.Key} | takes {g.Count()} ratio {g.Sum(r => (double)r.Stored) / g.Sum(r => (double)r.Plain):0.000} "
                + $"enc {plain / g.Sum(r => r.EncodeSeconds):0} MB/s dec {plain / g.Sum(r => r.DecodeSeconds):0} MB/s"));
        }

        return sb.ToString();
    }

    private static double Mb(long bytes) => bytes / 1048576.0;

    // frames of a canonical WAV and the frames in runs of at least one second where every sample byte is zero (a -0.0 is not counted here)
    private static (long Frames, long Zero) ZeroRuns(byte[] wav)
    {
        int width = Width(wav);
        int channels = Math.Max(1, (int)BinaryPrimitives.ReadInt16LittleEndian(wav.AsSpan(22)));
        int rate = Math.Max(1, BinaryPrimitives.ReadInt32LittleEndian(wav.AsSpan(24)));
        int frameBytes = width * channels;
        long frames = (wav.Length - Header) / frameBytes;
        long total = 0, run = 0;
        for (long f = 0; f < frames; f++)
        {
            if (!wav.AsSpan(Header + (int)(f * frameBytes), frameBytes).ContainsAnyExcept((byte)0))
            {
                run++;
                continue;
            }

            if (run >= rate) total += run;
            run = 0;
        }

        return (frames, run >= rate ? total + run : total);
    }

    [Fact]
    public void Every_candidate_gives_the_bytes_back_for_odd_lengths_and_special_floats()
    {
        Random random = new(5);
        foreach (int samples in new[] { 0, 1, 7, 100001 })
        {
            foreach (bool floats in new[] { true, false })
            {
                int width = floats ? 4 : 2;
                byte[] wav = new byte[Header + (samples * width) + 3];   // 3 bytes of tail
                random.NextBytes(wav);
                BinaryPrimitives.WriteInt16LittleEndian(wav.AsSpan(20), (short)(floats ? 3 : 1));
                BinaryPrimitives.WriteInt16LittleEndian(wav.AsSpan(22), 2);
                BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(24), 44100);
                wav.AsSpan((Header + (samples * width)) / 2, Math.Min(ChunkBytes, wav.Length / 4)).Clear();
                foreach (Codec c in Codecs())
                {
                    byte[] back = c.Decode(c.Encode(wav));
                    Assert.True(back.AsSpan().SequenceEqual(wav), c.Name + " " + samples + " " + floats);
                }
            }
        }
    }

    [Fact]
    public void One_sample_in_a_zero_chunk_is_not_eaten()
    {
        byte[] wav = new byte[Header + (3 * ChunkBytes)];
        BinaryPrimitives.WriteInt16LittleEndian(wav.AsSpan(20), 3);
        wav[Header + ChunkBytes + 12345] = 1;
        byte[] back = ZeroElision().Decode(ZeroElision().Encode(wav));
        Assert.True(back.AsSpan().SequenceEqual(wav));
    }

    [Fact]
    public void Zero_chunks_with_planes_keep_a_zero_chunk_and_a_partial_tail()
    {
        Random random = new(9);
        foreach (int width in new[] { 4, 2 })
        {
            byte[] wav = new byte[Header + (3 * ChunkBytes) + 1001];   // chunk 1 is all zero, the tail is partial and not a whole sample
            random.NextBytes(wav);
            BinaryPrimitives.WriteInt16LittleEndian(wav.AsSpan(20), (short)(width == 4 ? 3 : 1));
            wav.AsSpan(ChunkBytes, ChunkBytes).Clear();
            foreach (int quality in new[] { 1, 4 })
            {
                Codec c = ZeroChunksWithPlanes("t", quality);
                byte[] packed = c.Encode(wav);
                Assert.True(packed.Length < wav.Length - (ChunkBytes / 2), "the zero chunk is elided");
                Assert.True(c.Decode(packed).AsSpan().SequenceEqual(wav), width + " " + quality);
            }
        }
    }
}
