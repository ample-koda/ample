using System.IO;
using System.Security.Cryptography;
using Ample.Storage.Takes;

namespace Ample.Serendipity.Remote;

/// <summary>
/// The takes of a remote AMPLE kept on this machine (W41), one file per data id. The server names a data id (<c>sha256:</c> and the hash of the bytes),
/// so a file is kept only when the bytes that really came have that hash and are not more than the limit: the id is the check. The id is the only part of
/// a file name that comes from the server, and only after <see cref="Takebank.IsId"/> said it is the shape of an id (text from outside is never a path).
/// </summary>
/// <remarks>
/// The folder has a total limit (finding 66): the bytes of every kept take and of every download on its way are counted under one lock before they are
/// written, the takes used longest ago are removed to make room, and a download that does not fit even then is stopped. A server cannot fill the disk
/// past the limit. A take that is open (it plays) is not removed on Windows; it is skipped and the next one goes.
/// </remarks>
public sealed class RemoteTakeCache
{
    /// <summary>The default total limit of the folder.</summary>
    public const long DefaultMaxTotalBytes = 4L * 1024 * 1024 * 1024;

    private readonly long maxBytes;
    private readonly object gate = new();
    private readonly Dictionary<string, Entry> entries = new(StringComparer.Ordinal);   // hex -> size and last use
    private long used;       // the bytes of the kept takes
    private long reserved;   // the bytes of the downloads on their way
    private long clock;      // the order of use (ticks of the last use)

