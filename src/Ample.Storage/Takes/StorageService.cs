using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Ample.Core.Abstractions;
using Ample.Storage.Projects;
using Microsoft.Data.Sqlite;

namespace Ample.Storage.Takes;

/// <summary>Per-project storage options, kept in <c>.ample/storage.json</c> (all optional; the defaults apply when the file or a key is missing).</summary>
/// <param name="SoftLimitGb">The size of the takebank above which a clean-up is suggested (never deleted automatically); 0 turns the suggestion off.</param>
/// <param name="KeepSuperseded">How many older takes of a block are kept besides the current one when a clean-up runs (0: only the current take).</param>
/// <param name="KeepMinutes">How long the take a block had before its current one is kept (an open preview may still play it); older takes of a
/// block are not kept by it, so a clean-up right after a few builds gives back their space.</param>
/// <param name="DataPath">Folder for the take data on another drive, or null for <c>.ample/data</c>.</param>
/// <param name="ArchivePath">Folder a clean-up moves reclaimable data to instead of deleting it, or null to delete.</param>
/// <param name="Intermediates"><c>wav</c> or <c>compressed</c>: how intermediate takes are stored (see the compression of take data).</param>
/// <param name="SilenceRuns">Whether runs of digital silence in intermediate takes are stored as a length.</param>
public sealed record StorageSettings(double SoftLimitGb, int KeepSuperseded, int KeepMinutes, string? DataPath, string? ArchivePath, string Intermediates, bool SilenceRuns)
{
    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    /// <summary>
    /// Gets the folders a move that did not finish took data from (#2555): reads and the next move still look there, so a stopped move from one
    /// external folder to another loses nothing. A move that ends clears it.
    /// </summary>
    public IReadOnlyList<string> MovingFrom { get; init; } = [];

    /// <summary>Gets the defaults: a 10 GB soft limit, only the current takes kept, takes of the last 15 minutes protected, plain data folder, compressed intermediates with silence runs.</summary>
    public static StorageSettings Default { get; } = new(10, 0, 15, null, null, "compressed", true);

    /// <summary>
    /// Reads the settings that count on this computer (the defaults when there is no file or it cannot be read). A folder outside the project is left out
    /// until the person decided about it here, and it can be another folder than the project names (<see cref="StorageFolders"/>, security finding SA-05).
    /// To change an option, start from <see cref="LoadForChange"/>.
    /// </summary>
    public static StorageSettings Load(string projectRoot) => StorageFolders.Apply(projectRoot, LoadProject(projectRoot));

    /// <summary>
    /// Reads the settings as the project's file has them: what a change starts from and is saved over. Its folders may come from someone else: never read
    /// or write there, use <see cref="Load"/>.
    /// </summary>
    public static StorageSettings LoadProject(string projectRoot)
    {
        string path = Path.Combine(projectRoot, ProjectLayout.AmpleFolder, "storage.json");
        try
        {
            if (!File.Exists(path))
            {
                return Default;
            }

            // the time and the size of the file: two writes within one tick of the file system clock (a few ms on Linux) have the same time
            FileInfo file = new(path);
            Stamp stamp = new(file.LastWriteTimeUtc, file.Length);
            if (Cache.TryGetValue(path, out (Stamp Stamp, StorageSettings Value) hit) && hit.Stamp == stamp)
            {
                return hit.Value;
            }

            StorageSettings loaded = Read(path);
            Cache[path] = (stamp, loaded);
            return loaded;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // the file is there and someone holds it: what was known last, else the defaults. Neither is remembered as what the file says: the next call reads it
            return Cache.TryGetValue(path, out (Stamp Stamp, StorageSettings Value) last) ? last.Value : Default;
        }
    }

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, (Stamp Stamp, StorageSettings Value)> Cache = new();

    private readonly record struct Stamp(DateTime Written, long Size);

    /// <summary>Forgets what is known of the options of a project, as in a program that just started (a test).</summary>
    /// <param name="projectRoot">The project folder.</param>
    internal static void Forget(string projectRoot) => Cache.TryRemove(Path.Combine(projectRoot, ProjectLayout.AmpleFolder, "storage.json"), out _);

    /// <summary>The text of the file. A program that holds it for a moment (a virus scanner, a backup) is waited for, 50 ms at most.</summary>
    /// <param name="path">The file.</param>
    /// <returns>The text.</returns>
    internal static string ReadText(string path)
    {
        for (int again = 5; ; again--)
        {
            try
            {
                using FileStream stream = new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using StreamReader reader = new(stream);
                return reader.ReadToEnd();
            }
            catch (Exception ex) when (again > 0 && (ex is IOException or UnauthorizedAccessException))
            {
                Thread.Sleep(10);
            }
        }
    }

    // a file that cannot be opened is no file with the defaults: ReadText throws and the caller decides
    private static StorageSettings Read(string path) => Parse(ReadText(path));

