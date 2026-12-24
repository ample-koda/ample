using System.IO;
using Ample.Storage.Projects;
using Microsoft.Data.Sqlite;

namespace Ample.Serendipity;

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
/// The Outline panel's view of the project history (the twin of <c>appendHistoryStructure</c> in <c>web/app/history.js</c>): the path from the root line to the
/// current one and its direct sub-branches, by the rules of <see cref="HistoryModel"/>. The history is read from <c>.ample/history.db</c> read-only: nothing is
/// created or changed.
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
        HistoryModel model = new(history);
        string current = model.Line(history.Current) is not null ? history.Current : model.Lines[0].Name;
        IReadOnlyList<string> chain = model.Chain(current);
        BranchRow Row(string name, int depth) =>
            new(name, depth, name == "studio", name == current, model.Node(model.HeadOf(name))?.Message ?? string.Empty, model.Line(name)!.Archived);
        return [.. chain.Select(Row), .. model.Children(current, withArchived: false).Select(k => Row(k, chain.Count))];
    }

    /// <summary>The revisions of a line, newest first: from its head back through the revisions it owns, ending with the revision it was forked from.</summary>
    /// <param name="history">The history.</param>
    /// <param name="line">The line.</param>
    /// <returns>The revisions.</returns>
    public static IReadOnlyList<OutlineNode> LineRevisions(OutlineHistory history, string line)
    {
        ArgumentNullException.ThrowIfNull(history);
        if (history.Lines.FirstOrDefault(l => l.Name == line) is not { } found) return [];
        HistoryModel model = new(history);
        return Walk(history, found.Head, id => model.LineOf(id) == line);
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

    /// <summary>The short form of a revision id (<see cref="HistoryModel.ShortId"/>).</summary>
    /// <param name="id">The id.</param>
    /// <returns>Eight characters without "node:".</returns>
    public static string ShortId(string? id) => HistoryModel.ShortId(id);
}
