using System.IO;

namespace Ample.Serendipity.Tests;

/// <summary>Recovery drafts: written and read back, one file per draft, never mixed up between files or projects, and safe against a damaged file.</summary>
public sealed class RecoveryDraftsTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "ample-drafts-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
    }

    private RecoveryDrafts Drafts(string project = @"C:\music\song-a") => new(RecoveryDrafts.FolderFor(root, project));

    [Fact]
    public void A_draft_is_read_back_with_the_hash_of_the_text_it_was_made_on()
    {
        RecoveryDrafts drafts = Drafts();
        Assert.True(drafts.Save("song.amplet", "saved", "changed", DateTimeOffset.UnixEpoch));
        RecoveryDraft? draft = drafts.Load("song.amplet");
        Assert.NotNull(draft);
        Assert.Equal("changed", draft.Text);
        Assert.Equal(ReduxPatch.Hash("saved"), draft.BaseHash);
        Assert.Equal("song.amplet", draft.Path);
        Assert.Empty(Directory.GetFiles(drafts.Folder, "*" + Ample.Audio.IO.AtomicFile.TempSuffix));   // the temporary file of the save (issue #2546: a random name)
        Assert.Single(Directory.GetFiles(drafts.Folder));
    }

    [Fact]
    public void A_newer_draft_replaces_the_older_one_and_a_deleted_one_is_gone()
    {
        RecoveryDrafts drafts = Drafts();
        drafts.Save("song.amplet", "s", "one", DateTimeOffset.UtcNow);
        drafts.Save("song.amplet", "s", "two", DateTimeOffset.UtcNow);
        Assert.Equal("two", drafts.Load("song.amplet")!.Text);
        Assert.Single(Directory.GetFiles(drafts.Folder));
        drafts.Delete("song.amplet");
        Assert.Null(drafts.Load("song.amplet"));
        drafts.Delete("song.amplet");   // twice is fine
    }

    [Fact]
    public void Drafts_of_other_files_and_other_projects_are_kept_apart()
    {
        RecoveryDrafts a = Drafts(@"C:\music\song-a"), b = Drafts(@"C:\music\song-b");
        a.Save("song.amplet", "s", "of a", DateTimeOffset.UtcNow);
        a.Save("songs/other.amplet", "s", "other file", DateTimeOffset.UtcNow);
        b.Save("song.amplet", "s", "of b", DateTimeOffset.UtcNow);
        Assert.Equal("of a", a.Load("song.amplet")!.Text);
        Assert.Equal("other file", a.Load("songs/other.amplet")!.Text);
        Assert.Equal("of b", b.Load("song.amplet")!.Text);
        Assert.NotEqual(a.Folder, b.Folder);
        Assert.Equal(a.Folder, Drafts(@"c:\MUSIC\song-a").Folder);   // the same project in another letter case is the same folder
    }

    [Fact]
    public void A_draft_that_names_another_file_is_not_offered()
    {
        RecoveryDrafts drafts = Drafts();
        drafts.Save("song.amplet", "s", "text", DateTimeOffset.UtcNow);
        string file = Directory.GetFiles(drafts.Folder).Single();
        File.WriteAllText(file, File.ReadAllText(file).Replace("song.amplet", "someone-else.amplet", StringComparison.Ordinal));
        Assert.Null(drafts.Load("song.amplet"));
    }

    [Fact]
    public void A_write_that_was_cut_short_leaves_the_last_whole_draft_in_place_and_the_next_save_goes_on()
    {
        RecoveryDrafts drafts = Drafts();
        drafts.Save("song.amplet", "s", "first text", DateTimeOffset.UtcNow);
        string file = Directory.GetFiles(drafts.Folder).Single();
        // what a crash in the middle of the next write leaves: a cut temporary file (a random name since #2546) next to the draft, never the draft itself
        string cut = file + ".0123456789ab" + Ample.Audio.IO.AtomicFile.TempSuffix;
        File.WriteAllText(cut, "{ \"relativePath\": \"song.amplet\", \"te");
        Assert.Equal("first text", drafts.Load("song.amplet")!.Text);   // after the restart the last whole draft is the one that is offered
        drafts.Save("song.amplet", "s", "second text", DateTimeOffset.UtcNow);   // and the next save is not troubled by what was left
        Assert.Equal("second text", drafts.Load("song.amplet")!.Text);
        Assert.Equal([cut], Directory.GetFiles(drafts.Folder, "*" + Ample.Audio.IO.AtomicFile.TempSuffix));   // the leftover is for the doctor; the save left none of its own
    }

    [Fact]
    public void A_damaged_draft_is_kept_aside_and_not_offered()
    {
        RecoveryDrafts drafts = Drafts();
        drafts.Save("song.amplet", "s", "text", DateTimeOffset.UtcNow);
        string file = Directory.GetFiles(drafts.Folder).Single();
        File.WriteAllText(file, "{ not json");
        Assert.Null(drafts.Load("song.amplet"));
        Assert.True(File.Exists(file + ".bad"));
    }

    [Fact]
    public void The_file_name_of_a_draft_comes_from_a_hash_never_from_the_path()
    {
        RecoveryDrafts drafts = Drafts();
        Assert.True(drafts.Save("../../outside/evil.amplet", "s", "x", DateTimeOffset.UtcNow));
        string written = Directory.GetFiles(drafts.Folder).Single();
        Assert.Equal(drafts.Folder, Path.GetDirectoryName(written));   // inside the drafts folder, whatever the path says
        Assert.DoesNotContain("evil", Path.GetFileName(written), StringComparison.Ordinal);
    }

    [Fact]
    public void A_text_that_is_too_big_is_not_written()
    {
        RecoveryDrafts drafts = Drafts();
        Assert.False(drafts.Save("big.amplet", "s", new string('x', RecoveryDrafts.MaxChars + 1), DateTimeOffset.UtcNow));
        Assert.Null(drafts.Load("big.amplet"));
    }
}

