using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Ample.Core.Abstractions;
using Ample.Storage.BlackBox;
using Ample.Storage.Projects;
using Ample.Storage.Takes;
using Microsoft.Data.Sqlite;

namespace Ample.Storage.History;

/// <summary>A snapshot of the sources.</summary>
/// <param name="NodeId">Node id.</param>
/// <param name="ParentId">Previous node on the line, or null.</param>
/// <param name="Kind"><c>start</c>, <c>checkpoint</c>, <c>auto</c> or <c>promote</c>.</param>
/// <param name="Message">Message.</param>
/// <param name="At">When.</param>
/// <param name="Files">Path to content id (data id in the takebank).</param>
/// <param name="Reclaimed">True when cleanup removed the file content.</param>
/// <param name="ReduxSequence">Sequence of the exact durable command, when this revision has one.</param>
public sealed record NodeInfo(string NodeId, string? ParentId, string Kind, string Message, DateTimeOffset At, IReadOnlyDictionary<string, string> Files, bool Reclaimed, long? ReduxSequence)
{
    /// <summary>Gets the checkpoint of the other branch that a merge, or making a branch the main one, brought in; null for every other checkpoint.</summary>
    public string? OtherId { get; init; }

    /// <summary>Gets the checkpoint whose files this one put back (a restore); null for every other checkpoint.</summary>
    public string? RestoredId { get; init; }

    /// <summary>
    /// Gets a value indicating whether this merge counts no more: the files of its branch went back to a checkpoint from before it, so no open branch has it behind it.
    /// The other branch can be merged again, and is not "merged into" this one.
    /// </summary>
    public bool Undone { get; init; }

    /// <summary>
    /// Gets the open branches whose files are made from this merge or promote (it is behind them, by the walk that stops at a restore), in the order of
    /// <c>Lines()</c>; null for a checkpoint that brought in nothing of another branch. A merge is asked per branch: one branch can
    /// have taken it back with a restore while a branch that was made after it still holds it.
    /// </summary>
    public IReadOnlyList<string>? HeldBy { get; init; }
}

/// <summary>A line of work. <c>studio</c> is the real version, <c>garage</c> is where work happens.</summary>
/// <param name="Name">Line name.</param>
/// <param name="Kind"><c>studio</c>, <c>garage</c> or <c>work</c>.</param>
/// <param name="Head">The newest node.</param>
/// <param name="Archived">True when dropped (recoverable).</param>
public sealed record LineInfo(string Name, string Kind, string Head, bool Archived);

/// <summary>A file difference between two states.</summary>
/// <param name="Path">Project-relative path.</param>
/// <param name="Change"><c>added</c>, <c>removed</c> or <c>changed</c>.</param>
public sealed record FileChange(string Path, string Change);

/// <summary>What a cleanup would remove.</summary>
/// <param name="Nodes">Unreachable nodes.</param>
/// <param name="Blobs">File contents used only by those nodes.</param>
/// <param name="Bytes">Bytes that would be freed.</param>
/// <param name="ArchivedLines">Dropped lines whose content is copied to <c>.ample/history-archive</c> first.</param>
/// <param name="ArchivedBlobs">The contents of dropped branches that are archived: those of <paramref name="Blobs"/>, and those that stay in the store because a take uses them too.</param>
/// <param name="ArchiveBytes">Size of the archive this clean-up would write.</param>
public sealed record CleanupPlan(IReadOnlyList<string> Nodes, IReadOnlyList<string> Blobs, long Bytes, IReadOnlyList<string>? ArchivedLines = null, IReadOnlyList<string>? ArchivedBlobs = null, long ArchiveBytes = 0);

/// <summary>History: lines, checkpoints, tags, fork, go, peek, promote, drop and cleanup. Snapshots store file contents in the takebank (deduplicated); every change goes through the command bus, so the black box sees it. Nothing reachable from a tag or an active line is ever removed.</summary>
public sealed partial class HistoryService
{
    /// <summary>The triggers of the history; <see cref="SchemaGuard"/> knows them by this text.</summary>
    internal const string Triggers =
        "CREATE TRIGGER IF NOT EXISTS h_nodes_immutable BEFORE UPDATE OF node_id, parent_id, kind, message, at, files_json ON h_nodes" +
        " BEGIN SELECT RAISE(ABORT, 'AMP5244: history nodes are immutable'); END;" +
        "CREATE TRIGGER IF NOT EXISTS h_nodes_no_delete BEFORE DELETE ON h_nodes" +
        " BEGIN SELECT RAISE(ABORT, 'AMP5244: history nodes are never deleted'); END;";

    private static readonly string[] SourcePatterns =
    [
        ".amplet",
        ".module",
        ".amplec",
        ".amplelrc",
        ".lrc",
        ".chordpro",
        ".lyr",
        ".chords",
        ".txt",
        ".md",
        ".csv",
        ".json",
        ".seq",
        ".ampleseq",
        ".ampletracker",
    ];
    private readonly IFileSystem fs;
    private readonly IClock clock;
    private readonly string root;
    private readonly Takebank bank;
    private readonly CommandBus? journaled;   // null in a history that was opened to read
    private readonly string dbPath;

    internal HistoryService(IFileSystem fs, IClock clock, string root, Takebank bank, CommandBus? bus)
    {
        this.fs = fs;
        this.clock = clock;
        this.root = root;
        this.bank = bank;
        journaled = bus;
        dbPath = Path.Combine(root, ProjectLayout.AmpleFolder, "history.db");
    }

    /// <summary>Opens the history of a project; the first time it takes the first snapshot and creates the lines <c>studio</c> and <c>garage</c> (work happens on garage).</summary>
    /// <param name="fs">The file system.</param>
    /// <param name="clock">The clock.</param>
    /// <param name="root">The project folder.</param>
    /// <param name="bank">The takebank, which holds the content.</param>
    /// <param name="bus">The journal the changes go through.</param>
    /// <param name="cancellationToken">Stops it.</param>
    /// <returns>The history.</returns>
    public static ValueTask<HistoryService> OpenAsync(IFileSystem fs, IClock clock, string root, Takebank bank, CommandBus bus, CancellationToken cancellationToken = default) =>
        OpenAsync(fs, clock, root, bank, bus, "first snapshot", cancellationToken);

    /// <summary>Opens the history of a project as the other <c>OpenAsync</c> does, with a name for the first snapshot when one is taken.</summary>
    /// <param name="fs">The file system.</param>
    /// <param name="clock">The clock.</param>
    /// <param name="root">The project folder.</param>
    /// <param name="bank">The takebank, which holds the content.</param>
    /// <param name="bus">The journal the changes go through.</param>
    /// <param name="firstMessage">The name of the first snapshot.</param>
    /// <param name="cancellationToken">Stops it.</param>
    /// <returns>The history.</returns>
    public static async ValueTask<HistoryService> OpenAsync(
        IFileSystem fs, IClock clock, string root, Takebank bank, CommandBus bus, string firstMessage, CancellationToken cancellationToken)
    {
        HistoryService h = new(fs, clock, root, bank, bus);
        using (SqliteConnection c = h.Connect())
        {
            Exec(c, "CREATE TABLE IF NOT EXISTS h_nodes (node_id TEXT PRIMARY KEY, parent_id TEXT NULL, kind TEXT NOT NULL, message TEXT NOT NULL, at TEXT NOT NULL, files_json TEXT NOT NULL, reclaimed INTEGER NOT NULL DEFAULT 0);" +
                "CREATE TABLE IF NOT EXISTS h_node_redux (node_id TEXT PRIMARY KEY REFERENCES h_nodes(node_id), sequence INTEGER NOT NULL UNIQUE);" +
                HistorySamples.Table +
                MergeTable +
                RestoreTable +
                "CREATE TABLE IF NOT EXISTS h_lines (name TEXT PRIMARY KEY, kind TEXT NOT NULL, head TEXT NOT NULL REFERENCES h_nodes(node_id), archived INTEGER NOT NULL DEFAULT 0, created_at TEXT NOT NULL);" +
                "CREATE TABLE IF NOT EXISTS h_tags (name TEXT PRIMARY KEY, node_id TEXT NOT NULL REFERENCES h_nodes(node_id), reason TEXT NOT NULL, created_at TEXT NOT NULL);" +
                "CREATE TABLE IF NOT EXISTS h_state (key TEXT PRIMARY KEY, value TEXT NOT NULL);" +
                "CREATE TABLE IF NOT EXISTS h_tombstones (id INTEGER PRIMARY KEY AUTOINCREMENT, kind TEXT NOT NULL, name TEXT NOT NULL, reason TEXT NOT NULL, at TEXT NOT NULL, detail TEXT NOT NULL);" +
                Triggers +
                "INSERT OR IGNORE INTO schema_parts (part, version) VALUES ('history', 1);");
        }

        if (h.Lines().Count == 0)
        {
            using IDisposable first = HistoryLock.Take(root, HistoryLock.DefaultWaitMs);
            if (h.Lines().Count > 0) return h;   // looked again under the lock: another one that opened the project made the first checkpoint meanwhile
            using IDisposable held = bank.HoldPuts();   // the files of the first snapshot are put before the row that names them
            NodeInfo start = await h.SnapshotAsync("start", firstMessage, null, cancellationToken).ConfigureAwait(false);
            HistorySamples.Known samples = await h.SamplesOfAsync(start.Files, null, cancellationToken).ConfigureAwait(false);
            h.Run(c =>
            {
                Exec(c, "INSERT INTO h_nodes (node_id, parent_id, kind, message, at, files_json) VALUES ($id, NULL, $k, $m, $at, $f)", ("$id", start.NodeId), ("$k", start.Kind), ("$m", start.Message), ("$at", h.Now()), ("$f", JsonSerializer.Serialize(start.Files)));
                HistorySamples.Write(c, start.NodeId, samples);
                Exec(c, "INSERT INTO h_lines (name, kind, head, created_at) VALUES ('studio', 'studio', $h, $at), ('garage', 'garage', $h, $at)", ("$h", start.NodeId), ("$at", h.Now()));
                Exec(c, "INSERT OR REPLACE INTO h_state (key, value) VALUES ('current', 'garage')");
            });
        }

        return h;
    }

