using Ample.Audio.IO;
using Ample.Core.Abstractions;
using Ample.Storage.Projects;
using Microsoft.Data.Sqlite;

namespace Ample.Server.Tests;

/// <summary>
/// A server that opens a project with a database that never lets go (security finding 261, issue 3322) answers with AMP5217, and does so again the next time: before, it
/// was busy for good, and the project stayed locked (AMP5204).
/// </summary>
public sealed class ForeignDatabaseTests
{
    [Fact]
    public async Task A_server_refuses_a_project_with_a_trigger_that_never_ends_and_lets_go_of_it()
    {
        string folder = Path.Combine(Path.GetTempPath(), "ample-foreign-db-" + Guid.NewGuid().ToString("N"));
        try
        {
            using (OpenProject p = await ProjectStore.CreateAsync(new PhysicalFileSystem(), new SystemClock(), new GuidV7Generator(), folder, "demo", null, CancellationToken.None))
            {
                Ample.Storage.Takes.Takebank.Open(new PhysicalFileSystem(), new SystemClock(), folder);
            }

            using (SqliteConnection c = new($"Data Source={Path.Combine(folder, ".ample", "history.db")};Pooling=False"))
            {
                c.Open();
                using SqliteCommand plant = c.CreateCommand();
                plant.CommandText = "CREATE TRIGGER z BEFORE INSERT ON schema_parts BEGIN "
                    + "WITH RECURSIVE n(x) AS (SELECT 1 UNION ALL SELECT x + 1 FROM n) SELECT count(*) FROM n; END";
                plant.ExecuteNonQuery();
            }

            for (int time = 0; time < 2; time++)
            {
                Task<RunningServer> start = Task.Run(() => AmpleServer.StartAsync(new ServerOptions(folder, FindAmpleRoot(), LibraryHome: folder + "-library")));
                AmpleException refused = await Assert.ThrowsAsync<AmpleException>(() => start.WaitAsync(TimeSpan.FromSeconds(30)));
                Assert.Equal("AMP5217", refused.DiagnosticCode);
            }
        }
        finally
        {
            foreach (string path in new[] { folder, folder + "-library" })
            {
                try { Directory.Delete(path, true); } catch (IOException) { }
            }
        }
    }

    private static string FindAmpleRoot() => global::Ample.Testing.RepoRoot.Folder;
}