/// <summary>The draft of one document follows its newest state, whatever order the background writes run in.</summary>
public sealed class DraftKeeperTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "ample-keeper-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
    }

    [Fact]
    public async Task A_changed_document_gets_a_draft_and_a_saved_one_loses_it()
    {
        RecoveryDrafts drafts = new(root);
        DraftKeeper keeper = new(drafts, "song.amplet");
        await keeper.KeepLater("saved", "changed", dirty: true);
        Assert.Equal("changed", drafts.Load("song.amplet")!.Text);
        await keeper.KeepLater("changed", "changed", dirty: false);
        Assert.Null(drafts.Load("song.amplet"));
    }

    [Fact]
    public async Task An_older_write_that_runs_late_never_brings_back_a_removed_draft()
    {
        RecoveryDrafts drafts = new(root);
        DraftKeeper keeper = new(drafts, "song.amplet");
        List<Task> writes = [];
        for (int i = 0; i < 50; i++) writes.Add(keeper.KeepLater("saved", "draft " + i, dirty: true));
        Assert.True(keeper.KeepNow("saved", "saved", dirty: false));   // the newest request: no changes, no draft
        await Task.WhenAll(writes);
        Assert.Null(drafts.Load("song.amplet"));
    }

    [Fact]
    public async Task The_newest_of_many_quick_writes_is_the_draft_that_stays()
    {
        RecoveryDrafts drafts = new(root);
        DraftKeeper keeper = new(drafts, "song.amplet");
        List<Task> writes = [];
        for (int i = 0; i < 50; i++) writes.Add(keeper.KeepLater("saved", "draft " + i, dirty: true));
        Assert.True(keeper.KeepNow("saved", "the last", dirty: true));
        await Task.WhenAll(writes);
        Assert.Equal("the last", drafts.Load("song.amplet")!.Text);
    }
}
