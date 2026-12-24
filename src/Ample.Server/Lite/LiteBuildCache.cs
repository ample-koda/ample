using System.Text.Json;
using Ample.Audio.IO;
using Ample.Core.Abstractions;
using Ample.Storage.Takes;

namespace Ample.Server.Lite;

/// <summary>
/// The short-lived block cache shared by everybody on a Remix instance (owner decision: demos and repeated songs build fast for all). The takes a build finished are copied into one
/// takebank, and a later build reads it (read-only) before it renders a block. A take is reused only when its plan id (the fingerprint of all its inputs, rendered by the server itself)
/// is exactly the same, so nobody can plant a different sound under a key. Entries expire <see cref="LiteLimits.CacheMinutes"/> minutes after their last use; the total is limited to
/// <see cref="LiteLimits.CacheTotalMegabytes"/>: the bytes are counted before a take is written and the oldest entries go first. One lock (a file lock, so it also holds between the worker
/// processes and the server) covers every change. A miss or a fault of the cache is never a build error: the block is rendered as without a cache.
/// </summary>
internal sealed class LiteBuildCache
{
    /// <summary>The folder (inside the library home) that holds the cache.</summary>
    public const string FolderName = "lite-cache";

    /// <summary>The project id every cached build uses, so the plan ids of two builds of the same song are the same (a fresh project id per build would make every plan id new).</summary>
    public static readonly Guid CachedProjectId = new("6c1d5e0a-2b7f-7c3a-9d41-5a0f3e8b7c11");

    private const string IndexName = "index.json";
    private const int YieldMs = 40;
    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static readonly AsyncLocal<Action?> BeforeTakeFlow = new();
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly string folder;
    private readonly string root;
    private readonly LiteLimits limits;
    private readonly Func<DateTime> now;

    /// <summary>Opens the cache.</summary>
    /// <param name="folder">The folder of the cache, from <see cref="CacheFolder"/>.</param>
    /// <param name="limits">The limits.</param>
    /// <param name="now">The clock (UTC); null for the real one.</param>
    /// <exception cref="ArgumentException">The folder is not the folder of a cache.</exception>
    public LiteBuildCache(string folder, LiteLimits limits, Func<DateTime>? now = null)
    {
        ArgumentNullException.ThrowIfNull(limits);
        if (!IsCacheFolder(folder)) throw new ArgumentException("That is not the folder of the build cache.", nameof(folder));
        this.folder = Path.GetFullPath(folder);
        root = Path.GetDirectoryName(this.folder)!;
        this.limits = limits;
        this.now = now ?? (() => DateTime.UtcNow);
    }

    /// <summary>Gets the folder that holds the cache.</summary>
    /// <param name="libraryHome">The AMPLE library home of the instance.</param>
    /// <returns>The folder.</returns>
    public static string Root(string libraryHome) => Path.GetFullPath(Path.Combine(libraryHome, FolderName));

    /// <summary>Gets the folder of the shared cache (a fixed name inside <see cref="Root"/>, so no text of a visitor is ever part of a path).</summary>
    /// <param name="libraryHome">The AMPLE library home of the instance.</param>
    /// <returns>The folder.</returns>
    public static string CacheFolder(string libraryHome) => Path.Combine(Root(libraryHome), "shared");

    /// <summary>Gets whether a path is the folder of a cache: a full path named <c>shared</c> inside a folder named <c>lite-cache</c>. The only check before a path of the cache is used.</summary>
    /// <param name="path">The path.</param>
    /// <returns>True for a cache folder.</returns>
    public static bool IsCacheFolder(string? path)
    {
        if (string.IsNullOrEmpty(path) || !Path.IsPathFullyQualified(path)) return false;
        string full = Path.GetFullPath(path);
        return string.Equals(Path.GetFileName(full), "shared", StringComparison.Ordinal)
            && string.Equals(Path.GetFileName(Path.GetDirectoryName(full)), FolderName, StringComparison.Ordinal);
    }

    /// <summary>Gets whether the cache is on for these limits.</summary>
    /// <param name="limits">The limits.</param>
    /// <returns>True when entries may be kept.</returns>
    public static bool IsOn(LiteLimits limits) => limits.CacheMinutes > 0 && limits.CacheTotalMegabytes > 0;

    /// <summary>
    /// Gets the cache bank to read from at the start of a build, after the entries that ran out of time are removed (null when there is none).
    /// </summary>
    /// <param name="cancellationToken">Cancelled when the build stops.</param>
    /// <returns>A read-only takebank, or null.</returns>
    public async Task<Takebank?> OpenForReadAsync(CancellationToken cancellationToken = default)
    {
        using IDisposable? held = await AcquireAsync(cancellationToken).ConfigureAwait(false);
        if (held is null || !Directory.Exists(folder)) return null;
        Expire(Load());
        string database = Path.Combine(folder, ".ample", "history.db");
        if (!File.Exists(database)) return null;
        try
        {
            return Takebank.OpenReadOnly(new PhysicalFileSystem(), new SystemClock(), folder);
        }
        catch (AmpleException)
        {
            return null;
        }
    }

