using Microsoft.Data.Sqlite;

namespace Ample.Storage.Takes;

/// <summary>One exact Pulse segment kept in the take bank: which blob holds it and how many channels it has.</summary>
/// <param name="DataId">The data id (content address) of the blob.</param>
/// <param name="Channels">The channel count the blob was written with.</param>
public sealed record SegmentBlob(string DataId, int Channels);

/// <summary>What a put of a segment blob did.</summary>
/// <param name="DataId">The data id of the blob.</param>
/// <param name="NewBlob">True when the blob was not in the bank yet (false: deduplicated by content).</param>
public sealed record SegmentPut(string DataId, bool NewBlob);

/// <summary>What a trim of the segment blobs freed.</summary>
/// <param name="Rows">The segment rows that were dropped.</param>
/// <param name="Blobs">The blob files that were deleted (a blob that another segment or a take still uses stays).</param>
/// <param name="Bytes">The bytes those files took on disk.</param>
public sealed record SegmentTrim(int Rows, int Blobs, long Bytes);

public sealed partial class Takebank
{
    // one writer at a time for the segment rows and the files they own: a put that deduplicates onto a blob must not meet a trim that deletes it
    private readonly object segmentGate = new();

    // reads only note a use here; the numbers are written to the index (one transaction) just before an eviction decision, so a hit costs no commit
    private readonly Dictionary<(string Key, long Start, long End), long> segmentTouches = [];
    private long segmentTick;

    // the disk bytes of the segment blobs that no take uses; -1 until first needed, then kept up to date by puts and frees (RecountSegmentBytes scans again)
    private long segmentBytes = -1;

    /// <summary>How long a segment put waits for a removal of its data by another program (a seam for tests; a segment is a cache and does not wait long).</summary>
    internal int SegmentWaitMs { get; set; } = 500;

    /// <summary>
    /// Stores the bytes of an exact Pulse segment as a blob and records that the segment key and range own it. The owner row is what keeps the blob out of
    /// <see cref="FindOrphans"/> and out of every removal that only a clean-up of takes may do; <see cref="TrimSegments"/> and <see cref="ForgetSegments"/> are the only way to free it.
    /// </summary>
    /// <param name="key">The segment key (it scopes everything the audio depends on).</param>
    /// <param name="start">The first frame.</param>
    /// <param name="end">The frame after the last one.</param>
    /// <param name="channels">The channel count of the audio in the bytes.</param>
    /// <param name="data">The blob (a WAV, so the packing rules of the bank apply).</param>
    /// <returns>The data id and whether the blob was new.</returns>
    public SegmentPut PutSegment(string key, long start, long end, int channels, ReadOnlyMemory<byte> data)
    {
        EnsureWritable();
        ArgumentNullException.ThrowIfNull(key);

        // through the writers of its disk, before the takes that wait there (plan D step 7, Q7): live playback and a build share the disk
        string? into = ChooseRoot();
        return Writers.Run(into ?? WriteFolder(), () => PutSegmentNow(key, start, end, channels, data, into), live: true);
    }

