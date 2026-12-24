using System.Buffers.Binary;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace Ample.Engine.Segments;

/// <summary>The counters of the persistent checkpoint store (plan/pulse/segments-on-demand.md, T1b with Build: the walk persisted to disk).</summary>
public sealed record CheckpointDiskStats
{
    /// <summary>Gets the states read back from disk and verified (their hash is the name they were asked for).</summary>
    public long StateHits { get; init; }

    /// <summary>Gets the states asked for that no file held.</summary>
    public long StateMisses { get; init; }

    /// <summary>Gets the state files written.</summary>
    public long StateWrites { get; init; }

    /// <summary>Gets the bytes of the state files written (on disk, compressed).</summary>
    public long StateBytesWritten { get; init; }

    /// <summary>Gets the files that were damaged, truncated, of another version or of another hash: refused and removed.</summary>
    public long Corrupt { get; init; }

    /// <summary>Gets the transitions found on disk and used.</summary>
    public long TransitionHits { get; init; }

    /// <summary>Gets the transitions written to disk.</summary>
    public long TransitionWrites { get; init; }

    /// <summary>Gets the files removed to stay under the budget.</summary>
    public long Evicted { get; init; }

    /// <summary>Gets the writes that failed (the planner went on from memory).</summary>
    public long WriteFailures { get; init; }

    /// <summary>Gets the time spent reading transition files from disk (whole files, checked and parsed).</summary>
    public TimeSpan GroupLoadTime { get; init; }

    /// <summary>Gets the time spent in transition lookups, the file reads included.</summary>
    public TimeSpan LookupTime { get; init; }

    /// <summary>Gets the time spent reading, checking and decoding state files.</summary>
    public TimeSpan StateLoadTime { get; init; }

    /// <summary>Gets the transition files read.</summary>
    public long GroupsLoaded { get; init; }
}

/// <summary>
/// The persistent form of the state ledger: the transitions (a block's state hash after a bar, by what the bar was made from) and the saved states at the checkpoint bars, in a folder of
/// the project's private cache. Everything is content-addressed and nothing is trusted on read. A state file is named by the hash of the state it holds (32 hex digits), so it can be used
/// only for a chain that wants exactly that state, and its header, sizes and checksum are checked before the bytes are looked at (format 1: magic, version, flags, raw size, stored size,
/// the Brotli-packed longs, SHA-256 of all of it); a transition file holds the records of one block fingerprint in one scope (the scope is what the engine, the rate and the tempo make of
/// every state) and ends in the same checksum. A file that fails any check is removed and counted, and the planner makes the bar again. The names are made only from hashes (checked
/// against <c>[0-9A-F]{32}</c>), never from song text; files are made with user-only modes through a temporary name and a rename; a link in the folder is refused. The disk bytes are bounded
/// by <c>budgetBytes</c>: when a write goes over, the files least recently used go first. One process writes at a time per object; two processes on one folder only ever add valid files.
/// </summary>
internal sealed class CheckpointDisk
{
    internal const int FormatVersion = 1;
    internal const int MaxTransitionsPerFile = 8192;
    internal const long MaxStateBytes = 1L << 30;

