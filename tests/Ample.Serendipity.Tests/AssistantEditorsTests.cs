using System.Collections.Concurrent;
using System.IO;

namespace Ample.Serendipity.Tests;

/// <summary>
/// What the person sees is what the assistant gets, and a proposal never replaces what was typed (plan/koda, KP-01 to KP-04). The three texts: the file on the
/// disk, what the copy was given, and the editor now.
/// </summary>
[Collection("Fake Codex (process-wide environment variables)")]
public sealed class AssistantEditorsTests : IDisposable
{
    private const string Saved = "ample 4\ntempo 120\nblock a\nblock b\nblock c\n";
    private const string Typed = "ample 4\ntempo 90\nblock a\nblock b\nblock c\n";

    private readonly string temp = Path.Combine(Path.GetTempPath(), "ample-editors-" + Guid.NewGuid().ToString("N")[..8]);
    private readonly string project;
    private int tasks;

    public AssistantEditorsTests()
    {
        project = Path.Combine(temp, "project");
        Directory.CreateDirectory(project);
        File.WriteAllText(Song, Saved);
    }

    private string Song => Path.Combine(project, "song.amplet");

    private string Work => Path.Combine(temp, "work", "t" + tasks);

    public void Dispose()
    {
        try { Directory.Delete(temp, recursive: true); }
        catch (IOException) { /* a process still holds a file: the temp folder is left */ }
    }

    private static AssistantEditor Open(string text, bool dirty = true, string path = "song.amplet") => new(path, text, dirty);

    private AssistantWorkspace Copy(params AssistantEditor[] editors)
    {
        tasks++;
        return AssistantWorkspace.Create(project, Work, editors, "song.amplet");
    }

    private static void Propose(AssistantWorkspace space, Func<string, string> change, string path = "song.amplet")
    {
        string file = Path.Combine(space.CopyRoot, path);
        File.WriteAllText(file, change(File.ReadAllText(file)));
    }

    private static string AddReverb(string text) => text.Replace("block c\n", "block c\nblock reverb\n", StringComparison.Ordinal);

    [Fact]
    public void The_copy_has_the_text_of_the_editor_and_the_project_keeps_its_file()
    {
        AssistantWorkspace space = Copy(Open(Typed));
        Assert.Equal(Typed, File.ReadAllText(Path.Combine(space.CopyRoot, "song.amplet")));
        Assert.Equal(Saved, File.ReadAllText(Song));
        Assert.Empty(space.Changes());   // what the person typed is not a proposal of the assistant
        Assert.Equal(["song.amplet"], space.Unsaved);
        Assert.Contains("song.amplet", space.NoteForModel(), StringComparison.Ordinal);

        Propose(space, AddReverb);
        AssistantChange change = Assert.Single(space.Changes());
        Assert.Equal((1, 0), (change.Added, change.Removed));   // against what it was given, not against the file
    }

    [Fact]
    public void A_new_file_that_was_never_saved_and_other_open_files_go_along_and_a_clean_one_is_the_file()
    {
        Directory.CreateDirectory(Path.Combine(project, "components"));
        File.WriteAllText(Path.Combine(project, "components", "kit.amplec"), "old\n");
        AssistantWorkspace space = Copy(Open(Saved, dirty: false), Open("new\n", path: "components/kit.amplec"), Open("tempo 60\n", path: "fresh.amplet"));
        Assert.Equal("new\n", File.ReadAllText(Path.Combine(space.CopyRoot, "components", "kit.amplec")));
        Assert.Equal("tempo 60\n", File.ReadAllText(Path.Combine(space.CopyRoot, "fresh.amplet")));
        Assert.Equal(["components/kit.amplec", "fresh.amplet"], space.Unsaved.Order(StringComparer.Ordinal));
        Assert.False(File.Exists(Path.Combine(project, "fresh.amplet")));
    }

    [Theory]
    [InlineData("../escaped.amplet")]
    [InlineData(".ample/project.json")]
    [InlineData("CLAUDE.md")]
    [InlineData("a/../../escaped.amplet")]
    [InlineData("C:/escaped.amplet")]
    public void An_editor_of_a_file_the_assistant_may_not_see_is_not_copied(string path)
    {
        AssistantWorkspace space = Copy(Open("x\n", path: path));
        Assert.Equal(["song.amplet"], Directory.EnumerateFileSystemEntries(space.CopyRoot).Select(Path.GetFileName));
        Assert.Empty(space.Unsaved);
    }

