using Ample.Core.Abstractions;
using Ample.Serendipity;
using Ample.Storage.History;

namespace Ample.Core.Tests.Serendipity;

/// <summary>The steps around the acts of the history: what is asked, what is saved or left behind, in which order, and what is said. Every step is written down.</summary>
public sealed class HistoryFlowsTests
{
    private readonly List<string> log = [];
    private readonly Store store;
    private readonly Desk desk;
    private readonly HistoryFlows flows;

    public HistoryFlowsTests()
    {
        store = new Store(log);
        desk = new Desk(log);
        flows = new HistoryFlows(store, desk);
    }

    [Fact]
    public async Task Going_to_a_branch_replaces_the_files_and_shows_them()
    {
        await flows.GoToLineAsync("mix");
        Assert.Equal(["busy", "files will change", "go mix", "reload", "free", "say On mix."], log);
    }

    [Fact]
    public async Task Cancel_leaves_everything_as_it_was()
    {
        desk.Open.Add("song.amplet");
        desk.UnsavedAnswer = UnsavedAnswer.Cancel;
        await flows.GoToLineAsync("mix");
        Assert.Equal(["ask unsaved"], log);
        Assert.Contains("1 file has changes that are not saved: song.amplet. Going to another branch leaves them behind.", desk.Questions);
    }

    [Fact]
    public async Task Discarded_work_is_left_behind_and_a_draft_goes_only_after_the_files_are_replaced()
    {
        desk.Open.Add("song.amplet");
        desk.Drafts.Add(Draft("closed.amplet"));
        desk.UnsavedAnswer = UnsavedAnswer.Discard;
        await flows.GoToLineAsync("mix");
        Assert.Equal(["ask unsaved", "busy", "files will change", "revert open", "go mix", "discard closed.amplet", "reload", "free", "say On mix."], log);
    }

    [Fact]
    public async Task A_switch_that_fails_keeps_the_drafts_and_shows_what_is_on_the_disk()
    {
        desk.Drafts.Add(Draft("closed.amplet"));
        desk.UnsavedAnswer = UnsavedAnswer.Discard;
        store.Fails = new IOException("the disk is full");
        await flows.GoToLineAsync("mix");
        Assert.Equal(["ask unsaved", "busy", "files will change", "revert open", "go mix", "reload", "free", "PROBLEM the disk is full"], log);
        Assert.Single(desk.Drafts);
        store.Fails = null;
        log.Clear();
        desk.Drafts.Clear();
        await flows.GoToLineAsync("mix");
        Assert.Contains("go mix", log);   // the failure did not lock the acts
    }

    [Fact]
    public async Task A_failure_nobody_expected_goes_on_and_does_not_lock_the_acts()
    {
        store.Fails = new NotSupportedException("a bug");
        await Assert.ThrowsAsync<NotSupportedException>(() => flows.GoToLineAsync("mix"));
        Assert.Contains("free", log);   // the window is not left greyed out
        store.Fails = null;
        log.Clear();
        await flows.GoToLineAsync("mix");
        Assert.Contains("say On mix.", log);
    }

    [Fact]
    public async Task Save_first_writes_the_drafts_and_the_open_files_before_the_switch()
    {
        desk.Open.Add("song.amplet");
        desk.Drafts.Add(Draft("closed.amplet"));
        desk.UnsavedAnswer = UnsavedAnswer.Save;
        await flows.GoToLineAsync("mix");
        Assert.Equal(["ask unsaved", "write closed.amplet", "save open", "busy", "files will change", "go mix", "reload", "free", "say On mix."], log);
    }

    [Fact]
    public async Task A_save_that_leaves_something_behind_stops_the_switch()
    {
        desk.Open.Add("song.amplet");
        desk.SaveWorks = false;
        desk.UnsavedAnswer = UnsavedAnswer.Save;
        await flows.GoToLineAsync("mix");
        Assert.DoesNotContain("go mix", log);
        Assert.Equal("PROBLEM 1 file has changes that are not saved: song.amplet. Nothing was switched.", log[^1]);
    }

