using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Ample.Audio.IO;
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

    /// <summary>
    /// Gets whether the takebank is kept under <see cref="SoftLimitGb"/> by itself: after a build that leaves it above, the oldest takes a clean-up may remove
    /// go (the data of dropped takes first) until it is below again. Protected takes are never removed. On unless the project turns it off (owner, 2026-12-19).
    /// </summary>
    public bool AutoClean { get; init; } = true;

    /// <summary>
    /// Gets the extra folders for take data on other disks (plan D step 8), each with a cap: new data goes to the folder whose disk has the fewest writes
    /// waiting among those with room, reads look in all of them. A folder that is not a full path is left out; one that is not there gets no new data and
    /// its takes render again when needed.
    /// </summary>
    public IReadOnlyList<DataRoot> ExtraRoots { get; init; } = [];

    /// <summary>
    /// Gets the defaults: a 10 GB soft limit kept by itself (AutoClean), only the current takes kept,
    /// takes of the last 15 minutes protected, plain data folder, compressed intermediates with silence runs.
    /// </summary>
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

    // a file that cannot be opened is no file with the defaults: the read throws and the caller decides
    private static StorageSettings Read(string path) => Parse(AtomicFile.ReadShared(path));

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
                AutoClean = !(r.TryGetProperty("autoClean", out JsonElement ac) && ac.ValueKind == JsonValueKind.False),
                ExtraRoots = ReadRoots(r),
            };
        }
        catch (JsonException)
        {
            return Default;
        }
    }

    /// <summary>The extra take folders of a settings file: full paths only, a cap of 0 to 100000 GB (0: no cap), each folder once.</summary>
    private static List<DataRoot> ReadRoots(JsonElement r)
    {
        List<DataRoot> roots = [];
        if (!r.TryGetProperty("extraRoots", out JsonElement list) || list.ValueKind != JsonValueKind.Array) return roots;
        foreach (JsonElement e in list.EnumerateArray())
        {
            if (e.ValueKind != JsonValueKind.Object || !e.TryGetProperty("path", out JsonElement p) || p.ValueKind != JsonValueKind.String) continue;
            if (p.GetString() is not { Length: > 0 } path) continue;
            bool foreign = StorageFolders.IsForeign(path);   // kept, so the person can choose a folder of this computer for it
            if (!foreign && !Path.IsPathFullyQualified(path)) continue;
            double cap = e.TryGetProperty("capGb", out JsonElement c) && c.ValueKind == JsonValueKind.Number ? Math.Clamp(c.GetDouble(), 0, 100_000) : 0;
            string full = foreign ? path : Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
            if (!roots.Any(x => string.Equals(x.Path, full, StringComparison.OrdinalIgnoreCase))) roots.Add(new DataRoot(full, cap));
        }

        return roots;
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
            using JsonDocument doc = JsonDocument.Parse(text = AtomicFile.ReadShared(path));
            return doc.RootElement.ValueKind == JsonValueKind.Object ? null : new JsonException("not an object");
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            return ex;
        }
    }

    /// <summary>
    /// These settings with the options a request names (the server's storage settings): a key that is missing keeps its value, and what the request cannot
    /// set stays as it is (the folders a stopped move still reads: a save dropped them before, 2026-12-19).
    /// </summary>
    /// <param name="b">The request body.</param>
    public StorageSettings Merge(JsonElement b)
    {
        double Num(string n, double d) => b.TryGetProperty(n, out JsonElement v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : d;
        string? Txt(string n, string? d) => b.TryGetProperty(n, out JsonElement v) ? (v.ValueKind == JsonValueKind.String && v.GetString() is { Length: > 0 } x ? x : null) : d;
        bool silence = !(b.TryGetProperty("silenceRuns", out JsonElement sr) && sr.ValueKind == JsonValueKind.False) && SilenceRuns;
        bool auto = b.TryGetProperty("autoClean", out JsonElement ac) && ac.ValueKind is JsonValueKind.True or JsonValueKind.False ? ac.GetBoolean() : AutoClean;
        return this with
        {
            SoftLimitGb = Math.Clamp(Num("softLimitGb", SoftLimitGb), 0, 100_000),
            KeepSuperseded = (int)Math.Clamp(Num("keepSuperseded", KeepSuperseded), 0, 50),
            KeepMinutes = (int)Math.Clamp(Num("keepMinutes", KeepMinutes), 0, 100_000),
            DataPath = Txt("dataPath", DataPath),
            ArchivePath = Txt("archivePath", ArchivePath),
            Intermediates = Txt("intermediates", Intermediates) == "wav" ? "wav" : "compressed",
            SilenceRuns = silence,
            AutoClean = auto,
        };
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
            ["autoClean"] = AutoClean,
            ["extraRoots"] = ExtraRoots.Count > 0 ? ExtraRoots.Select(x => new Dictionary<string, object> { ["path"] = x.Path, ["capGb"] = x.CapGb }).ToList() : null,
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
public sealed record StorageProgress(int Done, int Total, long Bytes, long TotalBytes)
{
    /// <summary>Gets the files a clean-up left for the next one: in use while it ran, by a build or by another AMPLE.</summary>
    public int Left { get; init; }
}

/// <summary>
/// The storage overview, the protection rules and the clean-up of a project's takebank. One function decides what is protected
/// (<see cref="Classify()"/>); the overview, the clean-up and the tests all use it, and nothing else decides.
/// </summary>
public sealed partial class StorageService(Takebank bank, string projectRoot, string databasePath, IClock clock)
{
    /// <summary>The one rule of whether a build fits on its drive (the Studio's estimate and the CLI's check, AMP5497): a small build (under 50 MB)
    /// always does, a bigger one needs its bytes and a fifth more.</summary>
    /// <param name="bytes">The estimated bytes the build stores.</param>
    /// <param name="free">The free bytes it may use.</param>
    /// <returns>True when the build fits.</returns>
    public static bool Fits(long bytes, long free) => bytes < 50L * 1024 * 1024 || free >= (long)(bytes * 1.2);

    /// <summary>Gets the file system the take data move writes through (a test hands in one that fails a step).</summary>
    public IFileSystem FileSystem { get; init; } = new Ample.Audio.IO.PhysicalFileSystem();

    private static readonly string[] SourceExtensions = [".amplet", ".amplec", ".module", ".ampleseq", ".ampletracker", ".seq", ".lock", ".json", ".txt"];

    [GeneratedRegex("sha256:[0-9a-f]{64}", RegexOptions.None, matchTimeoutMilliseconds: 2000)]
    private static partial Regex TakeIdPattern();

    /// <summary>The data of every live take, the size of every blob and whether it is on disk, read once.</summary>
    private sealed class DataMap(Dictionary<string, List<string>> takeData, Dictionary<string, long> sizes, HashSet<string> present, HashSet<string> live, HashSet<string> segments)
    {
        public List<string> DataOf(string takeId) => takeData.TryGetValue(takeId, out List<string>? list) ? list : [];

        /// <summary>Gets the data of every take, live or dropped.</summary>
        public Dictionary<string, List<string>> AllTakes => takeData;

        /// <summary>Whether a take is live (not tombstoned), read from the takes table itself, not from the classification.</summary>
        public bool IsLive(string takeId) => live.Contains(takeId);

        /// <summary>
        /// Whether a Pulse segment (the segment cache frees it) or a checkpoint of the history (the history clean-up frees it) owns the blob too: content is
        /// stored once, so a file of the project with the bytes of a take's data is the same blob.
        /// </summary>
        public bool OwnedBySegment(string dataId) => segments.Contains(dataId);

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

        HashSet<string> live = new(StringComparer.Ordinal), segments = new(StringComparer.Ordinal);
        using (SqliteCommand cmd = c.CreateCommand())
        {
            cmd.CommandText = "SELECT take_id FROM takes WHERE tombstoned = 0";
            using SqliteDataReader r = cmd.ExecuteReader();
            while (r.Read())
            {
                live.Add(r.GetString(0));
            }
        }

        try
        {
            using SqliteCommand cmd = c.CreateCommand();
            cmd.CommandText = "SELECT DISTINCT data_id FROM segment_blobs";
            using SqliteDataReader r = cmd.ExecuteReader();
            while (r.Read())
            {
                segments.Add(r.GetString(0));
            }
        }
        catch (SqliteException ex) when (IsMissingTable(ex))
        {
            // no segment was ever kept
        }

        // for the plan and its count; the removal asks the takebank again for every file (Takebank.Remove)
        segments.UnionWith(bank.HistoryData());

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

        return new DataMap(takeData, sizes, present, live, segments);
    }

    // the part of a full clean-up that brings the takebank under a size: whether the dropped data is needed, then the oldest reclaimable takes until enough goes
    private static (bool Dropped, List<StorageTake> Victims) Oldest(DataMap map, List<StorageTake> takes, List<StorageTake> victims, long budget)
    {
        (List<string> dropped, _) = DroppedData(map);
        long droppedBytes = dropped.Sum(map.Size);
        long used = takes.SelectMany(t => map.DataOf(t.TakeId)).Distinct(StringComparer.Ordinal).Where(map.Exists).Sum(map.Size) + droppedBytes;
        long excess = used - budget;
        if (excess <= 0)
        {
            return (false, []);
        }

        excess -= droppedBytes;
        HashSet<string> victimIds = [.. victims.Select(v => v.TakeId)];
        HashSet<string> kept = [.. takes.Where(t => !victimIds.Contains(t.TakeId)).SelectMany(t => map.DataOf(t.TakeId))];
        HashSet<string> counted = [];
        List<StorageTake> picked = [];
        foreach (StorageTake v in victims.OrderBy(v => v.Created).ThenBy(v => v.TakeId, StringComparer.Ordinal))
        {
            if (excess <= 0)
            {
                break;
            }

            picked.Add(v);
            excess -= map.DataOf(v.TakeId).Where(d => !kept.Contains(d) && map.Exists(d) && counted.Add(d)).Sum(map.Size);
        }

        return (droppedBytes > 0, picked);
    }

    /// <summary>The reason of the data that only dropped takes use.</summary>
    public const string DroppedReason = "dropped";

    /// <summary>
    /// The data on disk that only dropped (tombstoned) takes use: no live take and no Pulse segment uses it. A clean-up tombstones its takes first and removes their data
    /// after, so a stop or a failure in between left that data on disk where no later plan looked (8.0 GB in one project, 2026-12-19); every clean-up of the whole project
    /// takes it. A blob no take names at all (a build between storing its data and its take) is not in it.
    /// </summary>
    private static (List<string> Ids, int Takes) DroppedData(DataMap map)
    {
        HashSet<string> used = new(StringComparer.Ordinal);
        foreach ((string takeId, List<string> data) in map.AllTakes)
        {
            if (map.IsLive(takeId)) used.UnionWith(data);
        }

        HashSet<string> ids = new(StringComparer.Ordinal);
        int takes = 0;
        foreach ((string takeId, List<string> data) in map.AllTakes)
        {
            if (map.IsLive(takeId)) continue;
            int before = ids.Count;
            ids.UnionWith(data.Where(d => !used.Contains(d) && map.Exists(d) && !map.OwnedBySegment(d)));
            if (ids.Count > before) takes++;
        }

        return ([.. ids.Order(StringComparer.Ordinal)], takes);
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

    // What a person or the program does to keep a take, in three kinds. Classify and the second look of a clean-up both read them here: one rule, one function.
    // The tables of the chosen takes; the same three are asked inside the transaction that drops a take (Takebank.TombstoneManyUnless).
    internal static readonly string[] ChosenTables =
    [
        "SELECT take_id FROM c_selected",
        "SELECT take_id FROM c_variants",
        "SELECT old_take FROM c_regen UNION SELECT new_take FROM c_regen",
    ];

    // chosen takes, variants and regenerations in progress
    private static List<string> Chosen(SqliteConnection c)
    {
        List<string> chosen = [];
        foreach (string sql in ChosenTables)
        {
            try
            {
                using SqliteCommand cmd = c.CreateCommand();
                cmd.CommandText = sql;
                using SqliteDataReader r = cmd.ExecuteReader();
                while (r.Read())
                {
                    chosen.Add(r.GetString(0));
                }
            }
            catch (SqliteException ex) when (IsMissingTable(ex))
            {
                // the table does not exist (nothing was ever chosen); any other database error aborts the plan (fail safe)
            }
        }

        return chosen;
    }

    // take ids named in the current sources (baked and pinned takes), in the project's own working files (finals, assistant proposals,
    // unsaved work) and in every history revision (also of dropped lines). Anything that cannot be read aborts the plan: nothing is deleted on a guess.
    private HashSet<string> Named(SqliteConnection c)
    {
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

        return named;
    }

    // the takes of a clean-up that something keeps now, whatever was so when the clean-up decided: asked again after the takes were dropped and before a file goes
    private HashSet<string> KeptNow(IReadOnlyCollection<string> ids)
    {
        using SqliteConnection c = TakeDatabase.Open(databasePath);
        HashSet<string> kept = [.. Chosen(c)];
        kept.UnionWith(new Ample.Audio.Engine.FinalsStore(projectRoot).TakeIds());
        kept.UnionWith(Named(c));
        kept.IntersectWith(ids);
        return kept;
    }

    private List<StorageTake> Classify(DataMap data, CancellationToken cancellationToken = default)
    {
        StorageSettings settings = Settings;
        DateTimeOffset now = clock.UtcNow;
        using SqliteConnection c = TakeDatabase.Open(databasePath);
        List<(string TakeId, string PlanId, string BlockUuid, string Block, DateTimeOffset Created)> takes = [];
        using (SqliteCommand cmd = c.CreateCommand())
        {
            cmd.CommandText = "SELECT t.take_id, t.plan_id, p.block_uuid, p.json, t.created_at FROM takes t JOIN plans p ON p.plan_id = t.plan_id"
                + " WHERE t.tombstoned = 0 ORDER BY t.created_at DESC, t.take_id";
            using SqliteDataReader r = cmd.ExecuteReader();
            while (r.Read())
            {
                cancellationToken.ThrowIfCancellationRequested();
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

        foreach (string id in Chosen(c)) Protect(id, "chosen");
        foreach (string id in new Ample.Audio.Engine.FinalsStore(projectRoot).TakeIds()) Protect(id, "final");   // the master take each final was cut from
        HashSet<string> named = Named(c);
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
    /// <param name="aiBytes">Gives the size of the AI files, or null to look at each of them.</param>
    /// <param name="cancellationToken">Stops the count (looked at per take, per blob and per file).</param>
    /// <returns>The overview.</returns>
    public StorageOverview Overview(Func<long>? aiBytes = null, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        StorageSettings settings = Settings;
        DataMap map = LoadData();
        bool Exists(string dataId)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return map.Exists(dataId);
        }

        List<StorageTake> takes = Classify(map, cancellationToken);
        HashSet<string> protectedData = [.. takes.Where(t => t.Protected).SelectMany(t => map.DataOf(t.TakeId))];
        long protectedBytes = protectedData.Where(Exists).Sum(map.Size);
        long reclaimable = takes.Where(t => !t.Protected).SelectMany(t => map.DataOf(t.TakeId)).Distinct(StringComparer.Ordinal)
            .Where(d => !protectedData.Contains(d) && Exists(d)).Sum(map.Size);
        (List<string> dropped, int droppedTakes) = DroppedData(map);
        long droppedBytes = dropped.Sum(map.Size);
        reclaimable += droppedBytes;
        long data = takes.SelectMany(t => map.DataOf(t.TakeId)).Distinct(StringComparer.Ordinal).Where(Exists).Sum(map.Size) + droppedBytes;
        string ample = Path.Combine(projectRoot, ProjectLayout.AmpleFolder);
        (long free, long total) = DriveSpace(projectRoot, settings.DataPath ?? Path.Combine(ample, "data"));
        long ai = aiBytes?.Invoke() ?? FolderBytes(Path.Combine(ample, "ai"), cancellationToken);   // once: it is shown and it counts for the limit

        List<StorageLine> byReason = [.. takes.GroupBy(t => t.Reason).Select(g => new StorageLine(g.Key, g.Count(), g.Sum(t => t.Bytes)))];
        if (dropped.Count > 0) byReason.Add(new StorageLine(DroppedReason, droppedTakes, droppedBytes));
        byReason = [.. byReason.OrderByDescending(l => l.Bytes)];
        List<StorageLine> byBlock = [.. takes.GroupBy(t => t.Block).Select(g => new StorageLine(g.Key, g.Count(), g.Sum(t => t.Bytes))).OrderByDescending(l => l.Bytes).Take(30)];
        int duplicates = takes.Count - takes.Select(t => string.Join('|', map.DataOf(t.TakeId).Order(StringComparer.Ordinal))).Distinct(StringComparer.Ordinal).Count();
        return new StorageOverview(
            data,
            takes.Count,
            protectedBytes,
            reclaimable,
            ai,
            FolderBytes(Path.Combine(ample, "tmp"), cancellationToken),
            FileBytes(Path.Combine(ample, "history.db")),
            free,
            total,
            settings.SoftLimitGb,
            settings.SoftLimitGb > 0 && data + ai > settings.SoftLimitGb * 1024 * 1024 * 1024,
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

    /// <summary>
    /// A dry run that brings the takebank under a size (<see cref="StorageSettings.AutoClean"/>): the data of dropped takes first, then the reclaimable takes from
    /// the oldest on, only as many as it takes. Nothing when the takebank is under the size already. Protected takes are never in it.
    /// </summary>
    /// <param name="budgetBytes">The size to get under.</param>
    public StorageCleanPlan PlanUnder(long budgetBytes) => Plan(null, null, null, budgetBytes);

    private StorageCleanPlan Plan(IReadOnlySet<string>? includeReasons, IReadOnlyList<(string Path, long Bytes)>? tempFolders, IReadOnlySet<string>? songBlocks, long? budget = null)
    {
        StorageSettings.EnsureReadable(projectRoot);
        StorageFolders.EnsureDecided(projectRoot);
        DataMap map = LoadData();
        List<StorageTake> takes = Classify(map);
        List<StorageTake> victims = songBlocks is null
            ? [.. takes.Where(t => !t.Protected && (includeReasons is null || includeReasons.Contains(t.Reason)))]
            : [.. takes.Where(t => ClearableForSong(t, songBlocks))];
        bool withDropped = songBlocks is null && (includeReasons is null || includeReasons.Contains(DroppedReason));
        if (budget is { } under)
        {
            (withDropped, victims) = Oldest(map, takes, victims, under);
        }

        HashSet<string> victimIds = [.. victims.Select(v => v.TakeId)];
        HashSet<string> keepData = [.. takes.Where(t => t.Protected && !victimIds.Contains(t.TakeId)).SelectMany(t => map.DataOf(t.TakeId))];
        // a blob that a take outside the plan (or a tombstoned-later take) still uses stays
        HashSet<string> stillUsed = [.. takes.Where(t => !victimIds.Contains(t.TakeId)).SelectMany(t => map.DataOf(t.TakeId)), .. keepData];
        List<string> dataIds = [.. victims.SelectMany(v => map.DataOf(v.TakeId)).Distinct(StringComparer.Ordinal).Where(d => !stillUsed.Contains(d) && map.Exists(d)).Order(StringComparer.Ordinal)];
        long bytes = dataIds.Sum(map.Size);
        long tempBytes = tempFolders?.Sum(f => f.Bytes) ?? 0;
        long free = DriveSpace(projectRoot, Settings.DataPath ?? Path.Combine(projectRoot, ProjectLayout.AmpleFolder, "data")).Free;   // not Overview(): that classifies all again
        // what each line frees: a blob counts once (for the first take that uses it), and a blob a kept take also uses counts nowhere, so the lines add up to `bytes`
        Dictionary<string, long> freedBy = new(StringComparer.Ordinal);
        HashSet<string> counted = [], dataSet = [.. dataIds];
        foreach (StorageTake v in victims.OrderBy(v => v.TakeId, StringComparer.Ordinal))
        {
            freedBy[v.TakeId] = map.DataOf(v.TakeId).Where(d => dataSet.Contains(d) && counted.Add(d)).Sum(map.Size);
        }

        List<StorageLine> byReason = [.. victims.GroupBy(v => v.Reason).Select(g => new StorageLine(g.Key, g.Count(), g.Sum(v => freedBy[v.TakeId])))];
        if (withDropped)
        {
            // the data of takes that were dropped before (a clean-up that stopped halfway): no live take uses it, so it is not in stillUsed
            (List<string> dropped, int droppedTakes) = DroppedData(map);
            long droppedBytes = dropped.Sum(map.Size);
            if (dropped.Count > 0)
            {
                dataIds = [.. dataIds.Concat(dropped).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];
                bytes += droppedBytes;
                byReason.Add(new StorageLine(DroppedReason, droppedTakes, droppedBytes));
            }
        }

        byReason = [.. byReason.OrderByDescending(l => l.Bytes)];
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

    // how many takes or files one transaction of a clean-up handles; a stop lands between batches
    private const int CleanBatch = 100;

    /// <summary>A seam for tests (null in production): runs after the clean-up decided what may go and before it drops the next batch of takes.</summary>
    internal Action? BeforeDrop { get; set; }

    private async Task<StorageProgress> RunAsync(StorageCleanPlan plan, IProgress<StorageProgress>? progress, IReadOnlySet<string>? songBlocks, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        StorageSettings.EnsureReadable(projectRoot);
        StorageFolders.EnsureDecided(projectRoot);
        StorageSettings settings = Settings;
        string? archive = CheckArchive(settings.ArchivePath);
        DataMap map = LoadData();
        List<StorageTake> fresh = Classify(map, cancellationToken);
        HashSet<string> allowed = [.. fresh.Where(t => songBlocks is null ? !t.Protected : ClearableForSong(t, songBlocks)).Select(t => t.TakeId)];
        List<string> takeIds = [.. plan.TakeIds.Where(allowed.Contains)];
        HashSet<string> dropping = [.. takeIds];
        HashSet<string> keep = [.. fresh.Where(t => !dropping.Contains(t.TakeId)).SelectMany(t => map.DataOf(t.TakeId))];
        // a blob a Pulse segment owns too stays (the cache frees it): it is not counted in what the clean-up frees
        // read from the fresh map, not with a connection per blob; the removal checks the segment and the live takes again on its own connection
        List<string> blobs = [.. plan.DataIds.Where(d => !keep.Contains(d) && map.Exists(d) && !map.OwnedBySegment(d))];
        Dictionary<string, long> sizes = blobs.Distinct().ToDictionary(d => d, bank.DiskSizeOfData);   // read once, before the files go
        long total = sizes.Values.Sum();
        int done = 0;
        long freed = 0;
        List<string> left = [];
        int steps = takeIds.Count + blobs.Count;
        // in batches on one connection each: one connection and one commit per take made a big song's clean-up take minutes (2026-12-17)
        // The decision above is old the moment it is made: a take can be selected, kept, named in a song or a checkpoint, or become the master of a final while the
        // batches run. Two looks close that. What is chosen in the database is asked again inside the transaction that drops the take, so choosing and dropping are
        // one step. What a file or a checkpoint names cannot be in that transaction: it is asked once more when all batches are done (also after a cancel or an
        // error half way), and a take that is kept now comes back before any of its files goes.
        List<string> dropped = [];
        try
        {
            foreach (string[] batch in takeIds.Chunk(CleanBatch))
            {
                cancellationToken.ThrowIfCancellationRequested();
                BeforeDrop?.Invoke();
                IReadOnlyList<string> skipped = bank.TombstoneManyUnless(batch, "storage clean-up", ChosenTables);
                dropped.AddRange(batch.Except(skipped));
                done += batch.Length;
                progress?.Report(new StorageProgress(done, steps, freed, total));
                await Task.Yield();
            }
        }
        finally
        {
            foreach (string id in KeptNow(dropped))
            {
                bank.Revive(id);
                dropped.Remove(id);
            }
        }

        // the files of a take that stayed stay too (the removal asks the live takes again for every file; this keeps them out of what is counted as left)
        HashSet<string> gone = [.. dropped];
        HashSet<string> stays = [.. takeIds.Where(t => !gone.Contains(t)).SelectMany(map.DataOf)];
        blobs.RemoveAll(stays.Contains);

        foreach (string[] batch in blobs.Chunk(CleanBatch))
        {
            cancellationToken.ThrowIfCancellationRequested();
            // freed counts the files that left, also when the archive refuses one halfway or a segment took one meanwhile
            List<string> removed = [];
            try
            {
                bank.RemoveDataOfDroppedTakesMany(batch, archive, removed, left);
            }
            finally
            {
                freed += removed.Sum(d => sizes[d]);
                done += removed.Count;
                progress?.Report(new StorageProgress(done, steps, freed, total) { Left = left.Count });
            }

            done += batch.Length - removed.Count;
            await Task.Yield();
        }

        return new StorageProgress(done, steps, freed, total) { Left = left.Count };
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

    private IEnumerable<string> DataFolders() => new[] { Path.Combine(projectRoot, ProjectLayout.AmpleFolder, "data"), Settings.DataPath }
        .Concat(Settings.MovingFrom).Concat(Settings.ExtraRoots.Select(x => x.Path)).Where(p => !string.IsNullOrEmpty(p)).Select(p => Path.GetFullPath(p!));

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
        if (sources.Concat(before.ExtraRoots.Select(x => x.Path)).Any(s => Overlaps(destination, s)))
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
            List<(string Path, bool Folder)> children;
            try
            {
                children = Entries(folder);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                throw new AmpleException("AMP5606", $"The folder {Path.GetFileName(folder)} cannot be listed, so the clean-up cannot tell which takes it names. Nothing was removed.");
            }

            foreach ((string child, bool isFolder) in children)
            {
                string name = Path.GetFileName(child);
                if (isFolder)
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

    // the entries of a folder with whether each is a folder (a link to a folder counts as one), read from the listing itself: no second look per entry
    // (30,547 files in one project's AI working folders took 4.7 s with a Directory.Exists per entry, 2026-12-19)
    private static List<(string Path, bool Folder)> Entries(string folder) =>
        [.. new DirectoryInfo(folder).EnumerateFileSystemInfos().Select(e => (e.FullName, e.Attributes.HasFlag(FileAttributes.Directory)))];

    private static List<string> InputTakes(string planJson)
    {
        // every take id written anywhere in the plan counts as an input (a plan that cannot be parsed still names its inputs as text)
        HashSet<string> ids = [];
        AddTakeIds(ids, planJson);
        return [.. ids];
    }

    private static bool IsMissingTable(SqliteException ex) => Takebank.IsMissingTable(ex);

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

    /// <summary>
    /// Adds every take id in a stream: the same ids as <see cref="TakeIdPattern"/> finds in its text. An id is ASCII, so a UTF-8 (or ASCII) stream is searched
    /// as bytes, without making text of it (the AI working folders of one project held 432 MB to scan, 2026-12-19); a stream that starts with a UTF-16 or UTF-32
    /// byte order mark is read as text, as before.
    /// </summary>
    internal static void ScanStream(Stream stream, HashSet<string> into)
    {
        byte[] head = new byte[4];
        int got = 0, n;
        while (got < head.Length && (n = stream.Read(head, got, head.Length - got)) > 0) got += n;
        if (IsWideText(head.AsSpan(0, got)))
        {
            ScanText(new ConcatStream(head.AsMemory(0, got), stream), into);
            return;
        }

        byte[] buffer = new byte[(1 << 16) + IdBytes];
        head.AsSpan(0, got).CopyTo(buffer);
        int length = got;
        while ((n = stream.Read(buffer, length, buffer.Length - length)) > 0 || length > 0)
        {
            length += n;
            int keep = ScanBytes(buffer.AsSpan(0, length), into, final: n == 0);
            if (n == 0) break;
            // an id that may go on in the next read starts in the last IdBytes - 1 bytes: they move to the front
            buffer.AsSpan(length - keep, keep).CopyTo(buffer);
            length = keep;
        }
    }

    private const int IdBytes = 71;   // "sha256:" + 64 hex digits

    private static readonly System.Buffers.SearchValues<byte> LowerHex = System.Buffers.SearchValues.Create("0123456789abcdef"u8);

    // finds the complete ids; returns how many bytes at the end could still start one (to carry into the next read)
    private static int ScanBytes(ReadOnlySpan<byte> data, HashSet<string> into, bool final)
    {
        int at = 0;
        while (true)
        {
            int i = data[at..].IndexOf("sha256:"u8);
            if (i < 0)
            {
                return final ? 0 : Math.Min(data.Length, IdBytes - 1);
            }

            int start = at + i;
            if (start + IdBytes > data.Length)
            {
                return final ? 0 : data.Length - start;
            }

            if (data.Slice(start + 7, 64).IndexOfAnyExcept(LowerHex) < 0)
            {
                into.Add(System.Text.Encoding.ASCII.GetString(data.Slice(start, IdBytes)));
                at = start + IdBytes;
            }
            else
            {
                at = start + 7;
            }
        }
    }

    private static bool IsWideText(ReadOnlySpan<byte> head) =>
        head.StartsWith(new byte[] { 0xFF, 0xFE }) || head.StartsWith(new byte[] { 0xFE, 0xFF }) || head.StartsWith(new byte[] { 0, 0, 0xFE, 0xFF });

    /// <summary>A few bytes already read, then the rest of a stream.</summary>
    private sealed class ConcatStream(ReadOnlyMemory<byte> first, Stream rest) : Stream
    {
        private ReadOnlyMemory<byte> first = first;

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        public override int Read(byte[] buffer, int offset, int count)
        {
            if (first.Length == 0) return rest.Read(buffer, offset, count);
            int take = Math.Min(count, first.Length);
            first.Span[..take].CopyTo(buffer.AsSpan(offset, take));
            first = first[take..];
            return take;
        }

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private static void ScanText(Stream stream, HashSet<string> into)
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
            List<(string Path, bool Folder)> children;
            try
            {
                children = Entries(folder);
            }
            catch (DirectoryNotFoundException)
            {
                continue;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                throw new AmpleException("AMP5606", $"The folder {Path.GetFileName(folder)} cannot be listed, so the clean-up cannot tell which takes it names. Nothing was removed.");
            }

            foreach ((string child, bool isFolder) in children)
            {
                string name = Path.GetFileName(child);
                if (isFolder)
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

    private static long FolderBytes(string folder, CancellationToken cancellationToken = default)
    {
        long Length(FileInfo file)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return file.Length;
        }

        try
        {
            // the length comes with the listing (a FileInfo per path looked at each file again: 15,467 AI files took about 8 s, 2026-12-19)
            return Directory.Exists(folder) ? new DirectoryInfo(folder).EnumerateFiles("*", SearchOption.AllDirectories).Sum(Length) : 0;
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
