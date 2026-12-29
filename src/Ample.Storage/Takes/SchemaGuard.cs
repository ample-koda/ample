using System.Text.RegularExpressions;
using Ample.Core.Abstractions;
using Ample.Storage.History;
using Microsoft.Data.Sqlite;

namespace Ample.Storage.Takes;

/// <summary>
/// Refuses a project database that holds code AMPLE did not write (security finding 261). A project can come from somebody else, with its database, and SQLite
/// runs what stands in the schema when AMPLE reads or writes: a trigger or a view with a query that never ends keeps the opening of the project busy for good, and
/// so do the expressions of a check, a computed column, a default or an index. AMPLE has its own triggers, compared by their whole text, and plain tables.
/// </summary>
internal static partial class SchemaGuard
{
    // the one check AMPLE writes (attempts.outcome)
    private const string OwnCheck = "CHECK (outcome IN ('started','completed','failed','cancelled'))";

    private static readonly HashSet<string> OwnTriggers =
        [.. OwnTrigger().Matches(Plain(TakeDatabase.Schema + HistoryService.Triggers)).Select(m => m.Value)];

    /// <summary>Refuses the database when its schema holds anything but AMPLE's triggers, plain tables and plain indexes. It reads the schema only, so it runs nothing of it.</summary>
    /// <param name="connection">An open connection, read-only or not.</param>
    /// <exception cref="AmpleException">AMP5217, or AMP5206 when a newer AMPLE wrote the database.</exception>
    internal static void Check(SqliteConnection connection)
    {
        string? foreign = null;
        bool partsArePlain = false;
        using (SqliteCommand read = connection.CreateCommand())
        {
            // no filter on the type: that column is only a word in the file, SQLite goes by the text
            // a row without a name is still read by SQLite: it is refused with AMP5217, not with an exception of the reader
            read.CommandText = "SELECT coalesce(name, ''), sql FROM sqlite_master WHERE sql IS NOT NULL";
            using SqliteDataReader rows = read.ExecuteReader();
            while (rows.Read())
            {
                string name = rows.GetString(0);
                bool own = IsOwn(Plain(rows.GetString(1)));
                if (!own) foreign ??= name;
                else if (name == "schema_parts") partsArePlain = true;
            }
        }

        if (foreign is null) return;
        if (partsArePlain) TakeDatabase.CheckParts(connection);   // a newer AMPLE may have triggers of its own: then that is what is said
        string shown = new([.. foreign.Where(c => !char.IsControl(c)).Take(60)]);
        throw new AmpleException(
            "AMP5217",
            $"The database of this project (.ample/history.db) holds '{shown}', which AMPLE did not make "
            + "and which could run code while the project opens. The project is not opened and nothing was changed.");
    }

    // sql: with single spaces
    private static bool IsOwn(string sql)
    {
        if (sql.StartsWith("CREATE TRIGGER ", StringComparison.OrdinalIgnoreCase)) return OwnTriggers.Contains(sql);
        if (sql.StartsWith("CREATE TABLE ", StringComparison.OrdinalIgnoreCase)) return !Computes().IsMatch(sql.Replace(OwnCheck, string.Empty, StringComparison.Ordinal));
        return PlainIndex().IsMatch(sql);
    }

    private static string Plain(string sql) => Spaces().Replace(sql, " ").Replace("IF NOT EXISTS ", string.Empty, StringComparison.Ordinal).Trim();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();

    // SQLite keeps the text without the last semicolon
    [GeneratedRegex(@"CREATE TRIGGER .*?; END")]
    private static partial Regex OwnTrigger();

    // a table that works something out: the words that start an expression cannot be written in another way, and a comment could stand between two of them
    [GeneratedRegex(@"\b(?:CHECK|AS|GENERATED)\b|\bDEFAULT ?\(|--|/\*", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Computes();

    // every term of an index is an expression: only bare column names, so a term of words alone (a LIKE b, a GLOB b, a COLLATE b) is refused too
    [GeneratedRegex(@"\ACREATE (?:UNIQUE )?INDEX \w+ ON \w+ ?\(\w+(?:, ?\w+)*\)\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex PlainIndex();
}