    private static StorageSettings Parse(string text)
    {
        try
        {
            using JsonDocument doc = JsonDocument.Parse(text);
            JsonElement r = doc.RootElement;
            string? Text(string name) => r.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.String && v.GetString() is { Length: > 0 } s ? s : null;
            double Number(string name, double fallback) => r.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : fallback;
            return new StorageSettings(
                Math.Clamp(Number("softLimitGb", Default.SoftLimitGb), 0, 100_000),
                (int)Math.Clamp(Number("keepSuperseded", Default.KeepSuperseded), 0, 50),
                (int)Math.Clamp(Number("keepMinutes", Default.KeepMinutes), 0, 100_000),
                Text("dataPath"),
                Text("archivePath"),
                Text("intermediates") is "wav" ? "wav" : "compressed",
                !(r.TryGetProperty("silenceRuns", out JsonElement sr) && sr.ValueKind == JsonValueKind.False))
            {
                MovingFrom = r.TryGetProperty("movingFrom", out JsonElement from) && from.ValueKind == JsonValueKind.Array
                    ? [.. from.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.String && e.GetString() is { Length: > 0 }).Select(e => e.GetString()!)]
                    : [],
            };
        }
        catch (JsonException)
        {
            return Default;
        }
    }

    /// <summary>
    /// Fails (AMP5606) when <c>storage.json</c> exists but cannot be read. A clean-up that guessed the defaults would ignore the keep rules and the
    /// archive folder the person chose (it would delete where the person wanted data archived), so it refuses instead.
    /// </summary>
    public static void EnsureReadable(string projectRoot)
    {
        if (Unreadable(projectRoot, out _) is not null)
        {
            throw new AmpleException("AMP5606", "The storage options (.ample/storage.json) cannot be read, so the clean-up does not know your keep rules and archive folder. "
                + "Nothing was removed. Repair or remove the file.");
        }
    }

    /// <summary>
    /// Reads the settings of the project's file to change them and save them again. Fails (AMP5606) when the file is there and cannot be read: a change that
    /// started from the defaults would write them over every other option.
    /// </summary>
    /// <param name="projectRoot">The project folder.</param>
    /// <returns>The settings.</returns>
    public static StorageSettings LoadForChange(string projectRoot)
    {
        if (Unreadable(projectRoot, out string? text) is { } why)
        {
            throw new AmpleException("AMP5606", why is JsonException
                ? "The storage options (.ample/storage.json) are damaged. Nothing was changed. Repair or remove the file."
                : "The storage options (.ample/storage.json) are in use by another program. Nothing was changed. Try again.");
        }

        return text is null ? Default : Parse(text);   // the text that was just checked: the file is not opened a second time
    }

    // why the file is there and cannot be read, or null; the text is null when there is no file
    private static Exception? Unreadable(string projectRoot, out string? text)
    {
        text = null;
        string path = Path.Combine(projectRoot, ProjectLayout.AmpleFolder, "storage.json");
        if (!File.Exists(path)) return null;
        try
        {
            using JsonDocument doc = JsonDocument.Parse(text = ReadText(path));
            return doc.RootElement.ValueKind == JsonValueKind.Object ? null : new JsonException("not an object");
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            return ex;
        }
    }

    /// <summary>Writes the settings. A folder outside the project that they add is the choice of the person here, so it counts as accepted.</summary>
    public void Save(string projectRoot)
    {
        // a file that is held or damaged fails here: read as the defaults, every folder of the project would count as new and be accepted
        StorageFolders.AcceptNew(projectRoot, LoadForChange(projectRoot), this);
        string path = Path.Combine(projectRoot, ProjectLayout.AmpleFolder, "storage.json");
        string json = JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["softLimitGb"] = SoftLimitGb,
            ["keepSuperseded"] = KeepSuperseded,
            ["keepMinutes"] = KeepMinutes,
            ["dataPath"] = DataPath,
            ["archivePath"] = ArchivePath,
            ["intermediates"] = Intermediates,
            ["silenceRuns"] = SilenceRuns,
            ["movingFrom"] = MovingFrom.Count > 0 ? MovingFrom : null,
        }, Indented);
        Ample.Audio.IO.AtomicFile.ReplaceText(path, json + "\n");
        Cache[path] = (default, this);   // no file has this stamp: what this process wrote is read again, and it is known when the file is held just then
    }
}

/// <summary>One take as the storage overview sees it.</summary>
/// <param name="TakeId">The take.</param>
/// <param name="Block">The block name at the time.</param>
/// <param name="Bytes">The data that only this take (among the takes that stay) would free.</param>
/// <param name="Protected">True when a clean-up never touches it.</param>
/// <param name="Reason">Why it is protected (<c>current</c>, <c>input</c>, <c>chosen</c>, <c>baked</c>, <c>history</c>, <c>recent</c>, <c>final</c>) or reclaimable (<c>superseded</c>, <c>missing</c>).</param>
/// <param name="Created">When it was made.</param>
public sealed record StorageTake(string TakeId, string Block, long Bytes, bool Protected, string Reason, DateTimeOffset Created);

/// <summary>A line of an impact table.</summary>
/// <param name="Name">The reason or block.</param>
/// <param name="Takes">How many takes.</param>
/// <param name="Bytes">How many bytes.</param>
public sealed record StorageLine(string Name, int Takes, long Bytes);

/// <summary>What the takebank and the project's working folders use, and what could be given back.</summary>
public sealed record StorageOverview(
    long DataBytes,
    int Takes,
    long ProtectedBytes,
    long ReclaimableBytes,
    long AiBytes,
    long TmpBytes,
    long HistoryBytes,
    long FreeBytes,
    long TotalBytes,
    double SoftLimitGb,
    bool OverLimit,
    bool LowDisk,
    IReadOnlyList<StorageLine> ByReason,
    IReadOnlyList<StorageLine> ByBlock,
    int DuplicateTakeRows,
    string DataFolder);

/// <summary>A clean-up as a dry run: exactly what would be done.</summary>
public sealed record StorageCleanPlan(
    IReadOnlyList<string> TakeIds,
    IReadOnlyList<string> DataIds,
    long Bytes,
    IReadOnlyList<StorageLine> ByReason,
    IReadOnlyList<StorageLine> ByBlock,
    long ProtectedBytes,
    long FreeBefore,
    long FreeAfter,
    IReadOnlyList<string> TempFolders,
    long TempBytes,
    string Fingerprint);

/// <summary>Progress of a running clean-up.</summary>
/// <param name="Done">Items done.</param>
/// <param name="Total">Items to do.</param>
/// <param name="Bytes">Bytes freed so far.</param>
/// <param name="TotalBytes">Bytes to free.</param>
public sealed record StorageProgress(int Done, int Total, long Bytes, long TotalBytes);

/// <summary>
/// The storage overview, the protection rules and the clean-up of a project's takebank. One function decides what is protected
/// (<see cref="Classify()"/>); the overview, the clean-up and the tests all use it, and nothing else decides.
/// </summary>
public sealed partial class StorageService(Takebank bank, string projectRoot, string databasePath, IClock clock)
{
    /// <summary>Gets the file system the take data move writes through (a test hands in one that fails a step).</summary>
    public IFileSystem FileSystem { get; init; } = new Ample.Audio.IO.PhysicalFileSystem();

