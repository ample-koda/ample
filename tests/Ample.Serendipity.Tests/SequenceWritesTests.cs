using System.IO;
using System.Net.Http;
using Ample.Serendipity.Playback;

namespace Ample.Serendipity.Tests;

/// <summary>The changes of sequence files that are on their way to the disk: one list for all songs, kept when a write fails, and waited for by every build.</summary>
public sealed class SequenceWritesTests : IAsyncLifetime
{
    private const string Song = "composition \"s\" { ample 3  tempo 120  master-seed 1 }\n\nsequencer sq at 1 for 4 {\n  file sequences/a.ampleseq\n}\n\n"
        + "master final {\n  from sq.audio -> audio\n}\n";

    private const string Sequence = "sequencer 1\nchannel lead notes wave=triangle vol=-8\npattern a bars=1\n  lead 1:0:1:60:96\nplaylist\n  clip a track=1 at=1 for=4\n";

    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(60);   // a wait that never ends fails the test, it does not hang it
    private static readonly string Other = Sequence.Replace("1:0:1:60:96", "1:2:1:72:96", StringComparison.Ordinal);

    private readonly string folder = Path.Combine(Path.GetTempPath(), "ample-sequence-writes-" + Guid.NewGuid().ToString("N"));
    private StudioSession session = null!;
    private string file = string.Empty;

    public async Task InitializeAsync()
    {
        session = await StudioSession.OpenAsync(Path.Combine(folder, "project"), Ample.Testing.RepoRoot.Folder);
        file = Path.Combine(session.ProjectRoot, "sequences", "a.ampleseq");
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        await File.WriteAllTextAsync(file, Sequence);
    }

    public Task DisposeAsync()
    {
        session.Dispose();
        try { Directory.Delete(folder, recursive: true); }
        catch (IOException) { /* a file of the takebank is still open: the folder stays in temp */ }
        return Task.CompletedTask;
    }

    [Fact]
    public async Task The_text_of_a_change_is_the_text_of_the_file_until_it_is_on_the_disk_and_changes_are_written_in_order()
    {
        Disk disk = new("a");
        SequenceWrites writes = new(disk.SaveAsync, disk.Read);
        disk.Hold();
        Task<string?> first = writes.PutAsync("f", "a", "b");
        Task<string?> second = writes.PutAsync("f", "b", "c");   // another song that uses the file makes its change on the first one
        Assert.Equal("c", writes.TextOf("f"));
        Assert.True(writes.Any);
        Task<string?> settled = writes.SettleAsync();
        Assert.False(settled.IsCompleted);
        disk.Release();
        Assert.Null(await settled.WaitAsync(Limit));
        Assert.Null(await first);
        Assert.Null(await second);
        Assert.Equal(["b", "c"], disk.Written);
        Assert.Null(writes.TextOf("f"));
        Assert.False(writes.Any);
    }

    [Fact]
    public async Task A_change_that_could_not_be_written_stays_and_is_written_by_who_needs_the_files()
    {
        Disk disk = new("a") { Fails = true };
        SequenceWrites writes = new(disk.SaveAsync, disk.Read);
        Assert.Contains("the disk is full", await writes.PutAsync("f", "a", "b").WaitAsync(Limit), StringComparison.Ordinal);
        Assert.Equal("b", writes.TextOf("f"));   // the rack goes on with it, and Undo still finds the text it made
        Assert.Contains("the disk is full", await writes.SettleAsync().WaitAsync(Limit), StringComparison.Ordinal);   // a build is told, and does not use the text of before
        disk.Fails = false;
        Assert.Null(await writes.SettleAsync().WaitAsync(Limit));
        Assert.Equal("b", disk.Text);
        Assert.Null(writes.TextOf("f"));
    }

    [Fact]
    public async Task An_undo_after_a_write_that_failed_leaves_the_file_as_it_was()
    {
        Disk disk = new("a") { Fails = true };
        SequenceWrites writes = new(disk.SaveAsync, disk.Read);
        await writes.PutAsync("f", "a", "b").WaitAsync(Limit);
        disk.Fails = false;
        Assert.Null(await writes.PutAsync("f", "b", "a").WaitAsync(Limit));
        Assert.Equal("a", disk.Text);
        Assert.False(writes.Any);
    }