    [Fact]
    public void The_file_in_view_is_never_the_one_that_is_left_out_and_what_is_left_out_is_named()
    {
        for (int i = 0; i < AssistantWorkspace.MaxFiles; i++) File.WriteAllText(Path.Combine(project, $"a{i:0000}.txt"), "x");
        File.WriteAllText(Path.Combine(project, "big.txt"), new string('a', AssistantWorkspace.MaxFileBytes + 1));
        File.WriteAllText(Song, Saved + new string('#', AssistantWorkspace.MaxFileBytes));   // bigger than an ordinary file may be
        AssistantWorkspace space = Copy(Open(File.ReadAllText(Song), dirty: false));
        Assert.True(File.Exists(Path.Combine(space.CopyRoot, "song.amplet")));
        Assert.Contains("big.txt", space.Omitted);
        Assert.Equal(2, space.Omitted.Count);   // and one of the small ones
        Assert.Contains("not in your copy", space.NoteForModel(), StringComparison.Ordinal);

        Propose(space, AddReverb);
        Assert.Equal("song.amplet", Assert.Single(space.Changes()).Path);   // a big file that was copied can be changed as well
    }

    [Fact]
    public void A_song_with_changes_gets_the_proposal_in_its_editor_and_the_file_is_not_written()
    {
        AssistantWorkspace space = Copy(Open(Typed));
        Propose(space, AddReverb);
        AssistantApplied done = space.Apply(space.Changes(), [Open(Typed)]);
        Assert.Empty(done.Written);
        Assert.Empty(done.Skipped);
        Assert.Equal(new AssistantEdit("song.amplet", Typed, AddReverb(Typed)), Assert.Single(done.Edits));
        Assert.Equal(Saved, File.ReadAllText(Song));
        Assert.Empty(space.Changes());   // it is not proposed a second time
    }

    [Fact]
    public void What_was_typed_while_the_assistant_worked_stays_next_to_the_proposal()
    {
        AssistantWorkspace space = Copy(Open(Saved, dirty: false));
        Propose(space, AddReverb);
        AssistantApplied done = space.Apply(space.Changes(), [Open(Typed)]);
        Assert.Equal(AddReverb(Typed), Assert.Single(done.Edits).Text);
        Assert.Equal(Saved, File.ReadAllText(Song));
    }

    [Fact]
    public void The_same_lines_changed_by_both_is_a_question_and_nothing_changes_before_the_answer()
    {
        AssistantWorkspace space = Copy(Open(Saved, dirty: false));
        Propose(space, t => t.Replace("tempo 120", "tempo 140", StringComparison.Ordinal));
        IReadOnlyList<AssistantChange> shown = space.Changes();
        AssistantApplied done = space.Apply(shown, [Open(Typed)]);
        Assert.Empty(done.Edits);
        Assert.Empty(done.Written);
        AssistantConflict conflict = Assert.Single(done.Conflicts);
        Assert.Equal(Typed, conflict.Mine);
        Assert.Contains("tempo 140", conflict.Proposed, StringComparison.Ordinal);
        Assert.Equal(Saved, File.ReadAllText(Song));
        Assert.Single(space.Changes());   // still proposed

        done = space.Apply(shown, [Open(Typed) with { TakeProposal = true }]);
        Assert.Contains("tempo 140", Assert.Single(done.Edits).Text, StringComparison.Ordinal);
        Assert.Equal(Saved, File.ReadAllText(Song));
    }

    [Fact]
    public void A_song_that_was_saved_meanwhile_keeps_both_changes_and_gets_them_in_the_editor()
    {
        AssistantWorkspace space = Copy(Open(Saved, dirty: false));
        Propose(space, AddReverb);
        File.WriteAllText(Song, Typed);   // typed and saved while the assistant worked
        AssistantApplied done = space.Apply(space.Changes(), [Open(Typed, dirty: false)]);
        Assert.Equal(AddReverb(Typed), Assert.Single(done.Edits).Text);
        Assert.Equal(Typed, File.ReadAllText(Song));   // a merged text never goes to the disk by itself
    }

    [Fact]
    public void Another_program_that_changed_the_file_is_never_overwritten()
    {
        AssistantWorkspace space = Copy(Open(Saved, dirty: false));
        Propose(space, AddReverb);
        File.WriteAllText(Song, Typed);
        AssistantApplied closed = space.Apply(space.Changes());
        AssistantApplied old = space.Apply(space.Changes(), [Open(Saved, dirty: false)]);   // the editor does not show the new file yet
        foreach (AssistantApplied done in (AssistantApplied[])[closed, old])
        {
            Assert.Empty(done.Written);
            Assert.Empty(done.Edits);
            Assert.Contains("it changed in the project", Assert.Single(done.Skipped), StringComparison.Ordinal);
        }

        Assert.Equal(Typed, File.ReadAllText(Song));
    }

