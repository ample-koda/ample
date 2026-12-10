using System.Security.Cryptography;
using System.Text.Json;

namespace Ample.Audio.Engine;

/// <summary>How much the sample files of the opened songs are checked.</summary>
public enum SampleCheckMode
{
    /// <summary>Every file is read and hashed once; after that the folder watcher says when it changed.</summary>
    Content,

    /// <summary>A hash kept from before is trusted while the size and the write time are the same.</summary>
    SizeAndDate,
}

/// <summary>
/// What the sample files of one open project hold, as sha256 (the identity the Pulse segment keys use). A file is hashed once and remembered with its size and write
/// time; the project or pack folder it is in is watched, so a file replaced with the same name, size and time is seen. Where a
/// folder cannot be watched (a network drive, a link on the way, a folder outside the project and the packs, a watcher that fails) the file is hashed again each
/// time it is asked in <see cref="SampleCheckMode.Content"/>, and compared by size and time in <see cref="SampleCheckMode.SizeAndDate"/>. The last known hashes are kept in a local file
/// (never inside the project); that file is read as untrusted: capped, validated, and its paths are only names to look up, never opened because it says so.
/// </summary>
public sealed class SampleFingerprints : IDisposable
{
    /// <summary>The identity of a file that is not there.</summary>
    public const string Missing = "missing";

    /// <summary>The start of the identity of a file that changed during every read: it is different each time, so nothing is reused under it.</summary>
    public const string Unstable = "unstable:";

    private const int MaxReads = 3;

    internal const long MaxStoreBytes = 16L << 20;
    internal const int MaxEntries = 50_000;
    internal const int MaxWatchedFolders = 16;   // roots: the project and the pack folders in use

    private static readonly StringComparer Paths = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
    private static readonly StringComparison PathText = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    private readonly object gate = new();
    private readonly object saveGate = new();   // one Save at a time: the snapshot is taken inside it, so an older one never overwrites a newer file
    private readonly Dictionary<string, Entry> entries = new(Paths);
    private readonly Dictionary<string, FileSystemWatcher> watchers = new(Paths);
    private readonly List<Flight> flights = [];
    private readonly string[] roots;
    private readonly string? storeFile;
    private long hashed;
    private bool changed;
    private bool disposed;
    private volatile SampleCheckMode mode;

    /// <summary>Opens the memory of a project.</summary>
    /// <param name="projectRoot">The project folder.</param>
    /// <param name="storeFile">The local file the hashes are kept in between runs, or null to keep nothing.</param>
    /// <param name="mode">How much is checked.</param>
    /// <param name="packRoots">The pack folders samples may also come from; null for the ones this machine has.</param>
    public SampleFingerprints(string projectRoot, string? storeFile = null, SampleCheckMode mode = SampleCheckMode.Content, IEnumerable<string>? packRoots = null)
    {
        ArgumentNullException.ThrowIfNull(projectRoot);
        packRoots ??= [.. Ample.Audio.IO.AmpleHome.PackFolders(Ample.Audio.IO.AmpleHome.DefaultPath(), null, projectRoot), Ample.Audio.IO.AmpleHome.DefaultPath()];
        roots = [.. new[] { projectRoot }.Concat(packRoots).Select(r => Path.TrimEndingDirectorySeparator(Path.GetFullPath(r))).Distinct(Paths)];
        this.storeFile = storeFile;
        this.mode = mode;
        Load();
    }

    /// <summary>Gets or sets how much is checked.</summary>
    public SampleCheckMode Mode
    {
        get => mode;
        set => mode = value;
    }

    /// <summary>Gets how many files were read and hashed (a test).</summary>
    public long Hashed => Interlocked.Read(ref hashed);

    /// <summary>Gets or sets a test seam: called with the full path after a file was read and before its hash is kept.</summary>
    internal Action<string>? AfterRead { get; set; }

    /// <summary>Gets or sets a test seam: called by Save after its snapshot is taken and before the file is written.</summary>
    internal Action? AfterSnapshot { get; set; }