    [Fact]
    public async Task A_file_that_was_changed_in_another_place_is_left_as_it_is()
    {
        Disk disk = new("a");
        SequenceWrites writes = new(disk.SaveAsync, disk.Read);
        disk.Hold();
        Task<string?> before = writes.PutAsync("other", null, "y");   // the queue is busy
        Task<string?> change = writes.PutAsync("f", "a", "b");
        Task<string?> onIt = writes.PutAsync("f", "b", "c");
        disk.Text = "theirs";
        disk.Release();
        await before.WaitAsync(Limit);
        Assert.Contains("changed in another place", await change.WaitAsync(Limit), StringComparison.Ordinal);
        Assert.Contains("changed in another place", await onIt.WaitAsync(Limit), StringComparison.Ordinal);
        Assert.Equal("theirs", disk.Text);
        Assert.Null(writes.TextOf("f"));
        Assert.Null(await writes.PutAsync("f", "theirs", "mine").WaitAsync(Limit));   // a change on the new text goes on
        Assert.Equal("mine", disk.Text);
    }

    [Fact]
    public async Task Who_waits_for_a_change_that_is_refused_hears_it_once_and_the_next_one_reads_the_file_as_it_is()
    {
        Disk disk = new("a");
        SequenceWrites writes = new(disk.SaveAsync, disk.Read);
        disk.Hold();
        Task<string?> busy = writes.PutAsync("f", "a", "b");
        Task<string?> change = writes.PutAsync("other", "x", "y");   // there is no such file any more: refused
        Task<string?> build = writes.SettleAsync();
        disk.Release();
        Assert.Null(await busy.WaitAsync(Limit));
        Assert.NotNull(await change.WaitAsync(Limit));
        Assert.Equal(await change, await build.WaitAsync(Limit));   // the build that waited for it does not go on without a word
        Assert.Null(await writes.SettleAsync().WaitAsync(Limit));   // it was said: the next build plays what the file holds
    }

    [Fact]
    public async Task A_file_that_was_removed_in_another_place_does_not_come_back()
    {
        Disk disk = new("a") { Text = null };
        SequenceWrites writes = new(disk.SaveAsync, disk.Read);
        Assert.Contains("removed in another place", await writes.PutAsync("f", "a", "b").WaitAsync(Limit), StringComparison.Ordinal);
        Assert.Null(disk.Text);
        Assert.Null(await writes.PutAsync("f", null, "new").WaitAsync(Limit));   // a new file is made
        Assert.Equal("new", disk.Text);
    }

    [Theory]
    [InlineData(null, null, true)]
    [InlineData(null, "", false)]
    [InlineData(null, "x", false)]
    [InlineData("", null, false)]   // it was empty and is gone: it does not come back
    [InlineData("", "", true)]
    [InlineData("", "x", false)]
    [InlineData("x", null, false)]
    [InlineData("x", "", false)]
    [InlineData("x", "x", true)]
    public async Task No_file_an_empty_one_and_one_with_text_are_three_different_things(string? before, string? now, bool written)
    {
        Disk disk = new(now);
        SequenceWrites writes = new(disk.SaveAsync, disk.Read);
        Task<string?> change = writes.PutAsync("f", before, "mine");
        string? settled = await writes.SettleAsync().WaitAsync(Limit);
        string? said = await change.WaitAsync(Limit);
        Assert.Equal(written, said is null);
        if (settled is not null) Assert.Equal(said, settled);   // null when the write was over before the wait began
        Assert.Equal(written ? "mine" : now, disk.Text);
        Assert.Null(writes.TextOf("f"));

        disk.Fails = true;   // a write that fails stays, for the same three
        disk.Text = before;
        Assert.Contains("the disk is full", await writes.PutAsync("f", before, "again").WaitAsync(Limit), StringComparison.Ordinal);
        Assert.Contains("the disk is full", await writes.SettleAsync().WaitAsync(Limit), StringComparison.Ordinal);
        disk.Fails = false;
        Assert.Null(await writes.SettleAsync().WaitAsync(Limit));
        Assert.Equal("again", disk.Text);
    }

    [Fact]
    public async Task A_change_made_on_an_older_text_does_not_replace_the_one_that_waits()
    {
        Disk disk = new("a");
        SequenceWrites writes = new(disk.SaveAsync, disk.Read);
        disk.Hold();
        Task<string?> first = writes.PutAsync("f", "a", "b");
        Task<string?> old = writes.PutAsync("f", "a", "c");   // did not see "b"
        disk.Release();
        Assert.Null(await first.WaitAsync(Limit));
        Assert.Contains("changed in another place", await old.WaitAsync(Limit), StringComparison.Ordinal);
        Assert.Equal("b", disk.Text);
    }

