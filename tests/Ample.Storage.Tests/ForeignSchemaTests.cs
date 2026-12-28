using Ample.Audio.IO;
using Ample.Core.Abstractions;
using Ample.Storage.History;
using Ample.Storage.Takes;
using Ample.Testing;
using Microsoft.Data.Sqlite;

namespace Ample.Core.Tests;

/// <summary>
/// A project database that came with a project can hold code of its own: a trigger, a view, a check, a computed column. SQLite runs it when AMPLE writes to its
/// tables, and it need never end (security finding 261, issue 3322). Such a database is refused with AMP5217 before anything is written to it.
/// </summary>
public sealed class ForeignSchemaTests
{
    private const string Endless = "WITH RECURSIVE n(x) AS (SELECT 1 UNION ALL SELECT x + 1 FROM n) SELECT count(*) FROM n";

    public static TheoryData<string, string> Plants => new()
    {
        { "trigger", $"CREATE TRIGGER z BEFORE INSERT ON schema_parts BEGIN {Endless}; END" },
        { "trigger with a name of AMPLE", $"DROP TRIGGER plans_no_delete; CREATE TRIGGER plans_no_delete BEFORE INSERT ON schema_parts BEGIN {Endless}; END" },
        { "view", $"CREATE VIEW h_lines AS {Endless}" },
        { "view for a table of AMPLE", "ALTER TABLE segment_blobs RENAME TO old; CREATE VIEW segment_blobs AS SELECT * FROM old" },
        { "check", "CREATE TABLE h_state (key TEXT PRIMARY KEY, value TEXT NOT NULL CHECK (length(hex(zeroblob(100000000))) > 0))" },
        { "check in small letters", "CREATE TABLE h_state (key TEXT PRIMARY KEY, value TEXT NOT NULL check(length(value) > 0))" },
        { "computed column", "CREATE TABLE h_state (key TEXT PRIMARY KEY, value TEXT NOT NULL, z AS (length(hex(zeroblob(100000000)))))" },
        { "computed default", "CREATE TABLE h_state (key TEXT PRIMARY KEY, value TEXT NOT NULL, z TEXT DEFAULT (hex(zeroblob(100000000))))" },
        { "computed default behind a comment", "CREATE TABLE h_state (key TEXT PRIMARY KEY, value TEXT NOT NULL, z TEXT DEFAULT /* x */ (hex(zeroblob(9))))" },
        { "computed index", "CREATE INDEX z ON plans (length(hex(zeroblob(100000000))))" },
        { "index with a condition", "CREATE INDEX z ON plans (plan_id) WHERE length(plan_id) > 3" },
        { "index of words that compute", "CREATE INDEX z ON plans (plan_id LIKE json)" },
        { "virtual table", "CREATE VIRTUAL TABLE z USING fts5(a)" },
    };

    private static void Change(string root, string sql)
    {
        SqliteConnection.ClearAllPools();
        using SqliteConnection c = new($"Data Source={Path.Combine(root, ".ample", "history.db")};Pooling=False");
        c.Open();
        using SqliteCommand cmd = c.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    // on a thread of its own: without the fix the call never comes back
    private static Exception? Ends(Action action)
    {
        Task<Exception?> run = Task.Factory.StartNew<Exception?>(() => Record.Exception(action), CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        Assert.True(run.Wait(TimeSpan.FromSeconds(20)), "the call did not come back");
        return run.Result;
    }

    [Theory]
    [MemberData(nameof(Plants))]
    public async Task A_database_with_code_of_somebody_else_is_refused_by_every_way_in(string what, string sql)
    {
        (string root, Takebank bank) = await TakeFixtures.NewBankAsync();
        try
        {
            Change(root, sql);
            PhysicalFileSystem fs = new();
            SystemClock clock = new();
            foreach (Action open in new Action[]
            {
                () => Takebank.Open(fs, clock, root),
                () => Takebank.OpenReadOnly(fs, clock, root),
                () => HistoryService.OpenForReading(fs, clock, root),
                () => HistoryService.HasNone(fs, root),
                () => HistoryPeek.Newest(root),
                () => HistoryPeek.One(root, "ab", string.Empty),
                () => bank.OpenConnection().Dispose(),   // a takebank that was open before the database changed
            })
            {
                Assert.Equal((what, "AMP5217"), (what, (Ends(open) as AmpleException)?.DiagnosticCode));
            }
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            TakeFixtures.Cleanup(root);
        }
    }

    [Fact]
    public async Task What_AMPLE_makes_itself_is_no_code_of_somebody_else_also_with_other_line_ends()
    {
        (string root, Takebank _) = await TakeFixtures.NewBankAsync();
        try
        {
            // the sources of a Windows checkout have CR LF in the text of a trigger, and SQLite keeps the text as it was given
            Change(root, "DROP TRIGGER plans_no_delete; CREATE TRIGGER plans_no_delete BEFORE DELETE ON plans\r\n    BEGIN SELECT RAISE(ABORT, 'AMP5224: plans are never deleted'); END");
            Change(root, "ALTER TABLE data DROP COLUMN removed; ANALYZE");   // a database of before that column, with the tables SQLite makes itself
            Takebank.Open(new PhysicalFileSystem(), new SystemClock(), root);
            Takebank.Open(new PhysicalFileSystem(), new SystemClock(), root);   // now with the column that was added
            Takebank.OpenReadOnly(new PhysicalFileSystem(), new SystemClock(), root);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            TakeFixtures.Cleanup(root);
        }
    }

    [Fact]
    public async Task A_database_of_a_newer_AMPLE_says_so_also_when_it_has_a_trigger_this_one_does_not_know()
    {
        (string root, Takebank _) = await TakeFixtures.NewBankAsync();
        try
        {
            Change(root, "INSERT INTO schema_parts (part, version) VALUES ('time_machine', 1); CREATE TRIGGER later BEFORE DELETE ON data BEGIN SELECT 1; END");
            Exception? said = Ends(() => Takebank.Open(new PhysicalFileSystem(), new SystemClock(), root));
            Assert.Equal("AMP5206", (said as AmpleException)?.DiagnosticCode);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            TakeFixtures.Cleanup(root);
        }
    }
}
