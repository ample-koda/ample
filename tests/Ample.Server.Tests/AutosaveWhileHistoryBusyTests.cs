using System.Text.Json;
using System.Text.Json.Nodes;
using Ample.Audio.IO;
using Ample.Storage.Projects;

namespace Ample.Server.Tests;

/// <summary>
/// A save with automatic checkpoints on, while the history is being changed or cleaned up by somebody else (another AMPLE has its lock): the save goes on, no
/// error is shown and nothing is half; the checkpoints that could not be made are made with the next save.
/// </summary>
public sealed class AutosaveWhileHistoryBusyTests : IAsyncLifetime
{
    private string folder = string.Empty;
    private string library = string.Empty;
    private ProjectSession session = null!;

    public async Task InitializeAsync()
    {
        folder = Path.Combine(Path.GetTempPath(), "ample-autosave-busy-" + Guid.NewGuid().ToString("N"));
        library = folder + "-library";
        using (await ProjectStore.CreateAsync(new PhysicalFileSystem(), new SystemClock(), new GuidV7Generator(), folder, "busy", null, CancellationToken.None)) { }
        await File.WriteAllTextAsync(Path.Combine(folder, "song.amplet"), "project busy\n");
        string file = Path.Combine(folder, ProjectLayout.AmpleFolder, ProjectLayout.ProjectFile);
        JsonNode project = JsonNode.Parse(await File.ReadAllTextAsync(file))!;
        project["settings"]!["autoCheckpoint"] = new JsonObject { ["enabled"] = true, ["minutes"] = 10 };
        await File.WriteAllTextAsync(file, project.ToJsonString());
        string root = global::Ample.Testing.RepoRoot.Folder ?? throw new InvalidOperationException("AMPLE root not found.");
        session = await ProjectSession.OpenAsync(new ServerOptions(folder, root, LibraryHome: library), new EventBus(), CancellationToken.None);
    }

    public async Task DisposeAsync()
    {
        await session.DisposeAsync();
        try { Directory.Delete(folder, true); } catch (IOException) { }
        try { Directory.Delete(library, true); } catch (IOException) { }
    }

    private static void Edit(DocSession d, string add)
    {
        using JsonDocument none = JsonDocument.Parse("{}");
        Routes.ChangeDoc(d, none.RootElement, versionRequired: false, basis: null, text => text + add, events: null);
    }

    [Fact]
    public async Task A_save_while_the_history_is_busy_writes_the_file_and_the_checkpoint_comes_with_the_next_save()
    {
        Assert.True(AutoCheckpoint.Read(folder).Enabled);
        DocSession d = await session.DocAsync("song.amplet", CancellationToken.None);
        string song = Path.Combine(folder, "song.amplet");
        string head = session.History.LineOf(session.History.CurrentLine).Head;
        Edit(d, "# work\n");
        string first = d.Text;
        string lockFile = Path.Combine(folder, ProjectLayout.AmpleFolder, "locks", "history.lock");
        Directory.CreateDirectory(Path.GetDirectoryName(lockFile)!);
        using (new FileStream(lockFile, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))   // another AMPLE cleans up the history
        {
            await session.AutoCheckpoint!.SaveAsync(d, "Autosave", suppressCheckpoint: false, CancellationToken.None);   // no error
            Assert.Equal(first, await File.ReadAllTextAsync(song));
            Assert.Equal(d.Text, d.Saved);
            Assert.Equal(head, session.History.LineOf(session.History.CurrentLine).Head);   // no checkpoint, and none that is half
        }

        Edit(d, "# more\n");
        await session.AutoCheckpoint!.SaveAsync(d, "Autosave", suppressCheckpoint: false, CancellationToken.None);
        Assert.NotEqual(head, session.History.LineOf(session.History.CurrentLine).Head);
        Assert.Equal(d.Text, await session.History.ReadFileAsync(session.History.CurrentLine, "song.amplet"));
        // the state that the first save left is in the history too: the checkpoint before the second save holds it
        string before = session.History.Node(session.History.LineOf(session.History.CurrentLine).Head).ParentId!;
        Assert.Equal(first, await session.History.ReadFileAsync(before, "song.amplet"));
    }

    // Where the lock file of the history cannot be made at all, the save is written and has something to say beside "saved", for as long as that holds: it does
    // not fail (the page would keep the song marked unsaved and save again for ever), it does not go on in silence, and no caller can take the line away from
    // the person by asking first.
    [Fact]
    public async Task A_save_where_the_lock_file_cannot_be_made_is_saved_and_every_save_says_so_while_it_holds()
    {
        DocSession d = await session.DocAsync("song.amplet", CancellationToken.None);
        string lockFile = Path.Combine(folder, ProjectLayout.AmpleFolder, "locks", "history.lock");
        if (File.Exists(lockFile)) File.Delete(lockFile);
        Directory.CreateDirectory(lockFile);   // a folder stands where the lock file must come
        string head = session.History.LineOf(session.History.CurrentLine).Head;
        try
        {
            Edit(d, "# work\n");
            string text = d.Text;
            await session.AutoCheckpoint!.SaveAsync(d, "Autosave", suppressCheckpoint: false, CancellationToken.None);   // an autosave comes first: nobody reads its answer
            Assert.Equal(text, await File.ReadAllTextAsync(Path.Combine(folder, "song.amplet")));   // the work is on the disk
            Assert.Equal(d.Text, d.Saved);
            foreach (int _ in new[] { 1, 2 })
            {
                string? said = session.AutoCheckpoint.Warning(suppressCheckpoint: false).Text;   // what the answer of a save carries: the same line, every time
                Assert.StartsWith("No checkpoint: AMPLE cannot make its lock file in " + Path.GetDirectoryName(lockFile) + ". Check the rights of that folder.", said, StringComparison.Ordinal);
            }

            Assert.Equal((false, null), session.AutoCheckpoint.Warning(suppressCheckpoint: true));   // a save that asked for no checkpoint did not look
            Assert.Equal(head, session.History.LineOf(session.History.CurrentLine).Head);
        }
        finally
        {
            Directory.Delete(lockFile);
        }

        Edit(d, "# more\n");
        await session.AutoCheckpoint!.SaveAsync(d, "Saved", suppressCheckpoint: false, CancellationToken.None);
        Assert.Equal((true, null), session.AutoCheckpoint.Warning(suppressCheckpoint: false));   // the folder works again: looked, and nothing beside "saved"
        Assert.NotEqual(head, session.History.LineOf(session.History.CurrentLine).Head);
    }

    [Fact]
    public async Task A_checkpoint_a_person_asks_for_says_that_the_history_is_busy()
    {
        DocSession d = await session.DocAsync("song.amplet", CancellationToken.None);
        Edit(d, "# work\n");
        await File.WriteAllTextAsync(Path.Combine(folder, "song.amplet"), d.Text);
        string head = session.History.LineOf(session.History.CurrentLine).Head;
        string lockFile = Path.Combine(folder, ProjectLayout.AmpleFolder, "locks", "history.lock");
        Directory.CreateDirectory(Path.GetDirectoryName(lockFile)!);
        using (new FileStream(lockFile, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
        {
            Assert.False(await session.History.TryCheckpointAsync("not asked for"));
            Assert.Equal(head, session.History.LineOf(session.History.CurrentLine).Head);
        }

        Assert.NotNull(await session.History.CheckpointAsync("asked for"));
    }
}