    [Fact]
    public async Task A_change_that_is_refused_while_the_project_closes_is_kept_as_a_draft()
    {
        await File.WriteAllTextAsync(file, "theirs");
        TaskCompletionSource busy = new();
        session.Sequences.Follow(busy.Task);
        Task<string?> change = session.Sequences.PutAsync(file, Sequence, Other);
        Task<(string? Said, bool Kept)> leaving = session.LeaveFilesAsync();   // waits for the change, which is refused only now
        busy.SetResult();
        (string? said, bool kept) = await leaving.WaitAsync(Limit);
        Assert.NotNull(await change.WaitAsync(Limit));
        Assert.True(kept);
        Assert.Contains("A draft of it was kept", said, StringComparison.Ordinal);
        Assert.Equal(Other, session.Drafts.Load("sequences/a.ampleseq")?.Text);
        Assert.Equal("theirs", await File.ReadAllTextAsync(file));
    }

    [Fact]
    public async Task What_could_not_be_written_is_handed_over_when_the_project_closes()
    {
        Disk disk = new("a") { Fails = true };
        SequenceWrites writes = new(disk.SaveAsync, disk.Read);
        await writes.PutAsync("f", "a", "b").WaitAsync(Limit);
        Assert.Equal(["f"], writes.HandOver((_, _, _) => false));
        Assert.True(writes.Any);
        (string, string?, string)? kept = null;
        Assert.Empty(writes.HandOver((path, before, text) => (kept = (path, before, text)) is not null));
        Assert.Equal(("f", "a", "b"), kept);
        Assert.False(writes.Any);
    }

    [Fact]
    public async Task A_build_waits_for_a_change_that_is_on_its_way()
    {
        string first = await TakeOf(session);
        TaskCompletionSource go = new(TaskCreationOptions.RunContinuationsAsynchronously);
        session.Sequences.Follow(go.Task);   // the queue is held: the change is asked for and not on the disk
        Task<string?> written = session.Sequences.PutAsync(file, Sequence, Other);
        Task<BuildOutcome> building = session.BuildAsync(session.FirstSong, Song);
        Task<WaveSource?> looking = session.CachedBlockAsync(session.FirstSong, Song, "sq");
        Assert.Equal(Sequence, await File.ReadAllTextAsync(file));
        Assert.False(building.IsCompleted);
        go.SetResult();
        BuildOutcome outcome = await building.WaitAsync(Limit);
        Assert.True(outcome.Audio is not null, outcome.Message);
        outcome.Audio!.Dispose();
        await looking.WaitAsync(Limit);
        Assert.Null(await written);
        Assert.Equal(Other, await File.ReadAllTextAsync(file));
        Assert.NotEqual(first, (await session.CachedBlockAsync(session.FirstSong, Song, "sq"))!.DataId);
    }

    [Fact]
    public async Task A_build_says_that_a_change_could_not_be_written_and_does_not_play_the_text_of_before()
    {
        File.Delete(file);
        Directory.CreateDirectory(file);   // a folder where the file has to come: the write fails on every machine, whoever runs the test
        Assert.NotNull(await session.Sequences.PutAsync(file, Sequence, Other).WaitAsync(Limit));
        BuildOutcome outcome = await session.BuildAsync(session.FirstSong, Song);
        Assert.Null(outcome.Audio);
        Assert.StartsWith("Not built: a.ampleseq was not written", outcome.Message, StringComparison.Ordinal);
        Directory.Delete(file);
        await File.WriteAllTextAsync(file, Sequence);   // the person puts the file back
        outcome = await session.BuildAsync(session.FirstSong, Song);   // the next build writes it
        Assert.True(outcome.Audio is not null, outcome.Message);
        outcome.Audio!.Dispose();
        Assert.Equal(Other, await File.ReadAllTextAsync(file));
    }