    /// <summary>
    /// Copies the finished takes of a build into the cache (the ones the cache has get a new time of use), within the limits. Nothing is ever written past a limit. The lock is
    /// taken for one take at a time (the check of the room and the write of that take are one step under it), so a build that starts meanwhile can read the cache.
    /// </summary>
    /// <param name="source">The takebank of the build.</param>
    /// <param name="cancellationToken">Cancelled when the copy has to stop.</param>
    /// <returns>How many takes were added.</returns>
    public async Task<int> StoreAsync(Takebank source, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        long totalCap = limits.CacheTotalMegabytes * 1024L * 1024;
        using (IDisposable? opened = await AcquireAsync(cancellationToken).ConfigureAwait(false))
        {
            if (opened is null) return 0;
            EnsureFolder(folder);
            SweepStale();
            Expire(Load());
        }

        int added = 0;
        bool wrote = false;
        foreach (TakeRecord take in source.ListTakes().Where(t => !t.Tombstoned))
        {
            // a pause after a take was written lets a build that waits for the lock in (the semaphore lets the releasing thread take it again at once, and another
            // process tries the lock file every 25 ms)
            if (wrote) await Task.Delay(YieldMs, cancellationToken).ConfigureAwait(false);
            wrote = false;
            cancellationToken.ThrowIfCancellationRequested();
            using IDisposable? held = await AcquireAsync(cancellationToken).ConfigureAwait(false);
            if (held is null) return added;
            BeforeTake?.Invoke();
            EnsureFolder(folder);
            // read again under this hold: another build may have changed the index since the last take
            Index index = Load();
            Takebank? bank = null;
            if (index.Entries.FirstOrDefault(e => e.Plan == take.PlanId) is { } known)
            {
                // an entry whose take cannot be found any more (dropped, or its data gone) is made again below instead of being counted for nothing
                bank ??= Takebank.Open(new PhysicalFileSystem(), new SystemClock(), folder);
                if (bank.FindTakeForPlan(take.PlanId) is not null)
                {
                    known.Used = now().Ticks;
                    Save(index);
                    continue;
                }

                index.Entries.Remove(known);
                Save(index);
            }

            if (!Takebank.IsId(take.PlanId) || take.Data.Any(d => !Takebank.IsId(d.DataId))) continue;
            // the bytes the take will take on disk (how the build stored them: packed or not; the copy is stored the same way)
            long bytes = take.Data.Select(d => d.DataId).Distinct(StringComparer.Ordinal).Sum(source.DiskSizeOfData);
            if (bytes <= 0 || bytes > totalCap) continue;
            if (!MakeRoom(index, bytes, totalCap)) continue;
            bank ??= Takebank.Open(new PhysicalFileSystem(), new SystemClock(), folder);
            PlanRecord plan = source.GetPlan(take.PlanId).Plan;
            TakeTicket ticket = await bank.BeginAsync(plan, cancellationToken).ConfigureAwait(false);
            List<(string Role, Stream Data)> data = [];
            try
            {
                foreach (TakeDataRef item in take.Data) data.Add((item.Role, source.OpenData(item.DataId)));
                TakeRecord kept = await ticket.CommitAsync(data, take.MetaJson, cancellationToken).ConfigureAwait(false);
                if (kept.Tombstoned) bank.Revive(kept.TakeId);   // made again after an eviction: the same take id
                long actual = kept.Data.Select(d => d.DataId).Distinct(StringComparer.Ordinal).Sum(bank.DiskSizeOfData);
                index.Entries.Add(new Entry { Plan = take.PlanId, Take = kept.TakeId, Used = now().Ticks, Bytes = Math.Max(bytes, actual) });
                added++;
                wrote = true;
                MakeRoom(index, 0, totalCap);   // the real size may be a little above the estimate: the cap holds all the same
            }
            finally
            {
                foreach ((_, Stream stream) in data) await stream.DisposeAsync().ConfigureAwait(false);
            }

            Save(index);
        }

        return added;
    }

    /// <summary>
    /// Called under the lock before each take is stored: a test seam to slow the copy down or to watch the order, null in the product. It follows the async flow that set it (a
    /// build started there, and the tail it hands its copy to), so tests that run at the same time do not see it.
    /// </summary>
    internal static Action? BeforeTake
    {
        get => BeforeTakeFlow.Value;
        set => BeforeTakeFlow.Value = value;
    }

    /// <summary>The bytes the cache holds, as counted (an entry counts the bytes of all its data, also when two entries share a blob, so the count is never too low).</summary>
    /// <returns>The bytes.</returns>
    public async Task<long> TotalBytesAsync()
    {
        using IDisposable? held = await AcquireAsync(CancellationToken.None).ConfigureAwait(false);
        return held is null ? 0 : Load().Entries.Sum(e => e.Bytes);
    }

    // the oldest entries go first, those used less than a build can last ago stay (a build that started a moment ago may still read them); true when the new bytes fit now
    private bool MakeRoom(Index index, long bytes, long totalCap)
    {
        long protectedTicks = now().Ticks - TimeSpan.FromSeconds(limits.BuildSeconds + 25).Ticks;
        while (index.Entries.Sum(e => e.Bytes) + bytes > totalCap)
        {
            Entry? oldest = index.Entries.Where(e => e.Used < protectedTicks).MinBy(e => e.Used);
            if (oldest is null) return false;
            Remove(folder, index, oldest);
        }

        return true;
    }

