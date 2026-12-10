using System.IO;
using Ample.Storage.Projects;
using Microsoft.Data.Sqlite;

namespace Ample.Serendipity;

/// <summary>A branch (a line of the project history) as the Outline lists it.</summary>
/// <param name="Name">The name.</param>
/// <param name="Head">The newest revision.</param>
/// <param name="Archived">Whether it was dropped (it can be brought back).</param>
public sealed record OutlineLine(string Name, string Head, bool Archived);

/// <summary>A locked tag of the project history.</summary>
/// <param name="Name">The name.</param>
/// <param name="NodeId">The revision it names.</param>
/// <param name="Reason">Why it was made.</param>
public sealed record OutlineTag(string Name, string NodeId, string Reason);

/// <summary>A revision of the project history (only what the Outline needs).</summary>
/// <param name="NodeId">The id.</param>
/// <param name="ParentId">The revision before it, or null for the first.</param>
/// <param name="Message">Its note.</param>
/// <param name="At">When it was made (as the history writes it), or empty.</param>
/// <param name="Kind">What made it (start, checkpoint, promote, ...), or empty.</param>
public sealed record OutlineNode(string NodeId, string? ParentId, string Message, string At = "", string Kind = "");

/// <summary>The project history the Outline reads: the lines, the tags, the revisions (oldest first) and the line the working files belong to.</summary>
/// <param name="Current">The current line.</param>
/// <param name="Lines">The lines.</param>
/// <param name="Tags">The tags.</param>
/// <param name="Nodes">The revisions in the order they were made.</param>
public sealed record OutlineHistory(string Current, IReadOnlyList<OutlineLine> Lines, IReadOnlyList<OutlineTag> Tags, IReadOnlyList<OutlineNode> Nodes)
{
    /// <summary>Gets an empty history (a project without one yet).</summary>
    public static OutlineHistory Empty { get; } = new(string.Empty, [], [], []);
}

/// <summary>One row of the Branches list: the name with its depth, the marks and the note of its newest revision.</summary>
/// <param name="Name">The line.</param>
/// <param name="Depth">How far it is indented.</param>
/// <param name="Studio">Whether it is <c>studio</c> (the real version, marked ★).</param>
/// <param name="Current">Whether the working files belong to it (marked ●).</param>
/// <param name="Note">The note of its newest revision.</param>
/// <param name="Archived">Whether it was dropped.</param>
public sealed record BranchRow(string Name, int Depth, bool Studio, bool Current, string Note, bool Archived)
{
    /// <summary>Gets the text of the row as the web writes it ("└ ★ ● studio").</summary>
    public string Label => $"{(Depth > 0 ? "└ " : string.Empty)}{(Studio ? "★ " : string.Empty)}{(Current ? "● " : string.Empty)}{Name}";
}