    [Theory]
    [InlineData(DraftAnswer.Cancel, "")]
    [InlineData(DraftAnswer.Open, "open one.amplet")]
    public async Task A_draft_that_differs_from_a_changed_file_is_asked_about_before_anything_is_written(DraftAnswer answer, string then)
    {
        desk.Drafts.Add(Draft("free.amplet"));
        desk.Drafts.Add(Draft("one.amplet"));
        desk.Conflicts.Add("one.amplet");
        desk.UnsavedAnswer = UnsavedAnswer.Save;
        desk.DraftAnswer = answer;
        await flows.GoToLineAsync("mix");
        Assert.Equal(((string[])["ask unsaved", "ask draft one.amplet", then]).Where(s => s.Length > 0), log);
    }

    [Theory]
    [InlineData(DraftAnswer.UseDraft, "write one.amplet")]
    [InlineData(DraftAnswer.UseFile, "discard one.amplet")]
    public async Task The_answer_about_a_draft_decides_which_text_stays(DraftAnswer answer, string then)
    {
        desk.Drafts.Add(Draft("one.amplet"));
        desk.Conflicts.Add("one.amplet");
        desk.UnsavedAnswer = UnsavedAnswer.Save;
        desk.DraftAnswer = answer;
        await flows.GoToLineAsync("mix");
        Assert.Contains(then, log);
        Assert.Contains("go mix", log);
    }

    [Fact]
    public async Task Tabs_of_files_that_are_not_on_the_branch_are_named()
    {
        desk.Closes.Add("extra.amplet");
        await flows.GoToLineAsync("mix");
        Assert.Equal("say On mix. Not on this branch, so its tab was closed: extra.amplet.", log[^1]);
    }

    [Fact]
    public async Task Go_here_on_the_revision_of_the_current_branch_does_nothing()
    {
        await flows.GoToNodeAsync("g2");
        Assert.Equal(["say You are on garage already, at this revision."], log);
    }

    [Fact]
    public async Task Go_here_goes_to_the_one_branch_that_ends_there_or_asks_which()
    {
        await flows.GoToNodeAsync("s1");
        Assert.Contains("go studio", log);
        log.Clear();
        desk.Branch = "b";
        await flows.GoToNodeAsync("ab");
        Assert.Equal("ask branch a,b", log[0]);
        Assert.Contains("go b", log);
        log.Clear();
        desk.Branch = null;
        await flows.GoToNodeAsync("ab");
        Assert.Equal(["ask branch a,b"], log);
    }

    [Fact]
    public async Task Go_here_where_no_open_branch_ends_makes_one_and_goes_there()
    {
        await flows.GoToNodeAsync("g1");   // the dropped branch that ends there does not count
        Assert.Equal(
            ["ask fork garage-6", "fork new g1", "busy", "files will change", "go new", "reload", "free", "say On new.", "say A new branch was made here and you are on it."], log);
    }

    [Fact]
    public async Task A_branch_alone_leaves_the_open_work_alone()
    {
        desk.Open.Add("song.amplet");
        Assert.True(await flows.ForkFromAsync("g1", false));
        Assert.Equal(["ask fork garage-6", "fork new g1", "say The new branch was made. You are still where you were."], log);
    }

    [Fact]
    public async Task Cancelling_the_unsaved_question_makes_no_branch()
    {
        desk.Open.Add("song.amplet");
        desk.UnsavedAnswer = UnsavedAnswer.Cancel;
        Assert.False(await flows.ForkFromAsync("g1", true));
        Assert.Equal(["ask fork garage-6", "ask unsaved"], log);
        log.Clear();
        desk.ForkName = null;
        Assert.False(await flows.ForkFromAsync("g1", false));
        Assert.Equal(["ask fork garage-6"], log);
    }

    [Fact]
    public async Task A_checkpoint_of_all_work_keeps_the_disk_first_and_saves_then()
    {
        desk.Open.Add("song.amplet");
        desk.Drafts.Add(Draft("closed.amplet"));
        desk.Checkpoint = new CheckpointChoice(" chorus ", true, true);
        await flows.CheckpointAsync();
        Assert.Equal(
            ["ask checkpoint garage", "checkpoint chorus (before saving)", "write closed.amplet", "save open", "checkpoint chorus", "say Checkpoint taken."], log);
    }

