using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using Ample.Core.Abstractions;
using Ample.Storage.Security;
using Ample.Storage.Takes;
using Microsoft.Data.Sqlite;

namespace Ample.Storage.Backup;

/// <summary>
/// A backup store in a folder the user chose: content-addressed objects (<c>objects/ab/abcd...</c>, one per distinct file
/// content, so a second backup only stores what changed) and one manifest per backup (<c>backups/&lt;id&gt;.json</c>).
/// Backups are immutable. An interrupted backup leaves only objects, which the next run reuses; the manifest is written last.
/// The SQLite database is copied with the SQLite backup API, so the copy is consistent while the project is open. Secrets
/// (<c>.ample/vault*</c>, <c>*.secret</c>), locks, temp files, journals of the database and earlier backups are never included.
/// </summary>
public sealed class BackupStore
{
    // what SQLite keeps beside a database: the write-ahead log and its index, and the journal of a database that is not in that mode
    private static readonly string[] Journals = ["-wal", "-shm", "-journal"];

    /// <summary>The most files one backup may list (a manifest from outside is refused above it).</summary>
    public const int MaxEntries = 1_000_000;

    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
    private readonly string target;
    private readonly IClock clock;
    private readonly Func<string, long> freeSpace;

    /// <summary>Opens a store. Nothing is written: the folders are made by the first backup.</summary>
    /// <param name="targetFolder">The folder.</param>
    /// <param name="clock">The clock.</param>
    /// <param name="freeSpace">Gives the free bytes at a path (the default asks the drive; tests inject their own).</param>
    public BackupStore(string targetFolder, IClock clock, Func<string, long>? freeSpace = null)
    {
        target = Path.GetFullPath(targetFolder);
        this.clock = clock;
        this.freeSpace = freeSpace ?? (p => new DriveInfo(Path.GetPathRoot(p)!).AvailableFreeSpace);
    }

    /// <summary>Gets the folder of the store.</summary>
    public string Target => target;

    /// <summary>Whether a project-relative path is a stored permission of the assistant. Those never travel with a project: not in a backup, not out of an archive.</summary>
    public static bool IsPermissionFile(string rel) =>
        string.Equals(rel, ".ample/ai/grants.json", StringComparison.OrdinalIgnoreCase) || string.Equals(rel, ".ample/ai/browser-access.json", StringComparison.OrdinalIgnoreCase);

    /// <summary>The files of a project that go into a backup or an export (relative path with <c>/</c>, full path).</summary>
    public static IEnumerable<(string Rel, string Full)> ProjectFiles(string projectRoot, bool includeTakes)
    {
        string root = Path.GetFullPath(projectRoot);
        foreach (string full in Ample.Audio.IO.LinkWalk.Files(root).Order(StringComparer.Ordinal))
        {
            string rel = Path.GetRelativePath(root, full).Replace('\\', '/');
            string name = Path.GetFileName(rel);
            // security-ok: a relative path that comes from listing a folder or a package, already canonical (no text from a caller)
            bool inAmple = rel.StartsWith(".ample/", StringComparison.Ordinal);
            // security-ok: a relative path that comes from listing a folder or a package, already canonical (no text from a caller)
            if (inAmple && (rel.StartsWith(".ample/locks/", StringComparison.Ordinal) || rel.StartsWith(".ample/tmp/", StringComparison.Ordinal) || rel.StartsWith(".ample/backups/", StringComparison.Ordinal) || rel.StartsWith(".ample/vault", StringComparison.Ordinal)))
            {
                continue;
            }

            if (IsPermissionFile(rel))
            {
                continue;
            }

            if (name.EndsWith(".db-wal", StringComparison.Ordinal)
                || name.EndsWith(".db-shm", StringComparison.Ordinal)
                || name.EndsWith(".secret", StringComparison.Ordinal)
                || name.EndsWith(".tmp", StringComparison.Ordinal)
                || name.EndsWith(Ample.Audio.IO.AtomicFile.TempSuffix, StringComparison.Ordinal))
            {
                continue;
            }

            // security-ok: a relative path that comes from listing a folder or a package, already canonical (no text from a caller)
            if (!includeTakes && inAmple && (rel.StartsWith(".ample/takes/", StringComparison.Ordinal) || rel.StartsWith(".ample/data/", StringComparison.Ordinal)))
            {
                continue;
            }

            yield return (rel, full);
        }
    }