    private static readonly byte[] StateMagic = "AMPCKPT1"u8.ToArray();
    private static readonly byte[] TransitionMagic = "AMPTRN01"u8.ToArray();
    private static readonly Regex Name = new("^[0-9A-F]{32}\\z", RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private readonly string states, transitions;
    private readonly long budgetBytes;
    private readonly object gate = new();   // guards: groups, the byte count and the counters; never held while a payload is read or written
    private readonly Dictionary<string, Group> groups = new(StringComparer.Ordinal);
    private long bytes = -1;   // the bytes in the folders; -1 until first needed
    private long stateTicks, groupTicks, lookupTicks, groupsLoaded;
    private long stateHits, stateMisses, stateWrites, stateBytesWritten, corrupt, transitionHits, transitionWrites, evicted, writeFailures;

    /// <summary>Initializes a new instance of the <see cref="CheckpointDisk"/> class.</summary>
    /// <param name="root">The folder of the store (the host's choice, for a project its private cache folder), never a path from a song.</param>
    /// <param name="budgetBytes">The most bytes the store may take on disk.</param>
    public CheckpointDisk(string root, long budgetBytes)
    {
        ArgumentException.ThrowIfNullOrEmpty(root);
        ArgumentOutOfRangeException.ThrowIfNegative(budgetBytes);
        Root = Path.GetFullPath(root);
        states = Path.Combine(Root, "state");
        transitions = Path.Combine(Root, "trn");
        this.budgetBytes = budgetBytes;
    }

    /// <summary>Gets the folder of the store.</summary>
    public string Root { get; }

    /// <summary>Gets the folder a project's checkpoints live in (its private cache folder).</summary>
    /// <param name="projectRoot">The project folder.</param>
    /// <returns>The folder.</returns>
    public static string FolderOf(string projectRoot) => Path.Combine(projectRoot, ".ample", "pulse-state");

    /// <summary>Gets the counters.</summary>
    /// <returns>A snapshot.</returns>
    public CheckpointDiskStats Stats()
    {
        lock (gate)
        {
            return new CheckpointDiskStats
            {
                StateHits = stateHits,
                StateMisses = stateMisses,
                StateWrites = stateWrites,
                StateBytesWritten = stateBytesWritten,
                Corrupt = corrupt,
                TransitionHits = transitionHits,
                TransitionWrites = transitionWrites,
                Evicted = evicted,
                WriteFailures = writeFailures,
                GroupLoadTime = TimeSpan.FromSeconds((double)groupTicks / System.Diagnostics.Stopwatch.Frequency),
                LookupTime = TimeSpan.FromSeconds((double)lookupTicks / System.Diagnostics.Stopwatch.Frequency),
                GroupsLoaded = groupsLoaded,
                StateLoadTime = TimeSpan.FromSeconds((double)stateTicks / System.Diagnostics.Stopwatch.Frequency),
            };
        }
    }

    /// <summary>Gets the bytes the store takes on disk now.</summary>
    /// <returns>The bytes.</returns>
    public long BytesOnDisk()
    {
        lock (gate) return Measure();
    }

    /// <summary>Finds the state hash a transition led to, when an earlier run wrote it.</summary>
    /// <param name="scope">What every state of the planner depends on besides the block (hash, 32 hex digits).</param>
    /// <param name="fingerprint">The block's fingerprint (32 hex digits).</param>
    /// <param name="transition">The transition text.</param>
    /// <returns>The hash of the state after the bar, or null.</returns>
    public string? TryTransition(string scope, string fingerprint, string transition)
    {
        if (!Valid(scope) || !Valid(fingerprint)) return null;
        long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        lock (gate)
        {
            Group group = GroupOf(scope, fingerprint);
            string key = KeyOf(transition);
            bool found = group.Records.TryGetValue(key, out string? next);
            lookupTicks += System.Diagnostics.Stopwatch.GetTimestamp() - t0;
            if (!found) return null;
            transitionHits++;
            return next;
        }
    }

    /// <summary>Notes a transition; it reaches the disk with the next <see cref="Flush()"/> or checkpoint of its block.</summary>
    /// <param name="scope">The scope.</param>
    /// <param name="fingerprint">The block's fingerprint.</param>
    /// <param name="transition">The transition text.</param>
    /// <param name="next">The hash of the state after the bar.</param>
    public void RecordTransition(string scope, string fingerprint, string transition, string next)
    {
        if (!Valid(scope) || !Valid(fingerprint) || !Valid(next)) return;
        lock (gate)
        {
            Group group = GroupOf(scope, fingerprint);
            string key = KeyOf(transition);
            if (group.Records.TryGetValue(key, out string? known) && known == next) return;
            group.Records[key] = next;
            group.Order.Enqueue(key);
            group.Dirty = true;
        }
    }

    /// <summary>Writes every transition that is not on disk yet.</summary>
    public void Flush()
    {
        List<KeyValuePair<string, Group>> dirty;
        lock (gate) dirty = [.. groups.Where(g => g.Value.Dirty)];
        foreach (KeyValuePair<string, Group> g in dirty) WriteGroup(g.Key, g.Value);
    }

    /// <summary>Writes the transitions of one block that are not on disk yet.</summary>
    /// <param name="scope">The scope.</param>
    /// <param name="fingerprint">The block's fingerprint.</param>
    public void Flush(string scope, string fingerprint)
    {
        if (!Valid(scope) || !Valid(fingerprint)) return;
        string id = scope + "-" + fingerprint;
        Group? group;
        lock (gate) groups.TryGetValue(id, out group);
        if (group is { Dirty: true }) WriteGroup(id, group);
    }

    /// <summary>Forgets what is on disk for one block (its transitions did not hold): the file is removed and the records in memory dropped.</summary>
    /// <param name="scope">The scope.</param>
    /// <param name="fingerprint">The block's fingerprint.</param>
    public void Forget(string scope, string fingerprint)
    {
        if (!Valid(scope) || !Valid(fingerprint)) return;
        string id = scope + "-" + fingerprint;
        lock (gate) groups.Remove(id);
        Refuse(GroupPath(id));
    }

    /// <summary>Reads the state a hash names. It is returned only when the file is whole and the state hashes to the name.</summary>
    /// <param name="hash">The hash of the state (<see cref="StateLedger.HashOf"/>).</param>
    /// <param name="state">The state.</param>
    /// <returns>True when a good file was read.</returns>
    public bool TryLoadState(string hash, out long[] state)
    {
        state = [];
        if (!Valid(hash)) return false;
        long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        try
        {
            return TryLoadStateCore(hash, out state);
        }
        finally
        {
            lock (gate) stateTicks += System.Diagnostics.Stopwatch.GetTimestamp() - t0;
        }
    }

    private bool TryLoadStateCore(string hash, out long[] state)
    {
        state = [];
        string path = StatePath(hash);
        byte[]? file;
        try
        {
            FileInfo info = new(path);
            if (!info.Exists)
            {
                lock (gate) stateMisses++;
                return false;
            }

            if (info.LinkTarget is not null || info.Length > MaxStateBytes) return Refuse(path);
            file = File.ReadAllBytes(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            lock (gate) stateMisses++;
            return false;
        }

        long[]? read = DecodeState(file);
        if (read is null || StateLedger.HashOf(read) != hash) return Refuse(path);
        try
        {
            File.SetLastWriteTimeUtc(path, DateTime.UtcNow);   // the order of eviction
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // a file that cannot be touched is still a good file
        }

        lock (gate) stateHits++;
        state = read;
        return true;
    }

    /// <summary>Tells whether a good-looking file for a state is on disk (its name and size only; a read checks the rest).</summary>
    /// <param name="hash">The hash of the state.</param>
    /// <returns>True when a file of that name exists.</returns>
    public bool HasState(string hash) => Valid(hash) && File.Exists(StatePath(hash));

    /// <summary>Writes a state under the hash it has (nothing is written when it is on disk already), then the transitions of its block.</summary>
    /// <param name="hash">The hash of the state.</param>
    /// <param name="state">The state.</param>
    public void StoreState(string hash, long[] state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (!Valid(hash) || 8L * state.Length > MaxStateBytes) return;
        string path = StatePath(hash);
        if (File.Exists(path)) return;
        byte[] file = EncodeState(state);
        if (file.Length > budgetBytes) return;
        if (!Write(path, file))
        {
            // the name is the content: when it is there now, another worker wrote the same state meanwhile and nothing was lost
            if (!File.Exists(path)) lock (gate) writeFailures++;
            return;
        }

        long total;
        lock (gate)
        {
            stateWrites++;
            stateBytesWritten += file.Length;
            total = bytes < 0 ? -1 : bytes += file.Length;
        }

        if (total < 0 || total > budgetBytes) Trim();
    }

    private static bool Valid(string text) => Name.IsMatch(text);

    private string StatePath(string hash) => Path.Combine(states, hash[..2], hash + ".ckp");

    private string GroupPath(string id) => Path.Combine(transitions, id + ".trn");

    private static string KeyOf(string transition) => Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(transition)))[..32];

