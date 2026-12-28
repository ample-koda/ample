using Ample.Core.Abstractions;
using Microsoft.Data.Sqlite;

namespace Ample.Storage.Takes;

/// <summary>The SQLite schema of the takebank (plans, attempts, data, takes). The Always rule lives here as well as in the code: a trigger refuses a take without a stored plan even when foreign keys are switched off, and plans and takes can neither be changed nor deleted.</summary>
internal static class TakeDatabase
{
    internal const int SchemaVersion = 1;

    /// <summary>
    /// Every part of the project database and the newest version of it this code reads: the takebank and its segment blobs here, the history
    /// (HistoryService) and the control store (ControlService) in their own code. A database that names a newer version, or a part this list
    /// does not know, was written by a newer AMPLE and is refused (AMP5206) before anything writes to it. A bump changes the version here and
    /// where the part writes its row (SchemaPartsTests checks both), keeps the frozen sample of the old version and adds one of the new
    /// (tests/Ample.Storage.Tests/fixtures/formats, FormatFixtureTests).
    /// </summary>
    internal static readonly IReadOnlyDictionary<string, int> KnownParts = new Dictionary<string, int>(StringComparer.Ordinal)
    {
        ["takebank"] = SchemaVersion,
        ["segment_blobs"] = 1,
        ["history"] = 1,
        ["control"] = 1,
        ["take_codec"] = 2,   // written by the takebank with its first take of more than two planes (TakeCodec)
    };

    internal const string Schema = """
        CREATE TABLE IF NOT EXISTS schema_parts (part TEXT PRIMARY KEY, version INTEGER NOT NULL);
        CREATE TABLE IF NOT EXISTS plans (
          plan_id TEXT PRIMARY KEY,
          block_uuid TEXT NOT NULL,
          parent_plan_id TEXT NULL REFERENCES plans(plan_id),
          json TEXT NOT NULL,
          created_at TEXT NOT NULL);
        CREATE INDEX IF NOT EXISTS plans_block ON plans(block_uuid);
        CREATE TABLE IF NOT EXISTS attempts (
          attempt_id TEXT PRIMARY KEY,
          plan_id TEXT NOT NULL REFERENCES plans(plan_id),
          started_at TEXT NOT NULL,
          outcome TEXT NOT NULL CHECK (outcome IN ('started','completed','failed','cancelled')),
          reason TEXT NULL,
          take_id TEXT NULL);
        CREATE TABLE IF NOT EXISTS data (
          data_id TEXT PRIMARY KEY,
          size INTEGER NOT NULL,
          created_at TEXT NOT NULL,
          quarantined INTEGER NOT NULL DEFAULT 0,
          removed INTEGER NOT NULL DEFAULT 0);
        CREATE TABLE IF NOT EXISTS takes (
          take_id TEXT PRIMARY KEY,
          plan_id TEXT NOT NULL REFERENCES plans(plan_id),
          created_at TEXT NOT NULL,
          meta_json TEXT NOT NULL,
          tombstoned INTEGER NOT NULL DEFAULT 0,
          tombstone_reason TEXT NULL,
          tombstone_at TEXT NULL);
        CREATE TABLE IF NOT EXISTS take_data (
          take_id TEXT NOT NULL REFERENCES takes(take_id),
          role TEXT NOT NULL,
          data_id TEXT NOT NULL REFERENCES data(data_id),
          PRIMARY KEY (take_id, role, data_id));
        CREATE TRIGGER IF NOT EXISTS takes_need_plan BEFORE INSERT ON takes
          WHEN NOT EXISTS (SELECT 1 FROM plans WHERE plan_id = NEW.plan_id)
          BEGIN SELECT RAISE(ABORT, 'AMP5220: a take needs a stored plan (the Always rule)'); END;
        CREATE TRIGGER IF NOT EXISTS takes_immutable BEFORE UPDATE OF take_id, plan_id, created_at, meta_json ON takes
          BEGIN SELECT RAISE(ABORT, 'AMP5224: takes are immutable'); END;
        CREATE TRIGGER IF NOT EXISTS takes_no_delete BEFORE DELETE ON takes
          BEGIN SELECT RAISE(ABORT, 'AMP5224: takes are never deleted; use a tombstone'); END;
        CREATE TRIGGER IF NOT EXISTS plans_immutable BEFORE UPDATE ON plans
          BEGIN SELECT RAISE(ABORT, 'AMP5224: plans are immutable'); END;
        CREATE TRIGGER IF NOT EXISTS plans_no_delete BEFORE DELETE ON plans
          BEGIN SELECT RAISE(ABORT, 'AMP5224: plans are never deleted'); END;
        CREATE TRIGGER IF NOT EXISTS take_data_immutable BEFORE UPDATE ON take_data
          BEGIN SELECT RAISE(ABORT, 'AMP5224: take data references are immutable'); END;
        CREATE TRIGGER IF NOT EXISTS take_data_no_delete BEFORE DELETE ON take_data
          BEGIN SELECT RAISE(ABORT, 'AMP5224: take data references are never deleted'); END;
        CREATE TABLE IF NOT EXISTS segment_blobs (
          segment_key TEXT NOT NULL,
          start_frame INTEGER NOT NULL,
          end_frame INTEGER NOT NULL,
          data_id TEXT NOT NULL REFERENCES data(data_id),
          channels INTEGER NOT NULL,
          created_at TEXT NOT NULL,
          last_used INTEGER NOT NULL,
          PRIMARY KEY (segment_key, start_frame, end_frame));
        CREATE INDEX IF NOT EXISTS segment_blobs_data ON segment_blobs(data_id);
        INSERT OR IGNORE INTO schema_parts (part, version) VALUES ('takebank', 1);
        INSERT OR IGNORE INTO schema_parts (part, version) VALUES ('segment_blobs', 1);
        """;