    /// <summary>The links of a project that a backup leaves out (relative paths with <c>/</c>): they lead out of the project, or back to a folder above them.</summary>
    public static IReadOnlyList<string> LinksLeftOut(string projectRoot)
    {
        string root = Path.GetFullPath(projectRoot);
        return [.. Ample.Audio.IO.LinkWalk.LeftOut(root).Select(full => Path.GetRelativePath(root, full).Replace('\\', '/')).Order(StringComparer.Ordinal)];
    }

    /// <summary>Makes a backup of a project (a consistent copy of the database, every other file as it is).</summary>
    /// <exception cref="AmpleException">AMP5300 when the target has not enough free space.</exception>
    public BackupReport Create(string projectRoot, Guid projectId, string projectName, bool includeTakes = true, CancellationToken cancellationToken = default) => CreateCore(projectRoot, projectId, projectName, includeTakes, true, cancellationToken);

    /// <summary>Makes a store copy that is never encrypted (the staging area of an export).</summary>
    internal BackupReport CreatePlain(string projectRoot, Guid projectId, string projectName, bool includeTakes, CancellationToken cancellationToken) => CreateCore(projectRoot, projectId, projectName, includeTakes, false, cancellationToken);

    private BackupReport CreateCore(string projectRoot, Guid projectId, string projectName, bool includeTakes, bool encrypt, CancellationToken cancellationToken)
    {
        StorageFolders.EnsureOwn(projectRoot);
        Directory.CreateDirectory(Path.Combine(target, "objects"));
        Directory.CreateDirectory(Path.Combine(target, "backups"));
        DataCipher? cipher = encrypt ? ProjectEncryption.CipherFor(projectRoot) : null;
        if (cipher is not null)
        {
            EnsureTargetKey(projectRoot);
            ProjectEncryption.Remember(target, cipher);
        }

        Stopwatch sw = Stopwatch.StartNew();
        string temp = Path.Combine(target, "tmp-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(temp);
        try
        {
            List<(string Rel, string Path, long Size, string Hash)> files = [];
            foreach ((string rel, string full) in ProjectFiles(projectRoot, includeTakes))
            {
                cancellationToken.ThrowIfCancellationRequested();
                string source = full;
                if (rel.EndsWith(".db", StringComparison.Ordinal))
                {
                    source = Path.Combine(temp, Guid.NewGuid().ToString("N") + ".db");
                    SnapshotDatabase(full, source);
                }

                files.Add((rel, source, new FileInfo(source).Length, HashFile(source)));
            }

            long needed = files.Where(f => !File.Exists(ObjectPath(f.Hash))).DistinctBy(f => f.Hash).Sum(f => f.Size);
            if (freeSpace(target) < needed + 1024 * 1024)
            {
                throw new AmpleException("AMP5300", $"The backup target has {freeSpace(target).ToString(CultureInfo.InvariantCulture)} bytes free but this backup needs about {needed.ToString(CultureInfo.InvariantCulture)} more. Free space or choose another target.");
            }

            int newObjects = 0;
            long newBytes = 0;
            foreach ((string _, string path, long size, string hash) in files.DistinctBy(f => f.Hash))
            {
                cancellationToken.ThrowIfCancellationRequested();
                string dest = ObjectPath(hash);
                if (File.Exists(dest))
                {
                    continue;
                }

                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                string partial = Ample.Audio.IO.AtomicFile.ReserveTemp(dest);   // a random name made exclusively (issue #2546), not a fixed "<object>.part"
                try
                {
                    if (cipher is not null)
                    {
                        cipher.SealFile(path, partial);
                    }
                    else
                    {
                        File.Copy(path, partial, true);
                    }
                }
                catch
                {
                    Ample.Audio.IO.AtomicFile.TryDelete(partial);
                    throw;
                }

                Ample.Audio.IO.AtomicFile.MoveOrDelete(partial, dest, overwrite: true);
                newObjects++;
                newBytes += size;
            }

            BackupEntry[] entries = [.. files.Select(f => new BackupEntry(f.Rel, f.Hash, f.Size)).OrderBy(e => e.Path, StringComparer.Ordinal)];
            DateTimeOffset now = clock.UtcNow;
            string digest = Convert.ToHexStringLower(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(string.Join('\n', entries.Select(e => e.Path + "|" + e.Hash)))))[..6];
            string id = now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + "-" + digest;
            BackupManifest manifest = new(1, id, projectId, projectName, now, includeTakes, entries);
            string file = Path.Combine(target, "backups", id + ".json");
            Ample.Audio.IO.AtomicFile.ReplaceText(file, JsonSerializer.Serialize(manifest, Indented) + "\n");
            return new BackupReport(id, entries.Length, newObjects, newBytes, entries.Sum(e => e.Size), sw.ElapsedMilliseconds)
            {
                LinksLeftOut = LinksLeftOut(projectRoot),
            };
        }
        finally
        {
            try
            {
                Directory.Delete(temp, true);
            }
            catch (IOException)
            {
                // Left for the next run to clean.
            }

            foreach (string leftover in Directory.GetDirectories(target, "tmp-*").Where(d => d != temp && Directory.GetCreationTimeUtc(d) < DateTime.UtcNow.AddHours(-1)))
            {
                try
                {
                    Directory.Delete(leftover, true);
                }
                catch (IOException)
                {
                    // Still in use.
                }
            }
        }
    }

