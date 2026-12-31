using Ample.Audio.IO;
using Ample.Core.Abstractions;
using Ample.Storage.BlackBox;
using Ample.Storage.History;
using Ample.Storage.Projects;
using Ample.Testing;

namespace Ample.Core.Tests;

/// <summary>
/// A command of the history that looks first and writes later (go, restore, promote, merge) decides under the lock of the history, and looks again at the files
/// right before it replaces them. Each test lets another writer come exactly between the look and the write: another AMPLE that has the lock, or a save, which
/// takes no lock at all.
/// </summary>
public sealed class HistoryStaleDecisionTests
{
    // Another AMPLE has the lock of the history, and this flow is that other AMPLE: what it writes through `other` lands while `act` waits. The wait is over when
    // `act` has looked at the files (the commands looked before they asked for the lock), or after half a second (they ask for the lock first now).
    private static async Task WhileAnotherWritesAsync(HistoryRig r, HookedFileSystem fs, Func<Task> act, Func<HistoryService, Task> another)
    {
        HistoryService other = await r.ReopenAsync();
        using SemaphoreSlim looked = new(0);
        Task waiting;
        using (HistoryLock.TryTake(r.Root, 5000) ?? throw new InvalidOperationException("no lock"))
        {
            fs.BeforePeek = _ => looked.Release();
            using (ExecutionContext.SuppressFlow()) waiting = Task.Run(act);   // not a child of the flow that has the lock
            await looked.WaitAsync(500);
            fs.BeforePeek = null;
            // test-pattern-ok: the time the old code needed to go from its look to the lock; with the repair the command waits at the lock whatever this is
            await Task.Delay(50);
            Assert.False(waiting.IsCompleted, "the command did not wait for the lock");
            await another(other);
        }

        await waiting;
    }

    private static async Task<(HistoryRig Rig, HookedFileSystem Fs)> RigAsync()
    {
        HookedFileSystem? fs = null;
        HistoryRig r = await HistoryRig.CreateAsync(inner => fs = new HookedFileSystem(inner), ("song.amplet", "start"));
        await r.History.CheckpointAsync("start");
        return (r, fs!);
    }

    private static async Task<string> BranchAsync(HistoryRig r, string name, string text)
    {
        await r.History.ForkAsync(name);
        await r.History.GoAsync(name);
        r.Write("song.amplet", text);
        await r.History.CheckpointAsync("work on " + name);
        await r.History.GoAsync("garage");
        return r.History.LineOf(name).Head;
    }

    // Pins: go read the head of the branch, waited for the lock and then put the files of that head in place. A checkpoint that the branch got meanwhile was not in the
    // folder, the folder differed from the branch it was said to be on, and the next checkpoint took the newer work out again.
    [Fact]
    public async Task Going_to_a_branch_that_got_a_checkpoint_while_the_history_was_busy_opens_the_newest_one()
    {
        (HistoryRig r, HookedFileSystem fs) = await RigAsync();
        using HistoryRig rig = r;
        await BranchAsync(r, "idea", "idea 1");
        await BranchAsync(r, "newer", "idea 2");
        await WhileAnotherWritesAsync(r, fs, async () => await r.History.GoAsync("idea"), async other => await other.PromoteAsync("newer", "idea"));

        Assert.Equal("idea", r.History.CurrentLine);
        Assert.Equal("idea 2", r.Read("song.amplet"));
        Assert.False(await r.History.IsDirtyAsync(), "the folder is not what the branch holds");
    }

    // Pins: promote compared the head that was shown with the head of the branch before it had the lock, and then promoted the head it had read then.
    [Fact]
    public async Task A_promote_of_a_branch_that_got_a_checkpoint_while_the_history_was_busy_is_refused()
    {
        (HistoryRig r, HookedFileSystem fs) = await RigAsync();
        using HistoryRig rig = r;
        string shown = await BranchAsync(r, "idea", "idea 1");
        await BranchAsync(r, "newer", "idea 2");
        string head = r.History.LineOf("garage").Head;
        AmpleException? refused = null;
        await WhileAnotherWritesAsync(
            r,
            fs,
            async () => refused = await Record.ExceptionAsync(async () => await r.History.PromoteAsync("idea", "garage", shown)) as AmpleException,
            async other => await other.PromoteAsync("newer", "idea"));

        Assert.Equal("AMP5244", refused?.DiagnosticCode);
        Assert.Equal(head, r.History.LineOf("garage").Head);
        Assert.Equal("start", r.Read("song.amplet"));
    }