    /// <summary>A test seam: what the watcher does when it is told that a file changed.</summary>
    /// <param name="path">The file.</param>
    internal void Changed(string path) => Invalidate(Path.GetFullPath(path));

    /// <summary>Gets how many folders are watched (a test).</summary>
    internal int WatchedFolders
    {
        get
        {
            lock (gate) return watchers.Count;
        }
    }

    /// <summary>A test: no folder can be watched.</summary>
    internal bool NoWatching { get; init; }

    /// <summary>The identity of a file when no project memory is at hand: its sha256, remembered while its size and write time stay.</summary>
    /// <param name="path">A path the engine resolved.</param>
    /// <returns>The hash, or <see cref="Missing"/>.</returns>
    public static string Plain(string path) => File.Exists(path) ? FileHashCache.Sha256Hex(path) : Missing;

    /// <summary>
    /// A file as a segment key names it: its full path, size, write time and content. Size and time stay in it, so a change of either counts at once, also where
    /// the content is trusted from before.
    /// </summary>
    /// <param name="path">A path the engine resolved.</param>
    /// <param name="content">The identity of its content, or null for <see cref="Plain"/>.</param>
    /// <returns>The text.</returns>
    public static string Describe(string path, Func<string, string>? content)
    {
        FileInfo file = new(path);
        if (!file.Exists)
        {
            content?.Invoke(file.FullName);   // a memory forgets the file
            return file.FullName + "|" + Missing;
        }

        return string.Create(
            System.Globalization.CultureInfo.InvariantCulture, $"{file.FullName}|{file.Length}|{file.LastWriteTimeUtc.Ticks}|{(content ?? Plain)(file.FullName)}");
    }

    /// <summary>The sha256 of a file's bytes (lower-case hex), or <see cref="Missing"/>.</summary>
    /// <param name="path">A path the engine resolved (this class checks no permissions: never give it a path as content writes it).</param>
    /// <param name="token">Stops a long hash.</param>
    /// <returns>The identity.</returns>
    public string Identity(string path, CancellationToken token = default)
    {
        string full = Path.GetFullPath(path);
        // A hash is returned only when the file did not change while it was read (size, time, and a change the watcher told). A read that was disturbed is made
        // again; a file that keeps changing gets an identity that is never the same twice, so no segment made from other bytes is ever found under it.
        for (int attempt = 0; attempt < MaxReads; attempt++)
        {
            FileInfo before = new(full);
            if (!before.Exists)
            {
                Invalidate(full);
                return Missing;
            }

            long length = before.Length, ticks = before.LastWriteTimeUtc.Ticks;
            Entry? known;
            lock (gate)
            {
                if (entries.TryGetValue(full, out known) && known.Length == length && known.Ticks == ticks && (known.Watched || mode != SampleCheckMode.Content))
                {
                    return known.Hash;
                }
            }

            bool watched = Watch(full);   // before the read: a change during it is then told
            Flight flight = new(full);
            lock (gate) flights.Add(flight);
            try
            {
                string hash = HashOf(full, token);
                Interlocked.Increment(ref hashed);
                AfterRead?.Invoke(full);
                FileInfo after = new(full);
                bool steady = after.Exists && after.Length == length && after.LastWriteTimeUtc.Ticks == ticks;
                if (known is null || known.Hash != hash) ForgetDecoded(full);   // what this process decoded or remembered of the file may be of other bytes
                bool keep;
                lock (gate)
                {
                    // a change told while the file was read (same size and time, by the watcher) makes this hash unknown, here and in the process-wide memory.
                    // Under the gate: an Invalidate that comes later forgets it again after this
                    keep = steady && !flight.Dirty;
                    if (keep) FileHashCache.Learn(full, length, ticks, hash);
                    else FileHashCache.Forget(full);
                    if (keep && (entries.ContainsKey(full) || entries.Count < MaxEntries))
                    {
                        entries[full] = new Entry(length, ticks, hash, watched);
                        changed = true;
                    }
                }

                if (keep) return hash;
            }
            finally
            {
                lock (gate) flights.Remove(flight);
            }
        }

        return Unstable + Guid.NewGuid().ToString("N");
    }