    /// <summary>Lists the backups, newest first.</summary>
    public IReadOnlyList<BackupManifest> List() => !Directory.Exists(Path.Combine(target, "backups")) ? [] :
    [
        .. Directory.GetFiles(Path.Combine(target, "backups"), "*.json").Select(f => Read(f)).OrderByDescending(m => m.Created).ThenByDescending(m => m.Id, StringComparer.Ordinal),
    ];

    // the stored files, by the only shape a store gives them: objects/ab/<64 hex digits that begin with ab>. Whatever else stands in the folder is not ours
    private IEnumerable<(string Hash, FileInfo File)> Objects()
    {
        DirectoryInfo objects = new(Path.Combine(target, "objects"));
        if (!objects.Exists || objects.LinkTarget is not null) yield break;
        foreach (DirectoryInfo folder in objects.EnumerateDirectories("??").Where(d => d.LinkTarget is null))
        {
            foreach (FileInfo file in folder.EnumerateFiles())
            {
                if (file.Name.Length == 64 && file.Name.All(char.IsAsciiHexDigitLower) && file.Name.StartsWith(folder.Name, StringComparison.Ordinal)) yield return ("sha256:" + file.Name, file);
            }
        }
    }

    /// <summary>Gets a backup by id or unique prefix (or the newest one with <c>latest</c>).</summary>
    /// <exception cref="AmpleException">AMP5303 when there is none.</exception>
    public BackupManifest Get(string idOrPrefix)
    {
        IReadOnlyList<BackupManifest> all = List();
        if (idOrPrefix == "latest" && all.Count > 0)
        {
            return all[0];
        }

        List<BackupManifest> hits = [.. all.Where(m => m.Id.StartsWith(idOrPrefix, StringComparison.Ordinal))];
        return hits.Count == 1 ? hits[0] : throw new AmpleException("AMP5303", hits.Count == 0 ? $"There is no backup '{idOrPrefix}' in {target}." : $"'{idOrPrefix}' matches {hits.Count.ToString(CultureInfo.InvariantCulture)} backups; give more of the id.");
    }

    /// <summary>Rehashes every object of a backup. A clean result is remembered as the "last good" backup.</summary>
    public BackupVerifyReport Verify(string idOrPrefix, CancellationToken cancellationToken = default)
    {
        BackupManifest m = Get(idOrPrefix);
        List<string> missing = [];
        List<string> corrupt = [];
        foreach (BackupEntry e in m.Entries.DistinctBy(e => e.Hash))
        {
            cancellationToken.ThrowIfCancellationRequested();
            string path = ObjectPath(e.Hash);
            if (!File.Exists(path))
            {
                missing.AddRange(m.Entries.Where(x => x.Hash == e.Hash).Select(x => x.Path));
            }
            else if (HashObject(path) != e.Hash)
            {
                corrupt.AddRange(m.Entries.Where(x => x.Hash == e.Hash).Select(x => x.Path));
            }
        }

        BackupVerifyReport report = new(m.Id, m.Entries.Select(e => e.Hash).Distinct().Count(), missing, corrupt);
        if (report.Ok)
        {
            Dictionary<string, DateTimeOffset> good = Verified();
            good[m.Id] = clock.UtcNow;
            Ample.Audio.IO.RawFiles.WriteText(Path.Combine(target, "verified.json"), JsonSerializer.Serialize(good, Indented) + "\n");
        }

        return report;
    }

    /// <summary>The newest backup that passed a verify, or null.</summary>
    public BackupManifest? LastGood()
    {
        Dictionary<string, DateTimeOffset> good = Verified();
        return List().FirstOrDefault(m => good.ContainsKey(m.Id));
    }

