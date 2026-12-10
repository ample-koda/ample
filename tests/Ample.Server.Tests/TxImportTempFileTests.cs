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
        string? ampleRoot = AppContext.BaseDirectory;
        while (ampleRoot is not null && !File.Exists(Path.Combine(ampleRoot, "global.json"))) ampleRoot = Path.GetDirectoryName(ampleRoot);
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
            await Assert.ThrowsAnyAsync<Exception>(() => TxImport.ApplyAsync(session, TxImport.Open(session, package), request, CancellationToken.None));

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
}