    private static readonly string[] SourceExtensions = [".amplet", ".amplec", ".module", ".ampleseq", ".seq", ".lock", ".json", ".txt"];

    [GeneratedRegex("sha256:[0-9a-f]{64}", RegexOptions.None, matchTimeoutMilliseconds: 2000)]
    private static partial Regex TakeIdPattern();

    /// <summary>The data of every live take, the size of every blob and whether it is on disk, read once.</summary>
    private sealed class DataMap(Dictionary<string, List<string>> takeData, Dictionary<string, long> sizes, HashSet<string> present)
    {
        public List<string> DataOf(string takeId) => takeData.TryGetValue(takeId, out List<string>? list) ? list : [];

        public Dictionary<string, long>.KeyCollection AllIds() => sizes.Keys;

        public bool Exists(string dataId) => present.Contains(dataId);

        public long Size(string dataId) => sizes.GetValueOrDefault(dataId);
    }

    private DataMap LoadData()
    {
        Dictionary<string, List<string>> takeData = new(StringComparer.Ordinal);
        Dictionary<string, long> sizes = new(StringComparer.Ordinal);
        using SqliteConnection c = TakeDatabase.Open(databasePath);
        using (SqliteCommand cmd = c.CreateCommand())
        {
            cmd.CommandText = "SELECT take_id, data_id FROM take_data";
            using SqliteDataReader r = cmd.ExecuteReader();
            while (r.Read())
            {
                if (!takeData.TryGetValue(r.GetString(0), out List<string>? list))
                {
                    takeData[r.GetString(0)] = list = [];
                }

                list.Add(r.GetString(1));
            }
        }

        using (SqliteCommand cmd = c.CreateCommand())
        {
            cmd.CommandText = "SELECT data_id, size FROM data WHERE removed = 0";
            using SqliteDataReader r = cmd.ExecuteReader();
            while (r.Read())
            {
                sizes[r.GetString(0)] = r.GetInt64(1);
            }
        }

        // what a blob takes on disk (a compressed take is smaller than the size of its content)
        HashSet<string> present = [];
        foreach (string id in sizes.Keys.ToList())
        {
            long onDisk = bank.DiskSizeOfData(id);
            if (onDisk > 0)
            {
                present.Add(id);
                sizes[id] = onDisk;
            }
        }

        return new DataMap(takeData, sizes, present);
    }

    /// <summary>Gets the settings of the project.</summary>
    public StorageSettings Settings => StorageSettings.Load(projectRoot);

    /// <summary>
    /// Decides for every live take whether it is protected, and why. Protected: chosen or variant takes, takes named in the current sources or in any
    /// history revision (baked and pinned takes), the current take of every block and what it was made from, finals, and the take just before the
    /// current one while it is younger than <see cref="StorageSettings.KeepMinutes"/>. Reclaimable: older takes of a block (beyond
    /// <see cref="StorageSettings.KeepSuperseded"/>) and takes whose data is gone.
    /// </summary>
    public IReadOnlyList<StorageTake> Classify()
    {
        return Classify(LoadData());
    }

