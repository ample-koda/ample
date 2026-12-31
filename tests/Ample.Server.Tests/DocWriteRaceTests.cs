using System.Text.Json;
using Ample.Audio.IO;
using Ample.Core.Abstractions;
using Ample.Storage.Projects;

namespace Ample.Server.Tests;

/// <summary>
/// The other writers of the working copy of a song take the version under the lock of the document, as a route does (#2725): the answer to a disk
/// conflict (#2727) and the version a checkpoint raises (#2728). Each test places a writer at the exact moment the old code was open, with a hook and no wait.
/// </summary>
public sealed class DocWriteRaceTests : IAsyncLifetime
{
    private string folder = string.Empty;
    private string library = string.Empty;
    private ProjectSession session = null!;

    public async Task InitializeAsync()
    {
        folder = Path.Combine(Path.GetTempPath(), "ample-docrace-" + Guid.NewGuid().ToString("N"));
        library = folder + "-library";
        using (await ProjectStore.CreateAsync(new PhysicalFileSystem(), new SystemClock(), new GuidV7Generator(), folder, "race", null, CancellationToken.None)) { }
        await File.WriteAllTextAsync(Path.Combine(folder, "song.amplet"), "project race\n");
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
    public async Task A_disk_conflict_answer_is_refused_when_another_write_came_in_between_the_check_and_the_lock()
    {
        DocSession d = await session.DocAsync("song.amplet", CancellationToken.None);
        string sha = ProjectSession.DiskSha(await File.ReadAllTextAsync(Path.Combine(folder, "song.amplet")));
        int seen = d.Version;
        ProjectSession.AfterDiskReadForResolve = doc =>
        {
            if (ReferenceEquals(doc, d)) Edit(d, "# another tab\n");   // a writer gets in after the file was read and before the lock is taken
        };
        try
        {
            AmpleException refused = await Assert.ThrowsAsync<AmpleException>(() => session.ResolveDiskAsync(d, "# my answer\n", sha, seen, CancellationToken.None));
            Assert.Equal("AMP5280", refused.DiagnosticCode);
            Assert.Equal("project race\n# another tab\n", d.Text);   // the other write stays; the answer did not overwrite it
            Assert.Equal(seen + 1, d.Version);
        }
        finally { ProjectSession.AfterDiskReadForResolve = null; }
    }

    [Fact]
    public async Task A_disk_conflict_answer_without_another_write_still_goes_through()
    {
        DocSession d = await session.DocAsync("song.amplet", CancellationToken.None);
        string sha = ProjectSession.DiskSha(await File.ReadAllTextAsync(Path.Combine(folder, "song.amplet")));
        int seen = d.Version;
        await session.ResolveDiskAsync(d, "# my answer\n", sha, seen, CancellationToken.None);
        Assert.Equal("# my answer\n", d.Text);
        Assert.Equal(seen + 1, d.Version);
    }

    [Fact]
    public async Task A_disk_conflict_answer_made_for_an_older_version_is_refused_without_any_hook()
    {
        DocSession d = await session.DocAsync("song.amplet", CancellationToken.None);
        string sha = ProjectSession.DiskSha(await File.ReadAllTextAsync(Path.Combine(folder, "song.amplet")));
        int old = d.Version;
        Edit(d, "# a later write\n");
        AmpleException refused = await Assert.ThrowsAsync<AmpleException>(() => session.ResolveDiskAsync(d, "# my answer\n", sha, old, CancellationToken.None));
        Assert.Equal("AMP5280", refused.DiagnosticCode);
        Assert.Equal("project race\n# a later write\n", d.Text);
    }

    [Fact]
    public async Task A_song_that_cannot_be_written_does_not_hold_back_the_autosave_of_the_others()
    {
        // several that cannot be written, so one of them comes before the good one in whatever order they are taken
        string[] bad = ["a.amplet", "b.amplet", "c.amplet", "d.amplet", "e.amplet"];
        byte[] latin = [.. "# caf"u8, 0xE9, (byte)'\n'];
        foreach (string name in bad)
        {
            await File.WriteAllTextAsync(Path.Combine(folder, name), "project race\n");
            Edit(await session.DocAsync(name, CancellationToken.None), "# unsaved\n");
            await File.WriteAllBytesAsync(Path.Combine(folder, name), latin);
        }

        DocSession good = await session.DocAsync("song.amplet", CancellationToken.None);
        Edit(good, "# unsaved\n");

        await session.AutoCheckpoint!.CheckpointDirtySongsAsync();

        Assert.Equal(good.Text, good.Saved);
        Assert.Equal(bad.Length, session.AutoCheckpoint!.Refused.Count);   // each one is said, and once
        await session.AutoCheckpoint.CheckpointDirtySongsAsync();
        Assert.Equal(bad.Length, session.AutoCheckpoint.Refused.Count);
        foreach (string name in bad) Assert.Equal(latin, await File.ReadAllBytesAsync(Path.Combine(folder, name)));
    }

    // only the refusal of an encoding is passed over: any other error of a save still comes out of the round
    [Fact]
    public async Task An_autosave_that_fails_for_another_reason_still_fails()
    {
        DocSession d = await session.DocAsync("song.amplet", CancellationToken.None);
        Edit(d, "# unsaved\n");
        AutoCheckpoint.AfterSaveWrite = _ => throw new AmpleException("AMP5243", "another reason");
        try
        {
            AmpleException failed = await Assert.ThrowsAsync<AmpleException>(() => session.AutoCheckpoint!.CheckpointDirtySongsAsync());
            Assert.Equal("AMP5243", failed.DiagnosticCode);
        }
        finally { AutoCheckpoint.AfterSaveWrite = null; }
    }

    [Fact]
    public async Task A_checkpoint_raises_the_version_under_the_lock_of_the_document()
    {
        DocSession d = await session.DocAsync("song.amplet", CancellationToken.None);
        Edit(d, "# unsaved\n");
        int before = d.Version;
        bool? locked = null;
        AutoCheckpoint.BeforeVersionBump = doc =>
        {
            if (ReferenceEquals(doc, d)) locked = Monitor.IsEntered(d);   // the version is read and written inside the lock: no route write between the two
        };
        try
        {
            await session.AutoCheckpoint!.CheckpointDirtySongsAsync();
        }
        finally { AutoCheckpoint.BeforeVersionBump = null; }

        Assert.True(locked, "the version is raised under lock (d)");
        Assert.Equal(before + 1, d.Version);
        Assert.Equal(d.Text, d.Saved);
    }

    [Fact]
    public async Task A_write_that_lands_during_a_save_stays_dirty_and_the_saved_text_is_the_one_that_was_written()
    {
        DocSession d = await session.DocAsync("song.amplet", CancellationToken.None);
        Edit(d, "# unsaved\n");
        string written = d.Text;
        AutoCheckpoint.AfterSaveWrite = doc =>
        {
            if (ReferenceEquals(doc, d)) Edit(d, "# landed during the save\n");
        };
        try
        {
            await session.AutoCheckpoint!.SaveAsync(d, "Autosave", suppressCheckpoint: true, CancellationToken.None);
        }
        finally { AutoCheckpoint.AfterSaveWrite = null; }

        Assert.Equal(written, d.Saved);
        Assert.Equal(written + "# landed during the save\n", d.Text);
        Assert.NotEqual(d.Text, d.Saved);   // still dirty: the next autosave takes it
        Assert.Equal(written, await File.ReadAllTextAsync(Path.Combine(folder, "song.amplet")));
    }

    [Fact]
    public async Task A_save_does_not_overwrite_the_saved_text_that_another_writer_set_during_the_save()
    {
        DocSession d = await session.DocAsync("song.amplet", CancellationToken.None);
        Edit(d, "# unsaved\n");
        AutoCheckpoint.AfterSaveWrite = doc =>
        {
            // the disk sync merged an outside change into the working copy while the autosave wrote: its Saved is the text it read from the disk
            if (!ReferenceEquals(doc, d)) return;
            lock (d)
            {
                d.Saved = "# from the disk\n";
                d.Text = "# from the disk\n# merged\n";
                d.Version++;
            }
        };
        try
        {
            await session.AutoCheckpoint!.SaveAsync(d, "Autosave", suppressCheckpoint: true, CancellationToken.None);
        }
        finally { AutoCheckpoint.AfterSaveWrite = null; }

        Assert.Equal("# from the disk\n", d.Saved);
        Assert.Equal("# from the disk\n# merged\n", d.Text);
    }
}
