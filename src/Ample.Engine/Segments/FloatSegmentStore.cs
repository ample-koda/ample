using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace Ample.Engine.Segments;

/// <summary>
/// The float side of the segment cache (ample 3, FloatMode All): exact effect segments as floats, in memory and optionally in a folder of their own. It sits next to
/// <see cref="SegmentStore"/> and never touches it, so the 16-bit segments and their disk tier keep their bytes.
/// </summary>
internal sealed class FloatSegmentStore
{
    // the folder is measured again after this share of its limit was written, so several sessions together go over it by at most that share each
    private const int MeasureShare = 16;

    private readonly ConcurrentDictionary<(string Key, long Start, long End), float[][]> held = new();
    private readonly string? directory;
    private readonly long maxBytes;
    private readonly long maxDiskBytes;
    private readonly object gate = new();
    private long bytes;
    private long diskBytes = -1;   // -1: the folder is not measured yet
    private long written;   // since the folder was measured

    public FloatSegmentStore(string? directory, long maxBytes = 1L << 30, long maxDiskBytes = 4L << 30)
    {
        this.directory = directory;
        this.maxBytes = maxBytes;
        this.maxDiskBytes = maxDiskBytes;
    }

    /// <summary>Gets the bytes the memory budget counts (always the sum of the held segments).</summary>
    internal long HeldBytes
    {
        get { lock (gate) return bytes; }
    }

    /// <summary>Gets how many segments were read back from the folder.</summary>
    public long DiskHits => Interlocked.Read(ref diskHits);

    private long diskHits, hits, misses, duplicates, clears;

    /// <summary>Gets how many reads found their segment, in memory or in the folder.</summary>
    public long Hits => Interlocked.Read(ref hits);

    /// <summary>Gets how many reads found nothing: the caller makes the segment.</summary>
    public long Misses => Interlocked.Read(ref misses);

    /// <summary>Gets how many segments were made while another caller had made the same one (its floats are the same; the first stays).</summary>
    public long Duplicates => Interlocked.Read(ref duplicates);

    /// <summary>Gets how often the memory went over its budget and was emptied.</summary>
    public long Clears => Interlocked.Read(ref clears);

    /// <summary>Gets how many segments are held in memory.</summary>
    public int Count => held.Count;

    /// <summary>Looks a segment up in memory, then in the folder.</summary>
    /// <param name="key">The segment key (<see cref="SegmentPlanner.SegmentKey"/>).</param>
    /// <param name="start">The first frame.</param>
    /// <param name="end">The frame after the last one.</param>
    /// <param name="samples">The channels, <c>end - start</c> floats each. Never write into it.</param>
    /// <returns>True when found.</returns>
    public bool TryGet(string key, long start, long end, out float[][] samples)
    {
        if (held.TryGetValue((key, start, end), out float[][]? found))
        {
            Interlocked.Increment(ref hits);
            samples = found;
            return true;
        }

        if (directory is not null && FloatSegmentFile.TryRead(PathOf(key, start, end), start, end, out float[][] loaded))
        {
            Interlocked.Increment(ref diskHits);
            Interlocked.Increment(ref hits);
            Touch(PathOf(key, start, end));
            Hold(key, start, end, loaded);
            samples = loaded;
            return true;
        }

        Interlocked.Increment(ref misses);
        samples = [];
        return false;
    }