    /// <summary>
    /// Opens the history of a project to read it: nothing is written, no writer lock is needed (another program may hold the project), and only the reads and the
    /// dry runs work. Null when there is no history yet, or one from before the present tables: <c>OpenAsync</c> makes or completes it.
    /// </summary>
    /// <param name="fs">The file system.</param>
    /// <param name="clock">The clock.</param>
    /// <param name="root">The project folder.</param>
    /// <returns>The history, or null.</returns>
    public static HistoryService? OpenForReading(IFileSystem fs, IClock clock, string root)
    {
        ArgumentNullException.ThrowIfNull(fs);
        string file = Path.Combine(root, ProjectLayout.AmpleFolder, "history.db");
        if (!fs.FileExists(file)) return null;
        try
        {
            using SqliteConnection c = TakeDatabase.OpenReadOnly(file);
            string tables = "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name IN ('h_nodes', 'h_node_redux', 'h_lines', 'h_tags', 'h_state', 'h_tombstones')";
            if ((long)Scalar(c, tables)! < 6 || (long)Scalar(c, "SELECT COUNT(*) FROM h_lines")! == 0) return null;
        }
        catch (SqliteException)
        {
            return null;   // left behind by a crash (a rollback that needs a writer): the caller opens it for writing, which repairs it
        }

        return new HistoryService(fs, clock, root, Takebank.OpenReadOnly(fs, clock, root), null);
    }

    /// <summary>
    /// Says why there is nothing to read when <see cref="OpenForReading"/> gives null: true when the project has no history, false when there is one that only
    /// <c>OpenAsync</c> can complete or repair. Writes nothing.
    /// </summary>
    /// <param name="fs">The file system.</param>
    /// <param name="root">The project folder.</param>
    /// <returns>True when there is no history.</returns>
    public static bool HasNone(IFileSystem fs, string root)
    {
        ArgumentNullException.ThrowIfNull(fs);
        string file = Path.Combine(root, ProjectLayout.AmpleFolder, "history.db");
        if (!fs.FileExists(file)) return true;
        try
        {
            using SqliteConnection c = TakeDatabase.OpenReadOnly(file);
            return (long)Scalar(c, "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = 'h_lines'")! == 0 || (long)Scalar(c, "SELECT COUNT(*) FROM h_lines")! == 0;
        }
        catch (SqliteException)
        {
            return false;
        }
    }

    /// <summary>
    /// Says what stands in the way when <see cref="OpenForReading"/> gives null and <see cref="HasNone"/> is false: that the history is of an older AMPLE or not
    /// complete (opening it to write completes it), or what the database itself said when it could not be opened or read. Writes nothing.
    /// </summary>
    /// <param name="fs">The file system.</param>
    /// <param name="root">The project folder.</param>
    /// <returns>Whether opening it to write is what helps, and the reason in words.</returns>
    public static (bool Completes, string Reason) WhyNotRead(IFileSystem fs, string root)
    {
        ArgumentNullException.ThrowIfNull(fs);
        try
        {
            using SqliteConnection c = TakeDatabase.OpenReadOnly(Path.Combine(root, ProjectLayout.AmpleFolder, "history.db"));
            Scalar(c, "SELECT COUNT(*) FROM sqlite_master");
            return (true, "it is not complete, or from an older AMPLE");
        }
        catch (Exception ex) when (ex is SqliteException or IOException or UnauthorizedAccessException)
        {
            return (false, ex.Message);   // also a file that cannot be opened at all: the reason is said, status does not end in a crash
        }
    }

    /// <summary>Gets the name of the line the working files belong to.</summary>
    public string CurrentLine => Run(c => (string)Scalar(c, "SELECT value FROM h_state WHERE key = 'current'")!);

    /// <summary>Lists the lines.</summary>
    public IReadOnlyList<LineInfo> Lines() => Run(c => Query(c, "SELECT name, kind, head, archived FROM h_lines ORDER BY name", r => new LineInfo(r.GetString(0), r.GetString(1), r.GetString(2), r.GetInt64(3) != 0)));

    /// <summary>Lists tags as name and node id.</summary>
    public IReadOnlyList<(string Name, string NodeId, string Reason)> Tags() => Run(c => Query(c, "SELECT name, node_id, reason FROM h_tags ORDER BY name", r => (r.GetString(0), r.GetString(1), r.GetString(2))));

    /// <summary>Gets a node.</summary>
    public NodeInfo Node(string nodeId) => Run(c => Query(c, "SELECT n.node_id, n.parent_id, n.kind, n.message, n.at, n.files_json, n.reclaimed, r.sequence FROM h_nodes n LEFT JOIN h_node_redux r ON r.node_id = n.node_id WHERE n.node_id = $id", ReadNode, ("$id", nodeId)).FirstOrDefault()) ?? throw new AmpleException("AMP5243", $"There is no history node {nodeId}.");

    /// <summary>Lists every node of every line, oldest first (the history view draws the graph from this).</summary>
    public IReadOnlyList<NodeInfo> AllNodes()
    {
        IReadOnlyList<NodeInfo> all = Run(c => Query(c, "SELECT n.node_id, n.parent_id, n.kind, n.message, n.at, n.files_json, n.reclaimed, r.sequence "
            + "FROM h_nodes n LEFT JOIN h_node_redux r ON r.node_id = n.node_id ORDER BY n.rowid", ReadNode));
        Dictionary<string, string> others = Others(all), restores = Restores(all);
        if (others.Count == 0 && restores.Count == 0) return all;
        // Per merge the open branches that have it behind them. A merge that a restore took back is on the way to the newest checkpoint of an open branch and behind
        // none of them any more. (A merge that only a dropped branch has behind it is not "taken back" in any history, and no open branch holds it.)
        Dictionary<string, List<string>> holders = new(StringComparer.Ordinal);
        HashSet<string> onTheWay = [];
        if (others.Count > 0)
        {
            Dictionary<string, NodeInfo> byId = all.ToDictionary(n => n.NodeId, StringComparer.Ordinal);
            foreach (LineInfo line in Lines().Where(l => !l.Archived))
            {
                foreach (string id in Behind(byId, others, restores, line.Head).Where(others.ContainsKey))
                {
                    if (!holders.TryGetValue(id, out List<string>? names)) holders[id] = names = [];
                    names.Add(line.Name);
                }

                if (restores.Count > 0) onTheWay.UnionWith(Behind(byId, others, NoRestores, line.Head));
            }
        }

        return [.. all.Select(n => n with
        {
            OtherId = others.GetValueOrDefault(n.NodeId),
            RestoredId = restores.GetValueOrDefault(n.NodeId),
            Undone = others.ContainsKey(n.NodeId) && onTheWay.Contains(n.NodeId) && !holders.ContainsKey(n.NodeId),
            HeldBy = others.ContainsKey(n.NodeId) ? holders.GetValueOrDefault(n.NodeId) ?? [] : null,
        })];
    }

    /// <summary>Lists the newest nodes of a line, newest first.</summary>
    public IReadOnlyList<NodeInfo> Log(string line, int max = 20)
    {
        List<NodeInfo> list = [];
        string? id = LineOf(line).Head;
        while (id is not null && list.Count < max)
        {
            NodeInfo n = Node(id);
            list.Add(n);
            id = n.ParentId;
        }

        return list;
    }

    /// <summary>Resolves a line name, tag name, node id or unique node-id prefix to a node.</summary>
    public NodeInfo Resolve(string reference)
    {
        ArgumentNullException.ThrowIfNull(reference);

        // line:NAME and tag:NAME say which one is meant when a line and a tag have the same name
        if (reference.StartsWith("line:", StringComparison.Ordinal))
        {
            string name = reference["line:".Length..];
            LineInfo? named = Lines().FirstOrDefault(l => l.Name == name);
            return named is not null ? Node(named.Head) : throw new AmpleException("AMP5243", $"'{name}' is not a branch.");
        }

        if (reference.StartsWith("tag:", StringComparison.Ordinal))
        {
            string name = reference["tag:".Length..];
            string? tagged = Run(c => Scalar(c, "SELECT node_id FROM h_tags WHERE name = $n", ("$n", name)) as string);
            return tagged is not null ? Node(tagged) : throw new AmpleException("AMP5243", $"'{name}' is not a tag.");
        }

        LineInfo? line = Lines().FirstOrDefault(l => l.Name == reference);
        string? tag = Run(c => Scalar(c, "SELECT node_id FROM h_tags WHERE name = $n", ("$n", reference)) as string);
        if (line is not null && tag is not null && line.Head != tag)
        {
            throw new AmpleException(
                "AMP5243",
                $"'{reference}' is both a branch and a tag, and they are at different checkpoints: write line:{reference} or tag:{reference}.");
        }

        if (line is not null)
        {
            return Node(line.Head);
        }

        if (tag is not null)
        {
            return Node(tag);
        }

        List<string> ids = Run(c => Query(c, "SELECT node_id FROM h_nodes WHERE node_id LIKE $p ORDER BY node_id", r => r.GetString(0), ("$p", reference.Replace("%", string.Empty, StringComparison.Ordinal) + "%")));
        if (ids.Count == 1) return Node(ids[0]);
        string why = ids.Count == 0 ? $"'{reference}' is not a branch, a tag or a checkpoint."
            : $"'{reference}' matches {ids.Count.ToString(CultureInfo.InvariantCulture)} checkpoints; give more characters.";
        throw new AmpleException("AMP5243", why);
    }

    /// <summary>Determines whether the working files differ from the head of the current line.</summary>
    public async ValueTask<bool> IsDirtyAsync(CancellationToken cancellationToken = default)
    {
        IReadOnlyDictionary<string, string> head = Node(LineOf(CurrentLine).Head).Files;
        return (await WorkingFileIdsAsync(cancellationToken).ConfigureAwait(false)).Select(f => (f.Key, f.Value)).Order().SequenceEqual(head.Select(f => (f.Key, f.Value)).Order()) is false;
    }

    /// <summary>Lists the source files on the disk that differ from the newest revision of the current line. Nothing is stored.</summary>
    /// <param name="cancellationToken">Stops the reading.</param>
    /// <returns>The files by path: "added" is on the disk only, "removed" in the revision only.</returns>
    public async ValueTask<IReadOnlyList<FileChange>> WorkingChangesAsync(CancellationToken cancellationToken = default)
    {
        IReadOnlyDictionary<string, string> head = Node(LineOf(CurrentLine).Head).Files;
        return Differences(head, await WorkingFileIdsAsync(cancellationToken).ConfigureAwait(false));
    }