    private void Expire(Index index)
    {
        long limit = now().Ticks - TimeSpan.FromMinutes(limits.CacheMinutes).Ticks;
        foreach (Entry old in index.Entries.Where(e => e.Used < limit).ToList()) Remove(folder, index, old);
    }

    // a cache nobody touched for longer than an entry may live (and a build may last) is deleted whole: it also removes what a crash left behind
    private void SweepStale()
    {
        DateTime stale = now() - TimeSpan.FromMinutes(limits.CacheMinutes) - TimeSpan.FromSeconds(limits.BuildSeconds + 25);
        string index = Path.Combine(folder, IndexName);
        if ((File.Exists(index) ? File.GetLastWriteTimeUtc(index) : Directory.GetLastWriteTimeUtc(folder)) < stale) TryDeleteFolder(folder);
    }

    private static void Remove(string folder, Index index, Entry entry)
    {
        index.Entries.Remove(entry);
        try
        {
            Takebank bank = Takebank.Open(new PhysicalFileSystem(), new SystemClock(), folder);
            TakeRecord take = bank.GetTake(entry.Take);
            bank.Tombstone(entry.Take, "evicted from the build cache");
            foreach (string data in take.Data.Select(d => d.DataId).Distinct(StringComparer.Ordinal).Where(Takebank.IsId))
            {
                try
                {
                    bank.RemoveDataOfDroppedTakes(data, null);
                }
                catch (AmpleException)
                {
                    // another entry still uses the same blob: it stays until that one goes
                }
            }
        }
        catch (AmpleException)
        {
            // the take is gone already; the entry is removed from the index all the same
        }

        Save(folder, index);
        if (index.Entries.Count == 0) TryDeleteFolder(folder);
    }

    private static void TryDeleteFolder(string folder)
    {
        if (!IsCacheFolder(folder)) return;
        try
        {
            Directory.Delete(folder, true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // a build still has it open; the next sweep takes it
        }
    }

    private Index Load() => Load(folder);

    private static Index Load(string folder)
    {
        string file = Path.Combine(folder, IndexName);
        if (!File.Exists(file)) return new Index { Folder = folder };
        try
        {
            Index? index = JsonSerializer.Deserialize<Index>(File.ReadAllText(file), Json);
            if (index is not null && index.Entries.All(e => Takebank.IsId(e.Plan) && Takebank.IsId(e.Take) && e.Bytes >= 0))
            {
                index.Folder = folder;
                return index;
            }
        }
        catch (JsonException)
        {
            // a damaged index is the same as none: the folder is cleared below
        }

        TryDeleteFolder(folder);
        return new Index { Folder = folder };
    }

    private void Save(Index index) => Save(folder, index);

    private static void Save(string folder, Index index)
    {
        if (!Directory.Exists(folder)) return;
        string temp = Path.Combine(folder, "index-" + Guid.NewGuid().ToString("N") + ".tmp");
        File.WriteAllText(temp, JsonSerializer.Serialize(index, Json));
        Ample.Audio.IO.AtomicFile.MoveOver(temp, Path.Combine(folder, IndexName));   // the rename is atomic: a reader sees the old or the new index, never half of one
    }

    // a folder only its owner may use (on Unix; Windows keeps the ACL of the parent)
    private static void EnsureFolder(string path)
    {
        Directory.CreateDirectory(path);
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
    }

    // the one lock of the cache: in this process a semaphore,
    // between processes a file that only one holder may open; null when it is not free in time (a cache is a help, never a reason to fail a build). The waits are
    // asynchronous, so a build that waits for the lock holds no pool thread.
    private async Task<Held?> AcquireAsync(CancellationToken cancellationToken)
    {
        if (!await Gate.WaitAsync(TimeSpan.FromSeconds(20), cancellationToken).ConfigureAwait(false)) return null;
        try
        {
            EnsureFolder(root);
            string lockFile = Path.Combine(root, ".lock");
            DateTime until = DateTime.UtcNow.AddSeconds(20);
            while (true)
            {
                try
                {
                    FileStream stream = new(lockFile, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);
                    return new Held(stream);
                }
                catch (IOException) when (DateTime.UtcNow < until)
                {
                    await Task.Delay(25, cancellationToken).ConfigureAwait(false);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Gate.Release();
            return null;
        }
        catch (OperationCanceledException)
        {
            Gate.Release();
            throw;
        }
    }

    private sealed class Held(FileStream stream) : IDisposable
    {
        public void Dispose()
        {
            stream.Dispose();
            Gate.Release();
        }
    }

    internal sealed class Index
    {
        public string Folder { get; set; } = string.Empty;

        public List<Entry> Entries { get; set; } = [];
    }

    internal sealed class Entry
    {
        public string Plan { get; set; } = string.Empty;

        public string Take { get; set; } = string.Empty;

        public long Used { get; set; }

        public long Bytes { get; set; }
    }
}