    // Pins: merge compared the branches and the folder with what was shown before it had the lock. Work that another AMPLE saved and kept meanwhile was replaced by a
    // result that was worked out without it, and the merge said it went well.
    [Fact]
    public async Task A_merge_into_a_branch_that_changed_while_the_history_was_busy_is_refused()
    {
        (HistoryRig r, HookedFileSystem fs) = await RigAsync();
        using HistoryRig rig = r;
        await BranchAsync(r, "idea", "idea 1");
        MergeSides sides = await r.History.ReadMergeAsync("idea");
        AmpleException? refused = null;
        await WhileAnotherWritesAsync(
            r,
            fs,
            async () => refused = await Record.ExceptionAsync(
                async () => await r.History.MergeAsync(sides, new Dictionary<string, string> { ["song.amplet"] = "merged" })) as AmpleException,
            async other =>
            {
                r.Write("song.amplet", "work of the other");
                await other.CheckpointAsync("of the other");
            });

        Assert.Equal("AMP5244", refused?.DiagnosticCode);
        Assert.Equal("work of the other", r.Read("song.amplet"));
        Assert.False(await r.History.IsDirtyAsync());
    }

    // Pins: a save takes no lock of the history. One that landed after the look for work that is in no checkpoint and before the files were replaced was written
    // over, and no checkpoint held it.
    [Theory]
    [InlineData("go")]
    [InlineData("restore")]
    [InlineData("promote")]
    public async Task A_save_that_lands_between_the_look_and_the_replacing_is_in_a_checkpoint(string command)
    {
        (HistoryRig r, HookedFileSystem fs) = await RigAsync();
        using HistoryRig rig = r;
        string idea = await BranchAsync(r, "idea", "idea 1");
        int reads = 0;
        fs.BeforeRead = path =>
        {
            if (Path.GetFileName(path) == "song.amplet" && Interlocked.Increment(ref reads) == 1) r.Write("song.amplet", "saved just now");
        };
        if (command == "go") await r.History.GoAsync("idea");
        else if (command == "restore") await r.History.RestoreRevisionAsync(idea);
        else await r.History.PromoteAsync("idea", "garage");
        fs.BeforeRead = null;

        Assert.Equal("idea 1", r.Read("song.amplet"));
        List<string?> kept = [];
        foreach (NodeInfo node in r.History.AllNodes()) kept.Add(await r.History.ReadFileAsync(node.NodeId, "song.amplet"));
        Assert.Contains("saved just now", kept);
        // the round that was given up says why in words a person can read, not in the name of a type
        JournalRecord failed = Assert.Single(await r.Journal.ReadAllAsync(), x => x.Phase == "failed");
        Assert.Contains("was saved at the moment", failed.Error, StringComparison.Ordinal);
    }

    // The result of a merge was worked out from the files that were shown: a save that lands after that makes the person look again, and stays in the folder.
    [Fact]
    public async Task A_save_that_lands_between_the_look_and_the_merge_refuses_the_merge_and_stays()
    {
        (HistoryRig r, HookedFileSystem fs) = await RigAsync();
        using HistoryRig rig = r;
        await BranchAsync(r, "idea", "idea 1");
        MergeSides sides = await r.History.ReadMergeAsync("idea");
        string head = r.History.LineOf("garage").Head;
        int reads = 0;
        fs.BeforeRead = path =>
        {
            // the first read is the comparison with what was shown, the second is the one of the files that are replaced
            if (Path.GetFileName(path) == "song.amplet" && Interlocked.Increment(ref reads) == 2) r.Write("song.amplet", "saved just now");
        };
        AmpleException refused = await Assert.ThrowsAsync<AmpleException>(
            async () => await r.History.MergeAsync(sides, new Dictionary<string, string> { ["song.amplet"] = "merged" }));
        fs.BeforeRead = null;

        Assert.Equal("AMP5244", refused.DiagnosticCode);
        Assert.Equal("saved just now", r.Read("song.amplet"));
        Assert.Equal(head, r.History.LineOf("garage").Head);
    }

    // Pins: a new branch read where it starts before it had the lock: a checkpoint that its source got meanwhile was not on the new branch.
    [Fact]
    public async Task A_new_branch_from_a_branch_that_got_a_checkpoint_while_the_history_was_busy_starts_at_the_newest_one()
    {
        (HistoryRig r, HookedFileSystem fs) = await RigAsync();
        using HistoryRig rig = r;
        await BranchAsync(r, "idea", "idea 1");
        string newest = await BranchAsync(r, "newer", "idea 2");
        await WhileAnotherWritesAsync(r, fs, async () => await r.History.ForkAsync("copy", "idea"), async other => await other.PromoteAsync("newer", "idea"));

        Assert.Equal(r.History.LineOf("idea").Head, r.History.LineOf("copy").Head);
        Assert.Equal("idea 2", await r.History.ReadFileAsync("copy", "song.amplet"));
        Assert.NotEqual(newest, string.Empty);
    }

