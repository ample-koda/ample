using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Ample.Audio.IO;
using Ample.Core.Abstractions;
using Ample.Storage.Projects;
using Microsoft.Data.Sqlite;

namespace Ample.Storage.Takes;

/// <summary>
/// The takebank: content-addressed, immutable data blobs and takes, and the plans they were made from. A take cannot exist without its plan (the Always rule):
/// <see cref="BeginAsync"/> stores the plan first and the only way to create a take is a commit of its <see cref="TakeTicket"/>.
/// </summary>
public sealed partial class Takebank
{
    private static readonly Regex IdPattern = HexId();

    /// <summary>Gets whether a text is the shape of a data or take id (<c>sha256:</c> and 64 lower-case hex digits), the one check before an id is a file name.</summary>
    /// <param name="id">The text, for example from a server.</param>
    /// <returns>True for a well-formed id.</returns>
    public static bool IsId(string? id) => id is not null && IdPattern.IsMatch(id);

    private readonly IFileSystem fs;
    private readonly IClock clock;
    private readonly string root;
    private readonly string databasePath;
    private readonly string pendingKey;   // the key of this takebank in PendingTakes: every object of one project sees the same pending takes
    private readonly string? locks;   // the lock files that say to another process which data a commit counts on (DataHolds); a scratch bank has one process
    private readonly bool readOnly;
    private readonly bool scratch;   // thrown away with its folder: no durable writes (OpenScratch)

    /// <summary>Gets or sets how long a commit waits for a removal of another process that is at its data, before it fails (AMP5601).</summary>
    internal int LockWaitMs { get; set; } = DataHolds.DefaultWaitMs;

    /// <summary>Gets or sets the writers per disk this takebank writes through (the process's own; a test gives one with lanes of its own).</summary>
    internal global::Ample.Storage.Disks.TakeWriterPool Writers { get; set; } = global::Ample.Storage.Disks.TakeWriterPool.Shared;

    private Takebank(IFileSystem fs, IClock clock, string root, bool readOnly, bool scratch = false)
    {
        this.scratch = scratch;
        this.fs = scratch ? new ScratchFileSystem(fs) : fs;
        this.clock = clock;
        this.root = root;
        this.readOnly = readOnly;
        databasePath = Path.Combine(root, ProjectLayout.AmpleFolder, "history.db");
        pendingKey = Path.GetFullPath(databasePath);
        locks = scratch ? null : Path.GetFullPath(Path.Combine(root, ProjectLayout.AmpleFolder, "locks", "data"));
    }

    /// <summary>Opens (and creates when needed) the takebank of a project folder.</summary>
    public static Takebank Open(IFileSystem fs, IClock clock, string projectRoot) => Open(fs, clock, projectRoot, scratch: false);

    /// <summary>
    /// Opens (and creates) a takebank that is thrown away with its folder, such as the temporary stage of a player: its files and its database are written without waiting
    /// for the disk (no write-through, no flush, SQLite synchronous off), so a build into it is not held up by the disk. Never for a project the person keeps.
    /// </summary>
    /// <param name="fs">The file system.</param>
    /// <param name="clock">The clock.</param>
    /// <param name="projectRoot">The folder, thrown away afterwards.</param>
    /// <returns>The takebank.</returns>
    public static Takebank OpenScratch(IFileSystem fs, IClock clock, string projectRoot) => Open(fs, clock, projectRoot, scratch: true);

    /// <summary>Closes the database connections a scratch takebank keeps open (<see cref="OpenScratch"/>), so its folder can be deleted; nothing for another takebank.</summary>
    public void Release()
    {
        if (scratch) TakeDatabase.Release(databasePath);
    }

    private static Takebank Open(IFileSystem fs, IClock clock, string projectRoot, bool scratch)
    {
        ArgumentNullException.ThrowIfNull(fs);
        ArgumentNullException.ThrowIfNull(clock);
        StorageFolders.EnsureOwn(projectRoot, deep: false);   // also for a caller that did not open the project (finding 185)
        Takebank bank = new(fs, clock, projectRoot, false, scratch);
        fs.CreateDirectory(Path.Combine(projectRoot, ProjectLayout.AmpleFolder));
        foreach (string folder in new[] { "data", "takes", "tmp" })
        {
            fs.CreateDirectory(bank.Ample(folder));
        }

        fs.CreateDirectory(bank.Ample("takes", "plans"));
        using SqliteConnection connection = TakeDatabase.Open(bank.databasePath, scratch);
        TakeDatabase.Initialize(connection);
        return bank;
    }

    /// <summary>Opens an existing project takebank without creating folders, initializing SQLite, or permitting writes.</summary>
    public static Takebank OpenReadOnly(IFileSystem fs, IClock clock, string projectRoot)
    {
        ArgumentNullException.ThrowIfNull(fs);
        ArgumentNullException.ThrowIfNull(clock);
        StorageFolders.EnsureOwn(projectRoot, deep: false);
        Takebank bank = new(fs, clock, projectRoot, true);
        if (!fs.FileExists(bank.databasePath)) throw new AmpleException("AMP5223", "The project takebank is not available for read-only cache lookup.");
        using SqliteConnection connection = TakeDatabase.OpenReadOnly(bank.databasePath);
        TakeDatabase.CheckParts(connection);
        return bank;
    }

    /// <summary>Stores the plan (file and database row) and records a started attempt. Only after this returns can a take be made, through the returned ticket.</summary>
    public async ValueTask<TakeTicket> BeginAsync(PlanRecord plan, CancellationToken cancellationToken = default)
    {
        EnsureWritable();
        string canonical = PlanCanonical.Serialize(plan);
        string planId = PlanCanonical.IdOf(canonical);
        string hex = planId["sha256:".Length..];
        string planFile = Ample("takes", "plans", hex + ".plan.json");
        if (!fs.FileExists(planFile))
        {
            await AtomicFile.WriteTextAsync(fs, planFile, canonical + "\n", cancellationToken).ConfigureAwait(false);
        }

        Guid attempt = Guid.NewGuid();
        Run(c =>
        {
            if (plan.ParentPlanId is not null && !Exists(c, "plans", "plan_id", plan.ParentPlanId))
            {
                throw new AmpleException("AMP5223", $"The parent plan {plan.ParentPlanId} is not stored.");
            }

            using SqliteTransaction tx = c.BeginTransaction();
            Exec(c, tx, "INSERT OR IGNORE INTO plans (plan_id, block_uuid, parent_plan_id, json, created_at) VALUES ($id, $block, $parent, $json, $at)", ("$id", planId), ("$block", plan.BlockUuid), ("$parent", plan.ParentPlanId), ("$json", canonical), ("$at", Now()));
            Exec(c, tx, "INSERT INTO attempts (attempt_id, plan_id, started_at, outcome) VALUES ($a, $p, $at, 'started')", ("$a", attempt.ToString("D")), ("$p", planId), ("$at", Now()));
            tx.Commit();
        });
        return new TakeTicket(this, attempt, planId);
    }

    /// <summary>Stores a blob by content (streamed, hashed on the way, deduplicated) and returns its id <c>sha256:...</c>.</summary>
    public ValueTask<string> PutDataAsync(Stream data, CancellationToken cancellationToken = default) =>
        PutDataAsync(data, TakeStore.AsConfigured, null, cancellationToken);