    [Fact]
    public void A_song_that_was_saved_with_the_text_the_copy_got_is_written()
    {
        AssistantWorkspace space = Copy(Open(Typed));
        Propose(space, AddReverb);
        File.WriteAllText(Song, Typed);
        AssistantApplied done = space.Apply(space.Changes(), [Open(Typed, dirty: false)]);
        Assert.Equal(["song.amplet"], done.Written);
        Assert.Equal(AddReverb(Typed), File.ReadAllText(Song));
    }

    [Fact]
    public void Changes_that_were_thrown_away_meanwhile_do_not_come_back_with_a_proposal()
    {
        AssistantWorkspace space = Copy(Open(Typed));
        Propose(space, AddReverb);
        AssistantApplied done = space.Apply(space.Changes());   // the song was closed without saving
        Assert.Empty(done.Written);
        Assert.Contains("not saved", Assert.Single(done.Skipped), StringComparison.Ordinal);
        Assert.Equal(Saved, File.ReadAllText(Song));
    }

    [Fact]
    public void A_file_with_changes_is_not_deleted_and_content_that_was_not_shown_does_not_reach_an_editor()
    {
        AssistantWorkspace space = Copy(Open(Typed));
        Propose(space, AddReverb);
        IReadOnlyList<AssistantChange> shown = space.Changes();
        Propose(space, t => t + "block later\n");   // written after the person looked
        AssistantApplied late = space.Apply(shown, [Open(Typed)]);
        Assert.Empty(late.Edits);
        Assert.Contains("not what was shown", Assert.Single(late.Skipped), StringComparison.Ordinal);

        File.Delete(Path.Combine(space.CopyRoot, "song.amplet"));
        AssistantApplied gone = space.Apply(space.Changes(), [Open(Typed)]);
        Assert.Empty(gone.Written);
        Assert.Contains("not deleted", Assert.Single(gone.Skipped), StringComparison.Ordinal);
        Assert.True(File.Exists(Song));
    }

    [Fact]
    public void The_next_turn_works_on_what_the_person_has_by_then_and_its_proposal_stays()
    {
        AssistantWorkspace space = Copy(Open(Saved, dirty: false));
        Propose(space, AddReverb);
        AssistantRefresh news = space.Refresh([Open(Typed)]);
        Assert.Equal(["song.amplet"], news.Updated);
        Assert.Contains("song.amplet", news.NoteForModel, StringComparison.Ordinal);
        Assert.Equal(AddReverb(Typed), File.ReadAllText(Path.Combine(space.CopyRoot, "song.amplet")));
        AssistantChange change = Assert.Single(space.Changes());
        Assert.DoesNotContain("tempo", string.Join('\n', change.Diff.Split('\n').Where(l => l.StartsWith('+') || l.StartsWith('-'))), StringComparison.Ordinal);
        Assert.Empty(space.Refresh([Open(Typed)]).Updated);   // nothing new the second time
        AssistantApplied done = space.Apply(space.Changes(), [Open(Typed)]);
        Assert.Equal(AddReverb(Typed), Assert.Single(done.Edits).Text);
        Assert.Equal(Saved, File.ReadAllText(Song));
    }

    [Fact]
    public void The_next_turn_says_what_it_could_not_bring_up_to_date_and_leaves_the_proposal()
    {
        AssistantWorkspace space = Copy(Open(Saved, dirty: false));
        Propose(space, t => t.Replace("tempo 120", "tempo 140", StringComparison.Ordinal));
        AssistantRefresh news = space.Refresh([Open(Typed)]);
        Assert.Equal(["song.amplet"], news.Behind);
        Assert.Contains("tempo 140", File.ReadAllText(Path.Combine(space.CopyRoot, "song.amplet")), StringComparison.Ordinal);
        Assert.Single(space.Apply(space.Changes(), [Open(Typed)]).Conflicts);   // and it is still a question, never a loss
    }