    // Pins: two that make a branch or a tag of one name both saw that the name was free; the second got an error of the database and not the one that says the name is taken.
    [Theory]
    [InlineData("branch", "AMP5241")]
    [InlineData("tag", "AMP5240")]
    public async Task A_name_that_was_taken_while_the_history_was_busy_is_refused_with_its_own_message(string what, string code)
    {
        (HistoryRig r, HookedFileSystem fs) = await RigAsync();
        using HistoryRig rig = r;
        Exception? refused = null;
        await WhileAnotherWritesAsync(
            r,
            fs,
            async () => refused = await Record.ExceptionAsync(async () =>
            {
                if (what == "branch") await r.History.ForkAsync("same");
                else await r.History.TagAsync("same", "garage", "mine");
            }),
            async other =>
            {
                if (what == "branch") await other.ForkAsync("same");
                else await other.TagAsync("same", "garage", "theirs");
            });

        Assert.Equal(code, (refused as AmpleException)?.DiagnosticCode);
    }

    // Pins: opening a project without a history looked whether there were branches before it had the lock: of two that opened it at once, the second made the
    // first checkpoint and the two branches again and failed on the database.
    [Fact]
    public async Task Two_that_open_a_project_without_a_history_at_once_make_one_history()
    {
        string folder = Directory.CreateTempSubdirectory("ample-first-").FullName;
        try
        {
            string root = Path.Combine(folder, "proj");
            Ample.Audio.IO.PhysicalFileSystem disk = new();
            FakeClock clock = new(new DateTimeOffset(2026, 10, 2, 9, 0, 0, TimeSpan.Zero));
            using OpenProject project = await ProjectStore.CreateAsync(disk, clock, new GuidV7Generator(), root, "first");
            await File.WriteAllTextAsync(Path.Combine(root, "song.amplet"), "start");
            using Ample.Storage.BlackBox.Journal journal = await Ample.Storage.BlackBox.Journal.OpenAsync(disk, clock, root, "p");
            Ample.Storage.BlackBox.CommandContext context = new(disk, root, clock);
            Ample.Storage.Takes.Takebank bank = Ample.Storage.Takes.Takebank.Open(disk, clock, root);
            using SemaphoreSlim looked = new(0);
            HookedFileSystem hooked = new(disk) { BeforeRead = _ => looked.Release() };   // the first checkpoint reads the files: the one that waits has seen "no branches" by then
            Task<HistoryService> Open(Ample.Core.Abstractions.IFileSystem through) =>
                HistoryService.OpenAsync(through, clock, root, bank, new Ample.Storage.BlackBox.CommandBus(journal, context, "test")).AsTask();
            Task<HistoryService> waiting;
            HistoryService first;
            using (HistoryLock.TryTake(root, 5000) ?? throw new InvalidOperationException("no lock"))
            {
                using (ExecutionContext.SuppressFlow()) waiting = Task.Run(() => Open(hooked));
                await looked.WaitAsync(500);
                // test-pattern-ok: the time the old code needed to go from its look to the lock; with the repair the command waits at the lock whatever this is
                await Task.Delay(50);
                first = await Open(disk);
            }

            HistoryService second = await waiting;
            Assert.Equal(["garage", "studio"], second.Lines().Select(l => l.Name).Order());
            Assert.Single(second.AllNodes());
            Assert.Equal(first.LineOf("garage").Head, second.LineOf("garage").Head);
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    // Pins: the wait for the lock file (another AMPLE has it) was a loop that slept and did not look at the cancellation: a request that was given up kept its
    // thread and the lock of this process for the whole wait.
    [Fact]
    public async Task A_wait_for_the_lock_that_another_program_has_stops_when_it_is_cancelled_and_holds_nobody_up()
    {
        (HistoryRig r, _) = await RigAsync();
        using HistoryRig rig = r;
        r.Write("song.amplet", "work");
        string file = HistoryLock.FileOf(r.Root);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        long from = Environment.TickCount64;
        using (new FileStream(file, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))   // another AMPLE
        {
            using CancellationTokenSource stop = new(200);
            await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await r.History.CheckpointAsync("given up", stop.Token));
            Assert.InRange(Environment.TickCount64 - from, 0, 10_000);   // the full wait is 30 s
        }

        Assert.NotNull(await r.History.CheckpointAsync("the next one"));   // the lock of this process was let go of
    }
}