    /// <summary>Initializes a new instance of the <see cref="RemoteTakeCache"/> class.</summary>
    /// <param name="folder">The folder of the cache (made when missing).</param>
    /// <param name="maxBytes">The most bytes one take may have; a bigger download is stopped at that count.</param>
    /// <param name="maxTotalBytes">The most bytes all takes together may have; the takes used longest ago go first.</param>
    public RemoteTakeCache(string folder, long maxBytes, long maxTotalBytes = DefaultMaxTotalBytes)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(folder);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxBytes, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxTotalBytes, 1);
        Folder = Path.GetFullPath(folder);
        this.maxBytes = Math.Min(maxBytes, maxTotalBytes);
        MaxTotalBytes = maxTotalBytes;
        Directory.CreateDirectory(Folder);
        Scan();
        lock (gate) MakeRoom(0);   // the clean-up when the Studio connects: a lower limit than before takes effect at once
    }

    /// <summary>Gets the folder.</summary>
    public string Folder { get; }

    /// <summary>Gets the total limit of the folder.</summary>
    public long MaxTotalBytes { get; }

    /// <summary>Gets the bytes of the takes that are kept now.</summary>
    public long UsedBytes
    {
        get
        {
            lock (gate) return used;
        }
    }

    /// <summary>Gets whether the data of an id is here.</summary>
    /// <param name="dataId">The id.</param>
    /// <returns>True when it is.</returns>
    public bool Has(string dataId)
    {
        if (!Takebank.IsId(dataId)) return false;
        bool here = File.Exists(PathOf(dataId));
        lock (gate)
        {
            if (!here) Forget(Hex(dataId));
            else if (entries.TryGetValue(Hex(dataId), out Entry? e)) e.LastUse = ++clock;
        }

        return here;
    }

    /// <summary>Opens the data of an id (seekable, read only); the caller disposes it.</summary>
    /// <param name="dataId">The id.</param>
    /// <returns>The stream.</returns>
    public Stream Open(string dataId)
    {
        string path = PathOf(dataId);
        Used(dataId);
        return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
    }

    /// <summary>Keeps the data of an id: reads the stream to its end (at most the limit), checks its hash against the id, and only then puts it in place.</summary>
    /// <param name="dataId">The id the server gave.</param>
    /// <param name="content">The bytes as they come.</param>
    /// <param name="cancellationToken">Stops the read.</param>
    /// <returns>The task.</returns>
    /// <exception cref="InvalidDataException">The id is not an id, the data is too big, it does not fit in the folder, or its hash is not the id.</exception>
    public async Task StoreAsync(string dataId, Stream content, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(content);
        string target = PathOf(dataId);
        if (File.Exists(target)) return;
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        string part = Path.Combine(Folder, Guid.NewGuid().ToString("N") + ".part");
        long mine = 0;   // the bytes this download has reserved
        bool kept = false;
        try
        {
            using (IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
            await using (FileStream file = new(part, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                byte[] buffer = new byte[81920];
                int got;
                while ((got = await content.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
                {
                    // the bytes that really came, not a length the server announced; counted and decided before they are written (rule 7)
                    if (mine + got > maxBytes) throw new InvalidDataException($"The take {Short(dataId)} is bigger than {maxBytes} bytes; it is not kept.");
                    Reserve(dataId, got);
                    mine += got;
                    hash.AppendData(buffer, 0, got);
                    await file.WriteAsync(buffer.AsMemory(0, got), cancellationToken).ConfigureAwait(false);
                }

                string actual = "sha256:" + Convert.ToHexStringLower(hash.GetHashAndReset());
                if (!string.Equals(actual, dataId, StringComparison.Ordinal))
                {
                    throw new InvalidDataException($"The data that came for {Short(dataId)} has another hash; it is not kept.");
                }
            }

            try
            {
                File.Move(part, target);
                kept = true;
            }
            catch (IOException) when (File.Exists(target))
            {
                // the same data came twice at once: the first one is kept
            }
        }
        finally
        {
            if (File.Exists(part)) File.Delete(part);
            lock (gate)
            {
                reserved -= mine;
                if (kept)
                {
                    used += mine;
                    entries[Hex(dataId)] = new Entry(mine) { LastUse = ++clock };
                }
            }
        }
    }

    /// <summary>Reads the whole data of an id (the notes an instrument plays).</summary>
    /// <param name="dataId">The id.</param>
    /// <returns>The bytes.</returns>
    public byte[] ReadAll(string dataId)
    {
        string path = PathOf(dataId);
        Used(dataId);
        return File.ReadAllBytes(path);
    }

    // room for more bytes of a download: the takes used longest ago go until the total fits, or the download is stopped
    private void Reserve(string dataId, int count)
    {
        lock (gate)
        {
            MakeRoom(count);
            if (used + reserved + count > MaxTotalBytes)
            {
                throw new InvalidDataException($"The take {Short(dataId)} does not fit in the cache of {MaxTotalBytes} bytes; it is not kept.");
            }

            reserved += count;
        }
    }

    // under the lock: the takes used longest ago go until the total plus this many bytes fits (or nothing more can go)
    private void MakeRoom(long count)
    {
        if (used + reserved + count <= MaxTotalBytes) return;
        foreach (KeyValuePair<string, Entry> oldest in entries.OrderBy(e => e.Value.LastUse).ToList())
        {
            if (used + reserved + count <= MaxTotalBytes) break;
            if (!TryDelete(oldest.Key)) continue;   // open (it plays): the next one goes
            Forget(oldest.Key);
        }
    }

    private bool TryDelete(string hex)
    {
        try
        {
            File.Delete(Path.Combine(Folder, hex[..2], hex));   // security-ok: hex is a key of this cache, 64 checked hex digits
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private void Forget(string hex)
    {
        if (entries.Remove(hex, out Entry? gone)) used -= gone.Size;
    }

    private void Used(string dataId)
    {
        lock (gate)
        {
            if (entries.TryGetValue(Hex(dataId), out Entry? e)) e.LastUse = ++clock;
        }

        try
        {
            File.SetLastWriteTimeUtc(PathOf(dataId), DateTime.UtcNow);   // the order of use survives a restart of the Studio
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // the order in memory still holds
        }
    }

    // what is on disk when the cache opens: the takes (oldest use first, by the time of their file), and no part of a download that was cut off
    private void Scan()
    {
        List<(string Hex, long Size, DateTime Time)> found = [];
        foreach (string file in Directory.EnumerateFiles(Folder, "*", SearchOption.AllDirectories))
        {
            string name = Path.GetFileName(file);
            if (name.EndsWith(".part", StringComparison.Ordinal))
            {
                try
                {
                    File.Delete(file);
                }
                catch (IOException)
                {
                    // another Studio still writes it
                }

                continue;
            }

            if (!Takebank.IsId("sha256:" + name) || !string.Equals(Path.GetFileName(Path.GetDirectoryName(file)), name[..2], StringComparison.Ordinal)) continue;
            FileInfo info = new(file);
            if (info.LinkTarget is not null) continue;   // a link is never counted or read as a take
            found.Add((name, info.Length, info.LastWriteTimeUtc));
        }

        foreach ((string hex, long size, DateTime _) in found.OrderBy(f => f.Time))
        {
            entries[hex] = new Entry(size) { LastUse = ++clock };
            used += size;
        }
    }

    private string PathOf(string dataId)
    {
        string hex = Hex(dataId);
        return Path.Combine(Folder, hex[..2], hex);   // security-ok: hex is 64 checked hex digits, never a path from outside
    }

    private static string Hex(string dataId)
    {
        if (!Takebank.IsId(dataId)) throw new InvalidDataException("The server gave a data id that is not one (sha256: and 64 hex digits).");
        return dataId["sha256:".Length..];
    }

    private static string Short(string dataId) => dataId.Length > 19 ? dataId[..19] : dataId;

    private sealed class Entry(long size)
    {
        public long Size { get; } = size;

        public long LastUse { get; set; }
    }
}