    [Fact]
    public async Task A_checkpoint_of_the_saved_files_saves_nothing()
    {
        desk.Open.Add("song.amplet");
        desk.Checkpoint = new CheckpointChoice(string.Empty, false, false);
        await flows.CheckpointAsync();
        Assert.Equal(["ask checkpoint garage", "checkpoint checkpoint", "say Checkpoint of the saved files taken. Unsaved changes were not included."], log);
    }

    [Fact]
    public async Task A_checkpoint_stops_when_a_draft_is_not_decided_or_a_file_is_not_saved()
    {
        desk.Drafts.Add(Draft("one.amplet"));
        desk.Conflicts.Add("one.amplet");
        desk.DraftAnswer = DraftAnswer.Cancel;
        desk.Checkpoint = new CheckpointChoice("x", true, true);
        await flows.CheckpointAsync();
        Assert.Equal(["ask checkpoint garage", "ask draft one.amplet"], log);   // not even the checkpoint of the disk

        log.Clear();
        desk.Drafts.Clear();
        desk.Open.Add("song.amplet");
        desk.SaveWorks = false;
        desk.Checkpoint = new CheckpointChoice("x", true, false);
        await flows.CheckpointAsync();
        Assert.Equal(["ask checkpoint garage", "save open", "PROBLEM 1 file has changes that are not saved: song.amplet. No checkpoint was made."], log);
    }