    /// <summary>Works out what a prune would remove. The last good backup (or, when none was verified, the newest) is never removed.</summary>
    /// <exception cref="AmpleException">AMP5303 for a folder without a backup: it may be any folder with an "objects" of its own.</exception>
    public PrunePlan PlanPrune(PruneRules rules)
    {
        IReadOnlyList<BackupManifest> all = List();
        if (all.Count == 0) throw new AmpleException("AMP5303", $"There is no backup in {target}, so there is nothing to prune.");
        HashSet<string> keep = [.. all.Take(Math.Max(1, rules.KeepLast)).Select(m => m.Id)];
        foreach (IGrouping<DateTime, BackupManifest> day in all.GroupBy(m => m.Created.UtcDateTime.Date).OrderByDescending(g => g.Key).Take(rules.KeepDaily))
        {
            keep.Add(day.OrderByDescending(m => m.Created).First().Id);
        }

        keep.Add((LastGood() ?? (all.Count > 0 ? all[0] : null))?.Id ?? string.Empty);
        List<string> remove = [.. all.Where(m => !keep.Contains(m.Id)).Select(m => m.Id)];
        HashSet<string> stillUsed = [.. all.Where(m => keep.Contains(m.Id)).SelectMany(m => m.Entries.Select(e => e.Hash))];
        long[] freed = [.. Objects().Where(o => !stillUsed.Contains(o.Hash)).Select(o => o.File.Length)];   // what Prune deletes, also what an interrupted backup left
        return new PrunePlan(remove, [.. all.Where(m => keep.Contains(m.Id)).Select(m => m.Id)], freed.Length, freed.Sum());
    }

    /// <summary>Removes the backups of a plan and the objects nothing else uses.</summary>
    public void Prune(PrunePlan plan)
    {
        foreach (string id in plan.Remove)
        {
            File.Delete(Path.Combine(target, "backups", id + ".json"));
        }

        // a half-written object (.part, a temp file) has another name than an object, so it is never swept
        HashSet<string> used = [.. List().SelectMany(m => m.Entries.Select(e => e.Hash))];
        foreach ((string hash, FileInfo file) in Objects().ToList())
        {
            if (!used.Contains(hash)) file.Delete();
        }

        Dictionary<string, DateTimeOffset> good = Verified();
        foreach (string id in plan.Remove)
        {
            good.Remove(id);
        }

        Ample.Audio.IO.RawFiles.WriteText(Path.Combine(target, "verified.json"), JsonSerializer.Serialize(good, Indented) + "\n");
    }

    /// <summary>Restores a backup into a new (empty or missing) folder, checking each object's hash on the way.</summary>
    /// <exception cref="AmpleException">AMP5301 when the folder is not empty or an object is missing or damaged.</exception>
    public void RestoreToFolder(string idOrPrefix, string folder, CancellationToken cancellationToken = default)
    {
        BackupManifest m = Get(idOrPrefix);
        string root = Path.GetFullPath(folder);
        if (Directory.Exists(root) && Directory.EnumerateFileSystemEntries(root).Any())
        {
            throw new AmpleException("AMP5301", $"The folder '{root}' is not empty. A restore goes into a new folder; use the in-place restore (a dangerous act) to change an existing project.");
        }

        foreach (BackupEntry e in m.Entries)
        {
            cancellationToken.ThrowIfCancellationRequested();
            CopyVerified(e, Ample.Audio.Engine.EngineFiles.ResolveWithPrivate(root, e.Path));   // a backup holds files of .ample
        }
    }

    /// <summary>Lists what restoring a backup into an existing project would change.</summary>
    public RestorePlan PlanRestoreInPlace(string idOrPrefix, string projectRoot)
    {
        StorageFolders.EnsureOwn(projectRoot);   // what is not in the backup is moved to a folder in .ample
        BackupManifest m = Get(idOrPrefix);
        List<string> replace = [];
        List<string> add = [];
        foreach (BackupEntry e in m.Entries)
        {
            string path = Ample.Audio.IO.ProjectPath.Resolve(new Ample.Audio.IO.PhysicalFileSystem(), projectRoot, e.Path);
            if (!File.Exists(path))
            {
                add.Add(e.Path);
            }
            else if (e.Path.EndsWith(".db", StringComparison.Ordinal) || HashFile(path) != e.Hash)
            {
                replace.Add(e.Path);
            }
        }

        HashSet<string> inBackup = [.. m.Entries.Select(e => e.Path)];
        List<string> remove = [.. ProjectFiles(projectRoot, m.IncludesTakes).Where(f => !inBackup.Contains(f.Rel)).Select(f => f.Rel)];
        return new RestorePlan(replace, add, remove);
    }

