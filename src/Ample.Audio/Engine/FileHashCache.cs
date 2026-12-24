using System.Collections.Concurrent;
using System.Security.Cryptography;

namespace Ample.Audio.Engine;

/// <summary>
/// The sha256 of a file, remembered while the file stays the same (same length and same last-write time).
/// A build plan names the hash of every file a block uses, and the plan is made again for every status request and every build:
/// without this a 200 MB SoundFont was read and hashed once for every block that uses it. The hash is exactly the sha256 of the bytes;
/// a file that changes in place without a new length or last-write time is the one case that is not noticed.
/// </summary>
public static class FileHashCache
{
    private static readonly ConcurrentDictionary<string, (long Length, long Ticks, string Hash)> Known = new(StringComparer.Ordinal);

    // what a project's fingerprint memory knows better than size and time: a file that was written again, or read again
    internal static void Forget(string path) => Known.TryRemove(Path.GetFullPath(path), out _);

    internal static void Learn(string path, long length, long ticks, string hash) => Known[Path.GetFullPath(path)] = (length, ticks, hash);

    // the reads under way: a second caller for the same file at the same length and time waits for the first one's hash instead of reading the file again
    // (the gm instruments of Transcendence, made at once when an exact open starts, each read the same SoundFont: 16.8 s of one-second reads, 2026-12-21)
    private static readonly ConcurrentDictionary<(string Path, long Length, long Ticks), Lazy<string>> Reading = new();

    // a test: how many times a file was read, and a seam before each read (both by full path)
    internal static readonly ConcurrentDictionary<string, int> Reads = new(StringComparer.Ordinal);

    internal static event Action<string>? BeforeRead;

    /// <summary>Gets the lower-case hex sha256 of the file's bytes.</summary>
    /// <param name="path">The file.</param>
    public static string Sha256Hex(string path)
    {
        string key = Path.GetFullPath(path);
        FileInfo before = new(key);
        long length = before.Length, ticks = before.LastWriteTimeUtc.Ticks;
        if (Known.TryGetValue(key, out (long Length, long Ticks, string Hash) known) && known.Length == length && known.Ticks == ticks)
        {
            return known.Hash;
        }

        Lazy<string> read = Reading.GetOrAdd((key, length, ticks), _ => new Lazy<string>(() => Read(key, length, ticks), LazyThreadSafetyMode.ExecutionAndPublication));
        try
        {
            return read.Value;
        }
        finally
        {
            Reading.TryRemove(new KeyValuePair<(string, long, long), Lazy<string>>((key, length, ticks), read));   // the next caller after a failure reads again
        }
    }

    /// <summary>The sha256 of a file of at most <paramref name="most"/> bytes, or null for a larger one. Never more is read, also when the file grows meanwhile.</summary>
    /// <param name="path">The file.</param>
    /// <param name="most">The most bytes.</param>
    /// <returns>The hash, or null.</returns>
    internal static string? Sha256Within(string path, long most)
    {
        string key = Path.GetFullPath(path);
        FileInfo before = new(key);
        long length = before.Length, ticks = before.LastWriteTimeUtc.Ticks;
        if (length > most) return null;
        if (Known.TryGetValue(key, out (long Length, long Ticks, string Hash) known) && known.Length == length && known.Ticks == ticks) return known.Hash;
        BeforeRead?.Invoke(key);
        Reads.AddOrUpdate(key, 1, static (_, n) => n + 1);
        using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        long read = 0;
        using (FileStream stream = new(key, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1, FileOptions.SequentialScan))
        {
            byte[] part = new byte[(int)Math.Clamp(length + 1, 4096, 1 << 17)];
            for (int got; (got = stream.Read(part)) > 0;)
            {
                if ((read += got) > most) return null;
                hash.AppendData(part.AsSpan(0, got));
            }
        }

        string made = Convert.ToHexStringLower(hash.GetHashAndReset());
        FileInfo after = new(key);
        if (after.Exists && read == length && after.Length == length && after.LastWriteTimeUtc.Ticks == ticks) Known[key] = (length, ticks, made);
        return made;
    }

    private static string Read(string key, long length, long ticks)
    {
        BeforeRead?.Invoke(key);
        Reads.AddOrUpdate(key, 1, static (_, n) => n + 1);
        string hash;
        using (FileStream stream = new(key, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16, FileOptions.SequentialScan))
        {
            hash = Convert.ToHexStringLower(SHA256.HashData(stream));
        }

        // a file that changed while it was being read is not remembered
        FileInfo after = new(key);
        if (after.Length == length && after.LastWriteTimeUtc.Ticks == ticks)
        {
            Known[key] = (length, ticks, hash);
        }

        return hash;
    }
}