    /// <summary>Keeps an exact segment (memory, and the folder when there is one).</summary>
    /// <param name="key">The segment key.</param>
    /// <param name="start">The first frame.</param>
    /// <param name="end">The frame after the last one.</param>
    /// <param name="samples">The channels (kept as they are: do not write into them afterwards).</param>
    public void Put(string key, long start, long end, float[][] samples)
    {
        if (!Hold(key, start, end, samples)) Interlocked.Increment(ref duplicates);
        if (directory is null) return;
        try
        {
            long size = 28 + (4L * (end - start) * samples.Length) + 32;
            if (size > maxDiskBytes) return;
            lock (gate)
            {
                Directory.CreateDirectory(directory);
                string path = PathOf(key, start, end);
                diskBytes = diskBytes < 0 ? Measure() : diskBytes;
                long old = File.Exists(path) ? new FileInfo(path).Length : 0;
                FloatSegmentFile.Write(path, start, end, samples);
                diskBytes += size - old;
                written += size;
                if (written > maxDiskBytes / MeasureShare)
                {
                    diskBytes = Measure();   // another session of the project may write into the same folder: count its files too
                    written = 0;
                }

                if (diskBytes > maxDiskBytes) Trim(path);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // the audio is served from memory; a full disk is no error here
        }
    }

    // the folder is over its limit: the least recently used files go first (a file is touched when it is read), as the 16-bit segment disk does; the one just written stays
    private void Trim(string keep)
    {
        FileInfo[] files = [.. new DirectoryInfo(directory!).EnumerateFiles("*.amfs").OrderBy(f => f.LastWriteTimeUtc).ThenBy(f => f.Name, StringComparer.Ordinal)];
        long total = files.Sum(f => f.Length);
        foreach (FileInfo f in files)
        {
            if (total <= maxDiskBytes) break;
            if (f.FullName == keep) continue;
            long length = f.Length;   // read before the delete: a deleted file has no length, and the loop would then empty the whole folder
            try
            {
                f.Delete();
                total -= length;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // in use: the next put tries again
            }
        }

        diskBytes = total;
    }

    private long Measure() => Directory.Exists(directory) ? new DirectoryInfo(directory).EnumerateFiles("*.amfs").Sum(f => f.Length) : 0;

    private static void Touch(string path)
    {
        try
        {
            File.SetLastWriteTimeUtc(path, DateTime.UtcNow);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // only the order of eviction
        }
    }

    // false: it was held already
    private bool Hold(string key, long start, long end, float[][] samples)
    {
        lock (gate)
        {
            if (!held.TryAdd((key, start, end), samples)) return false;
            bytes += 4L * (end - start) * samples.Length;
            if (bytes <= maxBytes) return true;
            held.Clear();   // over the budget: start again (the folder still has them); under the lock, so no segment is added between the clear and the reset
            bytes = 0;
            Interlocked.Increment(ref clears);
            return true;
        }
    }

    private string PathOf(string key, long start, long end)
    {
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes($"{key}|{start}|{end}"));
        return Path.Combine(directory!, Convert.ToHexString(hash)[..32] + ".amfs");
    }
}

/// <summary>
/// One float segment on disk: the tag "AMFS", a version, the frame range, the channels, the floats (little endian) and a SHA-256 of all that. A reader of the
/// 16-bit segment disk never opens these files, and this reader gives nothing for a file that is not this format.
/// </summary>
internal static class FloatSegmentFile
{
    private const int Version = 1;

    /// <summary>Writes a segment (to a temporary file first, then moved over the name).</summary>
    /// <param name="path">The file.</param>
    /// <param name="start">The first frame.</param>
    /// <param name="end">The frame after the last one.</param>
    /// <param name="samples">The channels.</param>
    public static void Write(string path, long start, long end, float[][] samples)
    {
        int channels = samples.Length;
        long frames = end - start;
        byte[] data = new byte[28 + (int)(4 * frames * channels) + 32];
        "AMFS"u8.CopyTo(data);
        BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(4), Version);
        BinaryPrimitives.WriteInt64LittleEndian(data.AsSpan(8), start);
        BinaryPrimitives.WriteInt64LittleEndian(data.AsSpan(16), end);
        BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(24), channels);
        int at = 28;
        foreach (float[] channel in samples)
        {
            MemoryMarshal.AsBytes(channel.AsSpan(0, (int)frames)).CopyTo(data.AsSpan(at));
            at += (int)(4 * frames);
        }

        SHA256.HashData(data.AsSpan(0, at)).CopyTo(data.AsSpan(at));
        Ample.Audio.IO.AtomicFile.WriteNew(path, data, overwrite: true);   // a random temporary name, made exclusively, removed on failure
    }

    /// <summary>Reads a segment back; false (never wrong audio) for a missing, damaged or other file.</summary>
    /// <param name="path">The file.</param>
    /// <param name="start">The first frame asked for.</param>
    /// <param name="end">The frame after the last one asked for.</param>
    /// <param name="samples">The channels.</param>
    /// <returns>True when read and verified.</returns>
    public static bool TryRead(string path, long start, long end, out float[][] samples)
    {
        samples = [];
        byte[] data;
        try
        {
            if (!File.Exists(path)) return false;
            data = File.ReadAllBytes(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;   // Windows refuses a file that another session is just deleting with UnauthorizedAccessException
        }

        if (data.Length < 28 + 32 || !data.AsSpan(0, 4).SequenceEqual("AMFS"u8)) return false;
        if (BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(4)) != Version) return false;
        if (BinaryPrimitives.ReadInt64LittleEndian(data.AsSpan(8)) != start || BinaryPrimitives.ReadInt64LittleEndian(data.AsSpan(16)) != end) return false;
        int channels = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(24));
        long frames = end - start;
        if (channels is < 1 or > 2 || frames < 0 || data.Length != 28 + (4 * frames * channels) + 32) return false;
        int body = data.Length - 32;
        if (!SHA256.HashData(data.AsSpan(0, body)).AsSpan().SequenceEqual(data.AsSpan(body))) return false;
        float[][] y = new float[channels][];
        int at = 28;
        for (int c = 0; c < channels; c++)
        {
            y[c] = new float[frames];
            MemoryMarshal.Cast<byte, float>(data.AsSpan(at, (int)(4 * frames))).CopyTo(y[c]);
            at += (int)(4 * frames);
        }

        samples = y;
        return true;
    }
}