    private List<StorageTake> Classify(DataMap data)
    {
        StorageSettings settings = Settings;
        DateTimeOffset now = clock.UtcNow;
        using SqliteConnection c = TakeDatabase.Open(databasePath);
        List<(string TakeId, string PlanId, string BlockUuid, string Block, DateTimeOffset Created)> takes = [];
        using (SqliteCommand cmd = c.CreateCommand())
        {
            cmd.CommandText = "SELECT t.take_id, t.plan_id, p.block_uuid, p.json, t.created_at FROM takes t JOIN plans p ON p.plan_id = t.plan_id WHERE t.tombstoned = 0 ORDER BY t.created_at DESC, t.take_id";
            using SqliteDataReader r = cmd.ExecuteReader();
            while (r.Read())
            {
                string block = r.GetString(2);
                try
                {
                    using JsonDocument plan = JsonDocument.Parse(r.GetString(3));
                    if (plan.RootElement.TryGetProperty("blockPath", out JsonElement bp) && bp.GetString() is { Length: > 0 } name)
                    {
                        block = name;
                    }
                }
                catch (JsonException)
                {
                    // the uuid is a good enough name
                }

                takes.Add((r.GetString(0), r.GetString(1), r.GetString(2), block, DateTimeOffset.Parse(r.GetString(4), CultureInfo.InvariantCulture)));
            }
        }

        Dictionary<string, string> protectedBy = new(StringComparer.Ordinal);
        void Protect(string takeId, string reason) => protectedBy.TryAdd(takeId, reason);

        // chosen takes, variants and regenerations in progress
        foreach (string sql in new[] { "SELECT take_id FROM c_selected", "SELECT take_id FROM c_variants", "SELECT old_take FROM c_regen UNION SELECT new_take FROM c_regen" })
        {
            try
            {
                using SqliteCommand cmd = c.CreateCommand();
                cmd.CommandText = sql;
                using SqliteDataReader r = cmd.ExecuteReader();
                while (r.Read())
                {
                    Protect(r.GetString(0), "chosen");
                }
            }
            catch (SqliteException ex) when (IsMissingTable(ex))
            {
                // the table does not exist (nothing was ever chosen); any other database error aborts the plan (fail safe)
            }
        }

        // finals: the master take each final was cut from
        foreach (string id in new Ample.Audio.Engine.FinalsStore(projectRoot).TakeIds())
        {
            Protect(id, "final");
        }

        // take ids named in the current sources (baked and pinned takes), in the project's own working files (finals, assistant proposals,
        // unsaved work) and in every history revision (also of dropped lines). Anything that cannot be read aborts the plan: nothing is deleted on a guess.
        HashSet<string> named = [];
        foreach (string file in SourceFiles())
        {
            ScanFile(file, named);
        }

        foreach (string file in AmpleWorkingFiles())
        {
            ScanFile(file, named);
        }

        try
        {
            using SqliteCommand cmd = c.CreateCommand();
            cmd.CommandText = "SELECT node_id, files_json FROM h_nodes";
            using SqliteDataReader r = cmd.ExecuteReader();
            HashSet<string> blobs = [];
            while (r.Read())
            {
                try
                {
                    using JsonDocument files = JsonDocument.Parse(r.GetString(1));
                    foreach (JsonProperty p in files.RootElement.EnumerateObject())
                    {
                        if (p.Value.ValueKind == JsonValueKind.String && p.Value.GetString() is { Length: > 0 } id)
                        {
                            blobs.Add(id);
                        }
                    }
                }
                catch (Exception ex) when (ex is JsonException or InvalidOperationException)
                {
                    throw new AmpleException("AMP5606", $"The history revision {r.GetString(0)} cannot be read, so the clean-up cannot tell which takes it names. Nothing was removed.");
                }
            }

            foreach (string blob in blobs.Where(bank.DataExists))
            {
                using Stream blobStream = bank.OpenData(blob);
                ScanStream(blobStream, named);
            }

            // the safety copy of dropped lines (a clean-up removed their content from the takebank): the takes they name stay protected so Bring back finds them
            foreach (string archived in Ample.Storage.History.HistoryArchive.BlobFiles(projectRoot))
            {
                using FileStream archivedStream = File.OpenRead(archived);
                ScanStream(archivedStream, named);
            }
        }
        catch (SqliteException ex) when (IsMissingTable(ex))
        {
            // no history yet
        }

        HashSet<string> live = [.. takes.Select(t => t.TakeId)];
        foreach (string id in named.Where(live.Contains))
        {
            Protect(id, "baked");
        }

        // the newest take of every block is current; what it was made from stays too
        Dictionary<string, string> planOf = takes.ToDictionary(t => t.TakeId, t => t.PlanId, StringComparer.Ordinal);
        Dictionary<string, string> planJson = new(StringComparer.Ordinal);
        using (SqliteCommand pj = c.CreateCommand())
        {
            pj.CommandText = "SELECT plan_id, json FROM plans";
            using SqliteDataReader pr = pj.ExecuteReader();
            while (pr.Read())
            {
                planJson[pr.GetString(0)] = pr.GetString(1);
            }
        }
        List<string> currents = [.. takes.GroupBy(t => t.BlockUuid, StringComparer.Ordinal).Select(g => g.First().TakeId)];
        Dictionary<string, int> rank = new(StringComparer.Ordinal);
        foreach (IGrouping<string, (string TakeId, string PlanId, string BlockUuid, string Block, DateTimeOffset Created)> g in takes.GroupBy(t => t.BlockUuid, StringComparer.Ordinal))
        {
            int i = 0;
            foreach ((string takeId, _, _, _, _) in g)
            {
                rank[takeId] = i++;
            }
        }

        Queue<string> pending = new(currents);
        HashSet<string> seen = [];
        while (pending.Count > 0)
        {
            string id = pending.Dequeue();
            if (!seen.Add(id) || !live.Contains(id))
            {
                continue;
            }

            Protect(id, currents.Contains(id) ? "current" : "input");
            foreach (string input in InputTakes(planJson[planOf[id]]))
            {
                pending.Enqueue(input);
            }
        }

        List<StorageTake> result = [];
        foreach ((string takeId, _, _, string block, DateTimeOffset created) in takes)
        {
            List<string> ids = data.DataOf(takeId);
            long bytes = ids.Distinct(StringComparer.Ordinal).Where(data.Exists).Sum(data.Size);
            if (protectedBy.TryGetValue(takeId, out string? why))
            {
                result.Add(new StorageTake(takeId, block, bytes, true, why, created));
            }
            else if (rank.GetValueOrDefault(takeId) <= 1 && now - created < TimeSpan.FromMinutes(settings.KeepMinutes))
            {
                result.Add(new StorageTake(takeId, block, bytes, true, "recent", created));
            }
            else if (rank.GetValueOrDefault(takeId) <= settings.KeepSuperseded)
            {
                result.Add(new StorageTake(takeId, block, bytes, true, "kept", created));
            }
            else
            {
                result.Add(new StorageTake(takeId, block, bytes, false, ids.All(data.Exists) ? "superseded" : "missing", created));
            }
        }

        return result;
    }

    /// <summary>Builds the overview (sizes from the database and file lengths, never from reading audio).</summary>
    public StorageOverview Overview(Func<long>? aiBytes = null)
    {
        StorageSettings settings = Settings;
        DataMap map = LoadData();
        List<StorageTake> takes = Classify(map);
        HashSet<string> protectedData = [.. takes.Where(t => t.Protected).SelectMany(t => map.DataOf(t.TakeId))];
        long protectedBytes = protectedData.Where(map.Exists).Sum(map.Size);
        long reclaimable = takes.Where(t => !t.Protected).SelectMany(t => map.DataOf(t.TakeId)).Distinct(StringComparer.Ordinal)
            .Where(d => !protectedData.Contains(d) && map.Exists(d)).Sum(map.Size);
        long data = takes.SelectMany(t => map.DataOf(t.TakeId)).Distinct(StringComparer.Ordinal).Where(map.Exists).Sum(map.Size);
        string ample = Path.Combine(projectRoot, ProjectLayout.AmpleFolder);
        (long free, long total) = DriveSpace(projectRoot, settings.DataPath ?? Path.Combine(ample, "data"));

        List<StorageLine> byReason = [.. takes.GroupBy(t => t.Reason).Select(g => new StorageLine(g.Key, g.Count(), g.Sum(t => t.Bytes))).OrderByDescending(l => l.Bytes)];
        List<StorageLine> byBlock = [.. takes.GroupBy(t => t.Block).Select(g => new StorageLine(g.Key, g.Count(), g.Sum(t => t.Bytes))).OrderByDescending(l => l.Bytes).Take(30)];
        int duplicates = takes.Count - takes.Select(t => string.Join('|', map.DataOf(t.TakeId).Order(StringComparer.Ordinal))).Distinct(StringComparer.Ordinal).Count();
        return new StorageOverview(
            data,
            takes.Count,
            protectedBytes,
            reclaimable,
            aiBytes?.Invoke() ?? FolderBytes(Path.Combine(ample, "ai")),
            FolderBytes(Path.Combine(ample, "tmp")),
            FileBytes(Path.Combine(ample, "history.db")),
            free,
            total,
            settings.SoftLimitGb,
            settings.SoftLimitGb > 0 && data + FolderBytes(Path.Combine(ample, "ai")) > settings.SoftLimitGb * 1024 * 1024 * 1024,
            free > 0 && free < 5L * 1024 * 1024 * 1024,
            byReason,
            byBlock,
            duplicates,
            settings.DataPath ?? Path.Combine(ample, "data"));
    }