    [Fact]
    public void The_next_turn_has_a_file_that_was_saved_or_made_meanwhile()
    {
        AssistantWorkspace space = Copy(Open(Saved, dirty: false));
        File.WriteAllText(Song, Typed);
        AssistantRefresh news = space.Refresh([Open(Typed, dirty: false), Open("ample 4\n", path: "new.amplet")]);
        Assert.Equal(["new.amplet", "song.amplet"], news.Updated.Order(StringComparer.Ordinal));
        Assert.Empty(space.Changes());
        Propose(space, AddReverb);
        AssistantApplied done = space.Apply(space.Changes(), [Open(Typed, dirty: false)]);
        Assert.Equal(["song.amplet"], done.Written);
        Assert.Equal(AddReverb(Typed), File.ReadAllText(Song));
    }

    [Fact]
    public void A_save_between_two_turns_is_remembered_after_a_restart()
    {
        AssistantWorkspace space = Copy(Open(Typed));
        Propose(space, AddReverb);
        File.WriteAllText(Song, Typed);   // the person saves: the same text as the copy got
        Assert.Empty(space.Refresh([Open(Typed, dirty: false)]).Updated);

        AssistantWorkspace again = AssistantWorkspace.Open(project, Work);
        File.WriteAllText(Song, Typed.Replace("block a", "block other", StringComparison.Ordinal));
        AssistantApplied done = again.Apply(again.Changes());
        Assert.Contains("changed in the project since", Assert.Single(done.Skipped), StringComparison.Ordinal);   // not "not saved are gone": it was saved
    }

    [Fact]
    public void A_change_whose_editor_was_closed_meanwhile_is_offered_when_the_file_is_opened_again()
    {
        AssistantWorkspace space = Copy(Open(Typed));
        Propose(space, AddReverb);
        AssistantEdit edit = Assert.Single(space.Apply(space.Changes(), [Open(Typed)]).Edits);   // and now the person closes the tab
        RecoveryDrafts drafts = new(Path.Combine(temp, "drafts"));
        Assert.Contains("A draft with the change was kept", AssistantTaking.KeepForLater(drafts, edit, Saved, DateTimeOffset.UnixEpoch), StringComparison.Ordinal);
        Assert.Equal(AddReverb(Typed), drafts.Load("song.amplet")?.Text);
    }

    [Fact]
    public void Several_files_are_taken_each_in_its_own_place()
    {
        File.WriteAllText(Path.Combine(project, "other.amplet"), "tempo 100\n");
        AssistantWorkspace space = Copy(Open(Typed));
        Propose(space, AddReverb);
        Propose(space, t => t + "block x\n", "other.amplet");
        File.WriteAllText(Path.Combine(space.CopyRoot, "added.amplet"), "tempo 1\n");
        AssistantApplied done = space.Apply(space.Changes(), [Open(Typed)]);
        Assert.Equal(["added.amplet", "other.amplet"], done.Written);
        Assert.Equal("song.amplet", Assert.Single(done.Edits).Path);
    }

    [Fact]
    public void A_conversation_that_is_opened_again_still_knows_what_it_was_given()
    {
        AssistantWorkspace made = Copy(Open(Typed));
        Propose(made, AddReverb);
        AssistantWorkspace space = AssistantWorkspace.Open(project, Work);
        Assert.Equal((1, 0), space.Changes().Select(c => (c.Added, c.Removed)).Single());
        Assert.Equal(AddReverb(Typed), Assert.Single(space.Apply(space.Changes(), [Open(Typed)]).Edits).Text);
        space.Delete();
        Assert.Empty(Directory.EnumerateFileSystemEntries(Path.Combine(temp, "work")));   // the copy, its baseline and the texts it was given
    }

    [Fact]
    public async Task A_conflict_is_asked_and_the_answer_counts_only_for_the_text_that_was_shown()
    {
        AssistantWorkspace space = Copy(Open(Saved, dirty: false));
        Propose(space, t => t.Replace("tempo 120", "tempo 140", StringComparison.Ordinal));
        Holder backend = new(space);
        string now = Typed;
        List<AssistantConflict> asked = [];

        AssistantAccepted kept = await AssistantTaking.AcceptAsync(backend, "t", space.Changes(), () => [Open(now)], c => { asked.Add(c); return false; });
        Assert.Equal((0, 1, 1), (kept.Count, kept.Conflicts.Count, asked.Count));

        // typed again while the question was open: the yes was for another text
        AssistantAccepted moved = await AssistantTaking.AcceptAsync(
            backend, "t", space.Changes(), () => [Open(now)], _ => { now = now.Replace("tempo 90", "tempo 91", StringComparison.Ordinal); return true; });
        Assert.Equal((0, 1), (moved.Count, moved.Conflicts.Count));

        AssistantAccepted taken = await AssistantTaking.AcceptAsync(backend, "t", space.Changes(), () => [Open(now)], _ => true);
        Assert.Contains("tempo 140", Assert.Single(taken.Edits).Text, StringComparison.Ordinal);
        Assert.Empty(taken.Conflicts);
        Assert.Equal(Saved, File.ReadAllText(Song));
    }