    private async ValueTask<string> PutDataAsync(Stream data, TakeStore store, DataHolds.Commit? commit, CancellationToken cancellationToken)
    {
        EnsureWritable();
        ArgumentNullException.ThrowIfNull(data);
        string? into = ChooseRoot();
        string temp = TempFor(into);
        using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        long size = 0;
        try
        {
            await using (Stream output = Writer(store, temp))
            {
                byte[] buffer = new byte[81920];
                int read;
                while ((read = await data.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
                {
                    hash.AppendData(buffer, 0, read);
                    await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                    size += read;
                }
            }

            string hex = Convert.ToHexStringLower(hash.GetHashAndReset());
            string dataId = "sha256:" + hex;
            using DataHolds.Commit own = new(pendingKey, locks, LockWaitMs);
            DataHolds.Commit holder = commit ?? Kept() ?? own;
            if (!holder.Hold(dataId)) own.Hold(dataId);   // the hold of the flow ended meanwhile: this put holds for itself
            bool exists = fs.FileExists(DataPath(dataId));
            if (!exists && store == TakeStore.AsConfigured && size >= TakeCodec.MinimumLength && StorageSettings.Load(root).Intermediates == "compressed")
            {
                temp = Compress(temp);
            }

            PublishData(temp, dataId, size, exists, into);
            return dataId;
        }
        catch
        {
            TryDelete(temp);
            throw;
        }
    }

    /// <summary>Puts a finished temp file in its place under the data id (or drops it when the content is already there) and records the blob.</summary>
    private void PublishData(string temp, string dataId, long size, bool exists, string? into)
    {
        string target = WritePath(dataId, into);
        if (exists)
        {
            TryDelete(temp);
        }
        else
        {
            fs.CreateDirectory(Path.GetDirectoryName(target)!);
            try
            {
                fs.Move(temp, target, overwrite: false);
            }
            catch (IOException) when (fs.FileExists(target))
            {
                // Another writer stored the same content first; content addressing makes that harmless.
                TryDelete(temp);
            }

            fs.FlushDirectory(Path.GetDirectoryName(target)!);
            if (into is not null) DataRoots.Wrote(Path.GetDirectoryName(into)!, File.Exists(target) ? new FileInfo(target).Length : size);
        }

        Run(c =>
        {
            Exec(c, null, "INSERT OR IGNORE INTO data (data_id, size, created_at, quarantined) VALUES ($id, $size, $at, 0)", ("$id", dataId), ("$size", size), ("$at", Now()));
            Exec(c, null, "UPDATE data SET removed = 0 WHERE data_id = $id", ("$id", dataId));
        });
    }

    /// <summary>
    /// Stores a buffer that is in memory already, by content, with the same id as the stream path. A blob that is there is not written again, and under compressed storage a new WAV is packed
    /// straight into its one durable temp file: no plain copy is written and read back first (issue 297).
    /// </summary>
    public ValueTask<string> PutBufferAsync(ReadOnlyMemory<byte> data, CancellationToken cancellationToken = default) =>
        PutBufferAsync(data, TakeStore.AsConfigured, null, cancellationToken, into: ChooseRoot());

    private async ValueTask<string> PutBufferAsync(ReadOnlyMemory<byte> data, TakeStore store, DataHolds.Commit? commit, CancellationToken cancellationToken,
        string? knownId = null, string? into = null)
    {
        EnsureWritable();
        cancellationToken.ThrowIfCancellationRequested();
        string dataId = knownId ?? IdOf(data.Span);
        using DataHolds.Commit own = new(pendingKey, locks, LockWaitMs);
        DataHolds.Commit holder = commit ?? Kept() ?? own;
        if (!holder.Hold(dataId)) own.Hold(dataId);   // the hold of the flow ended meanwhile: this put holds for itself
        bool exists = fs.FileExists(DataPath(dataId));
        string temp = TempFor(into);
        try
        {
            if (!exists)
            {
                bool pack = store == TakeStore.AsConfigured && data.Length >= TakeCodec.MinimumLength && StorageSettings.Load(root).Intermediates == "compressed"
                    && TakeCodec.IsWav(data.Span);
                await using Stream output = Writer(store, temp);
                if (pack)
                {
                    MarkCodec(data.Span);
                    TakeCodec.Encode(data.Span, output);
                }
                else
                {
                    await output.WriteAsync(data, cancellationToken).ConfigureAwait(false);
                }
            }

            PublishData(temp, dataId, data.Length, exists, into);
            return dataId;
        }
        catch
        {
            TryDelete(temp);
            throw;
        }
    }

    /// <summary>
    /// Stores a blob of another takebank as the file it is there: packed data stays packed. Packing costs more than rendering many blocks, so a take that was found
    /// in the cache of Remix cost half a second (2026-12-27). The content is compared with its id first. False when it does not fit or is gone: nothing is stored then.
    /// </summary>
    private async ValueTask<bool> PutStoredAsync(Takebank source, string dataId, TakeStore store, DataHolds.Commit commit, CancellationToken cancellationToken)
    {
        byte[] file;
        try
        {
            file = await File.ReadAllBytesAsync(source.DataPath(dataId), cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }

        long size = file.Length;
        if (TakeCodec.IsContainer(file.AsSpan(0, Math.Min(4, file.Length))))
        {
            byte[] content;
            try
            {
                using MemoryStream packed = new(file, writable: false);
                content = TakeCodec.Decode(packed);
            }
            catch (Exception ex) when (ex is InvalidDataException or EndOfStreamException or AmpleException)
            {
                return false;
            }

            if (IdOf(content) != dataId) return false;
            size = content.Length;
        }
        else if (IdOf(file) != dataId)
        {
            return false;
        }

        commit.Hold(dataId);
        bool exists = fs.FileExists(DataPath(dataId));
        string? into = ChooseRoot();
        string temp = TempFor(into);
        try
        {
            if (!exists)
            {
                await using Stream output = Writer(store, temp);
                await output.WriteAsync(file, cancellationToken).ConfigureAwait(false);
            }

            PublishData(temp, dataId, size, exists, into);
            return true;
        }
        catch
        {
            TryDelete(temp);
            throw;
        }
    }

    /// <summary>Commits a take of another takebank with its data as it is stored there (<see cref="PutStoredAsync"/>), or gives null when some of it is damaged or gone.</summary>
    internal async ValueTask<TakeRecord?> CommitCopyAsync(Guid attempt, string planId, Takebank source, TakeRecord take, TakeStore store, CancellationToken cancellationToken)
    {
        EnsureWritable();
        using DataHolds.Commit commit = new(pendingKey, locks, LockWaitMs);
        foreach (string dataId in take.Data.Select(d => d.DataId).Distinct(StringComparer.Ordinal))
        {
            if (!await PutStoredAsync(source, dataId, store, commit, cancellationToken).ConfigureAwait(false)) return null;
        }

        string takeId = TakeIdOf(planId, take.Data);
        await WriteTakeAsync(attempt, planId, takeId, take.Data, CanonicalMeta(take.MetaJson), Now(), cancellationToken).ConfigureAwait(false);
        return GetTake(takeId);
    }

    /// <summary>Determines whether the data is a packed take container (only WAV sound is packed), by its first four bytes and without decoding it.</summary>
    /// <param name="dataId">The data id.</param>
    /// <returns>True when the file starts the container; false when it is plain or missing.</returns>
    public bool IsPackedData(string dataId)
    {
        if (PendingTakes.HasData(pendingKey, dataId)) return false;   // still in memory, as it was rendered
        string path = DataPath(dataId);
        if (!fs.FileExists(path)) return false;
        using Stream raw = fs.OpenRead(path);
        byte[] start = new byte[4];
        int got = raw.ReadAtLeast(start, start.Length, throwOnEndOfStream: false);
        return got == 4 && TakeCodec.IsContainer(start);
    }

    /// <summary>Opens a stored blob for reading (a compressed take is decoded: the bytes are exactly the bytes that were stored).</summary>
    /// <exception cref="AmpleException">AMP5221 when the file is missing.</exception>
    public Stream OpenData(string dataId)
    {
        if (PendingTakes.OpenData(pendingKey, dataId) is { } pending) return pending;   // rendered, not written yet (plan D step 6)
        string path = DataPath(dataId);
        if (!fs.FileExists(path))
        {
            throw new AmpleException("AMP5221", $"The data {dataId} is not on disk. Re-render the take from its plan or restore it from a backup.");
        }

        Stream raw = fs.OpenRead(path);
        byte[] start = new byte[4];
        int got = raw.Read(start, 0, 4);
        if (got == 4 && TakeCodec.IsContainer(start))
        {
            try
            {
                raw.Position = 0;
                byte[] decoded = TakeCodec.Decode(raw);
                // publiclyVisible: a reader may take the decoded bytes without a copy (TryGetBuffer, BuildEngine.ReadAllAsync)
                return new MemoryStream(decoded, 0, decoded.Length, writable: false, publiclyVisible: true);
            }
            finally
            {
                raw.Dispose();
            }
        }

        raw.Dispose();
        return fs.OpenRead(path);
    }

    /// <summary>Opens stored data as a seekable stream without decoding a compressed take into memory.</summary>
    /// <remarks>The scratch factory is called only for a compressed take. The returned stream owns that scratch.</remarks>
    public Stream OpenDataSeekable(string dataId, Func<Stream> createScratch, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(createScratch);
        cancellationToken.ThrowIfCancellationRequested();
        if (PendingTakes.OpenData(pendingKey, dataId) is { } pending) return pending;   // rendered, not written yet: plain bytes in memory
        string path = DataPath(dataId);
        if (!fs.FileExists(path)) throw new AmpleException("AMP5221", $"The data {dataId} is not on disk.");
        Stream raw = fs.OpenRead(path);
        try
        {
            byte[] start = new byte[4];
            int got = raw.ReadAtLeast(start, start.Length, throwOnEndOfStream: false);
            raw.Position = 0;
            cancellationToken.ThrowIfCancellationRequested();
            if (got != start.Length || !TakeCodec.IsContainer(start)) return raw;
            Stream scratch = createScratch();
            try { return TakeCodec.DecodeSeekable(raw, scratch, cancellationToken); }
            finally { raw.Dispose(); }
        }
        catch
        {
            raw.Dispose();
            throw;
        }
    }
    /// <summary>
    /// Compresses a plain WAV blob in place (the content address does not change). The packed file is decoded and rehashed before it replaces the plain one,
    /// so a failure never costs data. Returns the bytes given back (0 when it was not worth it or not plain WAV).
    /// </summary>
    public long CompressInPlace(string dataId)
    {
        EnsureWritable();
        string path = DataPath(dataId);
        if (!fs.FileExists(path))
        {
            return 0;
        }

        long before = new FileInfo(path).Length;
        if (before < TakeCodec.MinimumLength)
        {
            return 0;
        }

        byte[] plain = File.ReadAllBytes(path);
        if (!TakeCodec.IsWav(plain))
        {
            return 0;
        }

        string packed = path + ".z" + AtomicFile.TempSuffix;
        try
        {
            MarkCodec(plain);
            using (Stream output = fs.CreateDurableWriteStream(packed))
            {
                TakeCodec.Encode(plain, output);
            }

            long after = new FileInfo(packed).Length;
            if (after >= before)
            {
                return 0;
            }

            using (FileStream check = File.OpenRead(packed))
            {
                if (!SHA256.HashData(TakeCodec.Decode(check)).AsSpan().SequenceEqual(Convert.FromHexString(dataId["sha256:".Length..])))
                {
                    return 0;
                }
            }

            fs.Move(packed, path, overwrite: true);
            return before - after;
        }
        finally
        {
            TryDelete(packed);
        }
    }

    /// <summary>
    /// Packs the data of takes that a build wrote plain (<see cref="TakeStore.PlainForNow"/>), when the storage options keep takes compressed; the takes and
    /// their ids do not change. A blob that is in use (open for playback: Windows refuses to replace it) stays plain and is named in the result, so the
    /// caller can try it again later.
    /// </summary>
    /// <param name="takeIds">The takes whose data is packed.</param>
    /// <param name="cancellationToken">Stops between blobs.</param>
    /// <returns>The bytes given back, and the data ids that stayed plain because they were in use.</returns>
    public (long Freed, IReadOnlyList<string> InUse) CompressTakes(IEnumerable<string> takeIds, CancellationToken cancellationToken)
    {
        List<string> inUse = [];
        if (readOnly || StorageSettings.Load(root).Intermediates != "compressed")
        {
            return (0, inUse);
        }

        long freed = 0;
        HashSet<string> seen = new(StringComparer.Ordinal);
        foreach (string takeId in takeIds)
        {
            TakeRecord take;
            try
            {
                take = GetTake(takeId);
            }
            catch (AmpleException)
            {
                continue;   // cleaned up meanwhile
            }

            foreach (TakeDataRef d in take.Data.Where(d => seen.Add(d.DataId)))
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    freed += CompressInPlace(d.DataId);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    inUse.Add(d.DataId);
                }
            }
        }

        return (freed, inUse);
    }

    // a store that is thrown away after the run is not flushed to the device: the flush of each take cost more than its write (plan D, 2026-12-19)
    private Stream Writer(TakeStore store, string path) => store == TakeStore.ThrowAway ? fs.CreateWriteStream(path) : fs.CreateDurableWriteStream(path);

    /// <summary>Determines whether a blob is stored as plain WAV (it could be compressed).</summary>
    public bool IsPlainWav(string dataId)
    {
        string path = DataPath(dataId);
        if (!fs.FileExists(path))
        {
            return false;
        }

        using Stream s = fs.OpenRead(path);
        byte[] start = new byte[12];
        return s.Read(start, 0, 12) == 12 && TakeCodec.IsWav(start);
    }

    /// <summary>Gets the bytes a blob takes on disk (what a clean-up gives back); 0 when it is not there.</summary>
    public long DiskSizeOfData(string dataId)
    {
        string path = DataPath(dataId);
        return fs.FileExists(path) ? new FileInfo(path).Length : 0;
    }

    private string Compress(string plainFile)
    {
        byte[] plain = File.ReadAllBytes(plainFile);
        if (!TakeCodec.IsWav(plain))
        {
            return plainFile;
        }

        string packed = plainFile + ".z";
        MarkCodec(plain);
        using (Stream output = fs.CreateDurableWriteStream(packed))
        {
            TakeCodec.Encode(plain, output);
        }

        TryDelete(plainFile);
        return packed;
    }

    /// <summary>Gets a stored plan.</summary>
    public StoredPlan GetPlan(string planId)
    {
        string? json = Run(c => Scalar(c, "SELECT json FROM plans WHERE plan_id = $id", ("$id", planId)) as string);
        return json is null ? throw new AmpleException("AMP5223", $"There is no plan {planId}.") : new StoredPlan(planId, json, PlanCanonical.Parse(json));
    }

    /// <summary>Gets a take (one that is rendered and not written yet too, plan D step 6).</summary>
    public TakeRecord GetTake(string takeId) => PendingTakes.Take(pendingKey, takeId) ?? StoredTake(takeId);

    private TakeRecord StoredTake(string takeId) => Run(c =>
    {
        using SqliteCommand cmd = c.CreateCommand();
        cmd.CommandText = "SELECT take_id, plan_id, created_at, meta_json, tombstoned, tombstone_reason FROM takes WHERE take_id = $id";
        cmd.Parameters.AddWithValue("$id", takeId);
        using SqliteDataReader r = cmd.ExecuteReader();
        if (!r.Read())
        {
            throw new AmpleException("AMP5223", $"There is no take {takeId}.");
        }

        return ReadTake(c, r);
    });

    /// <summary>Lists takes, newest first, optionally of one block.</summary>
    public IReadOnlyList<TakeRecord> ListTakes(string? blockUuid = null) => Run(c =>
    {
        using SqliteCommand cmd = c.CreateCommand();
        cmd.CommandText = "SELECT t.take_id, t.plan_id, t.created_at, t.meta_json, t.tombstoned, t.tombstone_reason FROM takes t JOIN plans p ON p.plan_id = t.plan_id WHERE $block IS NULL OR p.block_uuid = $block ORDER BY t.created_at DESC, t.take_id";
        cmd.Parameters.AddWithValue("$block", (object?)blockUuid ?? DBNull.Value);
        using SqliteDataReader r = cmd.ExecuteReader();
        List<(string, string, string, string, bool, string?)> rows = [];
        while (r.Read())
        {
            rows.Add((r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetInt64(4) != 0, r.IsDBNull(5) ? null : r.GetString(5)));
        }

        return (IReadOnlyList<TakeRecord>)[.. rows.Select(x => new TakeRecord(x.Item1, x.Item2, DateTimeOffset.Parse(x.Item3, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind), DataOf(c, x.Item1), x.Item4, x.Item5, x.Item6))];
    });

    /// <summary>Resolves an id or a unique prefix to a take id.</summary>
    public string ResolveTakeId(string idOrPrefix)
    {
        List<string> found = Run(c =>
        {
            using SqliteCommand cmd = c.CreateCommand();
            cmd.CommandText = "SELECT take_id FROM takes WHERE take_id LIKE $p ESCAPE '\\' ORDER BY take_id";
            cmd.Parameters.AddWithValue("$p", idOrPrefix.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("%", "\\%", StringComparison.Ordinal).Replace("_", "\\_", StringComparison.Ordinal) + "%");
            using SqliteDataReader r = cmd.ExecuteReader();
            List<string> ids = [];
            while (r.Read())
            {
                ids.Add(r.GetString(0));
            }

            return ids;
        });
        return found.Count switch
        {
            1 => found[0],
            0 => throw new AmpleException("AMP5223", $"There is no take starting with '{idOrPrefix}'."),
            _ => throw new AmpleException("AMP5223", $"'{idOrPrefix}' matches {found.Count.ToString(CultureInfo.InvariantCulture)} takes; give more characters."),
        };
    }

    /// <summary>Reads a take with its plan; blobs that are not on disk are listed in <see cref="TakeRead.Missing"/> instead of failing.</summary>
    public TakeRead ReadTake(string takeId)
    {
        TakeRecord take = GetTake(takeId);
        StoredPlan plan = GetPlan(take.PlanId);
        List<DataProblem> missing = [.. take.Data.Where(d => !fs.FileExists(DataPath(d.DataId))).Select(d => new DataProblem("missing", d.DataId, $"{d.Role} data is not on disk"))];
        return new TakeRead(take, plan, missing);
    }

    /// <summary>Rehashes every blob of a take and reports missing files, wrong sizes and bit rot.</summary>
    public async ValueTask<IReadOnlyList<DataProblem>> VerifyAsync(string takeId, CancellationToken cancellationToken = default)
    {
        List<DataProblem> problems = [];
        foreach (TakeDataRef d in GetTake(takeId).Data)
        {
            string path = DataPath(d.DataId);
            if (!fs.FileExists(path))
            {
                problems.Add(new DataProblem("missing", d.DataId, $"{d.Role} data is not on disk"));
                continue;
            }

            long expected = Run(c => (long)(Scalar(c, "SELECT size FROM data WHERE data_id = $id", ("$id", d.DataId)) ?? -1L));
            using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            long size = 0;
            await using (Stream input = OpenData(d.DataId))
            {
                byte[] buffer = new byte[81920];
                int read;
                while ((read = await input.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
                {
                    hash.AppendData(buffer, 0, read);
                    size += read;
                }
            }

            if (expected >= 0 && size != expected)
            {
                problems.Add(new DataProblem("size", d.DataId, $"expected {expected.ToString(CultureInfo.InvariantCulture)} bytes, found {size.ToString(CultureInfo.InvariantCulture)}"));
            }

            string actual = "sha256:" + Convert.ToHexStringLower(hash.GetHashAndReset());
            if (actual != d.DataId)
            {
                problems.Add(new DataProblem("hash", d.DataId, $"the content hashes to {actual}"));
            }
        }

        return problems;
    }

    /// <summary>Lists attempts, optionally only those with an outcome (for example <c>started</c> for interrupted renders).</summary>
    public IReadOnlyList<AttemptRecord> ListAttempts(string? outcome = null) => Run(c =>
    {
        using SqliteCommand cmd = c.CreateCommand();
        cmd.CommandText = "SELECT attempt_id, plan_id, started_at, outcome, reason, take_id FROM attempts WHERE $o IS NULL OR outcome = $o ORDER BY started_at, rowid";
        cmd.Parameters.AddWithValue("$o", (object?)outcome ?? DBNull.Value);
        using SqliteDataReader r = cmd.ExecuteReader();
        List<AttemptRecord> list = [];
        while (r.Read())
        {
            list.Add(new AttemptRecord(Guid.Parse(r.GetString(0)), r.GetString(1), DateTimeOffset.Parse(r.GetString(2), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind), r.GetString(3), r.IsDBNull(4) ? null : r.GetString(4), r.IsDBNull(5) ? null : r.GetString(5)));
        }

        return list;
    });

    /// <summary>Marks a take as dropped. The take, its plan and its metadata stay; removing the audio is a separate dangerous act (chunk 50).</summary>
    public void Tombstone(string takeId, string reason) => Run(c =>
    {
        EnsureWritable();
        int rows = Exec(c, null, "UPDATE takes SET tombstoned = 1, tombstone_reason = $r, tombstone_at = $at WHERE take_id = $id", ("$r", reason), ("$at", Now()), ("$id", takeId));
        if (rows == 0)
        {
            throw new AmpleException("AMP5223", $"There is no take {takeId}.");
        }
    });

    /// <summary>Tombstones many takes in one transaction on one connection (a song's clean-up made one connection and one commit per take, 2026-12-17).</summary>
    /// <param name="takeIds">The takes.</param>
    /// <param name="reason">Why they are dropped.</param>
    public void TombstoneMany(IReadOnlyList<string> takeIds, string reason) => Run(c =>
    {
        EnsureWritable();
        string at = Now();
        using SqliteTransaction tx = c.BeginTransaction();
        foreach (string id in takeIds)
        {
            const string Sql = "UPDATE takes SET tombstoned = 1, tombstone_reason = $r, tombstone_at = $at WHERE take_id = $id";
            if (Exec(c, tx, Sql, ("$r", reason), ("$at", at), ("$id", id)) == 0)
            {
                throw new AmpleException("AMP5223", $"There is no take {id}.");
            }
        }

        tx.Commit();
    });

    /// <summary>Whether a query failed because its table was never made (nothing was ever chosen, no history yet). One place: the plan and the drop both ask it.</summary>
    internal static bool IsMissingTable(SqliteException ex) => ex.Message.Contains("no such table", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Makes sure that a take that is about to be chosen is a take with its sound. One that was dropped (a clean-up that runs can do that a moment before) comes
    /// back when every file of it is still there; decided under the gate that a removal of a file has, so a file cannot go in between in this process.
    /// </summary>
    /// <param name="takeId">The take.</param>
    /// <returns>False when the take is dropped and a file of it is gone: it stays dropped.</returns>
    public bool ReviveIfWhole(string takeId) => Run(c =>
    {
        lock (DataHolds.GateOf(pendingKey))
        {
            // dropped is the flag alone: the reason and the time of a drop can be empty
            if (Scalar(c, "SELECT 1 FROM takes WHERE take_id = $id AND tombstoned = 1", ("$id", takeId)) is null) return true;   // a take that does not exist: the caller's
            EnsureWritable();
            // one transaction: the take counts again only together with the answer that all its files are there, also when the program ends in between
            using SqliteTransaction tx = c.BeginTransaction();
            Exec(c, tx, "UPDATE takes SET tombstoned = 0, tombstone_reason = NULL, tombstone_at = NULL WHERE take_id = $id", ("$id", takeId));
            List<string> files = [];
            using (SqliteCommand cmd = c.CreateCommand())
            {
                cmd.Transaction = tx;
                cmd.CommandText = "SELECT data_id FROM take_data WHERE take_id = $id";
                cmd.Parameters.AddWithValue("$id", takeId);
                using SqliteDataReader r = cmd.ExecuteReader();
                while (r.Read()) files.Add(r.GetString(0));
            }

            if (!files.All(DataExists))
            {
                tx.Rollback();   // it stays dropped, with the reason and the time it had
                return false;
            }

            tx.Commit();
            return true;
        }
    });

    /// <summary>
    /// Tombstones many takes in one transaction, but for those that one of the given queries names at that moment: asking and dropping are one step, so a take that
    /// is chosen while a clean-up runs is not dropped by it.
    /// </summary>
    /// <param name="takeIds">The takes.</param>
    /// <param name="reason">Why they are dropped.</param>
    /// <param name="keptBy">Queries that each give take ids to leave alone; one whose table does not exist names none.</param>
    /// <returns>The takes that were left alone.</returns>
    public IReadOnlyList<string> TombstoneManyUnless(IReadOnlyList<string> takeIds, string reason, IReadOnlyList<string> keptBy) => Run(c =>
    {
        EnsureWritable();
        ArgumentNullException.ThrowIfNull(keptBy);
        string at = Now();
        using SqliteTransaction tx = c.BeginTransaction();   // immediate: who chooses a take now waits, or was first and is seen below
        HashSet<string> kept = new(StringComparer.Ordinal);
        foreach (string sql in keptBy)
        {
            try
            {
                using SqliteCommand cmd = c.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText = sql;
                using SqliteDataReader r = cmd.ExecuteReader();
                while (r.Read()) kept.Add(r.GetString(0));
            }
            catch (SqliteException ex) when (IsMissingTable(ex))
            {
                // nothing was ever chosen that way
            }
        }

        List<string> skipped = [];
        foreach (string id in takeIds)
        {
            if (kept.Contains(id))
            {
                skipped.Add(id);
                continue;
            }

            const string Sql = "UPDATE takes SET tombstoned = 1, tombstone_reason = $r, tombstone_at = $at WHERE take_id = $id";
            if (Exec(c, tx, Sql, ("$r", reason), ("$at", at), ("$id", id)) == 0)
            {
                throw new AmpleException("AMP5223", $"There is no take {id}.");
            }
        }

        tx.Commit();
        return (IReadOnlyList<string>)skipped;
    });

    /// <summary>
    /// Takes a drop back without writing the take again, for a cache that finds it has the take it dropped. A take that is written again is taken back by the write
    /// itself (<c>WriteTakeAsync</c>).
    /// </summary>
    public void Revive(string takeId) => Run(c =>
    {
        EnsureWritable();
        Exec(c, null, "UPDATE takes SET tombstoned = 0, tombstone_reason = NULL, tombstone_at = NULL WHERE take_id = $id", ("$id", takeId));
    });

    /// <summary>Finds blobs that no take references: rows without takes and files on disk without a row.</summary>
    public IReadOnlyList<Orphan> FindOrphans()
    {
        HashSet<string> known = [];
        List<Orphan> orphans = Run(c =>
        {
            using SqliteCommand cmd = c.CreateCommand();
            // a blob that a take or a Pulse segment owns is not an orphan
            cmd.CommandText = "SELECT d.data_id, d.quarantined FROM data d WHERE d.removed = 0 "
                + "AND NOT EXISTS (SELECT 1 FROM take_data t WHERE t.data_id = d.data_id) "
                + "AND NOT EXISTS (SELECT 1 FROM segment_blobs g WHERE g.data_id = d.data_id) ORDER BY d.data_id";
            using SqliteDataReader r = cmd.ExecuteReader();
            List<Orphan> list = [];
            while (r.Read())
            {
                list.Add(new Orphan(r.GetString(0), true, r.GetInt64(1) != 0));
            }

            using SqliteCommand all = c.CreateCommand();
            all.CommandText = "SELECT data_id FROM data";
            using SqliteDataReader ar = all.ExecuteReader();
            while (ar.Read())
            {
                known.Add(ar.GetString(0));
            }

            return list;
        });
        List<string> dataFolders = [Ample("data")];
        if (StorageSettings.Load(root).DataPath is { Length: > 0 } custom && !string.Equals(Path.GetFullPath(custom), Path.GetFullPath(Ample("data")), StringComparison.OrdinalIgnoreCase) && fs.DirectoryExists(custom))
        {
            dataFolders.Add(custom);
        }

        dataFolders.AddRange(StorageSettings.Load(root).ExtraRoots.Select(x => DataRoots.FolderOf(x, root)));

        foreach (string dir in dataFolders.Where(fs.DirectoryExists).SelectMany(fs.GetDirectories))
        {
            foreach (string file in fs.GetFiles(dir))
            {
                string id = "sha256:" + Path.GetFileName(file);
                if (IdPattern.IsMatch(id) && !known.Contains(id))
                {
                    orphans.Add(new Orphan(id, false, false));
                }
            }
        }

        return orphans;
    }

    /// <summary>Quarantines orphans: unreferenced rows are flagged, files without a row get a flagged row. Nothing is deleted.</summary>
    public int QuarantineOrphans()
    {
        EnsureWritable();
        IReadOnlyList<Orphan> orphans = FindOrphans();
        Run(c =>
        {
            using SqliteTransaction tx = c.BeginTransaction();
            foreach (Orphan o in orphans.Where(x => !x.Quarantined))
            {
                if (o.InDatabase)
                {
                    Exec(c, tx, "UPDATE data SET quarantined = 1 WHERE data_id = $id", ("$id", o.DataId));
                }
                else
                {
                    long size = fs.OpenRead(DataPath(o.DataId)) is Stream s ? Length(s) : 0;
                    Exec(c, tx, "INSERT OR IGNORE INTO data (data_id, size, created_at, quarantined) VALUES ($id, $size, $at, 1)", ("$id", o.DataId), ("$size", size), ("$at", Now()));
                }
            }

            tx.Commit();
        });
        return orphans.Count(x => !x.Quarantined);
    }

    /// <summary>Finds the newest take of a plan whose data is still on disk (the build cache lookup), or null.</summary>
    public TakeRecord? FindTakeForPlan(string planId)
    {
        List<string> ids = Run(c =>
        {
            using SqliteCommand cmd = c.CreateCommand();
            cmd.CommandText = "SELECT take_id FROM takes WHERE plan_id = $p AND tombstoned = 0 ORDER BY created_at DESC, take_id";
            cmd.Parameters.AddWithValue("$p", planId);
            using SqliteDataReader r = cmd.ExecuteReader();
            List<string> list = [];
            while (r.Read())
            {
                list.Add(r.GetString(0));
            }

            return list;
        });
        return ids.Select(GetTake).FirstOrDefault(t => t.Data.All(d => fs.FileExists(DataPath(d.DataId))));
    }

    internal async ValueTask CopyPlanLineageToAsync(Takebank destination, PlanRecord plan, CancellationToken cancellationToken)
    {
        if (plan.ParentPlanId is null || destination.HasPlan(plan.ParentPlanId)) return;
        PlanRecord parent = GetPlan(plan.ParentPlanId).Plan;
        await CopyPlanLineageToAsync(destination, parent, cancellationToken).ConfigureAwait(false);
        TakeTicket copied = await destination.BeginAsync(parent, cancellationToken).ConfigureAwait(false);
        await copied.CancelAsync("parent plan copied for cached proposal audio").ConfigureAwait(false);
    }

    private bool HasPlan(string planId) => Run(c => Scalar(c, "SELECT 1 FROM plans WHERE plan_id = $id", ("$id", planId)) is not null);

    /// <summary>Gets the size in bytes of one blob (0 when unknown).</summary>
    public long SizeOfData(string dataId) => Run(c => (long)(Scalar(c, "SELECT size FROM data WHERE data_id = $id", ("$id", dataId)) ?? 0L));

    /// <summary>Determines whether a take uses the blob.</summary>
    public bool IsUsedByTake(string dataId) => Run(c => Scalar(c, "SELECT 1 FROM take_data WHERE data_id = $id", ("$id", dataId)) is not null);

    /// <summary>
    /// Removes a blob from disk and flags it removed. Only the cleanup dangerous act calls this; blobs used by a take are refused (AMP5226). What a segment, a
    /// commit on its way or a checkpoint of the history uses stays.
    /// </summary>
    /// <param name="dataId">The data.</param>
    /// <param name="cleanedCheckpoints">
    /// For the clean-up of the history: the checkpoints it removes. Data stays when a checkpoint that is not among them and is not reclaimed names it. Null: every
    /// checkpoint that is not reclaimed counts.
    /// </param>
    public void RemoveData(string dataId, IReadOnlySet<string>? cleanedCheckpoints = null)
    {
        EnsureWritable();
        if (Run(c => Remove(c, dataId, DataUse.AnyTake, null, cleaned: cleanedCheckpoints)) == Removal.Used)
        {
            throw new AmpleException("AMP5226", $"The data {dataId} belongs to a take and is not removed here.");
        }
    }

    /// <summary>
    /// Removes the blob of takes that were dropped (tombstoned): deleted, or moved to the archive folder when one is given. Refused (AMP5226) while a live take uses it.
    /// Only the storage clean-up calls this.
    /// </summary>
    public void RemoveDataOfDroppedTakes(string dataId, string? archiveFolder)
    {
        EnsureWritable();
        if (Run(c => Remove(c, dataId, DataUse.LiveTake, archiveFolder)) == Removal.Used)
        {
            throw new AmpleException("AMP5226", $"The data {dataId} belongs to a live take and is not removed.");
        }
    }

    /// <summary>
    /// Removes the data of dropped takes, many on one connection. Data that may not go now stays for the next clean-up and the rest goes on: what a segment owns,
    /// what a commit or a pending take counts on, and what a live take uses (a build can make a dropped take again while the clean-up runs).
    /// </summary>
    /// <param name="dataIds">The data.</param>
    /// <param name="archiveFolder">Where the files go, or null to delete them.</param>
    /// <param name="removed">Gets the data whose files left, in order, also when a later one fails.</param>
    /// <param name="left">Gets the data that stays for the next clean-up, or null.</param>
    public void RemoveDataOfDroppedTakesMany(IReadOnlyList<string> dataIds, string? archiveFolder, ICollection<string> removed, ICollection<string>? left = null)
    {
        ArgumentNullException.ThrowIfNull(dataIds);
        ArgumentNullException.ThrowIfNull(removed);
        EnsureWritable();
        Run(c =>
        {
            // every file is marked in its own transaction, under the gate; without a flush each, a power cut can lose a mark, as a stop between the file and the mark
            // always could: the file is gone then and no clean-up counts it
            if (!scratch) Exec(c, null, "PRAGMA synchronous = NORMAL");
            foreach (string dataId in dataIds)
            {
                if (Remove(c, dataId, DataUse.LiveTake, archiveFolder, removed) != Removal.Removed) left?.Add(dataId);
            }
        });
    }

    // the data that puts of this flow hold until the caller has written what names it (HoldPuts)
    private static readonly AsyncLocal<(string Bank, DataHolds.Commit Holds)?> PutScope = new();

    // a put that still sees a hold that ended (a task that outlived the flow that made it) holds for itself, as without one
    private DataHolds.Commit? Kept() =>
        PutScope.Value is { } scope && !scope.Holds.Ended && string.Equals(scope.Bank, pendingKey, StringComparison.OrdinalIgnoreCase) ? scope.Holds : null;

    /// <summary>
    /// Holds the data of every put of this flow (<see cref="PutDataAsync(Stream, CancellationToken)"/>, <see cref="PutBufferAsync(ReadOnlyMemory{byte}, CancellationToken)"/>)
    /// until the result is disposed: for a caller that writes the rows that name the data itself, after the put, as the history does with a checkpoint. Without it
    /// a clean-up could take the data between the put and those rows. Inside another hold of this bank it adds to that one.
    /// </summary>
    /// <returns>The hold; dispose it when the rows are in.</returns>
    public IDisposable HoldPuts()
    {
        if (Kept() is not null) return new MemoryStream(0);
        DataHolds.Commit holds = new(pendingKey, locks, LockWaitMs);
        PutScope.Value = (pendingKey, holds);
        return new PutHold(holds);
    }

    private sealed class PutHold(DataHolds.Commit holds) : IDisposable
    {
        public void Dispose()
        {
            PutScope.Value = null;
            holds.Dispose();
        }
    }

    /// <summary>How long the removal of a data file waits for a write or a clean-up of the history, before it leaves the file for the next clean-up.</summary>
    internal const int HistoryWaitMs = 2000;

    private const int HistoryMissedMs = 30000;
    private long historyMissedAt = -HistoryMissedMs;

    // What the checkpoints own, read again when a checkpoint came or went or when the history says that ownership changed (its counter 'owners', which the
    // history raises under its lock before it reclaims a checkpoint or takes one back): for the content they name, the checkpoints that name it.
    private (string Stamp, Dictionary<string, List<string>> Owners) history = (string.Empty, []);

    /// <summary>
    /// Gets the data that the checkpoints of the history own. Content is stored once, so a file of a checkpoint with the bytes of a take's data is the same blob.
    /// A checkpoint owns its content exactly while it is not reclaimed: after a clean-up of the history its content is in the history archive or gone, and a copy
    /// that is still in the store is somebody else's. Bring back makes it the owner again.
    /// </summary>
    /// <returns>The data ids; empty for a project without history.</returns>
    /// <exception cref="AmpleException">AMP5606 when a checkpoint cannot be read: nothing is removed on a guess.</exception>
    public IReadOnlySet<string> HistoryData() => Run(c => new HashSet<string>(HistoryOwners(c).Keys, StringComparer.Ordinal));

    // whether a checkpoint owns the data; the checkpoints in <cleaned> (those a clean-up of the history removes) do not count
    private bool HistoryOwns(SqliteConnection c, string dataId, IReadOnlySet<string>? cleaned) =>
        HistoryOwners(c).TryGetValue(dataId, out List<string>? nodes) && (cleaned is null || nodes.Exists(n => !cleaned.Contains(n)));

    // the counter the history raises before a checkpoint is reclaimed or taken back; a history that never did has none
    private static string OwnersChanged(SqliteConnection c)
    {
        try
        {
            return Scalar(c, "SELECT value FROM h_state WHERE key = 'owners'") as string ?? "0";
        }
        catch (SqliteException ex) when (ex.SqliteErrorCode == 1 && ex.Message.Contains("no such table", StringComparison.Ordinal))
        {
            return "0";
        }
    }

    private Dictionary<string, List<string>> HistoryOwners(SqliteConnection c)
    {
        bool reading = false;
        try
        {
            // the stamp and the rows in one read: the history changes both in one transaction, so a picture is never kept under a stamp it does not belong to.
            // BEGIN fails on a connection that has a transaction open already: no caller may wrap Remove (or this) in one
            Exec(c, null, "BEGIN");
            reading = true;
            string stamp = (Scalar(c, "SELECT COUNT(*) || ':' || COALESCE(MAX(rowid), 0) FROM h_nodes") as string) + ":" + OwnersChanged(c);
            lock (PutScope)
            {
                if (history.Stamp == stamp) return history.Owners;
            }

            Dictionary<string, List<string>> owners = new(StringComparer.Ordinal);
            using SqliteCommand cmd = c.CreateCommand();
            cmd.CommandText = "SELECT node_id, files_json FROM h_nodes WHERE reclaimed = 0";
            using SqliteDataReader r = cmd.ExecuteReader();
            while (r.Read())
            {
                string node = r.GetString(0);
                try
                {
                    using JsonDocument files = JsonDocument.Parse(r.GetString(1));
                    foreach (JsonProperty p in files.RootElement.EnumerateObject())
                    {
                        if (p.Value.ValueKind != JsonValueKind.String || p.Value.GetString() is not { Length: > 0 } id) continue;
                        if (!owners.TryGetValue(id, out List<string>? nodes)) owners[id] = nodes = [];
                        nodes.Add(node);
                    }
                }
                catch (Exception ex) when (ex is JsonException or InvalidOperationException)
                {
                    throw new AmpleException("AMP5606", $"The history revision {node} cannot be read, so the clean-up cannot tell which data it uses. Nothing was removed.");
                }
            }

            lock (PutScope) history = (stamp, owners);
            return owners;
        }
        catch (SqliteException ex) when (ex.SqliteErrorCode == 1 && ex.Message.Contains("no such table", StringComparison.Ordinal))
        {
            return [];   // no history yet
        }
        finally
        {
            if (reading) Exec(c, null, "COMMIT");
        }
    }

    // which takes keep a blob where it is
    private enum DataUse
    {
        AnyTake,
        LiveTake,
        None,   // a damaged blob goes also when a take names it
    }

    private enum Removal
    {
        Removed,
        Kept,   // a segment owns it, or a take that is on its way counts on it
        Used,   // a take uses it
    }

    // The one place that decides whether a data file may go, and that removes and marks it. All of it is under the gate, for one file: a commit that starts now waits
    // here and then writes the file again, and the mark cannot land after the one of that commit.
    private Removal Remove(SqliteConnection c, string dataId, DataUse use, string? archiveFolder, ICollection<string>? removed = null, IReadOnlySet<string>? cleaned = null,
        int historyWaitMs = HistoryWaitMs)
    {
        // the order in every path: the lock of the history, the gate, the lock file of the data. A flow that has the first one (the history's own clean-up) keeps it
        // after a wait in vain the files that follow do not wait again: a clean-up of a thousand files beside a long clean-up of the history is done at once,
        // with its files left, and not after a thousand waits
        bool justMissed = Environment.TickCount64 - Volatile.Read(ref historyMissedAt) < HistoryMissedMs;
        using IDisposable? history = locks is null ? new MemoryStream(0) : global::Ample.Storage.History.HistoryLock.TryTake(root, justMissed ? 0 : historyWaitMs);
        if (history is null)
        {
            // only a wait that was really waited in vain: the segment cache never waits, and its miss says nothing about how long the history is busy
            if (!justMissed && historyWaitMs > 0) Volatile.Write(ref historyMissedAt, Environment.TickCount64);
            return Removal.Kept;   // a write or a clean-up of the history is going on: the file waits for the next clean-up
        }

        const string Any = "SELECT 1 FROM take_data WHERE data_id = $id LIMIT 1";
        const string Live = "SELECT 1 FROM take_data td JOIN takes t ON t.take_id = td.take_id WHERE td.data_id = $id AND t.tombstoned = 0 LIMIT 1";
        lock (DataHolds.GateOf(pendingKey))
        {
            using IDisposable? alone = DataHolds.TryAlone(pendingKey, locks, dataId);
            if (alone is null || PendingTakes.HasData(pendingKey, dataId)) return Removal.Kept;
            if (Scalar(c, "SELECT 1 FROM segment_blobs WHERE data_id = $id LIMIT 1", ("$id", dataId)) is not null) return Removal.Kept;   // the segment cache frees it
            // asked now, under the lock of the history, and not from what was read before the clean-up. Only the history's own clean-up frees what a checkpoint
            // names, and then only when no checkpoint outside that clean-up names it too
            if (HistoryOwns(c, dataId, cleaned)) return Removal.Kept;
            if (use != DataUse.None && Scalar(c, use == DataUse.AnyTake ? Any : Live, ("$id", dataId)) is not null) return Removal.Used;
            MoveOrDelete(dataId, archiveFolder);
            removed?.Add(dataId);
            Exec(c, null, "UPDATE data SET removed = 1 WHERE data_id = $id", ("$id", dataId));
            return Removal.Removed;
        }
    }

    private void MoveOrDelete(string dataId, string? archiveFolder)
    {
        string path = DataPath(dataId);
        if (archiveFolder is { Length: > 0 } && fs.FileExists(path))
        {
            string target = Path.Combine(archiveFolder, dataId["sha256:".Length..][..2], dataId["sha256:".Length..]);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Move(path, target, true);
        }
        else
        {
            fs.DeleteFile(path);
        }
    }

    /// <summary>Determines whether a blob is on disk.</summary>
    public bool DataExists(string dataId) => PendingTakes.HasData(pendingKey, dataId) || fs.FileExists(DataPath(dataId));

    /// <summary>Gets the size in bytes of the data of one take.</summary>
    public long SizeOfTake(string takeId) => Run(c => (long)(Scalar(c, "SELECT COALESCE(SUM(d.size), 0) FROM (SELECT DISTINCT data_id FROM take_data WHERE take_id = $id) x JOIN data d ON d.data_id = x.data_id", ("$id", takeId)) ?? 0L));

    /// <summary>Gets the size in bytes of all distinct data used by the takes of one block.</summary>
    public long SizeOfBlock(string blockUuid) => Run(c => (long)(Scalar(c, "SELECT COALESCE(SUM(d.size), 0) FROM (SELECT DISTINCT td.data_id FROM take_data td JOIN takes t ON t.take_id = td.take_id JOIN plans p ON p.plan_id = t.plan_id WHERE p.block_uuid = $b) x JOIN data d ON d.data_id = x.data_id", ("$b", blockUuid)) ?? 0L));

    private volatile bool codecMarked;

    // a container with more than two planes is read only by this AMPLE and newer: before the first one is written the bank says so in schema_parts, so an
    // older AMPLE refuses the project with AMP5206 instead of failing on every packed take (plan D step 4b, 2026-12-19)
    private void MarkCodec(ReadOnlySpan<byte> plain)
    {
        if (codecMarked || TakeCodec.Planes(plain) == 2)
        {
            return;
        }

        Run(c => Exec(c, null, "INSERT OR IGNORE INTO schema_parts (part, version) VALUES ('take_codec', 2)"));
        codecMarked = true;
    }

    /// <summary>Opens a raw connection to the database (for tests and for later chunks).</summary>
    internal SqliteConnection OpenConnection()
    {
        EnsureWritable();
        return TakeDatabase.Open(databasePath, scratch);
    }

    internal async ValueTask<TakeRecord> CommitAsync(Guid attempt, string planId, IReadOnlyList<(string Role, Stream Data)> outputs, string metaJson, TakeStore store,
        CancellationToken cancellationToken)
    {
        EnsureWritable();
        if (Prepare(attempt, planId, outputs, metaJson) is { } prepared)
        {
            return await PersistAsync(prepared, store, ChooseRoot(), cancellationToken).ConfigureAwait(false);
        }

        return await CommitDataAsync(attempt, planId, outputs, metaJson, store, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// The part of a commit that runs on the render worker (plan D step 6): hashes every output once (aliased roles share one hash) and works out the take id,
    /// without a write. Null when an output is not a buffer in memory (a stream is hashed while it is written).
    /// </summary>
    internal PreparedTake? Prepare(Guid attempt, string planId, IReadOnlyList<(string Role, Stream Data)> outputs, string metaJson)
    {
        EnsureWritable();
        List<TakeDataRef> refs = [];
        Dictionary<string, ReadOnlyMemory<byte>> buffers = new(StringComparer.Ordinal);
        List<(byte[] Buffer, int Offset, int Count, string Id)> seen = [];
        foreach ((string role, Stream data) in outputs)
        {
            if (data is not MemoryStream ms || !ms.TryGetBuffer(out ArraySegment<byte> seg) || seg.Array is not { } array || ms.Position != 0) return null;
            (byte[] Buffer, int Offset, int Count, string Id) known = seen.FirstOrDefault(
                s => ReferenceEquals(s.Buffer, array) && s.Offset == seg.Offset && s.Count == seg.Count);
            if (known.Id is null)
            {
                ReadOnlyMemory<byte> bytes = new(array, seg.Offset, seg.Count);
                known = (array, seg.Offset, seg.Count, IdOf(bytes.Span));
                seen.Add(known);
                buffers[known.Id] = bytes;
            }

            refs.Add(new TakeDataRef(role, known.Id));
        }

        return new PreparedTake(attempt, planId, TakeIdOf(planId, refs), refs, buffers, CanonicalMeta(metaJson), Now());
    }

    /// <summary>
    /// The part of a commit that writes (plan D step 6, on the writer or at once): every data file, then the take rows in one transaction, then the take file.
    /// No removal takes a data file of it before its rows are in (<see cref="DataHolds"/>).
    /// </summary>
    /// <param name="take">The prepared take.</param>
    /// <param name="store">How the data is stored.</param>
    /// <param name="into">The extra take folder its data goes to (<see cref="ChooseRoot"/>), or null for the project's own.</param>
    /// <param name="cancellationToken">Stops the write.</param>
    internal async ValueTask<TakeRecord> PersistAsync(PreparedTake take, TakeStore store, string? into, CancellationToken cancellationToken)
    {
        EnsureWritable();
        using DataHolds.Commit commit = new(pendingKey, locks, LockWaitMs);
        foreach ((string id, ReadOnlyMemory<byte> bytes) in take.Buffers)
        {
            await PutBufferAsync(bytes, store, commit, cancellationToken, id, into).ConfigureAwait(false);
        }

        await WriteTakeAsync(take.Attempt, take.PlanId, take.TakeId, take.Refs, take.Meta, take.Created, cancellationToken).ConfigureAwait(false);
        return StoredTake(take.TakeId);
    }

    /// <summary>Adds a prepared take to the pending-takes table, so every reader in the process finds it before it is written.</summary>
    internal void HoldPending(PreparedTake take) => PendingTakes.Add(pendingKey, take);

    /// <summary>Takes a prepared take out of the pending-takes table (after its rows are in, or when it is dropped).</summary>
    internal void ReleasePending(PreparedTake take) => PendingTakes.Remove(pendingKey, take);

    /// <summary>Gets how many takes of this takebank wait for the writer.</summary>
    internal int PendingCount => PendingTakes.Count(pendingKey);

    private static string IdOf(ReadOnlySpan<byte> data) => "sha256:" + Convert.ToHexStringLower(SHA256.HashData(data));

    private async ValueTask<TakeRecord> CommitDataAsync(Guid attempt, string planId, IReadOnlyList<(string Role, Stream Data)> outputs, string metaJson, TakeStore store,
        CancellationToken cancellationToken)
    {
        using DataHolds.Commit commit = new(pendingKey, locks, LockWaitMs);
        List<TakeDataRef> refs = [];
        List<(byte[] Buffer, int Offset, int Count, string Id)> stored = [];
        foreach ((string role, Stream data) in outputs)
        {
            // Aliased roles (the same buffer under several names) are written and hashed once.
            if (data is MemoryStream ms && ms.TryGetBuffer(out ArraySegment<byte> seg) && seg.Array is { } array && ms.Position == 0)
            {
                (byte[] Buffer, int Offset, int Count, string Id) known = stored.FirstOrDefault(
                    s => ReferenceEquals(s.Buffer, array) && s.Offset == seg.Offset && s.Count == seg.Count);
                if (known.Id is not null)
                {
                    refs.Add(new TakeDataRef(role, known.Id));
                    continue;
                }

                // the buffer is hashed and written once, packed directly when storage is compressed (issue 297)
                ReadOnlyMemory<byte> bytes = new(array, seg.Offset, seg.Count);
                string id = await PutBufferAsync(bytes, store, commit, cancellationToken, into: ChooseRoot()).ConfigureAwait(false);
                stored.Add((array, seg.Offset, seg.Count, id));
                refs.Add(new TakeDataRef(role, id));
                continue;
            }

            refs.Add(new TakeDataRef(role, await PutDataAsync(data, store, commit, cancellationToken).ConfigureAwait(false)));
        }

        string meta = CanonicalMeta(metaJson);
        string takeId = TakeIdOf(planId, refs);
        await WriteTakeAsync(attempt, planId, takeId, refs, meta, Now(), cancellationToken).ConfigureAwait(false);
        return GetTake(takeId);
    }

    /// <summary>Writes the rows of a take (its data rows are in already) and completes its attempt in one transaction, then its take file.</summary>
    private async ValueTask WriteTakeAsync(Guid attempt, string planId, string takeId, IReadOnlyList<TakeDataRef> refs, string meta, string now,
        CancellationToken cancellationToken)
    {
        Run(c =>
        {
            using SqliteTransaction tx = c.BeginTransaction();
            Exec(c, tx, "INSERT OR IGNORE INTO takes (take_id, plan_id, created_at, meta_json) VALUES ($t, $p, $at, $m)", ("$t", takeId), ("$p", planId), ("$at", now), ("$m", meta));
            // a take id is the hash of its plan and its data: one that is made again after a clean-up is the same row, and is there again
            Exec(c, tx, "UPDATE takes SET tombstoned = 0, tombstone_reason = NULL, tombstone_at = NULL WHERE take_id = $t", ("$t", takeId));
            foreach (TakeDataRef r in refs)
            {
                Exec(c, tx, "INSERT OR IGNORE INTO take_data (take_id, role, data_id) VALUES ($t, $r, $d)", ("$t", takeId), ("$r", r.Role), ("$d", r.DataId));
            }

            Exec(c, tx, "UPDATE attempts SET outcome = 'completed', take_id = $t WHERE attempt_id = $a", ("$t", takeId), ("$a", attempt.ToString("D")));
            tx.Commit();
        });

        string takeFile = Ample("takes", takeId["sha256:".Length..][..2], takeId["sha256:".Length..] + ".take.json");
        if (!fs.FileExists(takeFile))
        {
            fs.CreateDirectory(Path.GetDirectoryName(takeFile)!);
            string json = JsonSerializer.Serialize(new { takeId, planId, created = now, data = refs.Select(r => new { role = r.Role, dataId = r.DataId }), meta = JsonDocument.Parse(meta).RootElement });
            await AtomicFile.WriteTextAsync(fs, takeFile, json + "\n", cancellationToken).ConfigureAwait(false);
        }
    }

    internal void Finish(Guid attempt, string outcome, string reason) => Run(c => Exec(c, null, "UPDATE attempts SET outcome = $o, reason = $r WHERE attempt_id = $a AND outcome = 'started'", ("$o", outcome), ("$r", reason), ("$a", attempt.ToString("D"))));

    private static string TakeIdOf(string planId, IEnumerable<TakeDataRef> refs)
    {
        string text = "take\n" + planId + "\n" + string.Join('\n', refs.OrderBy(r => r.Role, StringComparer.Ordinal).ThenBy(r => r.DataId, StringComparer.Ordinal).Select(r => r.Role + "=" + r.DataId));
        return "sha256:" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
    }

    private static string CanonicalMeta(string json)
    {
        using JsonDocument doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(json) ? "{}" : json);
        return doc.RootElement.GetRawText();
    }

    private static long Length(Stream s)
    {
        using (s)
        {
            return s.Length;
        }
    }

    private string Ample(params string[] parts) => Path.Combine([root, ProjectLayout.AmpleFolder, .. parts]);

    /// <summary>
    /// A new temp file for data on its way in, on the drive it is written to (<see cref="WritePath"/>): the move into place is then a rename, never a
    /// copy of every byte to another drive (plan D step 1, 2026-12-19). With a data path elsewhere it is <c>&lt;data path&gt;/tmp</c>.
    /// </summary>
    internal string TempFor(string? into = null)
    {
        string name = Guid.NewGuid().ToString("N") + AtomicFile.TempSuffix;
        if (into is not null)
        {
            fs.CreateDirectory(Path.Combine(into, "tmp"));
            return Path.Combine(into, "tmp", name);
        }

        string configured = StorageSettings.Load(root).DataPath ?? string.Empty;
        if (configured.Length == 0 || !fs.DirectoryExists(Path.GetFullPath(configured)))
        {
            return Ample("tmp", name);
        }

        string folder = Path.Combine(Path.GetFullPath(configured), "tmp");
        fs.CreateDirectory(folder);
        return Path.Combine(folder, name);
    }

    /// <summary>The folder new data goes to (its disk picks the writer, plan D step 7): the data path when it is set and reachable, else <c>.ample/data</c>.</summary>
    internal string WriteFolder()
    {
        string configured = StorageSettings.Load(root).DataPath ?? string.Empty;
        return configured.Length > 0 && Directory.Exists(Path.GetFullPath(configured)) ? Path.GetFullPath(configured) : Ample("data");
    }

    /// <summary>
    /// The take folder new data goes to (plan D step 8): of the project's own (<see cref="WriteFolder"/>) and the extra folders with room, the one whose
    /// disk has the fewest writes running or waiting; null for the project's own. A matter of speed only: the folder never enters an id.
    /// </summary>
    internal string? ChooseRoot()
    {
        IReadOnlyList<DataRoot> extras = StorageSettings.Load(root).ExtraRoots;
        if (extras.Count == 0) return null;
        string own = WriteFolder();
        global::Ample.Storage.Disks.TakeWriterPool pool = Writers;
        List<DataRoots.Candidate> candidates = [new(own, DataRoots.FreeBytes(own) is not { } f || f >= DataRoots.FreeFloorBytes, pool.Waiting(own))];
        foreach (DataRoot extra in extras)
        {
            if (DataRoots.HasRoom(extra)) candidates.Add(new(DataRoots.FolderOf(extra, root), true, pool.Waiting(extra.Path)));
        }

        string chosen = DataRoots.Pick(candidates);
        return ReferenceEquals(chosen, own) ? null : chosen;
    }

    /// <summary>Gets where new data is written: an extra take folder when one was chosen, else the data path of the project's storage options, else <c>.ample/data</c>.</summary>
    private string WritePath(string dataId, string? into)
    {
        string hex = HexOf(dataId);
        if (into is not null) return Path.Combine(into, hex[..2], hex);
        string configured = StorageSettings.Load(root).DataPath ?? string.Empty;
        if (configured.Length == 0)
        {
            return Ample("data", hex[..2], hex);
        }

        string full = Path.GetFullPath(configured);
        string drive = Path.GetPathRoot(full) ?? full;
        if (!Directory.Exists(drive) || (!Directory.Exists(full) && !Directory.Exists(Path.GetDirectoryName(full.TrimEnd(Path.DirectorySeparatorChar)) ?? drive)))
        {
            throw new AmpleException("AMP5603", $"The folder for the take data ({configured}) is not reachable. Connect the drive or change the data path (ample storage move); what is missing renders again.");
        }

        return Path.Combine(full, hex[..2], hex);
    }

    private static string HexOf(string dataId)
    {
        if (!IdPattern.IsMatch(dataId))
        {
            throw new AmpleException("AMP5223", $"'{dataId}' is not a data id (sha256: and 64 hex digits).");
        }

        return dataId["sha256:".Length..];
    }

    /// <summary>Gets where a blob is read from: the configured data path, or the project's own <c>.ample/data</c> while data has not been moved yet.</summary>
    private string DataPath(string dataId)
    {
        string hex = HexOf(dataId);
        StorageSettings settings = StorageSettings.Load(root);
        string configured = settings.DataPath ?? string.Empty;
        if (configured.Length > 0)
        {
            string moved = Path.Combine(Path.GetFullPath(configured), hex[..2], hex);
            if (fs.FileExists(moved))
            {
                return moved;
            }
        }

        // a move that did not finish left data in the folders it moved from (#2555)
        foreach (string from in settings.MovingFrom)
        {
            string left = Path.Combine(Path.GetFullPath(from), hex[..2], hex);
            if (fs.FileExists(left))
            {
                return left;
            }
        }

        // the extra take folders (plan D step 8); one that is not there is a miss
        foreach (DataRoot extra in settings.ExtraRoots)
        {
            string there = Path.Combine(DataRoots.FolderOf(extra, root), hex[..2], hex);
            if (fs.FileExists(there))
            {
                return there;
            }
        }

        string own = Ample("data", hex[..2], hex);
        return configured.Length > 0 && !fs.FileExists(own) ? Path.Combine(Path.GetFullPath(configured), hex[..2], hex) : own;
    }

    private string Now() => clock.UtcNow.UtcDateTime.ToString("O", CultureInfo.InvariantCulture);

    private void TryDelete(string path)
    {
        try
        {
            fs.DeleteFile(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A leftover temporary file is reported by the doctor.
        }
    }

    private static List<TakeDataRef> DataOf(SqliteConnection c, string takeId)
    {
        using SqliteCommand cmd = c.CreateCommand();
        cmd.CommandText = "SELECT role, data_id FROM take_data WHERE take_id = $id ORDER BY role, data_id";
        cmd.Parameters.AddWithValue("$id", takeId);
        using SqliteDataReader r = cmd.ExecuteReader();
        List<TakeDataRef> refs = [];
        while (r.Read())
        {
            refs.Add(new TakeDataRef(r.GetString(0), r.GetString(1)));
        }

        return refs;
    }

    private static TakeRecord ReadTake(SqliteConnection c, SqliteDataReader r)
    {
        string id = r.GetString(0);
        TakeRecord partial = new(id, r.GetString(1), DateTimeOffset.Parse(r.GetString(2), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind), [], r.GetString(3), r.GetInt64(4) != 0, r.IsDBNull(5) ? null : r.GetString(5));
        r.Close();
        return partial with { Data = DataOf(c, id) };
    }

    private T Run<T>(Func<SqliteConnection, T> action)
    {
        try
        {
            using SqliteConnection c = readOnly ? TakeDatabase.OpenReadOnly(databasePath) : TakeDatabase.Open(databasePath, scratch);
            return action(c);
        }
        catch (SqliteException ex)
        {
            if (AmpleException.FromTrigger(ex) is { } raised)
            {
                throw raised;
            }

            if (Explained(ex) is { } explained) throw explained;
            throw;
        }
    }

    /// <summary>
    /// A disk I/O error (10) or a full database (13) says no more than "disk I/O error": the same exception, with its extended code and the free
    /// space of the takebank's drive in the message, so a full disk can be told from a lock or a driver fault (plan/takebank step 2).
    /// </summary>
    /// <param name="ex">The error SQLite gave.</param>
    /// <returns>The explained error, or null for other errors.</returns>
    internal SqliteException? Explained(SqliteException ex)
    {
        if (ex.SqliteErrorCode is not (10 or 13)) return null;
        string free;
        try
        {
            free = (fs.GetFreeSpace(databasePath) / 1048576.0).ToString("0.#", CultureInfo.InvariantCulture) + " MB free";
        }
        catch (Exception e) when (e is IOException or ArgumentException or UnauthorizedAccessException)
        {
            free = "free space unknown";
        }

        string code = ex.SqliteExtendedErrorCode.ToString(CultureInfo.InvariantCulture);
        return new SqliteException($"{ex.Message} (SQLite extended code {code}; {free} on the drive of the takebank)", ex.SqliteErrorCode,
            ex.SqliteExtendedErrorCode);
    }

    private void EnsureWritable()
    {
        if (readOnly) throw new InvalidOperationException("This takebank was opened read-only.");
    }

    private void Run(Action<SqliteConnection> action) => Run<int>(c =>
    {
        action(c);
        return 0;
    });

    private static bool Exists(SqliteConnection c, string table, string column, string value) => Scalar(c, $"SELECT 1 FROM {table} WHERE {column} = $v", ("$v", value)) is not null;

    private static object? Scalar(SqliteConnection c, string sql, params (string Name, object? Value)[] parameters)
    {
        using SqliteCommand cmd = c.CreateCommand();
        cmd.CommandText = sql;
        foreach ((string name, object? value) in parameters)
        {
            cmd.Parameters.AddWithValue(name, value ?? DBNull.Value);
        }

        object? result = cmd.ExecuteScalar();
        return result is DBNull ? null : result;
    }

    private static int Exec(SqliteConnection c, SqliteTransaction? tx, string sql, params (string Name, object? Value)[] parameters)
    {
        using SqliteCommand cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = sql;
        foreach ((string name, object? value) in parameters)
        {
            cmd.Parameters.AddWithValue(name, value ?? DBNull.Value);
        }

        return cmd.ExecuteNonQuery();
    }

    // \z, not $: $ also matches before a last line break, so a text of "sha256:", 64 hex digits and a line break passed as an id
    [GeneratedRegex(@"^sha256:[0-9a-f]{64}\z", RegexOptions.None, matchTimeoutMilliseconds: 2000)]
    private static partial Regex HexId();
}

/// <summary>The right to make exactly one take for a stored plan. Obtained from <see cref="Takebank.BeginAsync"/>; finishing it (commit, fail or cancel) is one-shot.</summary>
public sealed class TakeTicket
{
    private readonly Takebank bank;
    private bool finished;
    private bool commitFailed;

    internal TakeTicket(Takebank bank, Guid attemptId, string planId)
    {
        this.bank = bank;
        AttemptId = attemptId;
        PlanId = planId;
    }

    /// <summary>Gets the attempt id.</summary>
    public Guid AttemptId { get; }

    /// <summary>Gets the id of the stored plan.</summary>
    public string PlanId { get; }

    /// <summary>Stores the outputs and creates the take. The only way to create a take.</summary>
    /// <param name="outputs">Role and content of each output (for example <c>audio</c>).</param>
    /// <param name="metaJson">Free metadata as JSON text.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    public ValueTask<TakeRecord> CommitAsync(IReadOnlyList<(string Role, Stream Data)> outputs, string metaJson = "{}", CancellationToken cancellationToken = default) =>
        CommitAsync(outputs, metaJson, TakeStore.AsConfigured, cancellationToken);

    /// <summary>Stores the outputs and creates the take, the data as the store says (<see cref="TakeStore"/>).</summary>
    /// <param name="outputs">Role and content of each output.</param>
    /// <param name="metaJson">Free metadata as JSON text.</param>
    /// <param name="store">Whether the data is packed now as the storage options say, or written plain for now.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    public async ValueTask<TakeRecord> CommitAsync(IReadOnlyList<(string Role, Stream Data)> outputs, string metaJson, TakeStore store, CancellationToken cancellationToken)
    {
        Claim();
        try
        {
            return await bank.CommitAsync(AttemptId, PlanId, outputs, metaJson, store, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (Failed(ex) is { } said)
        {
            throw said;
        }
    }

    /// <summary>Creates the take as a copy of a take of another takebank with the same plan: the data is copied as it is stored there, and not packed again.</summary>
    /// <param name="source">The takebank that has the take.</param>
    /// <param name="take">The take there.</param>
    /// <param name="store">How the data is stored; only whether it is flushed counts here.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <returns>The take, or null when the data there is damaged or gone; the attempt is closed then.</returns>
    public async ValueTask<TakeRecord?> CommitCopyAsync(Takebank source, TakeRecord take, TakeStore store, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(take);
        Claim();
        try
        {
            TakeRecord? made = await bank.CommitCopyAsync(AttemptId, PlanId, source, take, store, cancellationToken).ConfigureAwait(false);
            if (made is null) bank.Finish(AttemptId, "cancelled", "the data of the take to copy is damaged or gone");
            return made;
        }
        catch (Exception ex) when (Failed(ex) is { } said)
        {
            throw said;
        }
    }

    /// <summary>
    /// Commits behind the caller (plan D step 6): the outputs are hashed here and the take id is known at once; the bytes stay in memory, where every reader of
    /// the process finds them (<see cref="Takebank.OpenData"/>, <see cref="Takebank.GetTake"/>), until the writer has written them and the rows. A write that
    /// has not started when the token is cancelled is dropped (the attempt is cancelled); one that has started finishes.
    /// </summary>
    /// <param name="outputs">Role and content of each output: buffers in memory (a <see cref="MemoryStream"/> that exposes its buffer, at position 0).</param>
    /// <param name="metaJson">Free metadata as JSON text.</param>
    /// <param name="store">How the data is stored.</param>
    /// <param name="beforeWrite">A seam for tests: awaited before the write takes its turn; null for none.</param>
    /// <param name="cancellationToken">Drops the write while it waits.</param>
    /// <returns>
    /// The take id and the write, or null when an output is not a buffer
    /// (then <see cref="CommitAsync(IReadOnlyList{ValueTuple{string, Stream}}, string, TakeStore, CancellationToken)"/>).
    /// </returns>
    public PendingCommit? CommitBehind(IReadOnlyList<(string Role, Stream Data)> outputs, string metaJson, TakeStore store, Func<Task>? beforeWrite,
        CancellationToken cancellationToken)
    {
        if (bank.Prepare(AttemptId, PlanId, outputs, metaJson) is not { } prepared) return null;
        Claim();
        bank.HoldPending(prepared);
        PendingCommit pending = new(prepared.TakeId);
        pending.Written = Task.Run(async () =>
        {
            try
            {
                if (beforeWrite is not null) await beforeWrite().ConfigureAwait(false);
                string? into = bank.ChooseRoot();
                return await bank.Writers.RunAsync(into ?? bank.WriteFolder(), async () =>
                {
                    long start = System.Diagnostics.Stopwatch.GetTimestamp();
                    TakeRecord written = await bank.PersistAsync(prepared, store, into, CancellationToken.None).ConfigureAwait(false);
                    pending.WriteSeconds = System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalSeconds;
                    return written;
                }, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (Failed(ex) is { } said)
            {
                throw said;
            }
            finally
            {
                bank.ReleasePending(prepared);
            }
        }, CancellationToken.None);
        return pending;
    }

    /// <summary>Records a commit that did not complete on its attempt, and gives the exception to throw: a known one for a full disk or a folder it may not write.</summary>
    private AmpleException? Failed(Exception ex)
    {
        commitFailed = true;
        // a stop during the commit is a cancelled attempt, as a stop during the render is; commitFailed keeps the build's own Cancel/Fail call after it a no-op
        if (ex is OperationCanceledException) bank.Finish(AttemptId, "cancelled", "the commit was cancelled");
        else bank.Finish(AttemptId, "failed", "the commit did not complete");

        // a full disk or an unwritable folder says so (AMP5600, AMP5601) instead of a bare IO error
        if (ex is IOException io && !(ex is FileNotFoundException))
        {
            const int DiskFull = 0x70, HandleDiskFull = 0x27;
            int code = io.HResult & 0xFFFF;
            return new AmpleException(code is DiskFull or HandleDiskFull ? "AMP5600" : "AMP5601", code is DiskFull or HandleDiskFull
                ? "There is not enough free space on the drive of the takebank to store this take. Free space or clean up takes (Storage panel)."
                : "The take could not be stored: " + io.Message, io);
        }

        if (ex is UnauthorizedAccessException denied)
        {
            return new AmpleException("AMP5601", "The take could not be stored: " + denied.Message, denied);
        }

        return null;   // as it is
    }

    /// <summary>Records that the render failed. The plan stays, with the reason.</summary>
    public ValueTask FailAsync(string reason)
    {
        if (commitFailed)
        {
            // the commit already recorded the failure; do not hide the real error behind "ticket already used"
            return ValueTask.CompletedTask;
        }

        Claim();
        bank.Finish(AttemptId, "failed", reason);
        return ValueTask.CompletedTask;
    }

    /// <summary>Records that the render was cancelled. The plan stays, with the reason.</summary>
    public ValueTask CancelAsync(string reason)
    {
        if (commitFailed)
        {
            return ValueTask.CompletedTask;
        }

        Claim();
        bank.Finish(AttemptId, "cancelled", reason);
        return ValueTask.CompletedTask;
    }

    private void Claim()
    {
        if (finished)
        {
            throw new InvalidOperationException("This take ticket was already used.");
        }

        finished = true;
    }
}

/// <summary>A take that is committed behind its caller (<see cref="TakeTicket.CommitBehind"/>): its id at once, its write later.</summary>
/// <param name="TakeId">The take id.</param>
public sealed record PendingCommit(string TakeId)
{
    // no failed task as a start value: nobody waits for the one that is replaced, so each write left an "unobserved task" in the error log
    private Task<TakeRecord>? written;

    /// <summary>Gets the write: the stored take, or the error that kept it from being stored (the attempt says so too).</summary>
    public Task<TakeRecord> Written
    {
        get => written ?? throw new InvalidOperationException("not started");
        internal set => written = value;
    }

    /// <summary>Gets the seconds the writer spent on this take (its wait for its turn not included); 0 until it is written.</summary>
    public double WriteSeconds { get; internal set; }
}

/// <summary>How a commit stores the data of a take.</summary>
public enum TakeStore
{
    /// <summary>As the storage options say: a WAV is packed when intermediates are compressed.</summary>
    AsConfigured,

    /// <summary>
    /// Plain for now: a build writes its takes as they are (packing a take costs more than rendering many of them, plan D) and packs them afterwards,
    /// off the build (<see cref="Takebank.CompressTakes"/>), or never for a store that is thrown away.
    /// </summary>
    PlainForNow,

    /// <summary>Plain and not flushed to the device: for a store that is deleted after the run (a CLI build without --cache). A crash may leave a take whose file is short.</summary>
    ThrowAway,
}