    [Fact]
    public async Task Pulse_takes_the_sequence_the_Studio_wrote_under_the_same_song()
    {
        string first = await TakeOf(session);
        PulseProject pulse = new(session);
        await pulse.Prepare(session.FirstSong, Song, []);
        Assert.Equal(first, (await pulse.BuildBlockAsync(session.FirstSong, Song, "sq")).Sound!.DataId);
        Assert.Null(await session.Sequences.PutAsync(file, Sequence, Other).WaitAsync(Limit));
        string second = await TakeOf(session);
        Assert.NotEqual(first, second);
        await pulse.Prepare(session.FirstSong, Song, []);
        Assert.Equal(second, (await pulse.BuildBlockAsync(session.FirstSong, Song, "sq")).Sound!.DataId);
    }

    [Fact]
    public async Task A_write_that_fails_in_another_way_than_a_disk_is_kept_as_a_failed_write_and_never_stops_the_chain()
    {
        Disk disk = new("a") { Throws = new HttpRequestException("the server said no") };   // a remote project fails with other types than a disk
        SequenceWrites writes = new(disk.SaveAsync, disk.Read);
        string? first = await writes.PutAsync("f", "a", "b").WaitAsync(Limit);
        Assert.Contains("the server said no", first, StringComparison.Ordinal);
        Assert.Contains("a tab", first, StringComparison.Ordinal);
        Assert.Contains("fix the file", first, StringComparison.Ordinal);
        Assert.Contains("the server said no", await writes.PutAsync("f", "b", "c").WaitAsync(Limit), StringComparison.Ordinal);   // a later write is an answer too
        Assert.Contains("the server said no", await writes.SettleAsync().WaitAsync(Limit), StringComparison.Ordinal);
        Assert.Equal("c", writes.TextOf("f"));
        disk.Throws = null;
        Assert.Null(await writes.SettleAsync().WaitAsync(Limit));
        Assert.Equal("c", disk.Text);
        Assert.Null(writes.TextOf("f"));
    }

    [Fact]
    public async Task A_note_saved_in_a_tab_does_not_touch_Pulse_and_a_sequence_does()
    {
        string notes = Path.Combine(session.ProjectRoot, "notes.md");
        long before = session.FilesRevision;
        await session.SaveFileAsync(notes, "one");
        await session.SaveFileAsync(notes, "two");
        Assert.Equal(before, session.FilesRevision);   // the watcher never watched it
        await session.SaveFileAsync(file, Other);
        Assert.Equal(before + 1, session.FilesRevision);
    }

    [Fact]
    public async Task A_save_tells_that_a_file_changed_only_when_it_did_and_never_for_the_song_itself()
    {
        long before = session.FilesRevision;
        await session.SaveFileAsync(file, Sequence);   // the same text
        await session.SaveFileAsync(session.FirstSong, Song);
        Assert.Equal(before, session.FilesRevision);
        Assert.True(session.KnowsWrite("sequences/a.ampleseq"));
        Assert.False(session.KnowsWrite(session.RelativePath(session.FirstSong)));   // a song that imports it hears it from the watcher
        await session.SaveFileAsync(session.FirstSong, Song);
        Assert.True(session.KnowsWrite(session.RelativePath(session.FirstSong)));   // a build saves its song each time: no change
        await session.SaveFileAsync(file, Other);
        Assert.Equal(before + 1, session.FilesRevision);
        await File.WriteAllTextAsync(file, Sequence);
        File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddMinutes(1));   // another program, later
        Assert.False(session.KnowsWrite("sequences/a.ampleseq"));
    }

    private static async Task<string> TakeOf(StudioSession session)
    {
        BuildOutcome outcome = await session.BuildAsync(session.FirstSong, Song);
        Assert.True(outcome.Audio is not null, outcome.Message);
        outcome.Audio!.Dispose();
        return (await session.CachedBlockAsync(session.FirstSong, Song, "sq"))!.DataId;
    }

    // a disk of one file ("f"; any other name is written and forgotten) whose writes wait, or fail, when the test says so
    private sealed class Disk(string? text)
    {
        private TaskCompletionSource? held;

        public string? Text { get; set; } = text;

        public bool Fails { get; set; }

        public Exception? Throws { get; set; }

        public List<string> Written { get; } = [];

        public void Hold() => held = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        public void Release() => held!.SetResult();

        public string? Read(string path) => path == "f" ? Text : null;

        public async Task SaveAsync(string path, string next, CancellationToken cancellationToken)
        {
            if (held is { } wait) await wait.Task;
            if (Throws is not null) throw Throws;
            if (Fails) throw new IOException("the disk is full");
            if (path != "f") return;
            Text = next;
            Written.Add(next);
        }
    }
}