    /// <summary>
    /// The free and the total bytes of the drive that holds a folder: a relative path is read from the project folder (not from the working folder of the process),
    /// a folder that does not exist yet is read at its nearest existing parent, and a link (junction, symlink) is followed to the drive it leads to.
    /// </summary>
    /// <param name="projectRoot">The project folder.</param>
    /// <param name="folder">The folder (the take data folder).</param>
    /// <returns>The free and total bytes, or (0, 0) when the drive is unknown.</returns>
    public static (long Free, long Total) DriveSpace(string projectRoot, string folder)
    {
        try
        {
            string full = ExistingFolder(projectRoot, folder);
            if (OperatingSystem.IsWindows() && NativeDisk.GetDiskFreeSpaceEx(full, out ulong available, out ulong total, out _))
            {
                // asked about the folder itself: a junction, a symlink or a mount point anywhere in the path leads to the volume the folder is really on
                return ((long)Math.Min(available, long.MaxValue), (long)Math.Min(total, long.MaxValue));
            }

            if (Directory.ResolveLinkTarget(full, true) is { } target) full = target.FullName;
            DriveInfo drive = new(Path.GetPathRoot(full)!);
            return (drive.AvailableFreeSpace, drive.TotalSize);
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException)
        {
            return (0, 0);   // unknown drive: no numbers
        }
    }

    /// <summary>The folder that is asked about: a relative path is read from the project folder, and a folder that does not exist yet becomes its nearest existing parent.</summary>
    /// <param name="projectRoot">The project folder.</param>
    /// <param name="folder">The folder (the take data folder).</param>
    /// <returns>The full path of an existing folder, or of the last parent found.</returns>
    public static string ExistingFolder(string projectRoot, string folder)
    {
        string full = Path.GetFullPath(folder, Path.GetFullPath(projectRoot));
        while (!Directory.Exists(full) && Path.GetDirectoryName(full) is { Length: > 0 } parent) full = parent;
        return full;
    }

    /// <summary>Plans a clean-up (a dry run): the takes to tombstone and the blobs that go with them, never anything protected.</summary>
    /// <param name="includeReasons">Which reclaimable reasons to include (null: all).</param>
    /// <param name="tempFolders">Temporary working folders (of finished AI tasks, older temporary files) that may go too, with their size.</param>
    public StorageCleanPlan Plan(IReadOnlySet<string>? includeReasons = null, IReadOnlyList<(string Path, long Bytes)>? tempFolders = null) =>
        Plan(includeReasons, tempFolders, null);

    // the protections a clean-up of one song lifts: those that only keep a cache warm. Chosen, final and baked takes stay, also for the song.
    private static readonly string[] SongClearable = ["current", "input", "recent", "kept", "superseded", "missing"];

    /// <summary>Whether a take is cleared by a clean-up of one song: it belongs to one of the song's blocks and only cache rules keep it.</summary>
    /// <param name="take">The take as classified.</param>
    /// <param name="songBlocks">The names of the song's blocks.</param>
    /// <returns>True when it goes.</returns>
    public static bool ClearableForSong(StorageTake take, IReadOnlySet<string> songBlocks)
    {
        ArgumentNullException.ThrowIfNull(take);
        ArgumentNullException.ThrowIfNull(songBlocks);
        return songBlocks.Contains(take.Block) && (!take.Protected || SongClearable.Contains(take.Reason));
    }

    /// <summary>
    /// Plans the clean-up of one song's takes (Tools menu of the Studio): every take of its blocks that only a cache rule keeps (current, input,
    /// recent, kept), never a chosen, final or baked one. A block name is project-wide, so a block of the same name in another song loses its takes too.
    /// </summary>
    /// <param name="songBlocks">The names of the song's blocks.</param>
    /// <returns>The dry run.</returns>
    public StorageCleanPlan PlanSong(IReadOnlySet<string> songBlocks) => Plan(null, null, songBlocks);