    [Fact]
    public void An_edit_lands_on_top_of_what_was_typed_after_it_was_made_and_a_live_change_goes_back_the_same_way()
    {
        AssistantEdit edit = new("song.amplet", Saved, AddReverb(Saved));
        Assert.Equal(AddReverb(Typed), AssistantTaking.Into(edit, Typed));
        Assert.Null(AssistantTaking.Into(edit, Saved.Replace("block c\n", "block d\n", StringComparison.Ordinal)));

        LiveChange change = LiveChange.Capture(project, ["song.amplet"]);
        change.Taken(new AssistantAccepted([], "done") { Edits = [edit] });
        Assert.Equal(1, change.Count);
        Assert.Equal(Typed, AssistantTaking.Into(Assert.Single(change.Back()), AddReverb(Typed)));   // only Koda's part goes
    }

    [Fact]
    public async Task Codex_gets_the_unsaved_text_and_the_accept_gives_it_back_to_the_editor()
    {
        string fake = Path.Combine(temp, "fake-codex.js");
        File.WriteAllText(fake, AssistantTests.FakeCodex);
        await using CodexAssistantBackend backend = new(project, Path.Combine(temp, "codex"), fake);
        AssistantTask task = await backend.StartAsync(new AssistantRequest("Add a comment", "song.amplet", Editors: [Open(Typed)]), CancellationToken.None);
        DateTime end = DateTime.UtcNow.AddSeconds(30);
        while (task.Active && DateTime.UtcNow < end)
        {
            await Task.Delay(50);
            task = await backend.GetAsync(task.Id, 0, CancellationToken.None);
        }

        Assert.StartsWith(Typed, Assert.Single(task.Changes).Text, StringComparison.Ordinal);
        AssistantAccepted done = await backend.AcceptAsync(task.Id, task.Changes, CancellationToken.None, [Open(Typed)]);
        Assert.StartsWith(Typed, Assert.Single(done.Edits).Text, StringComparison.Ordinal);
        Assert.Contains("Not saved yet: song.amplet", done.Message, StringComparison.Ordinal);
        Assert.Equal(Saved, File.ReadAllText(Song));
    }

    [Fact]
    public async Task Claude_gets_the_unsaved_text_too()
    {
        TaskCompletionSource<string> heard = new(TaskCreationOptions.RunContinuationsAsynchronously);
        BlockingCollection<string?> says = [];
        ClaudeProcess Start(IReadOnlyList<string> args, string cwd) => new(
            new ClaudeAssistantTests.Writer(line => heard.TrySetResult(line + File.ReadAllText(Path.Combine(cwd, "project", "song.amplet")))),
            new ClaudeAssistantTests.Reader(says),
            () => says.TryAdd(null));
        await using ClaudeAssistantBackend backend = new(project, Path.Combine(temp, "claude"), () => new ClaudeOptions("sonnet", Accepted: true), start: Start);
        await backend.StartAsync(new AssistantRequest("Look", "song.amplet", Editors: [Open(Typed)]), CancellationToken.None);
        string first = await heard.Task.WaitAsync(TimeSpan.FromSeconds(30));
        Assert.Contains("tempo 90", first, StringComparison.Ordinal);
        Assert.Contains("not saved yet: song.amplet", first, StringComparison.Ordinal);
    }

    // a backend with one copy
    private sealed class Holder(AssistantWorkspace space) : IAssistantBackend
    {
        public string Id => "holder";

        public string Title => "Holder";

        public Task<AssistantStatus> StatusAsync(CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<AssistantTask> StartAsync(AssistantRequest request, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<AssistantTask> GetAsync(string id, long since, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<AssistantTask> MessageAsync(
            string id, string text, CancellationToken cancellationToken, IReadOnlyList<AssistantEditor>? editors = null, AssistantSaid? said = null) => throw new NotSupportedException();

        public Task<AssistantTask> AnswerAsync(string id, string approval, string decision, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<AssistantTask> StopAsync(string id, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<AssistantTask> RejectAsync(string id, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<AssistantAccepted> AcceptAsync(
            string id, IReadOnlyList<AssistantChange> shown, CancellationToken cancellationToken, IReadOnlyList<AssistantEditor>? editors = null) =>
            Task.FromResult(AssistantAccepted.From(space.Apply(shown, editors), space.Changes().Count));
    }
}