    internal static SqliteConnection Open(string path) => Open(path, scratch: false);

    // scratch: a database that is thrown away with its folder (a player's temporary stage) waits for no disk (synchronous off): nothing in it has to survive a power cut;
    // its connections are kept open between calls (a build of a big song opens one per take: about 0.9 s of Transcendence) until Release lets them go
    internal static SqliteConnection Open(string path, bool scratch)
    {
        // a scratch database is made by this process; its schema is looked at when the takebank is opened (Initialize), not for every take of a build
        return Start(
            new SqliteConnection(Connection(path, scratch)),
            scratch ? "PRAGMA foreign_keys = ON; PRAGMA busy_timeout = 5000; PRAGMA synchronous = OFF;" : "PRAGMA foreign_keys = ON; PRAGMA busy_timeout = 5000;",
            check: !scratch);
    }

    // trusted_schema off: an expression in the schema may only call functions that are harmless; check: nothing of a schema AMPLE did not make runs at all
    private static SqliteConnection Start(SqliteConnection connection, string pragmas, bool check)
    {
        try
        {
            connection.Open();
            using SqliteCommand pragma = connection.CreateCommand();
            pragma.CommandText = "PRAGMA trusted_schema = OFF; " + pragmas;
            pragma.ExecuteNonQuery();
            if (check) SchemaGuard.Check(connection);
            return connection;
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }

    // closes the kept connections of a scratch database, so its folder can be deleted
    internal static void Release(string path)
    {
        using SqliteConnection kept = new(Connection(path, scratch: true));
        SqliteConnection.ClearPool(kept);
    }

    private static string Connection(string path, bool scratch) =>
        new SqliteConnectionStringBuilder { DataSource = path, Pooling = scratch, Mode = SqliteOpenMode.ReadWriteCreate }.ToString();

    internal static SqliteConnection OpenReadOnly(string path) => Start(
        new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false, Mode = SqliteOpenMode.ReadOnly }.ToString()),
        "PRAGMA query_only = ON; PRAGMA busy_timeout = 5000;",
        check: true);

    /// <summary>Refuses a database that a newer AMPLE wrote: a part of <c>schema_parts</c> with a newer version than <see cref="KnownParts"/> names, or a part
    /// it does not know. A database without the table yet (a new one) passes.</summary>
    /// <param name="connection">An open connection, read-only or not.</param>
    internal static void CheckParts(SqliteConnection connection)
    {
        using SqliteCommand exists = connection.CreateCommand();
        exists.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = 'schema_parts'";
        if ((long)exists.ExecuteScalar()! == 0) return;
        using SqliteCommand read = connection.CreateCommand();
        read.CommandText = "SELECT part, version FROM schema_parts";
        using SqliteDataReader rows = read.ExecuteReader();
        while (rows.Read())
        {
            string part = rows.GetString(0);
            long version = rows.GetInt64(1);
            if (!KnownParts.TryGetValue(part, out int known) || version > known)
            {
                string what = KnownParts.ContainsKey(part) ? $"version {version} of its part '{part}' (this AMPLE reads up to {known})" : $"a part '{part}' this AMPLE does not know";
                throw new AmpleException("AMP5206", $"The project's takebank was written by a newer AMPLE: it has {what}. Open the project with a newer AMPLE.");
            }
        }
    }

    internal static void Initialize(SqliteConnection connection)
    {
        SchemaGuard.Check(connection);
        CheckParts(connection);
        using SqliteCommand wal = connection.CreateCommand();
        wal.CommandText = "PRAGMA journal_mode = WAL;";
        wal.ExecuteNonQuery();
        using SqliteCommand create = connection.CreateCommand();
        create.CommandText = Schema;
        create.ExecuteNonQuery();
        using SqliteCommand info = connection.CreateCommand();
        info.CommandText = "SELECT COUNT(*) FROM pragma_table_info('data') WHERE name = 'removed'";
        if ((long)info.ExecuteScalar()! == 0)
        {
            using SqliteCommand alter = connection.CreateCommand();
            alter.CommandText = "ALTER TABLE data ADD COLUMN removed INTEGER NOT NULL DEFAULT 0";
            alter.ExecuteNonQuery();
        }
    }
}