    /// <summary>How long a restore into a project waits for a writer of the history (a seam for tests).</summary>
    internal int HistoryWaitMs { get; init; } = 30000;

    /// <summary>
    /// Puts a backup into an existing project: files are replaced or added, files that are not in the backup are moved to <c>.ample/tmp/restore-trash-*</c>, and
    /// so are the journals of a database that is replaced. Used only by <see cref="RestoreInPlaceAct"/>. It has the lock of the history for all of it.
    /// </summary>
    internal void RestoreInPlace(string idOrPrefix, string projectRoot)
    {
        // The database of the history is one of the files that are replaced: wait for whoever writes it, and hold every writer off until all files are in place.
        // Taken before the plan is made, so what the plan saw is what is replaced. AMP5204 when it stays busy; nothing was changed then.
        using IDisposable history = Ample.Storage.History.HistoryLock.Take(projectRoot, HistoryWaitMs);
        BackupManifest m = Get(idOrPrefix);
        RestorePlan plan = PlanRestoreInPlace(m.Id, projectRoot);
        string trash = Path.Combine(projectRoot, ".ample", "tmp", "restore-trash-" + clock.UtcNow.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture));
        foreach (string rel in plan.Remove)
        {
            string from = Ample.Audio.IO.ProjectPath.Resolve(new Ample.Audio.IO.PhysicalFileSystem(), projectRoot, rel);
            string to = Path.Combine(trash, rel.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            File.Move(from, to, true);
        }

        foreach (BackupEntry e in m.Entries.Where(e => plan.Replace.Contains(e.Path) || plan.Add.Contains(e.Path)))
        {
            string to = Ample.Audio.IO.ProjectPath.Resolve(new Ample.Audio.IO.PhysicalFileSystem(), projectRoot, e.Path);
            List<(string Kept, string From)> moved = [];
            if (e.Path.EndsWith(".db", StringComparison.Ordinal))
            {
                // The journals of a database are never in a backup (the backup is made of a database that is whole). The ones of the database that is replaced
                // belong to that one: left beside the new file, SQLite reads them against it. They go with the other things that the backup does not hold
                foreach (string journal in Journals.Where(j => File.Exists(to + j)))
                {
                    string kept = Path.Combine(trash, (e.Path + journal).Replace('/', Path.DirectorySeparatorChar));
                    Directory.CreateDirectory(Path.GetDirectoryName(kept)!);
                    File.Move(to + journal, kept, true);
                    moved.Add((kept, to + journal));
                }
            }

            try
            {
                CopyVerified(e, to);
            }
            catch
            {
                // the old database still stands (a copy is put in place whole or not at all): it gets its journals back
                foreach ((string kept, string from) in moved)
                {
                    try
                    {
                        File.Move(kept, from, true);
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        // the error of the copy is the one to tell; the journal stays in the folder of the restore
                    }
                }

                throw;
            }
        }
    }

    /// <summary>The full path of an object in the store (it need not exist).</summary>
    public string ObjectPath(string hash)
    {
        string hex = hash.StartsWith("sha256:", StringComparison.Ordinal) ? hash[7..] : hash;
        return Path.Combine(target, "objects", hex[..2], hex);
    }

    /// <summary>The sha256 of a file, as <c>sha256:</c>... text.</summary>
    public static string HashFile(string path)
    {
        using FileStream s = new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        return "sha256:" + Convert.ToHexStringLower(SHA256.HashData(s));
    }

    /// <summary>The plain content of an object in a file (a copy, or the decrypted object).</summary>
    internal void MaterializeTo(string objectPath, string destination)
    {
        if (DataCipher.IsSealedFile(objectPath))
        {
            (ProjectEncryption.CipherForTarget(target) ?? throw new AmpleException("AMP5310", $"{target} holds encrypted backups but no key file (encryption.json).")).OpenFile(objectPath, destination);
        }
        else
        {
            File.Copy(objectPath, destination, true);
        }
    }

    private string HashObject(string path)
    {
        if (!DataCipher.IsSealedFile(path))
        {
            return HashFile(path);
        }

        string temp = path + ".open-" + Guid.NewGuid().ToString("N")[..6];
        try
        {
            MaterializeTo(path, temp);
            return HashFile(temp);
        }
        finally
        {
            File.Delete(temp);
        }
    }

