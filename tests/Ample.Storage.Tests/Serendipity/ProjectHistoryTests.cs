using Ample.Audio.IO;
using Ample.Core.Abstractions;
using Ample.Serendipity;
using Ample.Storage.Backup;
using Ample.Storage.BlackBox;
using Ample.Storage.History;
using Ample.Storage.Projects;
using Ample.Storage.Takes;
using Ample.Testing;

namespace Ample.Core.Tests.Serendipity;

/// <summary>Every act of the history as Serendipity runs it: on a real project on the disk, through the journal, with a slot and a writer lock of its own.</summary>
public sealed class ProjectHistoryTests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("ample-acts-").FullName;
    private readonly PhysicalFileSystem fs = new();
    private readonly FakeClock clock = new(new DateTimeOffset(2026, 12, 22, 9, 0, 0, TimeSpan.Zero));
    private readonly SemaphoreSlim slot = new(1, 1);
    private readonly string root;
    private readonly ProjectHistory history;
    private string? backups;
    private int changed;

    public ProjectHistoryTests()
    {
        root = Path.Combine(folder, "proj");
        history = new ProjectHistory(fs, clock, root, LockAsync, () => backups);
        history.Changed += () => changed++;
    }

    public void Dispose()
    {
        slot.Dispose();
        Directory.Delete(folder, true);
    }

    [Fact]
    public async Task Reading_needs_no_writer()
    {
        await MakeAsync();
        HistorySnapshot first = await history.ReadHistoryAsync();
        Assert.Equal("garage", first.Current);
        Assert.False(first.Dirty);
        Assert.Equal(["garage", "studio"], first.Lines.Select(l => l.Name).Order());
        Assert.Single(first.Nodes);
        Write("song.amplet", "two");

        // another program holds the project: the reads go on, an act is refused
        long steps = (await JournalAsync()).Count;
        using (await ProjectStore.OpenAsync(fs, clock, root, readOnly: false))
        {
            HistorySnapshot again = await history.ReadHistoryAsync();
            Assert.True(again.Dirty);
            Assert.Equal("one", (await history.PeekAsync("studio"))["song.amplet"]);
            Assert.Empty(await history.DiffAsync("studio", "garage"));
            Assert.Equal(first.Nodes[0].NodeId, (await history.PreviewPromoteAsync("garage")).Head);
            await Assert.ThrowsAnyAsync<Exception>(() => history.CheckpointAsync("not now"));
        }

        Assert.Equal(steps, (await JournalAsync()).Count);   // a read leaves nothing behind
        Assert.Equal(0, changed);
    }

    [Fact]
    public async Task A_checkpoint_is_made_once_and_named()
    {
        await MakeAsync();
        await history.ReadHistoryAsync();
        Assert.False(await history.CheckpointAsync("nothing"));
        Write("song.amplet", "two");
        Assert.True(await history.CheckpointAsync("the chorus"));
        HistorySnapshot now = await history.ReadHistoryAsync();
        Assert.Equal("the chorus", now.Nodes[^1].Message);
        Assert.False(now.Dirty);
        FileChange change = Assert.Single(await history.DiffAsync("studio", "garage"));
        Assert.Equal("song.amplet", change.Path);
    }

    [Fact]
    public async Task A_branch_starts_at_the_revision_and_going_there_writes_its_files_and_keeps_what_was_on_the_disk()
    {
        await MakeAsync();
        string start = (await history.ReadHistoryAsync()).Nodes[0].NodeId;
        Write("song.amplet", "two");
        await history.CheckpointAsync("second");
        LineInfo made = await history.ForkAsync(" try ", start);
        Assert.Equal(("try", start), (made.Name, made.Head));
        Assert.Equal("two", Read("song.amplet"));   // a branch alone changes no file
        await Assert.ThrowsAsync<AmpleException>(() => history.ForkAsync("  ", start));
        await Assert.ThrowsAsync<AmpleException>(() => history.ForkAsync("try", start));

        Write("song.amplet", "three");
        Write("extra.amplet", "extra");
        await history.GoAsync("try");
        Assert.Equal("one", Read("song.amplet"));
        Assert.Null(Read("extra.amplet"));   // the branch does not hold it
        HistorySnapshot there = await history.ReadHistoryAsync();
        Assert.Equal("try", there.Current);
        await history.GoAsync("garage");
        Assert.Equal("three", Read("song.amplet"));   // it was checkpointed before the switch
        Assert.Equal("extra", Read("extra.amplet"));
        Assert.True(changed >= 4);
    }

    [Fact]
    public async Task A_promote_is_only_of_the_revision_that_was_shown()
    {
        await MakeAsync();
        await history.ReadHistoryAsync();
        Write("song.amplet", "two");
        await history.CheckpointAsync("second");
        PromotePreview shown = await history.PreviewPromoteAsync("garage");
        Assert.Equal("garage", shown.Current);
        Assert.Equal("song.amplet", Assert.Single(shown.Changes).Path);
        Write("song.amplet", "three");
        await history.CheckpointAsync("third");   // garage moved on after the preview

        AmpleException refused = await Assert.ThrowsAsync<AmpleException>(() => history.PromoteAsync("garage", shown.Head));
        Assert.Equal("AMP5244", refused.DiagnosticCode);
        Assert.Equal("one", (await history.PeekAsync("studio"))["song.amplet"]);
        await Assert.ThrowsAnyAsync<ArgumentException>(() => history.PromoteAsync("garage", string.Empty));

        await history.PromoteAsync("garage", (await history.PreviewPromoteAsync("garage")).Head);
        Assert.Equal("three", (await history.PeekAsync("studio"))["song.amplet"]);
        Assert.Empty((await history.PreviewPromoteAsync("garage")).Changes);
    }

    [Fact]
    public async Task Another_branch_than_garage_becomes_the_main_branch()
    {
        await MakeAsync();
        await history.ReadHistoryAsync();
        await history.ForkAsync("idea", null);
        await history.GoAsync("idea");
        Write("song.amplet", "idea");
        await history.CheckpointAsync("an idea");
        PromotePreview shown = await history.PreviewPromoteAsync("idea");
        Assert.Equal(("idea", "idea", "song.amplet"), (shown.Branch, shown.Current, Assert.Single(shown.Changes).Path));
        await history.PromoteAsync("idea", shown.Head);
        Assert.Equal("idea", (await history.PeekAsync("studio"))["song.amplet"]);
        Assert.Equal("one", (await history.PeekAsync("garage"))["song.amplet"]);
        // what the new main branch got from idea is now what garage does not have
        Assert.Equal(["Made idea the main branch"], (await history.PreviewPromoteAsync("garage")).OnlyOnStudio);
    }

    [Fact]
    public async Task The_first_checkpoint_is_never_of_some_files_only()
    {
        Assert.Equal("AMP5243", (await Assert.ThrowsAsync<AmpleException>(() => history.CheckpointAsync("half", ["song.amplet"]))).DiagnosticCode);
    }

    [Fact]
    public async Task A_dropped_branch_keeps_the_reason_in_the_history_and_in_Redux_and_comes_back()
    {
        await MakeAsync();
        await history.ReadHistoryAsync();
        await history.ForkAsync("try", null);
        DangerRequest drop = DangerRequest.DropLine("try");
        DangerPlan plan = await history.PlanDangerAsync(drop);
        Assert.Equal("drop try", plan.Acceptance);
        Assert.NotEmpty(plan.Impact);
        Assert.False(await ArchivedAsync("try"));   // a dry run changes nothing

        foreach ((string typed, string reason) in new[] { ("drop tr", "because"), ("DROP TRY", "because"), (" drop try", "because"), ("drop try", "  ") })
        {
            AmpleException refused = await Assert.ThrowsAsync<AmpleException>(() => history.RunDangerAsync(drop, plan, typed, reason));
            Assert.Equal("AMP5232", refused.DiagnosticCode);
        }

        Assert.False(await ArchivedAsync("try"));
        await history.RunDangerAsync(drop, plan, "drop try", "it went nowhere");
        Assert.True(await ArchivedAsync("try"));
        Assert.Equal("it went nowhere", (await TombstonesAsync()).Single(t => t.Kind == "line-dropped").Reason);
        JournalRecord step = (await JournalAsync()).Single(r => r is { Kind: "dangerous:history.line.drop", Phase: "tombstone" });
        Assert.Equal("studio", step.Actor);
        Assert.Contains("it went nowhere", step.PayloadJson);

        await history.RestoreLineAsync("try", "brought back in the Branches tab");
        Assert.False(await ArchivedAsync("try"));
        Assert.Equal("brought back in the Branches tab", (await TombstonesAsync()).Single(t => t.Kind == "line-restored").Reason);
    }

    [Fact]
    public async Task The_main_branch_and_the_open_one_cannot_be_dropped()
    {
        await MakeAsync();
        await history.ReadHistoryAsync();
        Assert.Equal("AMP5241", (await Assert.ThrowsAsync<AmpleException>(() => history.PlanDangerAsync(DangerRequest.DropLine("studio")))).DiagnosticCode);
        Assert.Equal("AMP5242", (await Assert.ThrowsAsync<AmpleException>(() => history.PlanDangerAsync(DangerRequest.DropLine("garage")))).DiagnosticCode);
    }

    [Fact]
    public async Task A_tag_is_made_moved_and_removed_and_each_change_keeps_its_reason()
    {
        await MakeAsync();
        string start = (await history.ReadHistoryAsync()).Nodes[0].NodeId;
        await history.TagAsync(" v1 ", start, "the first take");
        Assert.Equal(new HistoryTag("v1", start, "the first take"), Assert.Single((await history.ReadHistoryAsync()).Tags));
        await Assert.ThrowsAsync<AmpleException>(() => history.TagAsync("v1", start, string.Empty));
        await Assert.ThrowsAsync<AmpleException>(() => history.TagAsync(" ", start, string.Empty));

        Write("song.amplet", "two");
        await history.CheckpointAsync("second");
        string second = (await history.ReadHistoryAsync()).Nodes[^1].NodeId;
        DangerRequest move = DangerRequest.MoveTag("v1", second);
        DangerPlan plan = await history.PlanDangerAsync(move);
        Assert.Equal("move v1", plan.Acceptance);
        await history.RunDangerAsync(move, plan, "move v1", "this one is better");
        Assert.Equal(second, Assert.Single((await history.ReadHistoryAsync()).Tags).NodeId);

        DangerRequest remove = DangerRequest.RemoveTag("v1");
        DangerPlan gone = await history.PlanDangerAsync(remove);
        await history.RunDangerAsync(remove, gone, "remove v1", "not needed");
        HistorySnapshot after = await history.ReadHistoryAsync();
        Assert.Empty(after.Tags);
        Assert.Contains(after.Nodes, n => n.NodeId == second);
        Assert.Equal(["this one is better", "not needed"], (await TombstonesAsync()).Where(t => t.Kind == "tag-changed").Select(t => t.Reason));
    }

    [Fact]
    public async Task An_act_whose_plan_changed_since_it_was_shown_does_nothing_not_even_a_backup()
    {
        await MakeAsync();
        await history.ReadHistoryAsync();
        backups = Path.Combine(folder, "backups");
        BackupPolicy.SetAuto(root, backups, true);
        await history.ForkAsync("try", null);
        DangerRequest move = DangerRequest.DropLine("try");
        DangerPlan shown = await history.PlanDangerAsync(move);
        await history.GoAsync("try");
        Write("song.amplet", "more on try");
        await history.CheckpointAsync("more");
        await history.GoAsync("garage");   // the branch holds one revision more than was shown

        AmpleException refused = await Assert.ThrowsAsync<AmpleException>(() => history.RunDangerAsync(move, shown, "drop try", "because"));
        Assert.Equal("AMP5245", refused.DiagnosticCode);
        Assert.False(await ArchivedAsync("try"));
        Assert.False(Directory.Exists(backups));
        await Assert.ThrowsAsync<AmpleException>(async () => await history.RunDangerAsync(move, await history.PlanDangerAsync(move), "drop tri", "because"));
        Assert.False(Directory.Exists(backups));   // an acceptance that is not right makes none either
    }

    [Fact]
    public async Task The_automatic_backup_is_made_before_the_act_and_only_into_the_folder_the_person_chose()
    {
        await MakeAsync();
        await history.ReadHistoryAsync();
        await history.ForkAsync("a", null);
        await history.ForkAsync("b", null);
        string mine = Path.Combine(folder, "mine"), theirs = Path.Combine(folder, "theirs");
        BackupPolicy.SetAuto(root, theirs, true);   // the note is a file of the project: it can name any folder

        await DropAsync("a");
        Assert.False(Directory.Exists(theirs));
        backups = mine;
        await DropAsync("a", back: true);
        Assert.False(Directory.Exists(mine));   // the note does not name this folder, so nothing was asked for it

        BackupPolicy.SetAuto(root, mine, true);
        await DropAsync("b");
        BackupManifest made = Assert.Single(new BackupStore(mine, clock).List());
        Assert.Equal(made.Id, BackupPolicy.Read(root, clock)!.Id);
        string restored = Path.Combine(folder, "restored");
        new BackupStore(mine, clock).RestoreToFolder(made.Id, restored);
        HistoryService before = HistoryService.OpenForReading(fs, clock, restored)!;
        Assert.False(before.LineOf("b").Archived);   // the backup is from before the act
    }

    [Fact]
    public async Task The_cleanup_takes_the_content_of_a_dropped_branch_and_bringing_it_back_works()
    {
        await MakeAsync();
        await history.ReadHistoryAsync();
        await history.ForkAsync("try", null);
        await history.GoAsync("try");
        Write("song.amplet", "only on try");
        await history.CheckpointAsync("try it");
        await history.GoAsync("garage");
        await DropAsync("try");
        DangerRequest cleanup = DangerRequest.Cleanup();
        DangerPlan plan = await history.PlanDangerAsync(cleanup);
        Assert.Contains(plan.Impact, l => l.Contains("try", StringComparison.Ordinal));
        await history.RunDangerAsync(cleanup, plan, "cleanup", "make room");
        Assert.Contains(await TombstonesAsync(), t => t is { Kind: "cleanup", Reason: "make room" });
        await history.RestoreLineAsync("try", "again");
        await history.GoAsync("try");
        Assert.Equal("only on try", Read("song.amplet"));
    }

    [Fact]
    public async Task Pruning_with_an_automatic_backup_removes_what_was_shown()
    {
        await MakeAsync();
        await history.ReadHistoryAsync();
        string target = Path.Combine(folder, "backups");
        BackupStore store = new(target, clock);
        List<string> ids = [];
        for (int i = 0; i < 3; i++)
        {
            Write("song.amplet", "text " + i);
            ids.Add(store.Create(root, Guid.NewGuid(), "p").Id);
            clock.Advance(TimeSpan.FromMinutes(1));
        }

        BackupPolicy.SetAuto(root, target, true);
        PruneRules rules = new(1, 0);
        CommandContext context = new(fs, root, clock);
        DangerPlan shown = await ProjectHistory.DryRunAsync(new PruneBackupsAct(store, rules), context, CancellationToken.None);
        Assert.Equal("prune 2 backups", shown.Acceptance);
        await history.RunActAsync(new PruneBackupsAct(store, rules), true, shown, "prune 2 backups", "too many", target, CancellationToken.None);
        string[] left = [.. store.List().Select(b => b.Id)];
        Assert.Equal(2, left.Length);   // the one that stays by the plan, and the automatic one
        Assert.Contains(ids[2], left);
        Assert.DoesNotContain(ids[0], left);
        Assert.DoesNotContain(ids[1], left);
    }

    [Fact]
    public async Task One_act_at_a_time_and_the_slot_is_free_after_a_failure()
    {
        await MakeAsync();
        await history.ReadHistoryAsync();
        await Assert.ThrowsAsync<AmpleException>(() => history.GoAsync("nowhere"));
        Assert.Equal(1, slot.CurrentCount);
        await slot.WaitAsync();
        Task<HistorySnapshot> waiting = history.ReadHistoryAsync();
        Assert.False(waiting.IsCompleted);
        slot.Release();
        Assert.Equal("garage", (await waiting).Current);
        Assert.Equal(0, changed);   // nothing changed: the views are not told to read again
    }

    private async Task<IDisposable> LockAsync(CancellationToken cancellationToken)
    {
        await slot.WaitAsync(cancellationToken);
        return new Free(slot);
    }

    private async Task MakeAsync()
    {
        using (await ProjectStore.CreateAsync(fs, clock, new GuidV7Generator(), root, "acts")) { }
        Write("song.amplet", "one");
        await history.SetUpAsync("first snapshot");
        changed = 0;
    }

    private async Task DropAsync(string line, bool back = false)
    {
        if (back) await history.RestoreLineAsync(line, "again");
        DangerRequest drop = DangerRequest.DropLine(line);
        await history.RunDangerAsync(drop, await history.PlanDangerAsync(drop), "drop " + line, "a test");
    }

    private async Task<bool> ArchivedAsync(string line) => (await history.ReadHistoryAsync()).Lines.Single(l => l.Name == line).Archived;

    private Task<IReadOnlyList<(string Kind, string Name, string Reason, string Detail)>> TombstonesAsync() =>
        Task.FromResult(HistoryService.OpenForReading(fs, clock, root)!.Tombstones());

    private async Task<IReadOnlyList<JournalRecord>> JournalAsync()
    {
        using Journal journal = await Journal.OpenAsync(fs, clock, root, "p");
        return await journal.ReadAllAsync();
    }

    private void Write(string path, string text) => File.WriteAllText(Path.Combine(root, path), text);

    private string? Read(string path) => File.Exists(Path.Combine(root, path)) ? File.ReadAllText(Path.Combine(root, path)) : null;

    private sealed class Free(SemaphoreSlim slot) : IDisposable
    {
        private int done;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref done, 1) == 0) slot.Release();
        }
    }
}
