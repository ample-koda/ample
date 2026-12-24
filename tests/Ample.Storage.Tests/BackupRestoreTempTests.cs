using Ample.Audio.IO;
using Ample.Core.Abstractions;
using Ample.Storage.Backup;
using Ample.Storage.BlackBox;
using Ample.Storage.History;
using Ample.Storage.Projects;
using Ample.Testing;

namespace Ample.Core.Tests;

/// <summary>
/// Security finding 172: a restore wrote each file to <c>&lt;file&gt;.restore</c> first, a name anybody can guess, so a link of that name in the project sent the
/// bytes to a file outside it. The working file has a random name now and is made exclusively.
/// </summary>
[Trait("Category", "Backup")]
public sealed class BackupRestoreTempTests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("ample-restore-temp-").FullName;
    private readonly FakeClock clock = new(new DateTimeOffset(2026, 12, 23, 9, 0, 0, TimeSpan.Zero));

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { Directory.Delete(folder, true); } catch (IOException) { /* a locked file must not fail the run */ }
    }

    private async Task<(string Root, BackupStore Store, string Id)> BackedUpAsync()
    {
        string root = Path.Combine(folder, "proj");
        using OpenProject p = await ProjectStore.CreateAsync(new PhysicalFileSystem(), clock, new GuidV7Generator(), root, "proj");
        await File.WriteAllTextAsync(Path.Combine(root, "song.amplet"), "the good song");
        ProjectManifest m = ProjectFile.Parse(await File.ReadAllTextAsync(Path.Combine(root, ".ample", "project.json")));
        BackupStore store = new(Path.Combine(folder, "target"), clock);
        string id = store.Create(root, m.Id, m.Name).Id;
        await File.WriteAllTextAsync(Path.Combine(root, "song.amplet"), "ruined");
        return (root, store, id);
    }

    private static async Task RestoreAsync(BackupStore store, string id, string root)
    {
        using HistoryRig h = await HistoryRig.CreateAsync(("song.amplet", "x"));
        RestoreInPlaceAct act = new(store, id, root);
        await act.DryRunAsync(h.Context, CancellationToken.None);
        await act.RunAsync(h.Journal, h.Context, "user", act.Acceptance, "the song was ruined");
    }

    [Fact]
    public async Task A_link_with_the_old_working_name_does_not_send_the_bytes_outside()
    {
        (string root, BackupStore store, string id) = await BackedUpAsync();
        string outside = Path.Combine(folder, "outside.txt");
        await File.WriteAllTextAsync(outside, "not yours");
        try
        {
            File.CreateSymbolicLink(Path.Combine(root, "song.amplet.restore"), outside);
        }
        catch (Exception ex) when (OperatingSystem.IsWindows() && ex is IOException or UnauthorizedAccessException)
        {
            await File.WriteAllTextAsync(Path.Combine(root, "song.amplet.restore"), "a person's file");   // no right to make links: the plain file is the case then
        }

        await RestoreAsync(store, id, root);
        Assert.Equal("not yours", await File.ReadAllTextAsync(outside));
        Assert.Equal("the good song", await File.ReadAllTextAsync(Path.Combine(root, "song.amplet")));
        Assert.Null(new FileInfo(Path.Combine(root, "song.amplet")).LinkTarget);
    }

    [Fact]
    public async Task A_damaged_object_leaves_the_file_as_it_was_and_no_working_file()
    {
        (string root, BackupStore store, string id) = await BackedUpAsync();
        string hash = store.Get(id).Entries.Single(e => e.Path == "song.amplet").Hash;
        await File.WriteAllTextAsync(store.ObjectPath(hash), "other bytes");
        AmpleException refused = await Assert.ThrowsAsync<AmpleException>(() => RestoreAsync(store, id, root));
        Assert.Equal("AMP5301", refused.DiagnosticCode);
        Assert.Equal("ruined", await File.ReadAllTextAsync(Path.Combine(root, "song.amplet")));
        Assert.Equal(["song.amplet"], Directory.GetFiles(root).Select(f => Path.GetFileName(f)));
    }
}