    private SegmentPut PutSegmentNow(string key, long start, long end, int channels, ReadOnlyMemory<byte> data, string? into)
    {
        lock (segmentGate)
        {
            FlushSegmentTouches();   // a use noted before this put is older than it
            string id = "sha256:" + Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(data.Span));
            // until the segment row is in: a clean-up of takes does not know this gate. A segment is a cache: it does not wait long for a removal
            using DataHolds.Commit commit = new(pendingKey, locks, Math.Min(LockWaitMs, SegmentWaitMs));
            commit.Hold(id);   // before the look: a removal between the look and the hold made the put write a file that was counted as there
            bool existed = DataExists(id);
            ValueTask<string> put = PutBufferAsync(data, TakeStore.AsConfigured, commit, CancellationToken.None, into: into);
            string dataId = put.AsTask().GetAwaiter().GetResult();   // under the gate: a put is not a long-running async wait
            Run(c =>
            {
                using SqliteTransaction tx = c.BeginTransaction();
                Exec(c, tx, "INSERT OR REPLACE INTO segment_blobs (segment_key, start_frame, end_frame, data_id, channels, created_at, last_used) "
                    + "VALUES ($k, $s, $e, $d, $ch, $at, COALESCE((SELECT MAX(last_used) FROM segment_blobs), 0) + 1)",
                    ("$k", key), ("$s", start), ("$e", end), ("$d", dataId), ("$ch", channels), ("$at", Now()));
                tx.Commit();
            });
            if (!existed && segmentBytes >= 0 && !IsUsedByTake(dataId)) segmentBytes += DiskSizeOfData(dataId);
            return new SegmentPut(dataId, !existed);
        }
    }

    /// <summary>Finds the blob of a segment and marks it as used now (the order of eviction). Null when the segment is not in the bank.</summary>
    /// <param name="key">The segment key.</param>
    /// <param name="start">The first frame.</param>
    /// <param name="end">The frame after the last one.</param>
    /// <returns>The blob, or null.</returns>
    public SegmentBlob? FindSegment(string key, long start, long end)
    {
        ArgumentNullException.ThrowIfNull(key);
        SegmentBlob? found = Run(c =>
        {
            SegmentBlob? found = null;
            using (SqliteCommand cmd = c.CreateCommand())
            {
                cmd.CommandText = "SELECT data_id, channels FROM segment_blobs WHERE segment_key = $k AND start_frame = $s AND end_frame = $e";
                cmd.Parameters.AddWithValue("$k", key);
                cmd.Parameters.AddWithValue("$s", start);
                cmd.Parameters.AddWithValue("$e", end);
                using SqliteDataReader r = cmd.ExecuteReader();
                if (r.Read()) found = new SegmentBlob(r.GetString(0), (int)r.GetInt64(1));
            }

            return found;
        });
        if (found is not null && !readOnly)
        {
            lock (segmentTouches) segmentTouches[(key, start, end)] = ++segmentTick;
        }

        return found;
    }

    /// <summary>Gets the ranges of the segments of a key that overlap <c>[start, end)</c>, in order of start (the rows only; nothing is marked as used).</summary>
    /// <param name="key">The segment key.</param>
    /// <param name="start">The first frame.</param>
    /// <param name="end">The frame after the last one.</param>
    /// <returns>The (start, end) of each segment.</returns>
    public IReadOnlyList<(long Start, long End)> SegmentRanges(string key, long start, long end)
    {
        ArgumentNullException.ThrowIfNull(key);
        return Run(c =>
        {
            List<(long, long)> list = [];
            using SqliteCommand cmd = c.CreateCommand();
            cmd.CommandText = "SELECT start_frame, end_frame FROM segment_blobs WHERE segment_key = $k AND start_frame < $e AND end_frame > $s ORDER BY start_frame, end_frame";
            cmd.Parameters.AddWithValue("$k", key);
            cmd.Parameters.AddWithValue("$s", start);
            cmd.Parameters.AddWithValue("$e", end);
            using SqliteDataReader r = cmd.ExecuteReader();
            while (r.Read()) list.Add((r.GetInt64(0), r.GetInt64(1)));
            return (IReadOnlyList<(long, long)>)list;
        });
    }

    /// <summary>Gets whether a segment owns the blob (the take bank's own clean-ups must leave such a blob alone).</summary>
    /// <param name="dataId">The data id.</param>
    /// <returns>True when a segment row names it.</returns>
    public bool IsOwnedBySegment(string dataId) => Run(c => Scalar(c, "SELECT 1 FROM segment_blobs WHERE data_id = $id LIMIT 1", ("$id", dataId)) is not null);

    /// <summary>Gets the disk bytes of the segment blobs that no take uses (what the segment cache costs; a blob shared with a take is the take's).</summary>
    /// <returns>The bytes, counting each blob once.</returns>
    public long SegmentBytesOnDisk()
    {
        lock (segmentGate) return segmentBytes >= 0 ? segmentBytes : RecountSegmentBytes();
    }

    /// <summary>Counts the disk bytes of the segment blobs again from the files (the running figure ignores a blob that a take started to use later).</summary>
    /// <returns>The bytes, counting each blob once.</returns>
    public long RecountSegmentBytes()
    {
        lock (segmentGate) return segmentBytes = OwnedBlobs(true).Sum(DiskSizeOfData);
    }

    /// <summary>Gets how many segment rows there are.</summary>
    /// <returns>The row count.</returns>
    public int SegmentCount() => Run(c => (int)(long)(Scalar(c, "SELECT COUNT(*) FROM segment_blobs") ?? 0L));

    /// <summary>
    /// Drops the owner row of one segment (a blob that failed its check, or an invalidated segment). The blob file goes with it when nothing else owns it and, for a damaged
    /// blob, also when a take names it, because a put of the same content would otherwise find the damaged file and keep it.
    /// </summary>
    /// <param name="key">The segment key.</param>
    /// <param name="start">The first frame.</param>
    /// <param name="end">The frame after the last one.</param>
    /// <param name="damaged">True when the blob failed its check.</param>
    /// <returns>The bytes freed on disk.</returns>
    public long ForgetSegment(string key, long start, long end, bool damaged = false)
    {
        EnsureWritable();
        lock (segmentGate)
        {
            string? id = Run(c => Scalar(c, "SELECT data_id FROM segment_blobs WHERE segment_key = $k AND start_frame = $s AND end_frame = $e", ("$k", key), ("$s", start), ("$e", end)) as string);
            if (id is null) return 0;
            Run(c => Exec(c, null, "DELETE FROM segment_blobs WHERE segment_key = $k AND start_frame = $s AND end_frame = $e", ("$k", key), ("$s", start), ("$e", end)));
            return FreeIfUnowned(id, damaged).Freed;
        }
    }

    /// <summary>Drops every segment of a key.</summary>
    /// <param name="key">The segment key.</param>
    /// <returns>What was freed.</returns>
    public SegmentTrim ForgetSegments(string key)
    {
        EnsureWritable();
        lock (segmentGate)
        {
            List<string> ids = Run(c => Strings(c, "SELECT data_id FROM segment_blobs WHERE segment_key = $k", ("$k", key)));
            Run(c => Exec(c, null, "DELETE FROM segment_blobs WHERE segment_key = $k", ("$k", key)));
            return Freed(ids);
        }
    }

    /// <summary>Evicts the least recently used segments until the blobs that only segments own take at most <paramref name="budgetBytes"/> on disk.</summary>
    /// <param name="budgetBytes">The disk budget.</param>
    /// <returns>What was dropped.</returns>
    public SegmentTrim TrimSegments(long budgetBytes)
    {
        EnsureWritable();
        lock (segmentGate)
        {
            int rows = 0, blobs = 0;
            long bytes = 0;
            long total = SegmentBytesOnDisk();
            if (total <= budgetBytes) return new SegmentTrim(0, 0, 0);
            FlushSegmentTouches();
            while (total > budgetBytes)
            {
                (string key, long start, long end, string id)? victim = Run(c =>
                {
                    using SqliteCommand cmd = c.CreateCommand();
                    cmd.CommandText = "SELECT segment_key, start_frame, end_frame, data_id FROM segment_blobs ORDER BY last_used, segment_key, start_frame LIMIT 1";
                    using SqliteDataReader r = cmd.ExecuteReader();
                    return r.Read() ? (r.GetString(0), r.GetInt64(1), r.GetInt64(2), r.GetString(3)) : ((string, long, long, string)?)null;
                });
                if (victim is null) break;
                Run(c => Exec(c, null, "DELETE FROM segment_blobs WHERE segment_key = $k AND start_frame = $s AND end_frame = $e",
                    ("$k", victim.Value.key), ("$s", victim.Value.start), ("$e", victim.Value.end)));
                rows++;
                (long left, long freed) = FreeIfUnowned(victim.Value.id, false);
                total -= left;
                if (freed > 0)
                {
                    blobs++;
                    bytes += freed;
                }
            }

            return new SegmentTrim(rows, blobs, bytes);
        }
    }

    // called under the gate: the uses noted since the last flush become last_used numbers, in the order they happened
    private void FlushSegmentTouches()
    {
        (string Key, long Start, long End, long Tick)[] touches;
        lock (segmentTouches)
        {
            touches = [.. segmentTouches.Select(t => (t.Key.Key, t.Key.Start, t.Key.End, t.Value)).OrderBy(t => t.Value)];
            segmentTouches.Clear();
        }

        if (touches.Length == 0) return;
        Run(c =>
        {
            using SqliteTransaction tx = c.BeginTransaction();
            long baseTick = (long)(Scalar(c, "SELECT COALESCE(MAX(last_used), 0) FROM segment_blobs") ?? 0L);
            foreach ((string key, long start, long end, _) in touches)
            {
                Exec(c, tx, "UPDATE segment_blobs SET last_used = $t WHERE segment_key = $k AND start_frame = $s AND end_frame = $e", ("$t", ++baseTick), ("$k", key), ("$s", start), ("$e", end));
            }

            tx.Commit();
        });
    }

    private SegmentTrim Freed(IEnumerable<string> ids)
    {
        int blobs = 0;
        long bytes = 0;
        foreach (string id in ids.Distinct(StringComparer.Ordinal))
        {
            long freed = FreeIfUnowned(id, false).Freed;
            if (freed > 0)
            {
                blobs++;
                bytes += freed;
            }
        }

        return new SegmentTrim(ids.Count(), blobs, bytes);
    }

    // called under the gate after the owner row is gone: the file is deleted only when no other segment and no take uses it (a damaged one also when a take names it).
    // Left: the bytes the segments no longer own; Freed: those of a file that went. One that a commit counts on now is that take's, or an orphan for a later clean-up.
    private (long Left, long Freed) FreeIfUnowned(string dataId, bool damaged)
    {
        if (IsOwnedBySegment(dataId)) return (0, 0);
        bool counted = !IsUsedByTake(dataId);
        if (!counted && !damaged) return (0, 0);
        long size = DiskSizeOfData(dataId);
        if (size == 0 && !DataExists(dataId)) return (0, 0);
        if (counted && segmentBytes >= 0) segmentBytes = Math.Max(0, segmentBytes - size);
        // the cache does not wait for the history: a file it cannot free now is an orphan for a later clean-up
        Removal done = Run(c => Remove(c, dataId, damaged ? DataUse.None : DataUse.AnyTake, null, historyWaitMs: 0));
        return (counted ? size : 0, done == Removal.Removed ? size : 0);
    }

    private List<string> OwnedBlobs(bool withoutTakes) => Run(c => Strings(c, withoutTakes
        ? "SELECT DISTINCT s.data_id FROM segment_blobs s WHERE NOT EXISTS (SELECT 1 FROM take_data t WHERE t.data_id = s.data_id)"
        : "SELECT DISTINCT data_id FROM segment_blobs"));

    private static List<string> Strings(SqliteConnection c, string sql, params (string Name, object? Value)[] parameters)
    {
        using SqliteCommand cmd = c.CreateCommand();
        cmd.CommandText = sql;
        foreach ((string name, object? value) in parameters) cmd.Parameters.AddWithValue(name, value ?? DBNull.Value);
        using SqliteDataReader r = cmd.ExecuteReader();
        List<string> list = [];
        while (r.Read()) list.Add(r.GetString(0));
        return list;
    }
}