/// <summary>
/// The Outline panel's view of the project history (the twin of <c>web/app/history-model.js</c> and <c>appendHistoryStructure</c> in <c>web/app/history.js</c>): which
/// line a revision belongs to, the line a line was forked from, the path from the root line to the current one and its direct sub-branches. The history is read from
/// <c>.ample/history.db</c> read-only (the native Studio has no history service of its own; nothing is created or changed).
/// </summary>
public static class OutlineModel
{
    /// <summary>Reads the history of a project, or <see cref="OutlineHistory.Empty"/> when it has none (or it cannot be read now).</summary>
    /// <param name="projectRoot">The project folder.</param>
    /// <returns>The history.</returns>
    public static OutlineHistory Read(string projectRoot)
    {
        ArgumentException.ThrowIfNullOrEmpty(projectRoot);
        string file = Path.Combine(projectRoot, ProjectLayout.AmpleFolder, "history.db");   // fixed names only, never text from outside
        if (!File.Exists(file)) return OutlineHistory.Empty;
        try
        {
            string connect = new SqliteConnectionStringBuilder { DataSource = file, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString();
            using SqliteConnection c = new(connect);
            c.Open();
            List<T> Query<T>(string sql, Func<SqliteDataReader, T> row)
            {
                using SqliteCommand command = c.CreateCommand();
                command.CommandText = sql;
                using SqliteDataReader reader = command.ExecuteReader();
                List<T> found = [];
                while (reader.Read()) found.Add(row(reader));
                return found;
            }

            string current = Query("SELECT value FROM h_state WHERE key = 'current'", r => r.GetString(0)).FirstOrDefault() ?? string.Empty;
            List<OutlineLine> lines = Query("SELECT name, head, archived FROM h_lines ORDER BY name", r => new OutlineLine(r.GetString(0), r.GetString(1), r.GetInt64(2) != 0));
            List<OutlineTag> tags = Query("SELECT name, node_id, reason FROM h_tags ORDER BY name", r => new OutlineTag(r.GetString(0), r.GetString(1), r.GetString(2)));
            List<OutlineNode> nodes = Query(
                "SELECT node_id, parent_id, message, at, kind FROM h_nodes ORDER BY rowid",
                r => new OutlineNode(r.GetString(0), r.IsDBNull(1) ? null : r.GetString(1), r.GetString(2), r.GetString(3), r.GetString(4)));
            return new OutlineHistory(current, lines, tags, nodes);
        }
        catch (SqliteException)
        {
            return OutlineHistory.Empty;   // a history that is being made or is locked: the Outline shows none for now
        }
    }

    /// <summary>The Branches rows: the path from the root line to the current one, then its direct sub-branches (dropped ones left out), as the web shows them.</summary>
    /// <param name="history">The history.</param>
    /// <returns>The rows.</returns>
    public static IReadOnlyList<BranchRow> Branches(OutlineHistory history)
    {
        ArgumentNullException.ThrowIfNull(history);
        if (history.Lines.Count == 0) return [];
        Dictionary<string, string> lineOf = LineOf(history);
        Dictionary<string, OutlineNode> byId = new(StringComparer.Ordinal);
        foreach (OutlineNode n in history.Nodes) byId.TryAdd(n.NodeId, n);
        string current = history.Lines.Any(l => l.Name == history.Current) ? history.Current : Ordered(history.Lines)[0].Name;
        List<string> chain = Chain(history, lineOf, current);
        BranchRow Row(string name, int depth)
        {
            OutlineLine line = history.Lines.First(l => l.Name == name);
            return new BranchRow(name, depth, name == "studio", name == current, byId.TryGetValue(line.Head, out OutlineNode? tip) ? tip.Message : string.Empty, line.Archived);
        }

        List<BranchRow> rows = [.. chain.Select((name, i) => Row(name, i))];
        rows.AddRange(Children(history, lineOf, current).Select(k => Row(k, chain.Count)));
        return rows;
    }

    /// <summary>The revisions of a line, newest first: from its head back through the revisions it owns, ending with the revision it was forked from.</summary>
    /// <param name="history">The history.</param>
    /// <param name="line">The line.</param>
    /// <returns>The revisions.</returns>
    public static IReadOnlyList<OutlineNode> LineRevisions(OutlineHistory history, string line)
    {
        ArgumentNullException.ThrowIfNull(history);
        if (history.Lines.FirstOrDefault(l => l.Name == line) is not { } found) return [];
        Dictionary<string, string> lineOf = LineOf(history);
        return Walk(history, found.Head, id => lineOf.TryGetValue(id, out string? owner) && owner == line);
    }

    /// <summary>The revision a tag names and the revisions before it, newest first (at most 500).</summary>
    /// <param name="history">The history.</param>
    /// <param name="nodeId">The revision of the tag.</param>
    /// <returns>The revisions.</returns>
    public static IReadOnlyList<OutlineNode> TagRevisions(OutlineHistory history, string nodeId)
    {
        ArgumentNullException.ThrowIfNull(history);
        return Walk(history, nodeId, _ => true);
    }

    /// <summary>The files of a revision (project path to the id of its content in the takebank), read-only; empty when it cannot be read.</summary>
    /// <param name="projectRoot">The project folder.</param>
    /// <param name="nodeId">The revision.</param>
    /// <returns>The files, by path.</returns>
    public static IReadOnlyDictionary<string, string> FilesOf(string projectRoot, string nodeId)
    {
        ArgumentException.ThrowIfNullOrEmpty(projectRoot);
        string file = Path.Combine(projectRoot, ProjectLayout.AmpleFolder, "history.db");
        if (!File.Exists(file)) return new Dictionary<string, string>();
        try
        {
            using SqliteConnection c = new(new SqliteConnectionStringBuilder { DataSource = file, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString());
            c.Open();
            using SqliteCommand command = c.CreateCommand();
            command.CommandText = "SELECT files_json FROM h_nodes WHERE node_id = $id";
            command.Parameters.AddWithValue("$id", nodeId ?? string.Empty);
            if (command.ExecuteScalar() is not string json) return new Dictionary<string, string>();
            return System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(json) is { } files
                ? new SortedDictionary<string, string>(files, StringComparer.Ordinal)
                : new Dictionary<string, string>();
        }
        catch (Exception ex) when (ex is SqliteException or System.Text.Json.JsonException)
        {
            return new Dictionary<string, string>();
        }
    }

    /// <summary>The text of a file of a revision from the takebank (read-only), or null when the id is not an id or the content is not there any more.</summary>
    /// <param name="projectRoot">The project folder.</param>
    /// <param name="dataId">The id of the content (from <see cref="FilesOf"/>).</param>
    /// <returns>The text, or null.</returns>
    public static string? TextOf(string projectRoot, string dataId)
    {
        if (string.IsNullOrEmpty(projectRoot) || !Ample.Storage.Takes.Takebank.IsId(dataId)) return null;   // an id from the file is checked before it names a file
        try
        {
            Ample.Storage.Takes.Takebank bank = Ample.Storage.Takes.Takebank.OpenReadOnly(new Ample.Audio.IO.PhysicalFileSystem(), new Ample.Audio.IO.SystemClock(), projectRoot);
            using Stream s = bank.OpenData(dataId);
            using StreamReader reader = new(s, System.Text.Encoding.UTF8);
            return reader.ReadToEnd();
        }
        catch (Exception ex) when (ex is Ample.Core.Abstractions.AmpleException or IOException or UnauthorizedAccessException or SqliteException)
        {
            return null;
        }
    }

    /// <summary>The text a song file has now on disk (the path resolved inside the project), or null when there is none or it leaves the project.</summary>
    /// <param name="projectRoot">The project folder.</param>
    /// <param name="path">The project path.</param>
    /// <returns>The text, or null.</returns>
    public static string? CurrentText(string projectRoot, string path)
    {
        try
        {
            string full = Ample.Audio.IO.ProjectPath.Resolve(new Ample.Audio.IO.PhysicalFileSystem(), projectRoot, path);
            return File.Exists(full) ? File.ReadAllText(full) : null;
        }
        catch (Exception ex) when (ex is Ample.Core.Abstractions.AmpleException or ArgumentException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static List<OutlineNode> Walk(OutlineHistory history, string? from, Func<string, bool> mine)
    {
        Dictionary<string, OutlineNode> byId = new(StringComparer.Ordinal);
        foreach (OutlineNode n in history.Nodes) byId.TryAdd(n.NodeId, n);
        List<OutlineNode> found = [];
        for (string? id = from; id is not null && found.Count < 500 && byId.TryGetValue(id, out OutlineNode? n); id = n.ParentId)
        {
            found.Add(n);
            if (!mine(id)) break;   // the revision the line was forked from is the last one shown
        }

        return found;
    }

    /// <summary>The short form of a revision id (the web's <c>shortId</c>).</summary>
    /// <param name="id">The id.</param>
    /// <returns>Eight characters without "node:".</returns>
    public static string ShortId(string? id)
    {
        if (string.IsNullOrEmpty(id)) return "-";
        string bare = id.StartsWith("node:", StringComparison.Ordinal) ? id[5..] : id;
        return bare.Length > 8 ? bare[..8] : bare;
    }

    /// <summary>Which line each revision belongs to: each line claims its head and the revisions before it that no line before it claimed (studio first, then garage, then by name).</summary>
    /// <param name="history">The history.</param>
    /// <returns>Revision id to line.</returns>
    public static Dictionary<string, string> LineOf(OutlineHistory history)
    {
        ArgumentNullException.ThrowIfNull(history);
        Dictionary<string, OutlineNode> byId = new(StringComparer.Ordinal);
        foreach (OutlineNode n in history.Nodes) byId.TryAdd(n.NodeId, n);
        Dictionary<string, string> lineOf = new(StringComparer.Ordinal);
        foreach (OutlineLine line in Ordered(history.Lines))
        {
            string? id = line.Head;
            for (int guard = 0; id is not null && !lineOf.ContainsKey(id) && guard <= byId.Count; guard++)
            {
                lineOf[id] = line.Name;
                id = byId.TryGetValue(id, out OutlineNode? n) ? n.ParentId : null;
            }
        }

        return lineOf;
    }

    /// <summary>The line a line was forked from (the line of the parent of its first revision), or null.</summary>
    /// <param name="history">The history.</param>
    /// <param name="lineOf">The lines of the revisions.</param>
    /// <param name="name">The line.</param>
    /// <returns>The parent line, or null.</returns>
    public static string? Parent(OutlineHistory history, IReadOnlyDictionary<string, string> lineOf, string name)
    {
        ArgumentNullException.ThrowIfNull(history);
        ArgumentNullException.ThrowIfNull(lineOf);
        OutlineNode? first = history.Nodes.FirstOrDefault(n => lineOf.TryGetValue(n.NodeId, out string? l) && l == name);
        if (first is null)
        {
            // a line that has no revision of its own yet starts at a revision of another line
            OutlineLine? line = history.Lines.FirstOrDefault(l => l.Name == name);
            string? owner = line is not null && lineOf.TryGetValue(line.Head, out string? o) ? o : null;
            return owner is not null && owner != name ? owner : null;
        }

        if (first.ParentId is null) return null;
        return lineOf.TryGetValue(first.ParentId, out string? parent) && parent != name ? parent : null;
    }

    private static List<string> Chain(OutlineHistory history, IReadOnlyDictionary<string, string> lineOf, string name)
    {
        List<string> chain = [name];
        for (string? p = Parent(history, lineOf, name); p is not null && !chain.Contains(p); p = Parent(history, lineOf, p)) chain.Insert(0, p);
        return chain;
    }

    private static IEnumerable<string> Children(OutlineHistory history, IReadOnlyDictionary<string, string> lineOf, string name) =>
        Ordered(history.Lines).Where(l => !l.Archived && Parent(history, lineOf, l.Name) == name).Select(l => l.Name);

    // studio, garage, then the others by name (the web's order)
    private static List<OutlineLine> Ordered(IEnumerable<OutlineLine> lines) =>
        [.. lines.OrderBy(l => l.Name == "studio" ? 0 : l.Name == "garage" ? 1 : 2).ThenBy(l => l.Name, StringComparer.Ordinal)];
}
