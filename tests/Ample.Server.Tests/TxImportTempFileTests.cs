using System.Text.Json.Nodes;
using Ample.Audio.IO;
using Ample.Plugins.Package;
using Ample.Storage.Package;
using Ample.Storage.Projects;

namespace Ample.Server.Tests;

/// <summary>
/// The package import writes each file to a temporary file next to its place and moves it in (issue #1841): the temporary file is made exclusively, and an import that
/// fails after it was made leaves no temporary file in the project.
/// </summary>
public sealed class TxImportTempFileTests
{
    [Theory]
    [InlineData("anyway")]
    [InlineData("convert")]
    public async Task A_failed_move_leaves_no_temporary_file_in_the_project(string mode)
    {
        string? ampleRoot = global::Ample.Testing.RepoRoot.Folder;
        string root = ampleRoot ?? throw new InvalidOperationException("AMPLE root not found.");
        string folder = Path.Combine(Path.GetTempPath(), "ample-tximport-temp-" + Guid.NewGuid().ToString("N"));
        string library = folder + "-library";
        string package = folder + "-pkg.ampletx";
        try
        {
            using (OpenProject project = await ProjectStore.CreateAsync(new PhysicalFileSystem(), new SystemClock(), new GuidV7Generator(), folder, "tx", null, CancellationToken.None)) { }
            TxWriter.Write(package, "project", new JsonObject(),
            [
                new TxSource("song.amplet", AmpleTx.Roles.Song, "text/plain", "song.amplet", "song.amplet", Text: "composition \"x\" { ample 1  tempo 100 }\n"),
                new TxSource("data/notes.txt", AmpleTx.Roles.Source, "text/plain", "notes.txt", "data/notes.txt", Text: "notes\n"),
            ]);

            // a folder where the file goes: File.Exists says no, the temporary file is written, and the move into place fails
            Directory.CreateDirectory(Path.Combine(folder, "data", "notes.txt"));
            await using ProjectSession session = await ProjectSession.OpenAsync(new ServerOptions(folder, root, LibraryHome: library), new EventBus(), CancellationToken.None);
            TxImportRequest request = new(package, mode, folder, null, null, null, false, null);
            using (TxPackage opened = TxImport.Open(session, package))
            {
                Task<JsonObject> import = TxImport.ApplyAsync(session, opened, request, CancellationToken.None);
                // "convert" may give the file another place, "anyway" may not
                if (mode == "anyway") await Assert.ThrowsAnyAsync<Exception>(() => import);
                else
                {
                    await import;
                    Assert.Contains("imported", Assert.Single(Directory.GetFiles(folder, "notes.txt", SearchOption.AllDirectories)), StringComparison.Ordinal);
                }
            }

            string[] left = [.. Directory.GetFiles(folder, "*", SearchOption.AllDirectories)
                .Where(f => f.EndsWith(".part", StringComparison.Ordinal) || f.EndsWith(AtomicFile.TempSuffix, StringComparison.Ordinal))];
            Assert.True(left.Length == 0, "left behind: " + string.Join(", ", left));
        }
        finally
        {
            foreach (string d in new[] { folder, library })
            {
                try { Directory.Delete(d, true); }
                catch (IOException) { }
            }

            File.Delete(package);
        }
    }

    [Fact]
    public async Task A_package_in_a_zip_is_unpacked_only_while_it_is_open_and_not_at_all_when_it_is_refused()
    {
        string root = global::Ample.Testing.RepoRoot.Folder;
        string folder = Path.Combine(Path.GetTempPath(), "ample-tximport-zip-" + Guid.NewGuid().ToString("N"));
        string library = folder + "-library";
        string package = folder + "-pkg.ampletx";
        try
        {
            using (OpenProject project = await ProjectStore.CreateAsync(new PhysicalFileSystem(), new SystemClock(), new GuidV7Generator(), folder, "tx", null, CancellationToken.None)) { }
            TxSource song = new("song.amplet", AmpleTx.Roles.Song, "text/plain", "song.amplet", "song.amplet", Text: "composition \"x\" { ample 1  tempo 100 }\n");
            TxWriter.Write(package, "project", new JsonObject(), [song]);
            string zip = TxPackage.Compress(package);
            await using ProjectSession session = await ProjectSession.OpenAsync(new ServerOptions(folder, root, LibraryHome: library), new EventBus(), CancellationToken.None);
            string[] Unpacked() => Directory.GetFiles(folder, "*.ampletx", SearchOption.AllDirectories);
            using (TxPackage open = TxImport.Open(session, zip))
            {
                Assert.Single(Unpacked());
                Assert.Equal("song.amplet", (string?)TxImport.Inspect(open)["song"]);
            }

            Assert.Empty(Unpacked());
            File.WriteAllText(package, File.ReadAllText(package).Replace("#endpackage", "#nothing", StringComparison.Ordinal));
            File.Delete(zip);   // an existing package is never overwritten
            string damaged = TxPackage.Compress(package);
            Assert.Equal("AMP5421", Assert.Throws<Ample.Core.Abstractions.AmpleException>(() => TxImport.Open(session, damaged)).DiagnosticCode);
            Assert.Empty(Unpacked());
        }
        finally
        {
            foreach (string d in new[] { folder, library })
            {
                try { Directory.Delete(d, true); }
                catch (IOException) { }
            }

            File.Delete(package);
            File.Delete(package + ".zip");
        }
    }
}