    private bool Refuse(string path)
    {
        lock (gate) corrupt++;
        try
        {
            File.Delete(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // it is refused again at the next read
        }

        return false;
    }

    // ----- state files -----

    internal static byte[] EncodeState(long[] state)
    {
        byte[] raw = new byte[8 * state.Length];
        for (int i = 0; i < state.Length; i++) BinaryPrimitives.WriteInt64LittleEndian(raw.AsSpan(8 * i), state[i]);
        using MemoryStream packed = new();
        using (BrotliStream brotli = new(packed, CompressionLevel.Fastest, leaveOpen: true)) brotli.Write(raw);
        byte[] stored = packed.ToArray();
        byte[] file = new byte[8 + 4 + 4 + 8 + 8 + stored.Length + 32];
        Span<byte> w = file;
        StateMagic.CopyTo(w);
        BinaryPrimitives.WriteInt32LittleEndian(w[8..], FormatVersion);
        BinaryPrimitives.WriteInt32LittleEndian(w[12..], 1);   // flags: Brotli
        BinaryPrimitives.WriteInt64LittleEndian(w[16..], raw.Length);
        BinaryPrimitives.WriteInt64LittleEndian(w[24..], stored.Length);
        stored.CopyTo(w[32..]);
        SHA256.HashData(w[..(32 + stored.Length)], w[(32 + stored.Length)..]);
        return file;
    }

    internal static long[]? DecodeState(byte[] file)
    {
        const int header = 32;
        if (file.Length < header + 32) return null;
        ReadOnlySpan<byte> r = file;
        if (!r[..8].SequenceEqual(StateMagic) || BinaryPrimitives.ReadInt32LittleEndian(r[8..]) != FormatVersion || BinaryPrimitives.ReadInt32LittleEndian(r[12..]) != 1) return null;
        long rawLength = BinaryPrimitives.ReadInt64LittleEndian(r[16..]), storedLength = BinaryPrimitives.ReadInt64LittleEndian(r[24..]);
        if (rawLength < 0 || rawLength > MaxStateBytes || rawLength % 8 != 0 || storedLength < 0 || storedLength != file.Length - header - 32) return null;
        Span<byte> sum = stackalloc byte[32];
        SHA256.HashData(r[..(header + (int)storedLength)], sum);
        if (!CryptographicOperations.FixedTimeEquals(sum, r[(header + (int)storedLength)..])) return null;
        byte[] raw = new byte[rawLength];
        try
        {
            using MemoryStream source = new(file, header, (int)storedLength, writable: false);
            using BrotliStream brotli = new(source, CompressionMode.Decompress);
            int got = 0;
            while (got < raw.Length)
            {
                int n = brotli.Read(raw, got, raw.Length - got);
                if (n == 0) return null;   // fewer bytes than the header said
                got += n;
            }

            if (brotli.ReadByte() != -1) return null;   // more than it said
        }
        catch (InvalidDataException)
        {
            return null;
        }

        long[] state = new long[rawLength / 8];
        for (int i = 0; i < state.Length; i++) state[i] = BinaryPrimitives.ReadInt64LittleEndian(raw.AsSpan(8 * i));
        return state;
    }

    // ----- transition files -----

    private sealed class Group
    {
        public Dictionary<string, string> Records { get; } = new(StringComparer.Ordinal);

        public Queue<string> Order { get; } = new();   // the keys in the order they were learned, so the oldest go when a file is over its bound

        public bool Dirty { get; set; }

        // one write of this group at a time, its records taken inside: two lanes that flushed the same block at once could otherwise finish in the other
        // order, and the older records overwrote the newer ones while the group no longer counted as dirty (they were lost for good)
        public object Writing { get; } = new();
    }

    /// <summary>Gets or sets a hook between taking a group's records and writing its file (tests: the order of two writers).</summary>
    internal Action<string>? BeforeGroupWrite { get; set; }

    // called under the lock: the group is read from disk once, then kept
    private Group GroupOf(string scope, string fingerprint)
    {
        string id = scope + "-" + fingerprint;
        if (groups.TryGetValue(id, out Group? group)) return group;
        group = new Group();
        long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        foreach ((string key, string next) in ReadGroup(GroupPath(id))) group.Records.TryAdd(key, next);
        groupTicks += System.Diagnostics.Stopwatch.GetTimestamp() - t0;
        groupsLoaded++;
        foreach (string key in group.Records.Keys) group.Order.Enqueue(key);
        groups[id] = group;
        return group;
    }

    // called under the lock (a small file; the read is quick)
    private List<(string Key, string Next)> ReadGroup(string path)
    {
        List<(string, string)> list = [];
        byte[] file;
        try
        {
            FileInfo info = new(path);
            if (!info.Exists) return list;
            if (info.LinkTarget is not null || info.Length > 16 + (MaxTransitionsPerFile * 32L) + 32)
            {
                Refuse(path);
                return list;
            }

            file = File.ReadAllBytes(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return list;
        }

        ReadOnlySpan<byte> r = file;
        bool good = file.Length >= 16 + 32 && r[..8].SequenceEqual(TransitionMagic) && BinaryPrimitives.ReadInt32LittleEndian(r[8..]) == FormatVersion;
        int count = good ? BinaryPrimitives.ReadInt32LittleEndian(r[12..]) : -1;
        good = good && count >= 0 && count <= MaxTransitionsPerFile && file.Length == 16 + (count * 32L) + 32;
        if (good)
        {
            Span<byte> sum = stackalloc byte[32];
            SHA256.HashData(r[..(16 + (count * 32))], sum);
            good = CryptographicOperations.FixedTimeEquals(sum, r[(16 + (count * 32))..]);
        }

        if (!good)
        {
            Refuse(path);
            return list;
        }

        for (int i = 0; i < count; i++)
        {
            int at = 16 + (32 * i);
            list.Add((Convert.ToHexString(r.Slice(at, 16)), Convert.ToHexString(r.Slice(at + 16, 16))));
        }

        return list;
    }

    private void WriteGroup(string id, Group group)
    {
        lock (group.Writing) WriteGroupAlone(id, group);
    }

    private void WriteGroupAlone(string id, Group group)
    {
        string path = GroupPath(id);
        List<(string Key, string Next)> records;
        lock (gate)
        {
            // what another process added meanwhile is merged in (a record is only ever added, and a second run makes the same one)
            foreach ((string key, string next) in ReadGroup(path))
            {
                if (group.Records.TryAdd(key, next)) group.Order.Enqueue(key);
            }

            while (group.Records.Count > MaxTransitionsPerFile && group.Order.TryDequeue(out string? old)) group.Records.Remove(old);
            records = [.. group.Order.Where(group.Records.ContainsKey).Distinct().Select(k => (k, group.Records[k]))];
            group.Dirty = false;
        }

        byte[] file = new byte[16 + (records.Count * 32) + 32];
        Span<byte> w = file;
        TransitionMagic.CopyTo(w);
        BinaryPrimitives.WriteInt32LittleEndian(w[8..], FormatVersion);
        BinaryPrimitives.WriteInt32LittleEndian(w[12..], records.Count);
        for (int i = 0; i < records.Count; i++)
        {
            Convert.FromHexString(records[i].Key).CopyTo(w[(16 + (32 * i))..]);
            Convert.FromHexString(records[i].Next).CopyTo(w[(16 + (32 * i) + 16)..]);
        }

        SHA256.HashData(w[..(16 + (records.Count * 32))], w[(16 + (records.Count * 32))..]);
        BeforeGroupWrite?.Invoke(id);
        if (!Write(path, file))
        {
            lock (gate)
            {
                writeFailures++;
                group.Dirty = true;
            }

            return;
        }

        lock (gate) transitionWrites += records.Count;
    }

    // ----- files -----

    // a file is written under a temporary name and renamed, so a reader sees all of it or none; user-only modes where the system has them
    private static bool Write(string path, byte[] data)
    {
        string temp = path + "." + Convert.ToHexString(RandomNumberGenerator.GetBytes(6)) + ".tmp";
        try
        {
            string folder = Path.GetDirectoryName(path)!;
            if (OperatingSystem.IsWindows()) Directory.CreateDirectory(folder);
            else Directory.CreateDirectory(folder, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            FileStreamOptions options = new() { Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None };
            if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            using (FileStream stream = new(temp, options)) stream.Write(data);
            File.Move(temp, path, overwrite: true);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            try
            {
                File.Delete(temp);
            }
            catch (Exception d) when (d is IOException or UnauthorizedAccessException)
            {
                // the leftover is a small file with a name that no reader looks at
            }

            return false;
        }
    }

    // only what this store writes itself, and never through a link: the folder lies inside a project that may come from someone else, and what is listed here is deleted when
    // the store is over its budget (state/<two hex>/*.ckp, trn/*.trn and the temporary files of both)
    private IEnumerable<FileInfo> Files()
    {
        if (IsLink(Root)) yield break;
        DirectoryInfo state = new(states), trn = new(transitions);
        IEnumerable<DirectoryInfo> folders = !state.Exists || IsLink(states)
            ? []
            : state.EnumerateDirectories().Where(d => d.Name.Length == 2 && d.Name.All(char.IsAsciiHexDigit) && d.LinkTarget is null);
        if (trn.Exists && !IsLink(transitions)) folders = folders.Append(trn);
        foreach (DirectoryInfo folder in folders)
        {
            foreach (FileInfo f in folder.EnumerateFiles())
            {
                if (f.LinkTarget is null && f.Extension is ".ckp" or ".trn" or ".tmp") yield return f;
            }
        }
    }

    private static bool IsLink(string folder) => new DirectoryInfo(folder) is { Exists: true, LinkTarget: not null };

    // called under the lock
    private long Measure()
    {
        if (bytes >= 0) return bytes;
        long total = 0;
        try
        {
            foreach (FileInfo f in Files()) total += f.Length;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // what could not be counted is not
        }

        return bytes = total;
    }

    // down to nine tenths of the budget: the least recently used first (a state file is touched when it is read)
    private void Trim()
    {
        List<FileInfo> files;
        try
        {
            files = [.. Files().OrderBy(f => f.LastWriteTimeUtc).ThenBy(f => f.Name, StringComparer.Ordinal)];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return;
        }

        long total = files.Sum(f => f.Length), goal = budgetBytes - (budgetBytes / 10);
        long removed = 0;
        foreach (FileInfo f in files)
        {
            if (total <= goal) break;
            try
            {
                long size = f.Length;
                f.Delete();
                total -= size;
                removed++;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // it stays
            }
        }

        lock (gate)
        {
            bytes = total;
            evicted += removed;
        }
    }
}