    private StorageCleanPlan Plan(IReadOnlySet<string>? includeReasons, IReadOnlyList<(string Path, long Bytes)>? tempFolders, IReadOnlySet<string>? songBlocks)
    {
        StorageSettings.EnsureReadable(projectRoot);
        StorageFolders.EnsureDecided(projectRoot);
        DataMap map = LoadData();
        List<StorageTake> takes = Classify(map);
        List<StorageTake> victims = songBlocks is null
            ? [.. takes.Where(t => !t.Protected && (includeReasons is null || includeReasons.Contains(t.Reason)))]
            : [.. takes.Where(t => ClearableForSong(t, songBlocks))];
        HashSet<string> victimIds = [.. victims.Select(v => v.TakeId)];
        HashSet<string> keepData = [.. takes.Where(t => t.Protected && !victimIds.Contains(t.TakeId)).SelectMany(t => map.DataOf(t.TakeId))];
        // a blob that a take outside the plan (or a tombstoned-later take) still uses stays
        HashSet<string> stillUsed = [.. takes.Where(t => !victimIds.Contains(t.TakeId)).SelectMany(t => map.DataOf(t.TakeId)), .. keepData];
        List<string> dataIds = [.. victims.SelectMany(v => map.DataOf(v.TakeId)).Distinct(StringComparer.Ordinal).Where(d => !stillUsed.Contains(d) && map.Exists(d)).Order(StringComparer.Ordinal)];
        long bytes = dataIds.Sum(map.Size);
        long tempBytes = tempFolders?.Sum(f => f.Bytes) ?? 0;
        long free = Overview().FreeBytes;
        // what each line frees: a blob counts once (for the first take that uses it), and a blob a kept take also uses counts nowhere, so the lines add up to `bytes`
        Dictionary<string, long> freedBy = new(StringComparer.Ordinal);
        HashSet<string> counted = [], dataSet = [.. dataIds];
        foreach (StorageTake v in victims.OrderBy(v => v.TakeId, StringComparer.Ordinal))
        {
            freedBy[v.TakeId] = map.DataOf(v.TakeId).Where(d => dataSet.Contains(d) && counted.Add(d)).Sum(map.Size);
        }

        List<StorageLine> byReason = [.. victims.GroupBy(v => v.Reason).Select(g => new StorageLine(g.Key, g.Count(), g.Sum(v => freedBy[v.TakeId]))).OrderByDescending(l => l.Bytes)];
        List<StorageLine> byBlock = [.. victims.GroupBy(v => v.Block).Select(g => new StorageLine(g.Key, g.Count(), g.Sum(v => freedBy[v.TakeId]))).OrderByDescending(l => l.Bytes).Take(30)];
        string identity = string.Join(',', victimIds.Order(StringComparer.Ordinal)) + ";" + string.Join(',', dataIds) + ";" + string.Join(',', (tempFolders ?? []).Select(f => f.Path).Order(StringComparer.Ordinal));
        string fingerprint = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(identity)))[..16];
        return new StorageCleanPlan([.. victimIds.Order(StringComparer.Ordinal)], dataIds, bytes, byReason, byBlock, keepData.Where(map.Exists).Sum(map.Size), free, free + bytes + tempBytes, [.. tempFolders?.Select(f => f.Path) ?? []], tempBytes, fingerprint);
    }

    /// <summary>
    /// Runs a planned clean-up. The plan is checked against a fresh classification first, so nothing that became protected since the dry run is touched.
    /// Takes are tombstoned (their record and plan stay; the take can be made again), the blobs are deleted or moved to the archive folder.
    /// </summary>
    /// <param name="plan">The dry run.</param>
    /// <param name="progress">Progress receiver.</param>
    /// <param name="cancellationToken">Cancellation; stops between blobs and leaves a consistent store.</param>
    public Task<StorageProgress> RunAsync(StorageCleanPlan plan, IProgress<StorageProgress>? progress, CancellationToken cancellationToken) =>
        RunAsync(plan, progress, null, cancellationToken);

    /// <summary>Runs a planned clean-up of one song (<see cref="PlanSong"/>), checked again against a fresh classification with the same song rule.</summary>
    /// <param name="plan">The dry run.</param>
    /// <param name="songBlocks">The names of the song's blocks, as for the plan.</param>
    /// <param name="progress">Progress receiver.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <returns>The final progress.</returns>
    public Task<StorageProgress> RunSongAsync(StorageCleanPlan plan, IReadOnlySet<string> songBlocks, IProgress<StorageProgress>? progress, CancellationToken cancellationToken) =>
        RunAsync(plan, progress, songBlocks ?? throw new ArgumentNullException(nameof(songBlocks)), cancellationToken);

    private async Task<StorageProgress> RunAsync(StorageCleanPlan plan, IProgress<StorageProgress>? progress, IReadOnlySet<string>? songBlocks, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        StorageSettings.EnsureReadable(projectRoot);
        StorageFolders.EnsureDecided(projectRoot);
        StorageSettings settings = Settings;
        string? archive = CheckArchive(settings.ArchivePath);
        DataMap map = LoadData();
        List<StorageTake> fresh = Classify(map);
        HashSet<string> allowed = [.. fresh.Where(t => songBlocks is null ? !t.Protected : ClearableForSong(t, songBlocks)).Select(t => t.TakeId)];
        List<string> takeIds = [.. plan.TakeIds.Where(allowed.Contains)];
        HashSet<string> keep = [.. fresh.Where(t => !takeIds.Contains(t.TakeId)).SelectMany(t => map.DataOf(t.TakeId))];
        List<string> blobs = [.. plan.DataIds.Where(d => !keep.Contains(d) && bank.DataExists(d))];
        long total = blobs.Sum(bank.DiskSizeOfData);
        int done = 0;
        long freed = 0;
        int steps = takeIds.Count + blobs.Count;
        foreach (string id in takeIds)
        {
            cancellationToken.ThrowIfCancellationRequested();
            bank.Tombstone(id, "storage clean-up");
            done++;
            progress?.Report(new StorageProgress(done, steps, freed, total));
            await Task.Yield();
        }

        foreach (string blob in blobs)
        {
            cancellationToken.ThrowIfCancellationRequested();
            long size = bank.DiskSizeOfData(blob);
            bank.RemoveDataOfDroppedTakes(blob, archive);
            freed += size;
            done++;
            progress?.Report(new StorageProgress(done, steps, freed, total));
            if (done % 20 == 0)
            {
                await Task.Yield();
            }
        }

        return new StorageProgress(done, steps, freed, total);
    }

    /// <summary>
    /// Validates the archive folder before anything is tombstoned: it must be creatable and must not be, contain or lie inside a take data folder
    /// (a move onto the same file would leave the data flagged as removed while nothing was archived). Returns the full path, or null to delete.
    /// </summary>
    private string? CheckArchive(string? archivePath)
    {
        if (string.IsNullOrWhiteSpace(archivePath))
        {
            return null;
        }

        string full;
        try
        {
            full = Path.GetFullPath(archivePath);
            Directory.CreateDirectory(full);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            throw new AmpleException("AMP5603", $"The archive folder {archivePath} cannot be used: {ex.Message} Nothing was removed.");
        }

        foreach (string data in DataFolders())
        {
            if (Overlaps(full, data))
            {
                throw new AmpleException("AMP5603", "The archive folder must be a different folder than the take data (and not inside it or around it). Nothing was removed.");
            }
        }

        return full;
    }

    private IEnumerable<string> DataFolders() => new[] { Path.Combine(projectRoot, ProjectLayout.AmpleFolder, "data"), Settings.DataPath }.Concat(Settings.MovingFrom).Where(p => !string.IsNullOrEmpty(p)).Select(p => Path.GetFullPath(p!));

    private static bool Inside(string folder, string parent)
    {
        string f = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        string p = Path.TrimEndingDirectorySeparator(Path.GetFullPath(parent));
        return string.Equals(f, p, StringComparison.OrdinalIgnoreCase) || f.StartsWith(p + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }

    private static bool Overlaps(string a, string b) => Inside(a, b) || Inside(b, a);

    private static readonly Regex DataFileName = new(@"^[0-9a-f]{64}\z", RegexOptions.None, TimeSpan.FromSeconds(2));

    /// <summary>
    /// Moves the take data to another folder (another drive), or back to <c>.ample/data</c> when <paramref name="target"/> is empty. The option is saved first, with
    /// the old folders as <see cref="StorageSettings.MovingFrom"/>, so new data goes to the new place at once and reads look in all of them while the move runs; a
    /// move that is stopped or interrupted continues when it is run again (#2555: also from one external folder to another). Each copy is written durably and its
    /// folder flushed before the original is deleted, all through <see cref="FileSystem"/>.
    /// Only take data files (a 64-digit hex name in a two-digit folder) are moved, whatever else lies in the old folder stays; a source file is deleted only after its copy
    /// is verified byte for byte, and never when the copy is the file itself.
    /// </summary>
    public async Task<StorageProgress> MoveAsync(string? target, IProgress<StorageProgress>? progress, CancellationToken cancellationToken)
    {
        StorageSettings.EnsureReadable(projectRoot);
        StorageFolders.EnsureDecided(projectRoot);
        string own = Path.Combine(projectRoot, ProjectLayout.AmpleFolder, "data");
        string? full = string.IsNullOrWhiteSpace(target) ? null : Path.GetFullPath(target);
        string destination = Path.GetFullPath(full ?? own);
        StorageSettings before = Settings;
        string[] sources = [.. new[] { own, before.DataPath }.Concat(before.MovingFrom).Where(p => !string.IsNullOrEmpty(p)).Select(p => Path.GetFullPath(p!)).Where(p => !string.Equals(Path.TrimEndingDirectorySeparator(p), Path.TrimEndingDirectorySeparator(destination), StringComparison.OrdinalIgnoreCase) && Directory.Exists(p)).Distinct(StringComparer.OrdinalIgnoreCase)];
        if (sources.Any(s => Overlaps(destination, s)))
        {
            throw new AmpleException("AMP5603", $"The folder {destination} lies inside the current take data folder or contains it. Choose a separate folder. Nothing was moved.");
        }

        try
        {
            Directory.CreateDirectory(destination);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            throw new AmpleException("AMP5603", $"The folder {destination} cannot be used for the take data: {ex.Message}");
        }

        (StorageSettings.LoadForChange(projectRoot) with { DataPath = full, MovingFrom = sources }).Save(projectRoot);
        StorageFolders.AcceptNamed(projectRoot, full);
        List<string> files = [.. sources.SelectMany(s => Directory.EnumerateFiles(s, "*", SearchOption.AllDirectories)).Where(f => DataFileName.IsMatch(Path.GetFileName(f)) && string.Equals(Path.GetFileName(Path.GetDirectoryName(f)), Path.GetFileName(f)[..2], StringComparison.OrdinalIgnoreCase))];
        long total = files.Sum(f => new FileInfo(f).Length), moved = 0;
        int done = 0;
        foreach (string file in files)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string name = Path.GetFileName(file);
            string target2 = Path.Combine(destination, name[..2], name);
            if (string.Equals(Path.GetFullPath(file), Path.GetFullPath(target2), StringComparison.OrdinalIgnoreCase))
            {
                continue;   // never delete a file that is its own copy
            }

            long length = new FileInfo(file).Length;
            string folder = Path.GetDirectoryName(target2)!;
            FileSystem.CreateDirectory(folder);
            if (!FileSystem.FileExists(target2) || new FileInfo(target2).Length != length || !SameContent(file, target2))
            {
                string temp = target2 + ".moving";
                using (Stream from = FileSystem.OpenRead(file))
                using (Stream to = FileSystem.CreateDurableWriteStream(temp))
                {
                    await from.CopyToAsync(to, cancellationToken).ConfigureAwait(false);
                }

                if (new FileInfo(temp).Length != length || !SameContent(file, temp))
                {
                    FileSystem.DeleteFile(temp);
                    throw new AmpleException("AMP5601", $"The copy of {name} to {destination} is incomplete (is the drive full?). Nothing was removed from the old place.");
                }

                FileSystem.Move(temp, target2, true);
            }

            FileSystem.FlushDirectory(folder);   // the copy is on the disk before the only other copy goes
            FileSystem.DeleteFile(file);
            moved += length;
            done++;
            progress?.Report(new StorageProgress(done, files.Count, moved, total));
            if (done % 10 == 0)
            {
                await Task.Yield();
            }
        }

        try
        {
            (StorageSettings.LoadForChange(projectRoot) with { MovingFrom = [] }).Save(projectRoot);   // every old folder was emptied of take data
        }
        catch (AmpleException ex) when (ex.DiagnosticCode == "AMP5606")
        {
            throw new AmpleException("AMP5606", "The takes are moved, but the storage options (.ample/storage.json) could not be read to finish the move. Move them to the same folder again.", ex);
        }

        return new StorageProgress(done, files.Count, moved, total);
    }

    private static bool SameContent(string a, string b)
    {
        using FileStream x = new(a, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using FileStream y = new(b, FileMode.Open, FileAccess.Read, FileShare.Read);
        byte[] bx = new byte[1 << 16], by = new byte[1 << 16];
        while (true)
        {
            int rx = x.ReadAtLeast(bx, bx.Length, false);
            int ry = y.ReadAtLeast(by, by.Length, false);
            if (rx != ry || !bx.AsSpan(0, rx).SequenceEqual(by.AsSpan(0, ry)))
            {
                return false;
            }

            if (rx == 0)
            {
                return true;
            }
        }
    }

    /// <summary>The blobs that are still plain WAV and big enough to compress, with their size (a dry run of <see cref="CompressAsync"/>).</summary>
    public IReadOnlyList<(string DataId, long Bytes)> PlainBlobs()
    {
        DataMap map = LoadData();
        List<(string, long)> list = [];
        foreach (string id in map.AllIds())
        {
            long size = map.Size(id);
            if (map.Exists(id) && size >= TakeCodec.MinimumLength && bank.IsPlainWav(id))
            {
                list.Add((id, size));
            }
        }

        return list;
    }

    /// <summary>Compresses the plain WAV takes of the project in place (lossless; the takes and their ids do not change).</summary>
    public async Task<StorageProgress> CompressAsync(IProgress<StorageProgress>? progress, CancellationToken cancellationToken)
    {
        IReadOnlyList<(string DataId, long Bytes)> blobs = PlainBlobs();
        long total = blobs.Sum(b => b.Bytes), freed = 0;
        int done = 0;
        foreach ((string id, _) in blobs)
        {
            cancellationToken.ThrowIfCancellationRequested();
            freed += bank.CompressInPlace(id);
            done++;
            progress?.Report(new StorageProgress(done, blobs.Count, freed, total));
            await Task.Yield();
        }

        return new StorageProgress(done, blobs.Count, freed, total);
    }

    private IEnumerable<string> SourceFiles()
    {
        Stack<string> folders = new();
        folders.Push(projectRoot);
        while (folders.Count > 0)
        {
            string folder = folders.Pop();
            List<string> children;
            try
            {
                children = [.. Directory.EnumerateFileSystemEntries(folder)];
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                throw new AmpleException("AMP5606", $"The folder {Path.GetFileName(folder)} cannot be listed, so the clean-up cannot tell which takes it names. Nothing was removed.");
            }

            foreach (string child in children)
            {
                string name = Path.GetFileName(child);
                if (Directory.Exists(child))
                {
                    if (name is not (ProjectLayout.AmpleFolder or "node_modules" or "renders" or "exports" or "recordings" or "samples" or "assets" or ".git"))
                    {
                        folders.Push(child);
                    }
                }
                else if (SourceExtensions.Contains(Path.GetExtension(name), StringComparer.OrdinalIgnoreCase))
                {
                    yield return child;
                }
            }
        }
    }

    private static List<string> InputTakes(string planJson)
    {
        // every take id written anywhere in the plan counts as an input (a plan that cannot be parsed still names its inputs as text)
        HashSet<string> ids = [];
        AddTakeIds(ids, planJson);
        return [.. ids];
    }

    private static bool IsMissingTable(SqliteException ex) => ex.Message.Contains("no such table", StringComparison.OrdinalIgnoreCase);

    /// <summary>Scans a file for take ids in chunks (any size). A file that cannot be read aborts the plan: what it names would not be protected.</summary>
    private static void ScanFile(string file, HashSet<string> into)
    {
        try
        {
            using FileStream stream = new(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            ScanStream(stream, into);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new AmpleException("AMP5606", $"The file {Path.GetFileName(file)} cannot be read, so the clean-up cannot tell which takes it names. Nothing was removed. Close it and try again.");
        }
    }

    private static void ScanStream(Stream stream, HashSet<string> into)
    {
        const int overlap = 70;   // "sha256:" + 64 hex digits is 71 characters
        using StreamReader reader = new(stream, System.Text.Encoding.UTF8, true, 1 << 16, leaveOpen: true);
        char[] buffer = new char[1 << 16];
        string tail = string.Empty;
        int read;
        while ((read = reader.Read(buffer, 0, buffer.Length)) > 0)
        {
            string text = tail + new string(buffer, 0, read);
            AddTakeIds(into, text);
            tail = text.Length > overlap ? text[^overlap..] : text;
        }
    }

    /// <summary>The text files in the project's own <c>.ample</c> folder that can name takes (finals, assistant proposals); the takebank itself, caches and nested projects are left out.</summary>
    private IEnumerable<string> AmpleWorkingFiles()
    {
        string ample = Path.Combine(projectRoot, ProjectLayout.AmpleFolder);
        string[] skip = ["data", "takes", "tmp", "peaks", "backups", "imports", "logs", "locks", "blackbox", "history-archive", ProjectLayout.AmpleFolder];
        Stack<string> folders = new();
        folders.Push(ample);
        while (folders.Count > 0)
        {
            string folder = folders.Pop();
            List<string> children;
            try
            {
                children = [.. Directory.EnumerateFileSystemEntries(folder)];
            }
            catch (DirectoryNotFoundException)
            {
                continue;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                throw new AmpleException("AMP5606", $"The folder {Path.GetFileName(folder)} cannot be listed, so the clean-up cannot tell which takes it names. Nothing was removed.");
            }

            foreach (string child in children)
            {
                string name = Path.GetFileName(child);
                if (Directory.Exists(child))
                {
                    if (!skip.Contains(name, StringComparer.OrdinalIgnoreCase))
                    {
                        folders.Push(child);
                    }
                }
                else if (SourceExtensions.Contains(Path.GetExtension(name), StringComparer.OrdinalIgnoreCase) || name.EndsWith(".jsonl", StringComparison.OrdinalIgnoreCase))
                {
                    yield return child;
                }
            }
        }
    }

    private static void AddTakeIds(HashSet<string> into, string text)
    {
        foreach (Match m in TakeIdPattern().Matches(text))
        {
            into.Add(m.Value);
        }
    }

    private static long FolderBytes(string folder)
    {
        try
        {
            return Directory.Exists(folder) ? Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Sum(f => new FileInfo(f).Length) : 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return 0;
        }
    }

    private static long FileBytes(string file) => File.Exists(file) ? new FileInfo(file).Length : 0;
}

internal static class NativeDisk
{
    [System.Runtime.InteropServices.DllImport("kernel32.dll", EntryPoint = "GetDiskFreeSpaceExW", CharSet = System.Runtime.InteropServices.CharSet.Unicode, SetLastError = true)]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    internal static extern bool GetDiskFreeSpaceEx(string directory, out ulong available, out ulong total, out ulong free);
}