    private void EnsureTargetKey(string projectRoot)
    {
        EncryptionConfig mine = ProjectEncryption.Read(projectRoot)!;
        string keyFile = Path.Combine(target, "encryption.json");
        EncryptionConfig? there = ProjectEncryption.ReadFile(keyFile);
        if (there is not null && there.KeyCheck != mine.KeyCheck)
        {
            throw new AmpleException("AMP5314", "This backup folder already holds backups that were encrypted with another key. Use another folder for this project.");
        }

        ProjectEncryption.WriteFile(keyFile, mine);
    }

    private void CopyVerified(BackupEntry e, string destination)
    {
        string obj = ObjectPath(e.Hash);
        if (!File.Exists(obj))
        {
            throw new AmpleException("AMP5301", $"The backup object for '{e.Path}' is missing from {target}.");
        }

        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        // a file of our own under a random name: a fixed "<file>.restore" was written through a link that a project had put there (security finding 172)
        string partial = Ample.Audio.IO.AtomicFile.ReserveTemp(destination);
        try
        {
            MaterializeTo(obj, partial);
            if (HashFile(partial) != e.Hash)
            {
                throw new AmpleException("AMP5301", $"The backup object for '{e.Path}' is damaged (its hash is not the recorded one). Nothing was overwritten with it.");
            }
        }
        catch
        {
            Ample.Audio.IO.AtomicFile.TryDelete(partial);
            throw;
        }

        Ample.Audio.IO.AtomicFile.MoveOrDelete(partial, destination, overwrite: true);
    }

    private static void SnapshotDatabase(string source, string destination)
    {
        // security-ok: the pages are copied as they are, no query runs, so nothing of the schema does either
        using SqliteConnection from = new(new SqliteConnectionStringBuilder { DataSource = source, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString());
        // security-ok: a new file of our own
        using SqliteConnection to = new(new SqliteConnectionStringBuilder { DataSource = destination, Mode = SqliteOpenMode.ReadWriteCreate, Pooling = false }.ToString());
        from.Open();
        to.Open();
        from.BackupDatabase(to);
        SqliteConnection.ClearPool(to);
    }

    private static BackupManifest Read(string file)
    {
        try
        {
            BackupManifest m = JsonSerializer.Deserialize<BackupManifest>(File.ReadAllText(file), Indented) ?? throw new JsonException("empty");
            return Checked(m, Path.GetFileNameWithoutExtension(file)) is { } wrong ? throw new JsonException(wrong) : m;
        }
        catch (JsonException ex)
        {
            throw new AmpleException("AMP5301", $"The backup manifest '{Path.GetFileName(file)}' is damaged: {ex.Message}");
        }
    }

    /// <summary>
    /// A manifest is input from a folder anyone may have changed (finding 100): its id names a file of the store (a prune deletes <c>backups/&lt;id&gt;.json</c>)
    /// and each hash names an object file, so both are checked here, where every manifest is read, before any path is made from them.
    /// </summary>
    /// <param name="m">The manifest.</param>
    /// <param name="fileId">The name of its file without <c>.json</c>.</param>
    /// <returns>Null when it is fine, otherwise what is wrong.</returns>
    internal static string? Checked(BackupManifest m, string fileId)
    {
        if (m.Id is null || !string.Equals(m.Id, fileId, StringComparison.Ordinal)) return "its id is not the name of its file";
        if (m.Entries is null) return "it has no list of files";
        if (m.Entries.Count > MaxEntries) return $"it lists more than {MaxEntries.ToString(CultureInfo.InvariantCulture)} files";
        foreach (BackupEntry e in m.Entries)
        {
            if (e is null || string.IsNullOrEmpty(e.Path) || e.Size < 0) return "an entry has no path or a negative size";
            if (e.Hash is null || !Ample.Storage.Takes.Takebank.IsId(e.Hash)) return $"the hash of '{e.Path}' is not a sha256 id";
        }

        return null;
    }

    private Dictionary<string, DateTimeOffset> Verified()
    {
        string file = Path.Combine(target, "verified.json");
        try
        {
            return File.Exists(file) ? JsonSerializer.Deserialize<Dictionary<string, DateTimeOffset>>(File.ReadAllText(file), Indented) ?? [] : [];
        }
        catch (JsonException)
        {
            return [];
        }
    }
}