    /// <summary>Hashes (or trusts, by the mode) every file, telling how far it is.</summary>
    /// <param name="files">Paths the engine resolved.</param>
    /// <param name="progress">Told the number done and the number of files; any thread.</param>
    /// <param name="token">Stops it.</param>
    public void Check(IReadOnlyList<string> files, Action<int, int>? progress, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(files);
        int done = 0;
        progress?.Invoke(0, files.Count);
        Parallel.ForEach(files, new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = token }, file =>
        {
            try
            {
                Identity(file, token);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // it is told when the file is played
            }

            progress?.Invoke(Interlocked.Increment(ref done), files.Count);
        });
    }

    /// <summary>Makes every kept hash one from before: the next content check reads the files again.</summary>
    public void Distrust()
    {
        lock (gate)
        {
            foreach (string key in entries.Keys.ToArray()) entries[key] = entries[key] with { Watched = false };
        }
    }

    /// <summary>Writes the hashes to the local file, when something changed.</summary>
    public void Save()
    {
        if (storeFile is null) return;
        lock (saveGate) SaveOne(storeFile);
    }

    private void SaveOne(string storeFile)
    {
        StoredFile[] kept;
        lock (gate)
        {
            if (!changed) return;
            kept = [.. entries.Select(e => new StoredFile(e.Key, e.Value.Length, e.Value.Ticks, e.Value.Hash))];
            changed = false;   // a change made while the file is written sets it again
        }

        AfterSnapshot?.Invoke();

        string? temp = null;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(storeFile))!);
            temp = storeFile + "." + Guid.NewGuid().ToString("N") + ".tmp";
            File.WriteAllBytes(temp, JsonSerializer.SerializeToUtf8Bytes(new Stored(1, kept)));
            File.Move(temp, storeFile, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // the next Save tries again; the next run checks the files again
            lock (gate) changed = true;
            if (temp is not null)
            {
                try
                {
                    File.Delete(temp);
                }
                catch (Exception cleanup) when (cleanup is IOException or UnauthorizedAccessException)
                {
                    // a temp file that cannot be removed stays
                }
            }
        }
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        FileSystemWatcher[] open;
        lock (gate)
        {
            if (disposed) return;
            disposed = true;
            open = [.. watchers.Values];
            watchers.Clear();
        }

        foreach (FileSystemWatcher w in open) w.Dispose();
        Save();
        lock (gate)
        {
            foreach (string key in entries.Keys.ToArray()) entries[key] = entries[key] with { Watched = false };   // nobody watches any more
        }
    }

    /// <summary>What a watcher that lost events does: nothing is known any more.</summary>
    internal void ForgetEverything()
    {
        string[] all;
        FileSystemWatcher[] open;
        lock (gate)
        {
            all = [.. entries.Keys];
            entries.Clear();
            changed = true;
            foreach (Flight f in flights) f.Dirty = true;
            open = [.. watchers.Values];
            watchers.Clear();   // made again when a file is hashed
        }

        foreach (string path in all) ForgetDecoded(path);
        foreach (FileSystemWatcher w in open) w.Dispose();
    }

    private static void ForgetDecoded(string full)
    {
        FileHashCache.Forget(full);
        Ample.Audio.Instruments.Sf2Reader.Forget(full);
    }

    // a path, or a folder and everything under it
    private void Invalidate(string full)
    {
        string under = full + Path.DirectorySeparatorChar;
        bool Hit(string p) => Paths.Equals(p, full) || p.StartsWith(under, PathText);
        List<string> gone;
        lock (gate)
        {
            gone = [.. entries.Keys.Where(Hit)];
            foreach (string p in gone) entries.Remove(p);
            if (gone.Count > 0) changed = true;
            foreach (Flight f in flights.Where(f => Hit(f.Path))) f.Dirty = true;
        }

        foreach (string p in gone) ForgetDecoded(p);
    }

    // One recursive watcher on the project or pack folder the file is in: one open handle there, so no folder below it is held (a handle on a folder keeps Windows
    // from renaming the folders above it). False when the file cannot be watched that way.
    private bool Watch(string full)
    {
        if (NoWatching) return false;
        string? root = roots.Where(r => full.StartsWith(r + Path.DirectorySeparatorChar, PathText)).OrderByDescending(r => r.Length).FirstOrDefault();
        if (root is null || IsRemote(full)) return false;
        try
        {
            if (new FileInfo(full).LinkTarget is not null) return false;   // the bytes live in another folder
            for (string? folder = Path.GetDirectoryName(full); folder is not null; folder = Path.GetDirectoryName(folder))
            {
                if (new DirectoryInfo(folder).LinkTarget is not null) return false;   // a link can be pointed elsewhere without an event here
                if (Paths.Equals(Path.TrimEndingDirectorySeparator(folder), root)) return Add(root);
            }

            return false;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or PlatformNotSupportedException)
        {
            return false;
        }
    }

    private bool Add(string root)
    {
        lock (gate)
        {
            if (disposed) return false;
            if (watchers.ContainsKey(root)) return true;
            if (watchers.Count >= MaxWatchedFolders) return false;
            FileSystemWatcher made = new(root) { IncludeSubdirectories = true, InternalBufferSize = 64 * 1024 };
            try
            {
                made.NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.CreationTime;
                made.Changed += (_, e) =>
                {
                    if (!Directory.Exists(e.FullPath)) Invalidate(e.FullPath);   // a folder "changes" whenever something in it does
                };
                made.Created += (_, e) => Invalidate(e.FullPath);
                made.Deleted += (_, e) => Invalidate(e.FullPath);
                made.Renamed += (_, e) =>
                {
                    Invalidate(e.OldFullPath);
                    Invalidate(e.FullPath);
                };
                made.Error += (_, _) => ForgetEverything();
                made.EnableRaisingEvents = true;
            }
            catch
            {
                made.Dispose();
                throw;
            }

            watchers[root] = made;
            return true;
        }
    }

    private static bool IsRemote(string full)
    {
        if (full.StartsWith(@"\\", StringComparison.Ordinal) || full.StartsWith("//", StringComparison.Ordinal)) return true;
        if (!OperatingSystem.IsWindows()) return false;
        try
        {
            return new DriveInfo(Path.GetPathRoot(full)!).DriveType == DriveType.Network;
        }
        catch (Exception e) when (e is ArgumentException or IOException)
        {
            return true;
        }
    }

    private static string HashOf(string full, CancellationToken token)
    {
        using FileStream stream = new(full, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16, FileOptions.SequentialScan);
        using IncrementalHash sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        byte[] buffer = new byte[1 << 17];
        for (int n; (n = stream.Read(buffer, 0, buffer.Length)) > 0;)
        {
            token.ThrowIfCancellationRequested();
            sha.AppendData(buffer, 0, n);
        }

        return Convert.ToHexStringLower(sha.GetHashAndReset());
    }

    private void Load()
    {
        if (storeFile is null) return;
        try
        {
            FileInfo file = new(storeFile);
            if (!file.Exists || file.Length > MaxStoreBytes) return;
            if (JsonSerializer.Deserialize<Stored>(File.ReadAllBytes(storeFile)) is not { Version: 1, Files: { } kept }) return;
            foreach (StoredFile f in kept.Take(MaxEntries))
            {
                if (f is { P: { Length: > 0 and < 4096 } path, H: { Length: 64 } hash, L: >= 0 } && hash.All(char.IsAsciiHexDigitLower))
                {
                    entries[path] = new Entry(f.L, f.T, hash, Watched: false);   // from before: not trusted by a content check
                }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
        {
            entries.Clear();
        }
    }

    private sealed record Entry(long Length, long Ticks, string Hash, bool Watched);

    private sealed record Stored(int Version, StoredFile[]? Files);

    private sealed record StoredFile(string? P, long L, long T, string? H);

    private sealed class Flight(string path)
    {
        public string Path { get; } = path;

        public bool Dirty { get; set; }
    }
}
