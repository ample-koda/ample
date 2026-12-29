using System.Text.Json;
using Ample.Storage.Projects;
using Microsoft.Data.Sqlite;

namespace Ample.Storage.History;

/// <summary>A saved point as a reader sees it: what it is called and which files differ from the point before it.</summary>
/// <param name="NodeId">The id.</param>
/// <param name="Kind">The kind.</param>
/// <param name="Message">The message.</param>
/// <param name="At">When (as stored).</param>
/// <param name="Changed">The files added, changed or removed compared with the parent.</param>
public sealed record PeekedRevision(string NodeId, string Kind, string Message, string At, IReadOnlyList<string> Changed);

/// <summary>
/// Reads the saved points of a project without opening its history for writing: no first snapshot, no tables, no lock. For an assistant that only wants to know what was saved.
/// </summary>
public static class HistoryPeek
{
    /// <summary>
    /// Opens the database of a project to read it, for a reader that has its own questions. The one way in outside the takebank: it refuses a database that holds code AMPLE
    /// did not write (security finding 261).
    /// </summary>
    /// <param name="file">The database: <c>.ample/history.db</c> of a project.</param>
    /// <returns>The connection; the caller closes it.</returns>
    /// <exception cref="Ample.Core.Abstractions.AmpleException">AMP5217, or AMP5206 when a newer AMPLE wrote the database.</exception>
    public static SqliteConnection OpenReadOnly(string file) => Takes.TakeDatabase.OpenReadOnly(file);

    /// <summary>The newest points, newest first; empty when the project has no history yet.</summary>
    /// <param name="projectRoot">The project.</param>
    /// <param name="max">The most points.</param>
    /// <returns>The points.</returns>
    public static IReadOnlyList<PeekedRevision> Newest(string projectRoot, int max = 20)
    {
        if (Ample.Storage.Security.ProjectEncryption.IsEnabled(projectRoot)) return [];   // as JournalPeek: an encrypted project is not read
        string file = Path.Combine(projectRoot, ProjectLayout.AmpleFolder, "history.db");
        if (!File.Exists(file)) return [];
        using SqliteConnection connection = OpenReadOnly(file);
        using SqliteCommand command = connection.CreateCommand();
        command.CommandText = "SELECT n.node_id, n.kind, n.message, n.at, n.files_json, p.files_json FROM h_nodes n LEFT JOIN h_nodes p ON p.node_id = n.parent_id ORDER BY n.at DESC LIMIT $max";
        command.Parameters.AddWithValue("$max", Math.Clamp(max, 1, 200));
        List<PeekedRevision> found = [];
        using SqliteDataReader reader = command.ExecuteReader();
        while (reader.Read())
        {
            Dictionary<string, string> now = Files(reader.GetString(4)), before = reader.IsDBNull(5) ? [] : Files(reader.GetString(5));
            List<string> changed = [.. now.Where(f => !before.TryGetValue(f.Key, out string? was) || was != f.Value).Select(f => f.Key), .. before.Keys.Where(k => !now.ContainsKey(k))];
            changed.Sort(StringComparer.Ordinal);
            found.Add(new PeekedRevision(reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.GetString(3), changed));
        }

        return found;
    }

    /// <summary>The one point whose id starts so, with the data ids of a file before and after it; null when none or more than one matches.</summary>
    /// <param name="projectRoot">The project.</param>
    /// <param name="idStart">The start of the id.</param>
    /// <param name="path">A file, or empty.</param>
    /// <returns>The point and the ids.</returns>
    public static (PeekedRevision Point, string? Before, string? After)? One(string projectRoot, string idStart, string path)
    {
        if (Ample.Storage.Security.ProjectEncryption.IsEnabled(projectRoot)) return null;
        string file = Path.Combine(projectRoot, ProjectLayout.AmpleFolder, "history.db");
        if (!File.Exists(file)) return null;
        using SqliteConnection connection = OpenReadOnly(file);
        using SqliteCommand command = connection.CreateCommand();
        command.CommandText = "SELECT n.node_id, n.kind, n.message, n.at, n.files_json, p.files_json FROM h_nodes n LEFT JOIN h_nodes p ON p.node_id = n.parent_id"
            + " WHERE substr(n.node_id, 1, length($id)) = $id LIMIT 2";
        command.Parameters.AddWithValue("$id", idStart);
        using SqliteDataReader reader = command.ExecuteReader();
        if (!reader.Read()) return null;
        Dictionary<string, string> now = Files(reader.GetString(4)), before = reader.IsDBNull(5) ? [] : Files(reader.GetString(5));
        List<string> changed = [.. now.Where(f => !before.TryGetValue(f.Key, out string? was) || was != f.Value).Select(f => f.Key), .. before.Keys.Where(k => !now.ContainsKey(k))];
        changed.Sort(StringComparer.Ordinal);
        PeekedRevision point = new(reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.GetString(3), changed);
        if (reader.Read()) return null;
        return (point, before.GetValueOrDefault(path), now.GetValueOrDefault(path));
    }

    private static Dictionary<string, string> Files(string json) => JsonSerializer.Deserialize<Dictionary<string, string>>(json) ?? [];
}