    /// <summary>Lists the files of the project that a revision would keep, by project path.</summary>
    /// <param name="fs">The file system.</param>
    /// <param name="root">The project folder.</param>
    /// <returns>The paths.</returns>
    public static IReadOnlyList<string> SourcesOf(IFileSystem fs, string root)
    {
        ArgumentNullException.ThrowIfNull(fs);
        return [.. ListSources(fs, root).Select(f => Path.GetRelativePath(root, f).Replace('\\', '/')).Order(StringComparer.Ordinal)];
    }

    /// <summary>Reads one file as it is in a line, tag or node, or null when that state does not hold it.</summary>
    /// <param name="reference">The line, tag or node.</param>
    /// <param name="path">The project path.</param>
    /// <param name="cancellationToken">Stops the reading.</param>
    /// <returns>The text, or null.</returns>
    public async ValueTask<string?> ReadFileAsync(string reference, string path, CancellationToken cancellationToken = default)
    {
        if (!Resolve(reference).Files.TryGetValue(path, out string? id)) return null;
        if (!bank.DataExists(id)) throw new AmpleException("AMP5247", $"The saved content of {path} is not in the history now: a clean-up moved it to the history archive, or it is gone.");
        await using Stream s = bank.OpenData(id);
        using StreamReader reader = new(s, Encoding.UTF8);
        return await reader.ReadToEndAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Takes a snapshot of the sources on the current line; returns null when nothing changed.</summary>
    public async ValueTask<NodeInfo?> CheckpointAsync(string message, CancellationToken cancellationToken = default)
    {
        if (!await IsDirtyAsync(cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        NodeInfo? made = null;
        await LockedWithStartAsync(
            "history.checkpoint",
            Json(new { message, line = CurrentLine }),
            async start => made = await AdvanceAsync(CurrentLine, "checkpoint", message, null, start.Seq, cancellationToken).ConfigureAwait(false),
            cancellationToken).ConfigureAwait(false);
        return made;
    }

    /// <summary>
    /// Takes a snapshot of some of the changed sources on the current line: every other file stays in it as it was, and stays changed on the disk. Returns null when
    /// none of them changed.
    /// </summary>
    /// <param name="message">The name of the snapshot.</param>
    /// <param name="paths">The project paths that go into it. A path that did not change is left out.</param>
    /// <param name="cancellationToken">Stops it.</param>
    /// <returns>The snapshot, or null.</returns>
    public async ValueTask<NodeInfo?> CheckpointAsync(string message, IReadOnlyCollection<string> paths, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(paths);
        HashSet<string> wanted = new(paths, StringComparer.Ordinal);
        List<FileChange> chosen = [.. (await WorkingChangesAsync(cancellationToken).ConfigureAwait(false)).Where(c => wanted.Contains(c.Path))];
        if (chosen.Count == 0) return null;
        NodeInfo? made = null;
        using IDisposable held = bank.HoldPuts();   // until the checkpoint names what is put here
        await LockedWithStartAsync(
            "history.checkpoint",
            Json(new { message, line = CurrentLine, files = chosen.Select(c => c.Path) }),
            async start =>
            {
                Dictionary<string, string> files = new(Node(LineOf(CurrentLine).Head).Files, StringComparer.Ordinal);
                foreach (FileChange change in chosen)
                {
                    if (change.Change == "removed")
                    {
                        files.Remove(change.Path);
                        continue;
                    }

                    // the path is one that the project itself listed a moment ago (WorkingChangesAsync), never the text of the caller
                    string text = await fs.ReadAllTextAsync(Path.Combine(root, change.Path), cancellationToken).ConfigureAwait(false);
                    files[change.Path] = await bank.PutDataAsync(new MemoryStream(Encoding.UTF8.GetBytes(text)), cancellationToken).ConfigureAwait(false);
                }

                made = await AdvanceAsync(CurrentLine, "checkpoint", message, files, start.Seq, cancellationToken).ConfigureAwait(false);
            },
            cancellationToken).ConfigureAwait(false);
        return made;
    }

    /// <summary>
    /// Puts all files back as they are in a line, tag or node, and keeps that as a new snapshot on the current line. What is on the disk and not in a snapshot yet is
    /// checkpointed first (kind <c>auto</c>). A module that the older state does not hold stays, as in <see cref="GoAsync"/>. Returns null when the files are the same already.
    /// </summary>
    /// <param name="reference">The line, tag or node.</param>
    /// <param name="cancellationToken">Stops it.</param>
    /// <returns>The new snapshot, or null.</returns>
    public ValueTask<NodeInfo?> RestoreRevisionAsync(string reference, CancellationToken cancellationToken = default) =>
        WholeAsync(() => RestoreRevisionLockedAsync(reference, cancellationToken), cancellationToken);

    private async ValueTask<NodeInfo?> RestoreRevisionLockedAsync(string reference, CancellationToken cancellationToken)
    {
        NodeInfo wanted = Resolve(reference);
        Places(wanted.Files);   // refused before anything is saved or written
        string shown = wanted.Message.Length > 0 ? wanted.Message : wanted.NodeId.Replace("node:", string.Empty, StringComparison.Ordinal)[..8];
        NodeInfo? made = null;
        bool same = false;
        await KeptFirstAsync("Automatic checkpoint before restoring " + shown, async () =>
        {
            IReadOnlyDictionary<string, string> now = Node(LineOf(CurrentLine).Head).Files;
            same = Differences(now, wanted.Files).All(c => c.Change == "removed" && c.Path.EndsWith(".module", StringComparison.OrdinalIgnoreCase));
            if (same) return;
            await LockedWithStartAsync(
                "history.restore",
                Json(new { node = wanted.NodeId, line = CurrentLine }),
                async start =>
                {
                    async ValueTask Advance() =>
                        made = await AdvanceAsync(CurrentLine, "checkpoint", RestoredWord + shown, null, start.Seq, cancellationToken, wanted.NodeId, restores: true)
                            .ConfigureAwait(false);
                    await RestoreAndAsync(wanted.Files, null, Advance, cancellationToken).ConfigureAwait(false);
                },
                cancellationToken).ConfigureAwait(false);
        }, cancellationToken).ConfigureAwait(false);
        return same ? null : made;
    }

    /// <summary>Gives a line another name. Its snapshots, and the tags on them, stay as they are. <c>studio</c> and <c>garage</c> keep their names: promote works by them.</summary>
    /// <param name="name">The line.</param>
    /// <param name="to">The new name.</param>
    /// <param name="cancellationToken">Stops it.</param>
    /// <returns>The line with its new name.</returns>
    public ValueTask<LineInfo> RenameLineAsync(string name, string to, CancellationToken cancellationToken = default) =>
        WholeAsync(() => RenameLineLockedAsync(name, to, cancellationToken), cancellationToken);

    private async ValueTask<LineInfo> RenameLineLockedAsync(string name, string to, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(to);
        if (name is "studio" or "garage") throw new AmpleException("AMP5241", $"The branch {name} keeps its name.");
        ActiveLine(name);
        if (Lines().Any(l => l.Name == to)) throw new AmpleException("AMP5241", $"There is already a branch called '{to}'.");
        await LockedAsync("history.line.rename", Json(new { name, to }), () =>
        {
            // one transaction: the line that is open is never one that does not exist
            string sql = "BEGIN IMMEDIATE; UPDATE h_lines SET name = $to WHERE name = $name;"
                + " UPDATE h_state SET value = $to WHERE key = 'current' AND value = $name; COMMIT;";
            Run(c => Exec(c, sql, ("$to", to), ("$name", name)));
            return ValueTask.CompletedTask;
        }, cancellationToken).ConfigureAwait(false);
        return LineOf(to);
    }

    /// <summary>Creates a new line at a node (default: the head of the current line). The working files stay as they are.</summary>
    public ValueTask<LineInfo> ForkAsync(string name, string? from = null, CancellationToken cancellationToken = default) =>
        WholeAsync(() => ForkLockedAsync(name, from, cancellationToken), cancellationToken);

    private async ValueTask<LineInfo> ForkLockedAsync(string name, string? from, CancellationToken cancellationToken)
    {
        if (Lines().Any(l => l.Name == name))
        {
            throw new AmpleException("AMP5241", $"There is already a branch called '{name}'.");
        }

        NodeInfo at = Resolve(from ?? CurrentLine);
        await LockedAsync("history.fork", Json(new { name, from = at.NodeId }), () =>
        {
            Run(c => Exec(c, "INSERT INTO h_lines (name, kind, head, created_at) VALUES ($n, 'work', $h, $at)", ("$n", name), ("$h", at.NodeId), ("$at", Now())));
            return ValueTask.CompletedTask;
        }, cancellationToken).ConfigureAwait(false);
        return LineOf(name);
    }

    /// <summary>Switches the working files to a line. Work that is in no checkpoint gets one first (kind <c>auto</c>), so switching never loses anything.</summary>
    /// <param name="line">The line.</param>
    /// <param name="cancellationToken">Stops it.</param>
    /// <returns>The automatic checkpoint on the line that was left, or null when none was needed.</returns>
    public ValueTask<NodeInfo?> GoAsync(string line, CancellationToken cancellationToken = default) =>
        WholeAsync(() => GoLockedAsync(line, cancellationToken), cancellationToken);

    private async ValueTask<NodeInfo?> GoLockedAsync(string line, CancellationToken cancellationToken)
    {
        LineInfo target = ActiveLine(line);
        Places(Node(target.Head).Files);   // refused before anything is saved or written
        return await KeptFirstAsync("Automatic checkpoint before going to " + line, async () =>
        {
            // read under the lock and after the automatic checkpoint, which moves the head of the open branch: where we go, and what we leave
            string head = LineOf(line).Head, left = LineOf(CurrentLine).Head;
            await LockedAsync("history.go", Json(new { line, head }), async () =>
            {
                await RestoreAndAsync(
                    Node(head).Files,
                    RemovedModules(head, left),
                    () =>
                    {
                        Run(c => Exec(c, "INSERT OR REPLACE INTO h_state (key, value) VALUES ('current', $l)", ("$l", line)));
                        return ValueTask.CompletedTask;
                    },
                    cancellationToken,
                    CurrentLine).ConfigureAwait(false);
            }, cancellationToken).ConfigureAwait(false);
        }, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Reads the files of a line, tag or node without changing anything (a read-only peek).</summary>
    public async ValueTask<IReadOnlyDictionary<string, string>> PeekAsync(string reference, CancellationToken cancellationToken = default)
    {
        NodeInfo n = Resolve(reference);
        // content that a clean-up moved to the history archive (or that is gone) cannot be read here: say so, and where it can be brought back (issue 157)
        string[] missing = [.. n.Files.Where(file => !bank.DataExists(file.Value)).Select(file => file.Key).Order(StringComparer.Ordinal)];
        if (missing.Length > 0)
        {
            throw new AmpleException(
                "AMP5247",
                $"The saved content of {missing.Length} file(s) of this checkpoint ({string.Join(", ", missing.Take(3))}{(missing.Length > 3 ? ", ..." : string.Empty)}) is not in the history now: "
                + "a clean-up moved it to the history archive, or it is gone. Use Bring back in the Branch Manager to restore the branch, then look at it again. Nothing was changed.");
        }

        Dictionary<string, string> texts = [];
        foreach ((string path, string id) in n.Files)
        {
            await using Stream s = bank.OpenData(id);
            using StreamReader reader = new(s, Encoding.UTF8);
            texts[path] = await reader.ReadToEndAsync(cancellationToken).ConfigureAwait(false);
        }

        return texts;
    }

    /// <summary>Lists the file differences from one state to another.</summary>
    public IReadOnlyList<FileChange> Diff(string from, string to)
    {
        return Differences(Resolve(from).Files, Resolve(to).Files);
    }

    private static IReadOnlyList<FileChange> Differences(IReadOnlyDictionary<string, string> a, IReadOnlyDictionary<string, string> b) =>
    [
        .. a.Keys.Union(b.Keys).Order(StringComparer.Ordinal).Select(p =>
            !a.TryGetValue(p, out string? x) ? new FileChange(p, "added") : !b.TryGetValue(p, out string? y) ? new FileChange(p, "removed") : x == y ? null : new FileChange(p, "changed"))
            .OfType<FileChange>(),
    ];

    /// <summary>Creates a locked tag. Moving or removing a tag is a dangerous act (see <see cref="RetagAct"/>).</summary>
    public async ValueTask TagAsync(string name, string reference, string reason, CancellationToken cancellationToken = default) =>
        await WholeAsync(async () =>
        {
            await TagLockedAsync(name, reference, reason, cancellationToken).ConfigureAwait(false);
            return true;
        }, cancellationToken).ConfigureAwait(false);

    private async ValueTask TagLockedAsync(string name, string reference, string reason, CancellationToken cancellationToken)
    {
        if (Tags().Any(t => t.Name == name))
        {
            throw new AmpleException("AMP5240", $"The tag '{name}' exists and is locked. Moving or removing it needs the dangerous-act contract.");
        }

        Quality.QualityService.Enforce(root, bank, clock, "tag");
        NodeInfo n = Resolve(reference);
        await LockedAsync("history.tag", Json(new { name, node = n.NodeId, reason }), () =>
        {
            Run(c => Exec(c, "INSERT INTO h_tags (name, node_id, reason, created_at) VALUES ($n, $id, $r, $at)", ("$n", name), ("$id", n.NodeId), ("$r", reason), ("$at", Now())));
            return ValueTask.CompletedTask;
        }, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Shows what promoting one line into another would change.</summary>
    public IReadOnlyList<FileChange> PreviewPromote(string from = "garage", string to = "studio")
    {
        LineInfo source = ActiveLine(from), target = ActiveLine(to);
        return Differences(Node(target.Head).Files, Node(source.Head).Files);
    }

    /// <summary>
    /// Tells whether a checkpoint was made by the command that began with a record of AMPLE Redux: its change ended, whatever the black box says. If AMPLE Redux of a
    /// project was ever started again from 1 while the history was kept (its folder deleted by hand), an old checkpoint answers for a new record with the same number.
    /// </summary>
    /// <param name="sequence">The number of the start record.</param>
    /// <returns>True when the checkpoint is there.</returns>
    public bool HasCheckpointOf(long sequence) => Run(c => (long)Scalar(c, "SELECT COUNT(*) FROM h_node_redux WHERE sequence = $s", ("$s", sequence))! > 0);

    /// <summary>
    /// Lists the revisions of <paramref name="to"/> whose work is not in <paramref name="from"/>, newest first: promoting takes it out of the working version. The list
    /// ends at a state that <paramref name="from"/> has had itself, so what an earlier promote brought over does not count.
    /// </summary>
    /// <param name="from">The line that is promoted.</param>
    /// <param name="to">The line that is replaced.</param>
    /// <returns>The revisions.</returns>
    public IReadOnlyList<NodeInfo> OnlyOnPromoted(string from = "garage", string to = "studio")
    {
        LineInfo source = LineOf(from), target = LineOf(to);
        IReadOnlyList<NodeInfo> nodes = AllNodes();
        Dictionary<string, NodeInfo> all = nodes.ToDictionary(n => n.NodeId, StringComparer.Ordinal);
        // the states the files of the source were made from, also what came in with a merge. The list is shown as "only on studio, so it leaves the song": work that the
        // source merged and then restored away from is not in its files, so it leaves too and the walk stops at the restore (unlike RemovedModules)
        HashSet<string> known = [.. Behind(all, Others(nodes), Restores(nodes), source.Head).Select(id => StateOf(all[id]))];
        return [.. Up(all, target.Head).TakeWhile(n => !known.Contains(StateOf(n)))];
    }

    // a revision and the ones before it, newest first; a damaged history (a parent that is gone, or that is one of its own children) ends the walk
    private static IEnumerable<NodeInfo> Up(Dictionary<string, NodeInfo> all, string head)
    {
        HashSet<string> seen = new(StringComparer.Ordinal);
        for (string? id = head; id is not null && seen.Add(id) && all.TryGetValue(id, out NodeInfo? node); id = node.ParentId) yield return node;
    }

    // the files of a revision as one text: two revisions with the same files are the same state
    private static string StateOf(NodeInfo n) => string.Join('\n', n.Files.OrderBy(f => f.Key, StringComparer.Ordinal).Select(f => f.Key + "=" + f.Value));

    private LineInfo ActiveLine(string name)
    {
        LineInfo line = LineOf(name);
        return line.Archived ? throw new AmpleException("AMP5242", $"The branch '{name}' is dropped. Bring it back first.") : line;
    }

    /// <summary>
    /// Makes the head of <paramref name="from"/> the new head of <paramref name="to"/> (default garage into studio). The old head stays in the history. Promote is
    /// replace-with-preview, not a merge. When both hold the same files nothing is made and the head of <paramref name="to"/> comes back.
    /// </summary>
    public ValueTask<NodeInfo> PromoteAsync(string from = "garage", string to = "studio", string? expectedHead = null, CancellationToken cancellationToken = default) =>
        WholeAsync(() => PromoteLockedAsync(from, to, expectedHead, cancellationToken), cancellationToken);

    private async ValueTask<NodeInfo> PromoteLockedAsync(string from, string to, string? expectedHead, CancellationToken cancellationToken)
    {
        LineInfo source = ActiveLine(from), target = ActiveLine(to);
        // what was shown in the preview is what is promoted: a revision that arrived on the branch meanwhile makes the person look again (issue 152)
        if (expectedHead is { Length: > 0 } && !string.Equals(source.Head, expectedHead, StringComparison.Ordinal))
        {
            throw new AmpleException("AMP5244", $"The branch {from} has a newer checkpoint than the one that was shown. Look at the preview again, then make it the main branch.");
        }

        if (PreviewPromote(from, to).Count == 0) return Node(target.Head);
        Quality.QualityService.Enforce(root, bank, clock, "promote");
        if (CurrentLine == to) Places(Node(source.Head).Files);   // refused before the head of the line moves
        // the line that is replaced is the one that is open: its files are overwritten below, so what is not saved yet goes into its history first
        string before = target.Kind == "studio" ? $"Automatic checkpoint before making {from} the main branch" : $"Automatic checkpoint before {to} got the files of {from}";
        NodeInfo? made = null;
        async ValueTask Replace() =>
            await LockedWithStartAsync("history.promote", Json(new { from, to, changes = PreviewPromote(from, to).Count }), async start =>
            {
                string message = target.Kind == "studio" ? $"Made {from} the main branch" : $"{to} got the files of {from}";
                IReadOnlyDictionary<string, string> files = Node(source.Head).Files;
                async ValueTask Advance() =>
                    made = await AdvanceAsync(to, "promote", message, files, start.Seq, cancellationToken, source.Head, source.Head).ConfigureAwait(false);
                if (CurrentLine == to) await RestoreAndAsync(files, RemovedModules(source.Head), Advance, cancellationToken).ConfigureAwait(false);
                else await Advance().ConfigureAwait(false);
            }, cancellationToken).ConfigureAwait(false);
        if (CurrentLine == to) await KeptFirstAsync(before, Replace, cancellationToken).ConfigureAwait(false);
        else await Replace().ConfigureAwait(false);
        return made!;
    }

    /// <summary>Archives a line (recoverable). Used by <see cref="DropLineAct"/>.</summary>
    internal void Archive(string name, bool archived, string reason) => Run(c =>
    {
        using IDisposable held = HistoryLock.Take(root, WaitMs);   // a dropped branch stops keeping its checkpoints reachable, a restored one starts again
        Exec(c, "UPDATE h_lines SET archived = $a WHERE name = $n", ("$a", archived ? 1 : 0), ("$n", name));
        Exec(c, "INSERT INTO h_tombstones (kind, name, reason, at, detail) VALUES ($k, $n, $r, $at, $d)", ("$k", archived ? "line-dropped" : "line-restored"), ("$n", name), ("$r", reason), ("$at", Now()), ("$d", LineOf(name).Head));
    });

    /// <summary>
    /// Drops (archives) a line without the contract of a dangerous act: nothing is deleted and <see cref="RestoreLineAsync"/> undoes it. What removes content is the
    /// clean-up, which keeps that contract. <see cref="DropLineAct"/> is the same act for a caller that must be asked (the command line, the web).
    /// </summary>
    /// <param name="name">The line.</param>
    /// <param name="reason">Why, for the tombstone.</param>
    /// <param name="cancellationToken">Stops it before it starts.</param>
    /// <returns>When it is dropped.</returns>
    public async ValueTask DropLineAsync(string name, string reason, CancellationToken cancellationToken = default) =>
        await WholeAsync(async () =>
        {
            await DropLineLockedAsync(name, reason, cancellationToken).ConfigureAwait(false);
            return true;
        }, cancellationToken).ConfigureAwait(false);

    private async ValueTask DropLineLockedAsync(string name, string reason, CancellationToken cancellationToken)
    {
        CheckDrop(name);
        await LockedAsync("history.line.drop", Json(new { name, reason }), () =>
        {
            Archive(name, true, reason);
            return ValueTask.CompletedTask;
        }, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The one rule of which line can be dropped: not studio, not the one that is open, and not one that is dropped already.</summary>
    /// <param name="name">The line.</param>
    internal void CheckDrop(string name)
    {
        LineInfo line = LineOf(name);
        if (line.Kind == "studio") throw new AmpleException("AMP5241", "studio is the main branch and cannot be dropped.");
        if (CurrentLine == name) throw new AmpleException("AMP5242", $"You are working on '{name}'. Go to another branch first.");
        if (line.Archived) throw new AmpleException("AMP5242", $"The branch '{name}' is dropped already.");
    }

    /// <summary>Restores a dropped line.</summary>
    public async ValueTask RestoreLineAsync(string name, string reason, CancellationToken cancellationToken = default) =>
        await WholeAsync(async () =>
        {
            await RestoreLineLockedAsync(name, reason, cancellationToken).ConfigureAwait(false);
            return true;
        }, cancellationToken).ConfigureAwait(false);

    private async ValueTask RestoreLineLockedAsync(string name, string reason, CancellationToken cancellationToken)
    {
        LineInfo line = LineOf(name);
        await LockedAsync("history.line.restore", Json(new { name, reason }), async () =>
        {
            await BringBackContentAsync(line, cancellationToken).ConfigureAwait(false);
            Archive(name, false, reason);
        }, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Puts the content of a dropped line back into the takebank from <c>.ample/history-archive</c> when a clean-up removed it; content that is not archived is left as it is (going there then fails with AMP5246).</summary>
    private async ValueTask BringBackContentAsync(LineInfo line, CancellationToken cancellationToken)
    {
        for (string? id = line.Head; id is not null; id = Node(id).ParentId)
        {
            NodeInfo node = Node(id);
            bool complete = true;
            foreach (string blob in node.Files.Values.Distinct())
            {
                if (bank.DataExists(blob))
                {
                    continue;
                }

                string? file = HistoryArchive.Find(root, blob);
                if (file is not null)
                {
                    await using FileStream s = File.OpenRead(file);
                    if (string.Equals(await bank.PutDataAsync(s, cancellationToken).ConfigureAwait(false), blob, StringComparison.Ordinal))
                    {
                        continue;
                    }
                }

                complete = false;
            }

            if (complete && node.Reclaimed)
            {
                OwnersChangeWith(c => Exec(c, "UPDATE h_nodes SET reclaimed = 0 WHERE node_id = $id", ("$id", id)));
            }
        }
    }

    /// <summary>Moves or removes a tag (dangerous act body).</summary>
    internal void MoveTag(string name, string? newNode, string reason) => Run(c =>
    {
        using IDisposable held = HistoryLock.Take(root, WaitMs);   // a tag keeps a checkpoint reachable
        string old = (string?)Scalar(c, "SELECT node_id FROM h_tags WHERE name = $n", ("$n", name)) ?? throw new AmpleException("AMP5243", $"There is no tag '{name}'.");
        if (newNode is null)
        {
            Exec(c, "DELETE FROM h_tags WHERE name = $n", ("$n", name));
        }
        else
        {
            Exec(c, "UPDATE h_tags SET node_id = $id WHERE name = $n", ("$id", newNode), ("$n", name));
        }

        Exec(c, "INSERT INTO h_tombstones (kind, name, reason, at, detail) VALUES ('tag-changed', $n, $r, $at, $d)", ("$n", name), ("$r", reason), ("$at", Now()), ("$d", old));
    });

    /// <summary>Computes what a cleanup would remove: nodes that no active line and no tag can reach, and the file contents only they use (content used by a take is never touched).</summary>
    public CleanupPlan PlanCleanup()
    {
        HashSet<string> reachable = ReachableNodes();
        List<NodeInfo> unreachable = [.. Run(c => Query(c, "SELECT n.node_id, n.parent_id, n.kind, n.message, n.at, n.files_json, n.reclaimed, r.sequence FROM h_nodes n LEFT JOIN h_node_redux r ON r.node_id = n.node_id WHERE n.reclaimed = 0", ReadNode)).Where(n => !reachable.Contains(n.NodeId))];
        HashSet<string> keep = [.. reachable.SelectMany(id => Node(id).Files.Values)];
        List<string> free = [.. unreachable.SelectMany(n => n.Files.Values).Distinct().Where(b => !keep.Contains(b) && bank.DataExists(b)).Order(StringComparer.Ordinal)];
        List<string> blobs = [.. free.Where(b => !bank.IsUsedByTake(b))];
        List<string> droppedLines = [];
        HashSet<string> droppedBlobs = [];
        foreach (LineInfo line in Lines().Where(l => l.Archived))
        {
            List<NodeInfo> mine = DroppedLineRevisions(line, reachable, unreachable);
            if (mine.Count > 0)
            {
                droppedLines.Add(line.Name);
                droppedBlobs.UnionWith(mine.SelectMany(n => n.Files.Values));
            }
        }

        // also content that a take uses too and that stays in the store for now: its checkpoint is reclaimed all the same, the take can be removed later, and
        // Bring back then has only the archive
        List<string> archived = [.. free.Where(droppedBlobs.Contains)];
        return new CleanupPlan([.. unreachable.Select(n => n.NodeId)], blobs, blobs.Sum(bank.SizeOfData), droppedLines, archived, archived.Sum(bank.SizeOfData));
    }

    private List<NodeInfo> DroppedLineRevisions(LineInfo line, HashSet<string> reachable, List<NodeInfo> unreachable)
    {
        HashSet<string> open = [.. unreachable.Select(n => n.NodeId)];
        List<NodeInfo> mine = [];
        for (string? id = line.Head; id is not null && open.Contains(id); id = Node(id).ParentId)
        {
            mine.Add(Node(id));
        }

        _ = reachable;
        return mine;
    }

    internal void ExecuteCleanup(CleanupPlan plan, string reason)
    {
        // for the whole run: no checkpoint lands and none becomes reachable (a tag, a branch, Bring back) between what is read here and the last file that goes
        using IDisposable held = HistoryLock.Take(root, WaitMs);
        HashSet<string> reachable = ReachableNodes();
        foreach (string id in plan.Nodes.Where(reachable.Contains))
        {
            throw new AmpleException("AMP5245", $"Node {id} became reachable; the cleanup plan is out of date.");
        }

        HashSet<string> keep = [.. reachable.SelectMany(id => Node(id).Files.Values)];
        HashSet<string> cleaned = new(plan.Nodes, StringComparer.Ordinal);

        // dropped lines are copied to .ample/history-archive and read back BEFORE the first original is removed; a failure here removes nothing
        List<string> toArchive = [.. (plan.ArchivedBlobs ?? []).Where(b => !keep.Contains(b) && bank.DataExists(b) && HistoryArchive.Find(root, b) is null)];
        if (toArchive.Count > 0)
        {
            List<NodeInfo> openNodes = [.. plan.Nodes.Select(Node)];
            List<(string, string, IReadOnlyList<(string, string, IReadOnlyDictionary<string, string>)>)> lines = [];
            foreach (string name in plan.ArchivedLines ?? [])
            {
                LineInfo line = LineOf(name);
                List<(string, string, IReadOnlyDictionary<string, string>)> revisions = [.. DroppedLineRevisions(line, reachable, openNodes).Select(n => (n.NodeId, n.Message, n.Files))];
                lines.Add((name, line.Head, revisions));
            }

            HistoryArchive.Write(root, clock.UtcNow, reason, lines, toArchive, bank.OpenData);
        }

        foreach (string blob in plan.Blobs.Where(b => !keep.Contains(b)))
        {
            if (bank.IsUsedByTake(blob))
            {
                continue;   // a take started using it since the dry run: it stays
            }

            // asked again for every file: a checkpoint that is not of this clean-up and is not reclaimed keeps what it names, also one the plan did not know
            bank.RemoveData(blob, cleaned);
        }

        OwnersChangeWith(c =>
        {
            foreach (string id in plan.Nodes)
            {
                Exec(c, "UPDATE h_nodes SET reclaimed = 1 WHERE node_id = $id", ("$id", id));
            }

            Exec(c, "INSERT INTO h_tombstones (kind, name, reason, at, detail) VALUES ('cleanup', 'cleanup', $r, $at, $d)", ("$r", reason), ("$at", Now()), ("$d", Json(new { nodes = plan.Nodes.Count, blobs = plan.Blobs.Count, plan.Bytes })));
        });
    }

    /// <summary>Gets the tombstones (what was dropped, re-tagged or cleaned up, and why).</summary>
    public IReadOnlyList<(string Kind, string Name, string Reason, string Detail)> Tombstones() => Run(c => Query(c, "SELECT kind, name, reason, detail FROM h_tombstones ORDER BY id", r => (r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3))));

    /// <summary>Gets a line by name.</summary>
    public LineInfo LineOf(string name) => Lines().FirstOrDefault(l => l.Name == name) ?? throw new AmpleException("AMP5243", $"There is no branch '{name}'.");

    /// <summary>Lists the revisions that only this line reaches: no other active line and no tag does.</summary>
    /// <param name="line">The line.</param>
    /// <returns>The revisions, newest first.</returns>
    internal IReadOnlyList<NodeInfo> OnlyOn(string line)
    {
        HashSet<string> others = ReachableNodes(line);
        return [.. Up(AllNodes().ToDictionary(n => n.NodeId, StringComparer.Ordinal), LineOf(line).Head).TakeWhile(n => !others.Contains(n.NodeId))];
    }

    private HashSet<string> ReachableNodes(string? without = null)
    {
        HashSet<string> seen = [];
        Queue<string> todo = new([.. Lines().Where(l => !l.Archived && l.Name != without).Select(l => l.Head), .. Tags().Select(t => t.NodeId)]);
        while (todo.Count > 0)
        {
            string id = todo.Dequeue();
            if (seen.Add(id) && Node(id).ParentId is string parent)
            {
                todo.Enqueue(parent);
            }
        }

        return seen;
    }

    private async ValueTask<NodeInfo> AdvanceAsync(string line, string kind, string message, IReadOnlyDictionary<string, string>? files, long reduxSequence, CancellationToken cancellationToken,
        string? samplesOf = null, string? other = null, bool restores = false)
    {
        using IDisposable held = bank.HoldPuts();   // the files of the snapshot are put before the row that names them
        LineInfo l = LineOf(line);
        NodeInfo node = await SnapshotAsync(kind, message, l.Head, cancellationToken, files).ConfigureAwait(false);
        // a promote and a restore take over what another checkpoint knows: the samples on the disk can be others by now
        HistorySamples.Known? samples = Run(c => HistorySamples.Read(c, samplesOf ?? l.Head));
        // a merge brings files of the other branch: what that one knows of its samples comes along, so one that is gone is still named
        if (samplesOf is null && other is not null) samples = HistorySamples.Both(samples, Run(c => HistorySamples.Read(c, other)));
        if (samplesOf is null) samples = await SamplesOfAsync(node.Files, samples, cancellationToken).ConfigureAwait(false);
        Run(c =>
        {
            using SqliteTransaction all = c.BeginTransaction();   // the checkpoint, what it was merged from and the head of the branch: all of it or nothing
            Exec(c, "INSERT OR IGNORE INTO h_nodes (node_id, parent_id, kind, message, at, files_json) VALUES ($id, $p, $k, $m, $at, $f)", ("$id", node.NodeId), ("$p", node.ParentId), ("$k", kind), ("$m", message), ("$at", Now()), ("$f", JsonSerializer.Serialize(node.Files)));
            Exec(c, "INSERT OR IGNORE INTO h_node_redux (node_id, sequence) VALUES ($id, $seq)", ("$id", node.NodeId), ("$seq", reduxSequence));
            if (samples is not null) HistorySamples.Write(c, node.NodeId, samples);
            if (restores && samplesOf is null) throw new InvalidOperationException("A restore names the checkpoint it put back.");
            if (restores) Exec(c, "INSERT OR IGNORE INTO h_node_restores (node_id, of_id) VALUES ($id, $o)", ("$id", node.NodeId), ("$o", samplesOf));
            if (other is not null) Exec(c, "INSERT OR IGNORE INTO h_node_merges (node_id, other_id) VALUES ($id, $o)", ("$id", node.NodeId), ("$o", other));
            Exec(c, "UPDATE h_lines SET head = $id WHERE name = $n", ("$id", node.NodeId), ("$n", line));
            all.Commit();
        });
        return node with { ReduxSequence = reduxSequence };
    }

    /// <summary>
    /// Lists the samples of a line, tag or node that are gone from the project ("removed") or are another file than when it was made ("changed"). The history keeps
    /// their names and checksums and not the samples. Null when that state does not know them: it is from before AMPLE kept them.
    /// </summary>
    /// <param name="reference">The line, tag or node.</param>
    /// <param name="cancellationToken">Stops the reading.</param>
    /// <returns>The samples, or null.</returns>
    public IReadOnlyList<FileChange>? SampleChanges(string reference, CancellationToken cancellationToken = default)
    {
        string node = Resolve(reference).NodeId;
        return Run(c => HistorySamples.Read(c, node)) is { } known ? HistorySamples.Changes(fs, root, known.Samples, cancellationToken) : null;
    }

    private async ValueTask<HistorySamples.Known> SamplesOfAsync(
        IReadOnlyDictionary<string, string> files, HistorySamples.Known? before, CancellationToken cancellationToken)
    {
        Dictionary<string, string> texts = new(StringComparer.Ordinal);
        foreach ((string path, string id) in files.Where(f => HistorySamples.NamesSamples(f.Key) && bank.DataExists(f.Value)))
        {
            await using Stream s = bank.OpenData(id);
            using StreamReader reader = new(s, Encoding.UTF8);
            texts[path] = await reader.ReadToEndAsync(cancellationToken).ConfigureAwait(false);
        }

        return HistorySamples.Of(fs, root, texts, before, cancellationToken);
    }

    // whether a checkpoint keeps the text of a file itself
    internal static bool IsSource(string path) => SourcePatterns.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);

    private async ValueTask<NodeInfo> SnapshotAsync(string kind, string message, string? parent, CancellationToken cancellationToken, IReadOnlyDictionary<string, string>? files = null)
    {
        Dictionary<string, string> map = [];
        if (files is null)
        {
            foreach ((string path, (string id, _)) in await WorkingFilesAsync(cancellationToken).ConfigureAwait(false))
            {
                map[path] = id;
            }
        }
        else
        {
            foreach ((string p, string id) in files)
            {
                map[p] = id;
            }
        }

        string text = "node\n" + parent + "\n" + string.Join('\n', map.OrderBy(m => m.Key, StringComparer.Ordinal).Select(m => m.Key + "=" + m.Value)) + "\n" + kind + "\n" + message + "\n" + Now();
        string nodeId = "node:" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..32];
        return new NodeInfo(nodeId, parent, kind, message, clock.UtcNow, map, false, null);
    }

    /// <summary>The data id of every source file, without storing anything: the id is the sha256 of the text, the same one that storing it gives. A check for unsaved changes used to write every source file into the takebank (a durable write each), which took seconds on a big project.</summary>
    private async ValueTask<Dictionary<string, string>> WorkingFileIdsAsync(CancellationToken cancellationToken)
    {
        Dictionary<string, string> result = [];
        foreach (string file in ListSources(fs, root))
        {
            string text = await fs.PeekTextAsync(file, cancellationToken).ConfigureAwait(false);   // the Studio looks often: nobody's save fails on it
            result[Path.GetRelativePath(root, file).Replace('\\', '/')] = "sha256:" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
        }

        return result;
    }

    private async ValueTask<Dictionary<string, (string Id, string Text)>> WorkingFilesAsync(CancellationToken cancellationToken)
    {
        Dictionary<string, (string, string)> result = [];
        foreach (string file in ListSources(fs, root))
        {
            string text = await fs.ReadAllTextAsync(file, cancellationToken).ConfigureAwait(false);
            string id = await bank.PutDataAsync(new MemoryStream(Encoding.UTF8.GetBytes(text)), cancellationToken).ConfigureAwait(false);
            result[Path.GetRelativePath(root, file).Replace('\\', '/')] = (id, text);
        }

        return result;
    }

    private static IEnumerable<string> ListSources(IFileSystem fs, string folder)
    {
        foreach (string file in fs.GetFiles(folder).Where(f => SourcePatterns.Contains(Path.GetExtension(f), StringComparer.OrdinalIgnoreCase)))
        {
            yield return file;
        }

        foreach (string dir in fs.GetDirectories(folder).Where(d => !string.Equals(Path.GetFileName(d), ProjectLayout.AmpleFolder, StringComparison.Ordinal)
            && !Ample.Audio.IO.SteeringFiles.IsGit(Path.GetFileName(d))))
        {
            foreach (string file in ListSources(fs, dir))
            {
                yield return file;
            }
        }
    }

    /// <summary>
    /// The files of a revision that going to it may write. The history of a received project can name any file (security finding 220). What lies in .git is left alone: a branch
    /// or a tool of git can have a file there with an extension of the sources, so a snapshot of before that rule can hold one. Any other place that a command does not write to
    /// refuses the whole revision, before the first file changes.
    /// </summary>
    /// <exception cref="AmpleException">AMP5201, AMP5202 or AMP5203.</exception>
    private Dictionary<string, string> Places(IReadOnlyDictionary<string, string> files)
    {
        CommandContext context = new(fs, root, clock);
        Dictionary<string, string> places = files.Where(f => !Ample.Audio.IO.SteeringFiles.IsGit(f.Key)).ToDictionary(StringComparer.Ordinal);
        foreach (string path in places.Keys) CommandPath.Resolve(context, path, ownFiles: false);

        // two names of the revision that are one file on this disk (made where they are two): the second would be written into the first, and the next checkpoint
        // would record the first as removed. Refused before a file changes and before the automatic checkpoint; on a disk that tells them apart nothing is refused.
        foreach (IGrouping<string, string> names in places.Keys.GroupBy(DiskNames.Fold, StringComparer.Ordinal).Where(g => g.Count() > 1))
        {
            string[] same = [.. names.Order(StringComparer.Ordinal)];
            if (same.Skip(1).Any(other => (OneFileOnThisDisk?.Invoke(same[0], other) ?? DiskNames.OneFile(root, same[0], other))))
            {
                throw new AmpleException(
                    "AMP5249",
                    $"This version holds {string.Join(" and ", same)}. On this disk those names are one file, so it cannot hold them all. Nothing in the project was changed. "
                    + "Give one of them another name on a computer that tells them apart (Linux), keep that as a checkpoint, then try again here.");
            }
        }

        return places;
    }

    // The files first, then the history that says that they are there: a branch whose head went on without its files would lose the work at its next checkpoint. When the
    // history cannot be written, the files go back.
    private async ValueTask RestoreAndAsync(
        IReadOnlyDictionary<string, string> target, IReadOnlySet<string>? removed, Func<ValueTask> record, CancellationToken cancellationToken,
        string? stillOn = null)
    {
        string before = Where();
        List<(string Path, string? Before, string? Written)> changed = await RestoreAsync(target, cancellationToken, removed, stillOn).ConfigureAwait(false);
        try
        {
            await record().ConfigureAwait(false);
            AfterRecord?.Invoke();
        }
        catch (Exception first)
        {
            // An error can come after the history moved (the answer to a commit that landed, anything after it). The files belong to where the history is now:
            // putting them back then would leave a branch that holds files the folder does not. The caller has the lock, so nobody else moved it.
            if (!Moved(before)) await PutBackAsync(changed, first, stillOn).ConfigureAwait(false);
            throw;
        }
    }

    // the open branch and where every branch is: what a record of RestoreAndAsync changes
    private string Where() => CurrentLine + "\n" + string.Join("\n", Lines().Select(l => l.Name + "=" + l.Head));

    private bool Moved(string before)
    {
        try
        {
            return Where() != before;
        }
        catch (Exception ex) when (ex is Microsoft.Data.Sqlite.SqliteException or IOException or AmpleException)
        {
            return false;   // the history cannot be read: as before, the files go back to what the person had
        }
    }

    // the modules that a branch held once and holds no more: it removed them. One that none of its checkpoints held says nothing: they may be from before modules were kept
    // left: the head of the branch that is left. A branch whose checkpoints hold modules says what it has, so a module of the other one does not go along; it is in
    // that branch's head and comes back there. A branch that never held a module says nothing
    private HashSet<string> RemovedModules(string head, string? left = null)
    {
        IReadOnlyList<NodeInfo> all = AllNodes();
        Dictionary<string, NodeInfo> byId = all.ToDictionary(n => n.NodeId, StringComparer.Ordinal);
        Dictionary<string, string> others = all.Where(n => n.OtherId is not null).ToDictionary(n => n.NodeId, n => n.OtherId!, StringComparer.Ordinal);
        // by parents and merges, through every restore: "held once" asks for the past of the branch. What its files were made from (the walk of a merge) would forget a
        // module that was made and removed between a restore and the checkpoint it put back
        HashSet<string> held = [.. Behind(byId, others, NoRestores, head).SelectMany(id => byId[id].Files.Keys).Where(p => p.EndsWith(".module", StringComparison.OrdinalIgnoreCase))];
        if (left is not null && held.Count > 0) held.UnionWith(byId[left].Files.Keys.Where(p => p.EndsWith(".module", StringComparison.OrdinalIgnoreCase)));
        held.ExceptWith(byId[head].Files.Keys);
        return held;
    }

    // removed: the files that were taken out on purpose. Any other module that the target does not hold stays, see below
    private async ValueTask<List<(string Path, string? Before, string? Written)>> RestoreAsync(
        IReadOnlyDictionary<string, string> target, CancellationToken cancellationToken, IReadOnlySet<string>? removed = null, string? stillOn = null)
    {
        Dictionary<string, (string Id, string Text)> working = await WorkingFilesAsync(cancellationToken).ConfigureAwait(false);
        target = Places(target);

        // every caller made sure that the open branch holds what is on the disk. A save takes no lock: one that landed since is in no checkpoint, so nothing is
        // replaced. (What lands between this read and a single write below is not seen: only a lock on the files themselves could, see the risk register.)
        IReadOnlyDictionary<string, string> held = Node(LineOf(CurrentLine).Head).Files;
        if (working.Count != held.Count || working.Any(w => !held.TryGetValue(w.Key, out string? id) || id != w.Value.Id)) throw new FilesChangedException();

        bool OneFile(string a, string b) => OneFileOnThisDisk?.Invoke(a, b) ?? DiskNames.OneFile(root, a, b);

        // check that everything needed is still there before touching a single working file (a clean-up may have reclaimed the content of a dropped line)
        foreach ((string path, string id) in target)
        {
            if ((!working.TryGetValue(path, out (string Id, string Text) have) || have.Id != id) && !bank.DataExists(id))
            {
                throw new AmpleException("AMP5246", $"The saved content of {path} is gone (a history clean-up removed it), so this version cannot be restored. Nothing in the project was changed.");
            }
        }

        // the files are written and deleted one by one: when one fails, the ones that were already changed are put back,
        // so a failed switch leaves the project as it was and not a mixture of two versions
        List<(string Path, string? Before, string? Written)> changed = [];
        try
        {
            // a module is never deleted by going back: a revision made before modules were part of the history
            // cannot tell "no module" from "not recorded"
            List<string> gone = [.. working.Keys.Where(
                p => !target.ContainsKey(p) && (!p.EndsWith(".module", StringComparison.OrdinalIgnoreCase) || removed?.Contains(p) == true))];

            // a name that differs from one that is written only in its case is the same file on a disk that does not tell them apart (Windows, macOS): it goes first.
            // Deleted after the write it would take the file that was just written
            // The names are compared without case and with one way to write an accent (macOS). A module that stays is not in `gone`; where the disk takes its name
            // for one that is written, it is that file under its old name: it gets the new name (a rename, not a removal; on a disk that tells them apart it stays).
            Dictionary<string, string> written = target.Keys.GroupBy(DiskNames.Fold, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
            HashSet<string> leaving = new(gone, StringComparer.Ordinal);
            List<string> first = [.. working.Keys.Where(p => !target.ContainsKey(p) && written.TryGetValue(DiskNames.Fold(p), out string? to)
                && (leaving.Contains(p) || OneFile(p, to)))];
            foreach (string path in first)
            {
                changed.Add((path, working[path].Text, null));
                await Bus.ExecuteAsync(new DeleteFileCommand(path), cancellationToken).ConfigureAwait(false);
            }

            // a folder that held only such files goes with them: left there, the disk that takes the names for one would write the files back into it under its old name
            foreach (string path in first.OrderByDescending(p => p.Length)) DropEmptyFolders(path);
            HashSet<string> wentFirst = new(first, StringComparer.Ordinal);

            foreach ((string path, string id) in target)
            {
                if (!working.TryGetValue(path, out (string Id, string Text) w) || w.Id != id)
                {
                    await using Stream s = bank.OpenData(id);
                    using StreamReader reader = new(s, Encoding.UTF8);
                    string text = await reader.ReadToEndAsync(cancellationToken).ConfigureAwait(false);
                    changed.Add((path, working.TryGetValue(path, out (string Id, string Text) before) ? before.Text : null, text));
                    await Bus.ExecuteAsync(new WriteFileCommand(path, text), cancellationToken).ConfigureAwait(false);
                }
            }

            foreach (string path in gone.Where(p => !wentFirst.Contains(p)))
            {
                changed.Add((path, working[path].Text, null));
                await Bus.ExecuteAsync(new DeleteFileCommand(path), cancellationToken).ConfigureAwait(false);
            }

            return changed;
        }
        catch (Exception first)
        {
            await PutBackAsync(changed, first, stillOn).ConfigureAwait(false);
            throw;
        }
    }

    // The folders that held only this file, from the inside out. A folder with anything in it, also a file that the history does not keep, stays.
    private void DropEmptyFolders(string path)
    {
        for (int cut = path.LastIndexOf('/'); cut > 0; cut = path.LastIndexOf('/', cut - 1))
        {
            try
            {
                string folder = CommandPath.Resolve(new CommandContext(fs, root, clock), path[..cut], ownFiles: false);
                if (!fs.DirectoryExists(folder) || fs.GetFiles(folder).Count > 0 || fs.GetDirectories(folder).Count > 0) return;
                fs.DeleteDirectory(folder, false);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or AmpleException)
            {
                return;   // the folder stays: the files are right, only a name can keep its old case
            }
        }
    }

    /// <summary>
    /// Puts back the files that a failed restore had already changed: the earlier text, or removed when the file was new.
    /// </summary>
    /// <param name="changed">What was changed, with the text of before.</param>
    /// <param name="first">What stopped the command.</param>
    /// <param name="stillOn">For a switch of branches, the branch that is still open; null for a command that was to change a branch.</param>
    /// <exception cref="AmpleException">AMP5248 when a file is not as it was: it names them, with <paramref name="first"/> inside.</exception>
    private async ValueTask PutBackAsync(List<(string Path, string? Before, string? Written)> changed, Exception first, string? stillOn)
    {
        List<string> stuck = [];
        int others = 0;
        for (int i = changed.Count - 1; i >= 0; i--)
        {
            (string path, string? before, string? written) = changed[i];
            // only what still holds what the command wrote is put back: a save made meanwhile (an editor) is newer than both, and stays
            if (await IsAsBeforeAsync(path, before).ConfigureAwait(false)) continue;
            if (!await IsAsBeforeAsync(path, written).ConfigureAwait(false))
            {
                stuck.Add(path);
                others++;
                continue;
            }

            try
            {
                if (before is null)
                {
                    await Bus.ExecuteAsync(new DeleteFileCommand(path), CancellationToken.None).ConfigureAwait(false);
                    DropEmptyFolders(path);   // the folder that the write made: the file that comes back may have it under a name in another case
                }
                else
                {
                    await Bus.ExecuteAsync(new WriteFileCommand(path, before), CancellationToken.None).ConfigureAwait(false);
                }
            }
            catch (Exception)
            {
                // of every kind: this clean-up must finish, and the first error is the one that goes on. A file whose write failed before it changed
                // anything is as it was
                if (!await IsAsBeforeAsync(path, before).ConfigureAwait(false)) stuck.Add(path);
            }
        }

        if (stuck.Count == 0) return;
        stuck.Sort(StringComparer.Ordinal);
        const int Shown = 10;
        string names = string.Join(", ", stuck.Take(Shown)) + (stuck.Count > Shown ? $" and {stuck.Count - Shown} more" : string.Empty);
        string where = stillOn is null ? "The branch did not move" : $"You are still on {stillOn}";
        AmpleException mixed = new(
            "AMP5248",
            $"{first.Message} The project could not be put back as it was; not as before: {names}. "
            + $"{where}: its last checkpoint holds these files as they were (a file that was not there before can be deleted)."
            + (others > 0 ? " What was saved or could not be read meanwhile is left as it is." : string.Empty),
            first);
        mixed.Data["files"] = stuck.ToArray();   // all of them, also when the message names only some
        throw mixed;
    }

    private async ValueTask<bool> IsAsBeforeAsync(string path, string? before)
    {
        try
        {
            string full = Path.Combine(root, path);   // a path that was just written through the command bus, which checked it
            if (!fs.FileExists(full)) return before is null;
            return before is not null && await fs.ReadAllTextAsync(full, CancellationToken.None).ConfigureAwait(false) == before;
        }
        catch (Exception)
        {
            return false;   // what cannot be read is not known to be as it was
        }
    }

    private CommandBus Bus => journaled ?? throw new InvalidOperationException("This history was opened to read.");

    /// <summary>How long <see cref="TryHoldStill"/> waits: longer than a checkpoint, an autosave or another short write of this program has the lock.</summary>
    public const int StillWaitMs = 2000;

    /// <summary>
    /// Takes the lock of the history: while it is held no merge, promote or other write of the history is under way anywhere. It waits a short time, because
    /// this program itself has the lock for a moment now and then (a first checkpoint, an autosave); a merge of another AMPLE has it for longer.
    /// </summary>
    /// <param name="waitMs">How long to wait.</param>
    /// <returns>The lock, to dispose; null when another flow or another AMPLE still has it after the wait.</returns>
    public IDisposable? TryHoldStill(int waitMs = StillWaitMs) => HistoryLock.TryTake(root, waitMs);

    /// <summary>Gets or sets how long a write of this history waits for another write or a clean-up, before it fails with nothing changed (AMP5204).</summary>
    internal int LockWaitMs { get; set; } = HistoryLock.DefaultWaitMs;

    // a shorter wait for one call and what it calls (TryCheckpointAsync)
    private static readonly AsyncLocal<int?> ShortWait = new();

    private int WaitMs => Math.Min(LockWaitMs, ShortWait.Value ?? int.MaxValue);

    /// <summary>
    /// Gets what there is to say beside "saved" while no checkpoint can be made in this project: the lock file of the history cannot be made. Null when it can
    /// (also while the history is busy). Asked again at every save, so it is said for as long as it holds and not after.
    /// </summary>
    /// <returns>The line for the person, or null.</returns>
    public string? WhyNoCheckpoint() =>
        HistoryLock.CannotLockIn(root) is { } folder ? $"No checkpoint: AMPLE cannot make its lock file in {folder}. Check the rights of that folder." : null;

    /// <summary>
    /// A checkpoint that nobody asked for (an autosave, the one before a save): made when the history is free, and left for later when it is being changed or
    /// cleaned up right now. Nothing is half then: the working files are as they were, and the next checkpoint holds what this one would have.
    /// </summary>
    /// <param name="message">Its name.</param>
    /// <param name="cancellationToken">Stops it.</param>
    /// <returns>False when the history was busy and no checkpoint was made; true otherwise (also when nothing had changed).</returns>
    /// <exception cref="AmpleException">AMP5614 when the lock file of the history cannot be made: that is not "busy", and the next time will not be better.</exception>
    public async ValueTask<bool> TryCheckpointAsync(string message, CancellationToken cancellationToken = default)
    {
        ShortWait.Value = 2000;
        try
        {
            await CheckpointAsync(message, cancellationToken).ConfigureAwait(false);
            return true;
        }
        catch (AmpleException busy) when (busy.DiagnosticCode == "AMP5204")
        {
            return false;
        }
        finally
        {
            ShortWait.Value = null;
        }
    }

    // A command that looks first and writes later (go, restore, promote, merge, and every one that checks a name or a checkpoint first) has the lock
    // for all of it: what it read of the branches and of the folder is still so
    // when it writes. Nothing under it waits for a person or for a network. What it calls takes nothing again (HeldHere).
    private async ValueTask<T> WholeAsync<T>(Func<ValueTask<T>> work, CancellationToken cancellationToken)
    {
        if (HistoryLock.HeldHere(root)) return await work().ConfigureAwait(false);
        using HistoryLock.Holder held = await HistoryLock.TakeAsync(root, WaitMs, cancellationToken).ConfigureAwait(false);
        using IDisposable mine = held.Mark();
        return await work().ConfigureAwait(false);
    }

    /// <summary>How often a command makes its automatic checkpoint again because a save landed right before it replaced the files.</summary>
    internal const int KeepTries = 3;

    // What is in no checkpoint gets one, then the files are replaced. A save takes no lock of the history: one that lands between the two is seen by RestoreAsync
    // (FilesChanged, before it changed a file), and gets its checkpoint in the next round. A person who types while they switch can get up to KeepTries checkpoints.
    private async ValueTask<NodeInfo?> KeptFirstAsync(string message, Func<ValueTask> replace, CancellationToken cancellationToken)
    {
        NodeInfo? kept = null;
        for (int round = 1; ; round++)
        {
            if (await IsDirtyAsync(cancellationToken).ConfigureAwait(false))
            {
                await LockedWithStartAsync(
                    "history.checkpoint",
                    Json(new { message, line = CurrentLine, auto = true }),
                    async start => kept = await AdvanceAsync(CurrentLine, "auto", message, null, start.Seq, cancellationToken).ConfigureAwait(false),
                    cancellationToken).ConfigureAwait(false);
            }

            try
            {
                await replace().ConfigureAwait(false);
                return kept;
            }
            catch (FilesChangedException) when (round < KeepTries)
            {
                // again: the save that landed is on the disk, and the next round keeps it
            }
            catch (FilesChangedException)
            {
                throw new AmpleException(
                    "AMP5244",
                    "The files of this project keep changing while AMPLE wants to replace them. Nothing was changed. Wait until nothing saves them, then try again.");
            }
        }
    }

    // the files on the disk are not what the open branch holds, right before they are replaced: a save landed after the look. Nothing was changed yet.
    // Its text is what the failed record of that round says in the journal
    private sealed class FilesChangedException()
        : Exception("A file of the project was saved at the moment AMPLE wanted to replace the files. Nothing was changed; the save is kept first.");

    // Every write of the history goes through one of these two (or takes the lock itself: Archive, MoveTag, ExecuteCleanup, the first snapshot): it has the
    // lock of the history from before its record in the journal until its rows are in. Inside a flow that has the lock, nothing is taken again.
    private async ValueTask LockedAsync(string kind, string payloadJson, Func<ValueTask> action, CancellationToken cancellationToken = default)
    {
        if (HistoryLock.HeldHere(root))
        {
            await Bus.RunAsync(kind, payloadJson, action, cancellationToken).ConfigureAwait(false);
            return;
        }

        using HistoryLock.Holder held = await HistoryLock.TakeAsync(root, WaitMs, cancellationToken).ConfigureAwait(false);
        using IDisposable mine = held.Mark();
        await Bus.RunAsync(kind, payloadJson, action, cancellationToken).ConfigureAwait(false);
    }

    private async ValueTask<JournalRecord> LockedWithStartAsync(string kind, string payloadJson, Func<JournalRecord, ValueTask> action, CancellationToken cancellationToken = default)
    {
        if (HistoryLock.HeldHere(root)) return await Bus.RunWithStartRecordAsync(kind, payloadJson, action, cancellationToken).ConfigureAwait(false);
        using HistoryLock.Holder held = await HistoryLock.TakeAsync(root, WaitMs, cancellationToken).ConfigureAwait(false);
        using IDisposable mine = held.Mark();
        return await Bus.RunWithStartRecordAsync(kind, payloadJson, action, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>A seam for tests (null in production): answers for the disk whether two paths of the project are one file there.</summary>
    internal Func<string, string, bool>? OneFileOnThisDisk { get; set; }

    /// <summary>A seam for tests (null in production): runs right after the history recorded a change of the files, as an error that comes after the commit.</summary>
    internal Action? AfterRecord { get; set; }

    /// <summary>A seam for tests (null in production): runs between the counter of ownership and the rows it is raised for, inside their transaction.</summary>
    internal Action? WhileOwnersChange { get; set; }

    // The counter and the rows it is raised for change together or not at all: a reader that keeps a picture under the counter (Takebank.HistoryOwners, which reads
    // both in one read transaction) never sees the new counter with the old rows.
    private void OwnersChangeWith(Action<SqliteConnection> rows) => Run(c =>
    {
        Exec(c, "BEGIN IMMEDIATE");
        try
        {
            OwnersChange(c);
            WhileOwnersChange?.Invoke();
            rows(c);
            Exec(c, "COMMIT");
        }
        catch
        {
            Exec(c, "ROLLBACK");
            throw;
        }
    });

    // said under the lock, with the rows in one transaction (OwnersChangeWith): who keeps a picture of what the checkpoints own reads it again
    private static void OwnersChange(SqliteConnection c) =>
        Exec(c, "INSERT INTO h_state (key, value) VALUES ('owners', '1') ON CONFLICT(key) DO UPDATE SET value = CAST(CAST(value AS INTEGER) + 1 AS TEXT)");

    private SqliteConnection Connect() => journaled is null ? TakeDatabase.OpenReadOnly(dbPath) : TakeDatabase.Open(dbPath);

    private T Run<T>(Func<SqliteConnection, T> action)
    {
        try
        {
            using SqliteConnection c = Connect();
            return action(c);
        }
        catch (SqliteException ex)
        {
            if (AmpleException.FromTrigger(ex) is { } raised)
            {
                throw raised;
            }

            throw;
        }
    }

    private void Run(Action<SqliteConnection> action) => Run<int>(c =>
    {
        action(c);
        return 0;
    });

    private string Now() => clock.UtcNow.UtcDateTime.ToString("O", CultureInfo.InvariantCulture);

    private static string Json(object value) => JsonSerializer.Serialize(value);

    private static NodeInfo ReadNode(SqliteDataReader r) => new(r.GetString(0), r.IsDBNull(1) ? null : r.GetString(1), r.GetString(2), r.GetString(3), DateTimeOffset.Parse(r.GetString(4), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind), JsonSerializer.Deserialize<Dictionary<string, string>>(r.GetString(5))!, r.GetInt64(6) != 0, r.IsDBNull(7) ? null : r.GetInt64(7));

    private static List<T> Query<T>(SqliteConnection c, string sql, Func<SqliteDataReader, T> read, params (string Name, object? Value)[] parameters)
    {
        using SqliteCommand cmd = c.CreateCommand();
        cmd.CommandText = sql;
        foreach ((string name, object? value) in parameters)
        {
            cmd.Parameters.AddWithValue(name, value ?? DBNull.Value);
        }

        using SqliteDataReader r = cmd.ExecuteReader();
        List<T> list = [];
        while (r.Read())
        {
            list.Add(read(r));
        }

        return list;
    }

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

    private static void Exec(SqliteConnection c, string sql, params (string Name, object? Value)[] parameters)
    {
        using SqliteCommand cmd = c.CreateCommand();
        cmd.CommandText = sql;
        foreach ((string name, object? value) in parameters)
        {
            cmd.Parameters.AddWithValue(name, value ?? DBNull.Value);
        }

        cmd.ExecuteNonQuery();
    }
}