    [Fact]
    public async Task When_nothing_changed_a_typed_name_can_go_on_the_newest_revision_as_a_tag()
    {
        store.CheckpointMakes = false;
        desk.Checkpoint = new CheckpointChoice("v1", false, false);
        await flows.CheckpointAsync();
        Assert.Equal(["ask checkpoint garage", "checkpoint v1", "ask tag instead v1", "tag v1 g2 (named checkpoint)", "say Tagged the newest revision as v1."], log);
        log.Clear();
        desk.Checkpoint = new CheckpointChoice(" ", false, false);
        await flows.CheckpointAsync();
        Assert.Equal("say Nothing changed since the last checkpoint: it already holds these files.", log[^1]);
        Assert.DoesNotContain(log, l => l.StartsWith("ask tag", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_tag_goes_on_the_revision_that_was_clicked()
    {
        await flows.TagAsync("g1");
        Assert.Equal(["ask tag g1 \"first\"", "tag v2 g1 (why not)", "say Tagged v2."], log);
    }

    [Fact]
    public async Task A_promote_from_another_branch_leaves_the_working_files_alone()
    {
        desk.Open.Add("song.amplet");
        await flows.PromoteAsync();
        Assert.Equal(["ask promote g2", "busy", "promote g2", "free", "say studio is now what garage was."], log);
        Assert.Equal(["song.amplet"], desk.Promoted!.Unsaved);
        log.Clear();
        desk.Promote = false;
        await flows.PromoteAsync();
        Assert.Equal(["ask promote g2"], log);
    }

    [Fact]
    public async Task A_promote_of_the_same_files_asks_nothing_and_makes_nothing()
    {
        store.Changes = [];
        await flows.PromoteAsync();
        Assert.Equal(["say garage and studio hold the same files already."], log);
    }

    [Fact]
    public async Task A_tag_or_a_branch_from_here_starts_at_the_newest_revision_of_the_open_branch()
    {
        await flows.TagHereAsync();
        Assert.Equal(["ask tag g2 \"second\"", "tag v2 g2 (why not)", "say Tagged v2."], log);
        log.Clear();
        store.Current = "studio";   // the branch is read when it is asked for, not remembered
        Assert.True(await flows.ForkHereAsync());
        Assert.Contains("fork new s1", log);
        log.Clear();
        store.Current = "nowhere";
        await flows.TagHereAsync();
        Assert.Equal(["say There is no history yet: make a checkpoint first."], log);
    }

    [Fact]
    public async Task A_promote_on_studio_deals_with_unsaved_work_and_shows_the_new_files()
    {
        store.Current = "studio";
        desk.Open.Add("song.amplet");
        desk.UnsavedAnswer = UnsavedAnswer.Discard;
        await flows.PromoteAsync();
        Assert.Equal(
            ["ask promote g2", "ask unsaved", "busy", "files will change", "revert open", "promote g2", "reload", "free", "say studio is now what garage was."], log);
        log.Clear();
        desk.Open.Add("song.amplet");
        desk.UnsavedAnswer = UnsavedAnswer.Cancel;
        await flows.PromoteAsync();
        Assert.Equal(["ask promote g2", "ask unsaved"], log);
    }

    [Fact]
    public async Task The_dangerous_acts_go_through_the_one_dialog()
    {
        await flows.DropLineAsync("a");
        await flows.RemoveTagAsync("v1");
        await flows.MoveTagAsync("v1");
        await flows.CleanupAsync();
        Assert.Equal([DangerRequest.DropLine("a"), DangerRequest.RemoveTag("v1"), DangerRequest.MoveTag("v1", "s1"), DangerRequest.Cleanup()], desk.Dangers);
        Assert.Equal(4, log.Count(l => l.StartsWith("say ", StringComparison.Ordinal)));
        log.Clear();
        desk.Accepts = false;
        await flows.DropLineAsync("a");
        Assert.DoesNotContain(log, l => l.StartsWith("say ", StringComparison.Ordinal));   // nothing was done, so nothing is claimed
        await flows.MoveTagAsync("not there");
        Assert.StartsWith("PROBLEM", log[^1], StringComparison.Ordinal);
    }

    [Fact]
    public async Task Bringing_back_says_where_it_was_asked()
    {
        await flows.BringBackAsync("old");
        Assert.Equal(["busy", "restore old (brought back in the Branches tab)", "free", "say old is back."], log);
    }

    [Fact]
    public async Task While_an_older_state_is_shown_every_act_that_writes_is_refused_and_going_somewhere_leaves_it()
    {
        desk.LookOnly = true;
        Func<Task>[] acts =
        [
            flows.CheckpointAsync, () => flows.ForkFromAsync("g1", false), () => flows.TagAsync("g1"), () => flows.MoveTagAsync("v1"), () => flows.RemoveTagAsync("v1"),
            flows.PromoteAsync, () => flows.DropLineAsync("a"), () => flows.BringBackAsync("old"), flows.CleanupAsync,
            () => flows.RestoreBackupAsync(_ => throw new InvalidOperationException("it ran")),
        ];
        foreach (Func<Task> act in acts)
        {
            log.Clear();
            await act();
            Assert.Equal("PROBLEM You are looking at an older state, read-only. Go back to the working files first.", Assert.Single(log));
        }

        log.Clear();
        await flows.GoToLineAsync("mix");
        Assert.Equal("leave look only", log[0]);
        Assert.Contains("go mix", log);
    }

    [Fact]
    public async Task One_step_at_a_time()
    {
        TaskCompletionSource gate = new();
        store.Wait = gate.Task;
        Task first = flows.GoToLineAsync("mix");
        await flows.GoToLineAsync("studio");
        Assert.Equal("PROBLEM Another step in the history is still going on.", log[^1]);
        gate.SetResult();
        await first;
        Assert.DoesNotContain("go studio", log);
        await flows.GoToLineAsync("studio");
        Assert.Contains("go studio", log);
    }

    [Fact]
    public async Task A_question_answered_after_the_project_was_switched_does_nothing()
    {
        desk.Open.Add("song.amplet");
        desk.UnsavedAnswer = UnsavedAnswer.Discard;
        desk.OnAsk = () => desk.Current = false;
        await flows.GoToLineAsync("mix");
        await flows.PromoteAsync();
        await flows.TagAsync("g1");
        await flows.CheckpointAsync();
        await flows.ForkFromAsync("g1", false);
        Assert.DoesNotContain(log, l => l.StartsWith("go ", StringComparison.Ordinal) || l.StartsWith("promote", StringComparison.Ordinal));
        Assert.DoesNotContain(log, l => l.StartsWith("tag ", StringComparison.Ordinal) || l.StartsWith("checkpoint", StringComparison.Ordinal) || l.StartsWith("fork", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_restored_backup_deals_with_unsaved_work_and_loads_the_open_files()
    {
        desk.Open.Add("song.amplet");
        desk.Drafts.Add(Draft("closed.amplet"));
        desk.UnsavedAnswer = UnsavedAnswer.Discard;
        await flows.RestoreBackupAsync(before =>
        {
            log.Add("dialog");
            before();
            log.Add("restore");
            return Task.FromResult(true);
        });
        Assert.Equal(
            ["ask unsaved", "dialog", "files will change", "revert open", "restore", "discard closed.amplet", "reload", "say The backup was restored into this project."], log);
        log.Clear();
        desk.Drafts.Add(Draft("closed.amplet"));
        await flows.RestoreBackupAsync(_ => Task.FromResult(false));
        Assert.Equal(["ask unsaved"], log);   // the dialog was cancelled: nothing was touched
    }

    private static RecoveryDraft Draft(string path) => new(path, ReduxPatch.Hash("0"), "draft", DateTimeOffset.UnixEpoch);

    private sealed class Store(List<string> log) : IHistoryStore
    {
        public string Current { get; set; } = "garage";

        public bool CheckpointMakes { get; set; } = true;

        public Exception? Fails { get; set; }

        public Task Wait { get; set; } = Task.CompletedTask;

        public Task<HistorySnapshot> ReadHistoryAsync(CancellationToken cancellationToken = default)
        {
            LineInfo[] lines = [new("studio", "studio", "s1", false), new("garage", "work", "g2", false), new("a", "work", "ab", false), new("b", "work", "ab", false), new("old", "work", "g1", true)];
            NodeInfo[] nodes = [.. new[] { ("s1", "start"), ("g1", "first"), ("g2", "second"), ("ab", "both") }.Select(n =>
                new NodeInfo(n.Item1, null, "checkpoint", n.Item2, DateTimeOffset.UnixEpoch, new Dictionary<string, string>(), false, null))];
            return Task.FromResult(new HistorySnapshot(Current, false, lines, [new HistoryTag("v1", "g2", "x")], nodes));
        }

        public Task<bool> CheckpointAsync(string message, CancellationToken cancellationToken = default)
        {
            log.Add("checkpoint " + message);
            return Task.FromResult(CheckpointMakes);
        }

        public Task<LineInfo> ForkAsync(string name, string? from, CancellationToken cancellationToken = default)
        {
            log.Add($"fork {name} {from}");
            return Task.FromResult(new LineInfo(name, "work", from!, false));
        }

        public async Task GoAsync(string line, CancellationToken cancellationToken = default)
        {
            log.Add("go " + line);
            await Wait;
            if (Fails is not null) throw Fails;
        }

        public Task TagAsync(string name, string reference, string reason, CancellationToken cancellationToken = default) => Done($"tag {name} {reference} ({reason})");

        public Task<PromotePreview> PreviewPromoteAsync(CancellationToken cancellationToken = default) => Task.FromResult(new PromotePreview("g2", Current, false, Changes));

        public IReadOnlyList<FileChange> Changes { get; set; } = [new("song.amplet", "changed")];

        public Task<NodeInfo> PromoteAsync(string expectedHead, CancellationToken cancellationToken = default)
        {
            log.Add("promote " + expectedHead);
            return Task.FromResult(new NodeInfo("n", null, "promote", "p", DateTimeOffset.UnixEpoch, new Dictionary<string, string>(), false, null));
        }

        public Task RestoreLineAsync(string line, string reason, CancellationToken cancellationToken = default) => Done($"restore {line} ({reason})");

        public Task<DangerPlan> PlanDangerAsync(DangerRequest request, CancellationToken cancellationToken = default) => throw new InvalidOperationException("the window asks for it");

        public Task RunDangerAsync(DangerRequest request, DangerPlan shown, string typed, string reason, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("the window runs it");

        private Task Done(string what)
        {
            log.Add(what);
            return Task.CompletedTask;
        }
    }

    private sealed class Desk(List<string> log) : IHistoryDesk
    {
        public List<string> Open { get; } = [];

        public List<RecoveryDraft> Drafts { get; } = [];

        public HashSet<string> Conflicts { get; } = [];

        public List<string> Closes { get; } = [];

        public List<string> Questions { get; } = [];

        public List<DangerRequest> Dangers { get; } = [];

        public UnsavedAnswer UnsavedAnswer { get; set; }

        public DraftAnswer DraftAnswer { get; set; }

        public CheckpointChoice? Checkpoint { get; set; } = new(string.Empty, true, false);

        public string? Branch { get; set; }

        public string? ForkName { get; set; } = "new";

        public bool Promote { get; set; } = true;

        public bool Accepts { get; set; } = true;

        public bool SaveWorks { get; set; } = true;

        public Action? OnAsk { get; set; }

        public bool LookOnly { get; set; }

        public bool Current { get; set; } = true;

        public void LeaveLookOnly()
        {
            LookOnly = false;
            log.Add("leave look only");
        }

        public void Say(string text, bool problem = false) => log.Add((problem ? "PROBLEM " : "say ") + text);

        public IDisposable Busy(string text)
        {
            log.Add("busy");
            return new Free(log);
        }

        public IReadOnlyList<UnsavedItem> Unsaved() =>
            [.. Open.Select(p => new UnsavedItem(p)), .. Drafts.Select(d => new UnsavedItem(d.Path, d, Conflicts.Contains(d.Path)))];

        public Task<bool> SaveOpenAsync()
        {
            log.Add("save open");
            if (SaveWorks) Open.Clear();
            return Task.FromResult(SaveWorks);
        }

        public void RevertOpen()
        {
            log.Add("revert open");
            Open.Clear();
        }

        public Task WriteDraftAsync(RecoveryDraft draft)
        {
            log.Add("write " + draft.Path);
            Drafts.Remove(draft);
            return Task.CompletedTask;
        }

        public void DiscardDraft(RecoveryDraft draft)
        {
            log.Add("discard " + draft.Path);
            Drafts.Remove(draft);
        }

        public Task OpenAsync(string path)
        {
            log.Add("open " + path);
            return Task.CompletedTask;
        }

        public void FilesWillChange() => log.Add("files will change");

        public Task<IReadOnlyList<string>> ReloadAsync(string description)
        {
            log.Add("reload");
            return Task.FromResult<IReadOnlyList<string>>(Closes);
        }

        public UnsavedAnswer AskUnsaved(string message)
        {
            Questions.Add(message);
            return Ask("unsaved", UnsavedAnswer);
        }

        public DraftAnswer AskDraft(RecoveryDraft draft) => Ask("draft " + draft.Path, DraftAnswer);

        public CheckpointChoice? AskCheckpoint(string branch) => Ask("checkpoint " + branch, Checkpoint);

        public bool AskTagInstead(string name) => Ask("tag instead " + name, true);

        public string? AskBranch(IReadOnlyList<string> names) => Ask("branch " + string.Join(',', names), Branch);

        public string? AskFork(string suggested, IReadOnlyList<string> taken) => Ask("fork " + suggested, ForkName);

        public (string Name, string Reason)? AskTag(string revision, IReadOnlyList<string> taken) => Ask<(string, string)?>("tag " + revision, ("v2", " why not "));

        public string? AskTagTarget(HistoryTag tag, HistorySnapshot history) => Ask("tag target " + tag.Name, "s1");

        public bool AskPromote(PromotePreview preview)
        {
            Promoted = preview;
            return Ask("promote " + preview.Head, Promote);
        }

        public PromotePreview? Promoted { get; private set; }

        public Task<bool> DangerAsync(DangerRequest request)
        {
            Dangers.Add(request);
            return Task.FromResult(Accepts);
        }

        private T Ask<T>(string what, T answer)
        {
            log.Add("ask " + what);
            OnAsk?.Invoke();
            return answer;
        }

        private sealed class Free(List<string> log) : IDisposable
        {
            public void Dispose() => log.Add("free");
        }
    }
}
