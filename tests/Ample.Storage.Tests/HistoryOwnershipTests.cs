using System.Text;
using Ample.Audio.IO;
using Ample.Core.Abstractions;
using Ample.Storage.History;
using Ample.Storage.Takes;
using Ample.Testing;

namespace Ample.Core.Tests;

/// <summary>
/// A checkpoint owns its content in the takebank exactly while it is not reclaimed, and the two moments that change that (the clean-up of the history, Bring back)
/// are whole for everybody who asks: every write of the history has one lock, the clean-up of the history has it for its whole run, and a removal of a data file by
/// anybody else has it for that one file. Content is stored once, so a take and a checkpoint can own the same file; it goes when the last of them does.
/// </summary>
[Trait("Category", "Takebank")]
public sealed class HistoryOwnershipTests
{
    private const string Text = "the text of a song that a take also holds\n";

    // a branch with one checkpoint of its own (the song with Text), dropped: nothing reaches that checkpoint, and it still owns its content
    private static async Task<string> DropBranchAsync(HistoryRig r)
    {
        await r.History.ForkAsync("experiment");
        await r.History.GoAsync("experiment");
        r.Write("song.amplet", Text);
        await r.History.CheckpointAsync("experiment work");
        await r.History.GoAsync("garage");
        await r.History.DropLineAsync("experiment", "done");
        return r.History.PlanCleanup().Blobs.Single();
    }

    private static async Task<TakeRecord> TakeOfAsync(Takebank bank, string text) =>
        await (await bank.BeginAsync(TakeFixtures.Plan("block:lead", "{\"v\":1}"))).CommitAsync([("audio", TakeFixtures.Bytes(text))]);

    private static async Task CleanHistoryAsync(HistoryRig r)
    {
        CleanupAct act = new(r.History);
        await act.RunAsync(r.Journal, r.Context, "user", act.Acceptance, "space");
    }

    private static (List<string> Removed, List<string> Left) CleanTakes(Takebank bank, string dataId)
    {
        List<string> removed = [], left = [];
        bank.RemoveDataOfDroppedTakesMany([dataId], null, removed, left);
        return (removed, left);
    }

    // the lock of the history, held by somebody else in this process until the result is disposed
    private sealed class OtherWriter : IDisposable
    {
        private readonly SemaphoreSlim done = new(0);
        private readonly Task holding;

        public OtherWriter(string root)
        {
            using SemaphoreSlim taken = new(0);
            holding = Task.Run(() =>
            {
                using IDisposable held = HistoryLock.Take(root, 60_000);
                taken.Release();
                done.Wait();
            });
            Assert.True(taken.Wait(TimeSpan.FromMinutes(1)));
        }

        public void Dispose()
        {
            done.Release();
            holding.Wait(TimeSpan.FromMinutes(1));
            done.Dispose();
        }
    }

    [Fact]
    public async Task What_a_checkpoint_and_a_take_share_stays_for_the_take_and_goes_when_the_take_goes()
    {
        using HistoryRig r = await HistoryRig.CreateAsync(("song.amplet", "base"));
        string shared = await DropBranchAsync(r);
        TakeRecord take = await TakeOfAsync(r.Bank, Text);
        Assert.Equal(shared, take.Data[0].DataId);

        await CleanHistoryAsync(r);   // the checkpoint is reclaimed; the take still uses the content
        Assert.True(r.Bank.DataExists(shared));
        Assert.Empty(await r.Bank.VerifyAsync(take.TakeId));
        Assert.DoesNotContain(shared, r.Bank.HistoryData());   // a reclaimed checkpoint owns nothing in the store
        Assert.NotNull(HistoryArchive.Find(r.Root, shared));   // and its content is in the archive, also when the file itself stayed for the take

        r.Bank.Tombstone(take.TakeId, "test");
        Assert.Equal([shared], CleanTakes(r.Bank, shared).Removed);   // the last owner went: before, the reclaimed checkpoint kept it for good
        Assert.False(r.Bank.DataExists(shared));

        await r.History.RestoreLineAsync("experiment", "needed after all");   // before, nothing was archived for content a take used, and this had nothing to bring back
        Assert.Equal(Text, await r.History.ReadFileAsync("experiment", "song.amplet"));
    }

    [Fact]
    public async Task What_a_checkpoint_and_a_take_share_stays_for_the_checkpoint_and_goes_when_the_checkpoint_goes()
    {
        using HistoryRig r = await HistoryRig.CreateAsync(("song.amplet", "base"));
        string shared = await DropBranchAsync(r);
        TakeRecord take = await TakeOfAsync(r.Bank, Text);
        r.Bank.Tombstone(take.TakeId, "test");

        Assert.Equal([shared], CleanTakes(r.Bank, shared).Left);   // nothing reaches the checkpoint, and it is not reclaimed: it still owns its content
        Assert.True(r.Bank.DataExists(shared));

        // The clean-up of the history never removes what a take names, dropped or not: that file is the take clean-up's. It archives the content and reclaims
        // the checkpoint; then nobody of the history owns the file and the clean-up of takes frees it.
        await CleanHistoryAsync(r);
        Assert.True(r.Bank.DataExists(shared));
        Assert.NotNull(HistoryArchive.Find(r.Root, shared));
        Assert.Equal([shared], CleanTakes(r.Bank, shared).Removed);
        Assert.False(r.Bank.DataExists(shared));
        await r.History.RestoreLineAsync("experiment", "needed after all");
        Assert.Equal(Text, await r.History.ReadFileAsync("experiment", "song.amplet"));
    }

    [Fact]
    public async Task After_bring_back_the_checkpoint_owns_its_content_again_and_the_archive_copy_stays()
    {
        using HistoryRig r = await HistoryRig.CreateAsync(("song.amplet", "base"));
        string shared = await DropBranchAsync(r);
        await CleanHistoryAsync(r);
        Assert.False(r.Bank.DataExists(shared));
        string archived = HistoryArchive.Find(r.Root, shared)!;

        TakeRecord take = await TakeOfAsync(r.Bank, Text);   // the same content comes back as the data of a take
        r.Bank.Tombstone(take.TakeId, "test");
        Assert.DoesNotContain(shared, r.Bank.HistoryData());   // this takebank has read who owns what: nobody of the history

        await r.History.RestoreLineAsync("experiment", "needed after all");
        Assert.Contains(shared, r.Bank.HistoryData());   // read again: the count of checkpoints did not change, their ownership did
        (List<string> removed, List<string> left) = CleanTakes(r.Bank, shared);
        Assert.Empty(removed);
        Assert.Equal([shared], left);
        Assert.Equal(Text, await r.History.ReadFileAsync("experiment", "song.amplet"));

        // no clean-up deletes the copy in the archive: neither the one of the takes nor the next one of the history
        StorageService storage = new(r.Bank, r.Root, Path.Combine(r.Root, ".ample", "history.db"), r.Clock);
        await storage.RunAsync(storage.Plan(), null, CancellationToken.None);
        await r.History.DropLineAsync("experiment", "done again");
        await CleanHistoryAsync(r);
        Assert.True(File.Exists(archived));
    }

    [Fact]
    public async Task Bring_back_puts_content_back_from_the_archive_and_a_clean_up_of_takes_leaves_it()
    {
        using HistoryRig r = await HistoryRig.CreateAsync(("song.amplet", "base"));
        string shared = await DropBranchAsync(r);
        await CleanHistoryAsync(r);
        Assert.False(r.Bank.DataExists(shared));
        await r.History.RestoreLineAsync("experiment", "needed after all");
        Assert.True(r.Bank.DataExists(shared));
        Assert.Equal([shared], CleanTakes(r.Bank, shared).Left);
        Assert.Equal(Text, await r.History.ReadFileAsync("experiment", "song.amplet"));
    }

    // While the history is being written or cleaned up, nobody else removes a data file: it stays for the next clean-up. And the order is the lock of the
    // history first, then the gate of the takebank: a removal that waits for the history holds nothing that a commit needs.
    [Fact]
    public async Task While_the_history_is_written_a_removal_leaves_the_file_and_holds_up_no_commit()
    {
        (string root, Takebank bank) = await TakeFixtures.NewBankAsync();
        try
        {
            TakeRecord dropped = await TakeOfAsync(bank, Text);
            string id = dropped.Data[0].DataId;
            bank.Tombstone(dropped.TakeId, "test");
            Task<(List<string> Removed, List<string> Left)> removal;
            using (new OtherWriter(root))
            {
                removal = Task.Run(() => CleanTakes(bank, id));
                long from = Environment.TickCount64;
                TakeRecord other = await (await bank.BeginAsync(TakeFixtures.Plan("block:other", "{\"v\":2}"))).CommitAsync([("audio", TakeFixtures.Bytes("another sound"))]);
                Assert.True(Environment.TickCount64 - from < 1500, "a commit waited for a removal that waits for the history");   // test-pattern-ok: the removal waits 2 s
                Assert.Empty(await bank.VerifyAsync(other.TakeId));
                Assert.Equal([id], (await removal.WaitAsync(TimeSpan.FromMinutes(1))).Left);
                Assert.True(bank.DataExists(id));
            }

            Assert.Equal([id], CleanTakes(bank, id).Removed);
        }
        finally
        {
            TakeFixtures.Cleanup(root);
        }
    }

    // The clean-up of the history has the lock for its whole run. A write that comes meanwhile does not land in the middle of it: with a short wait it fails with
    // nothing changed, with the ordinary wait it lands after the clean-up, whole. The clean-up is stopped just before its first file goes.
    [Theory]
    [InlineData("checkpoint")]
    [InlineData("chosen files")]
    [InlineData("tag")]
    [InlineData("branch")]
    [InlineData("bring back")]
    public async Task A_write_of_the_history_does_not_land_in_the_middle_of_a_clean_up(string write)
    {
        using SemaphoreSlim reached = new(0), go = new(0);
        string? stopAt = null;   // the file of the content the clean-up removes; every put deletes a temp file through the same file system
        using HistoryRig r = await HistoryRig.CreateWithBankAsync(
            disk => new HookedFileSystem(disk)
            {
                BeforeDelete = path =>
                {
                    if (Path.GetFileName(path) != Volatile.Read(ref stopAt)) return;
                    Volatile.Write(ref stopAt, null);
                    reached.Release();
                    go.Wait(TimeSpan.FromMinutes(1));
                },
            },
            ("song.amplet", "base"));
        string shared = await DropBranchAsync(r);
        Volatile.Write(ref stopAt, shared["sha256:".Length..]);
        string dropped = r.History.LineOf("experiment").Head;
        Task clean = Task.Run(() => CleanHistoryAsync(r));
        Assert.True(await reached.WaitAsync(TimeSpan.FromMinutes(1)));   // the clean-up decided that the file goes and has not deleted it yet

        Assert.False(HistoryLock.HeldHere(r.Root), "the flow of the test is marked as the holder");
        Assert.True(await Task.Run(() => HistoryLock.TryTake(r.Root, 100) is null), "the clean-up does not have the lock");
        HistoryService other = await r.ReopenAsync();   // another request of the same server
        r.Write("song.amplet", Text);   // work that is in no checkpoint: the same content as the file that is on its way out
        Func<ValueTask> act = write switch
        {
            "checkpoint" => async () => await other.CheckpointAsync("lands"),
            "chosen files" => async () => await other.CheckpointAsync("lands", ["song.amplet"]),
            "tag" => async () => await other.TagAsync("kept", dropped, "it is needed"),   // the checkpoint that is being cleaned up would become reachable
            "branch" => async () => await other.ForkAsync("again", dropped),
            _ => async () => await other.RestoreLineAsync("experiment", "needed after all"),
        };
        string head = other.LineOf("garage").Head;
        other.LockWaitMs = 300;
        AmpleException busy = await Assert.ThrowsAsync<AmpleException>(async () => await act());
        Assert.Equal("AMP5204", busy.DiagnosticCode);
        Assert.Equal("The history of this project is being changed or cleaned up right now. Nothing was changed. Try again when that is done.", busy.Message);
        Assert.Equal(Text, r.Read("song.amplet"));   // the working files are as they were
        Assert.Equal(head, other.LineOf("garage").Head);
        Assert.Empty(other.Tags());
        Assert.DoesNotContain(other.Lines(), l => l.Name == "again");
        Assert.True(other.LineOf("experiment").Archived);

        other.LockWaitMs = 60_000;
        Task later = Task.Run(async () => await act());
        await Task.Delay(300);   // test-pattern-ok: a write that does not wait is done long before this
        Assert.False(later.IsCompleted, "the write landed in the middle of the clean-up: " + (later.Exception?.GetBaseException().ToString() ?? "it is done"));
        go.Release();
        await clean.WaitAsync(TimeSpan.FromMinutes(1));
        if (write is "tag" or "branch")
        {
            // the checkpoint was cleaned up before the write could reach it: its content is in the archive, and going there says so
            await later.WaitAsync(TimeSpan.FromMinutes(1));
            Assert.NotNull(HistoryArchive.Find(r.Root, shared));
            return;
        }

        await later.WaitAsync(TimeSpan.FromMinutes(1));
        string reference = write == "bring back" ? "experiment" : "garage";
        Assert.Equal(Text, await other.ReadFileAsync(reference, "song.amplet"));   // whole: put again after the clean-up, or brought back from the archive
        Assert.True(r.Bank.DataExists(shared));
        Assert.Equal([shared], CleanTakes(r.Bank, shared).Left);
    }

    [Fact]
    public async Task A_clean_up_of_the_history_that_cannot_get_the_lock_does_not_start_and_says_why()
    {
        using HistoryRig r = await HistoryRig.CreateAsync(("song.amplet", "base"));
        string shared = await DropBranchAsync(r);
        r.History.LockWaitMs = 300;
        using (new OtherWriter(r.Root))
        {
            AmpleException busy = await Assert.ThrowsAsync<AmpleException>(() => CleanHistoryAsync(r));
            Assert.Equal("AMP5204", busy.DiagnosticCode);
            Assert.Contains("Nothing was changed.", busy.Message, StringComparison.Ordinal);
        }

        Assert.True(r.Bank.DataExists(shared));
        Assert.Null(HistoryArchive.Find(r.Root, shared));
        Assert.Equal([shared], r.History.PlanCleanup().Blobs);   // still to do: nothing was reclaimed
    }

    // a checkpoint that the plan of the clean-up did not know (it is not among the checkpoints being cleaned up, and nothing reaches it) keeps what it names
    [Fact]
    public async Task The_clean_up_of_the_history_asks_again_for_every_file_who_else_owns_it()
    {
        using HistoryRig r = await HistoryRig.CreateAsync(("song.amplet", "base"));
        string shared = await DropBranchAsync(r);
        CleanupPlan plan = r.History.PlanCleanup();
        using (Microsoft.Data.Sqlite.SqliteConnection c = r.Bank.OpenConnection())
        {
            using Microsoft.Data.Sqlite.SqliteCommand insert = c.CreateCommand();
            insert.CommandText = "INSERT INTO h_nodes (node_id, kind, message, at, files_json) VALUES ('node:late', 'checkpoint', 'm', 'now', $f)";
            insert.Parameters.AddWithValue("$f", "{\"song.amplet\":\"" + shared + "\"}");
            insert.ExecuteNonQuery();
        }

        r.History.ExecuteCleanup(plan, "space");
        Assert.True(r.Bank.DataExists(shared));
    }

    // an automatic checkpoint is left for later when the history is busy: no error, nothing half, and the next one holds the work
    [Fact]
    public async Task A_checkpoint_nobody_asked_for_is_left_for_later_while_the_history_is_busy()
    {
        using HistoryRig r = await HistoryRig.CreateAsync(("song.amplet", "base"));
        string head = r.History.LineOf("garage").Head;
        r.Write("song.amplet", Text);
        using (new OtherWriter(r.Root))
        {
            Assert.False(await r.History.TryCheckpointAsync("autosave"));
            Assert.Equal(Text, r.Read("song.amplet"));
            Assert.Equal(head, r.History.LineOf("garage").Head);
        }

        Assert.True(await r.History.TryCheckpointAsync("autosave"));
        Assert.NotEqual(head, r.History.LineOf("garage").Head);
        Assert.Equal(Text, await r.History.ReadFileAsync("garage", "song.amplet"));
    }

    // The counter that says "ownership changed" and the rows it is raised for change in one transaction, and a reader takes both in one read. Before, a reader
    // without the lock (the storage overview, another process) that came between the two kept "nobody owns it" under the new counter, for good.
    [Fact]
    public async Task A_reader_that_comes_between_the_counter_and_the_rows_of_a_bring_back_does_not_keep_a_wrong_picture()
    {
        using HistoryRig r = await HistoryRig.CreateAsync(("song.amplet", "base"));
        string shared = await DropBranchAsync(r);
        await CleanHistoryAsync(r);
        TakeRecord take = await TakeOfAsync(r.Bank, Text);   // the content is in the store again, as the data of a take that is then dropped
        r.Bank.Tombstone(take.TakeId, "test");
        Takebank reader = Takebank.Open(new PhysicalFileSystem(), new SystemClock(), r.Root);
        bool asked = false;
        r.History.WhileOwnersChange = () =>
        {
            asked = true;
            Assert.DoesNotContain(shared, reader.HistoryData());   // still the state before: the checkpoint is not taken back yet
        };
        await r.History.RestoreLineAsync("experiment", "needed after all");
        r.History.WhileOwnersChange = null;
        Assert.True(asked);
        Assert.Contains(shared, reader.HistoryData());
        Assert.Equal([shared], CleanTakes(reader, shared).Left);
        Assert.Equal(Text, await r.History.ReadFileAsync("experiment", "song.amplet"));
    }

    // A mark that outlives its lock marks nothing: what was started while the lock was held does not pass as its holder afterwards.
    [Fact]
    public async Task What_was_started_under_the_lock_does_not_hold_it_after_it_was_let_go_of()
    {
        (string root, Takebank bank) = await TakeFixtures.NewBankAsync();
        try
        {
            _ = bank;
            using SemaphoreSlim go = new(0);
            Task<bool> stray;
            using (HistoryLock.Take(root, 1000))
            {
                Assert.True(HistoryLock.HeldHere(root));
                stray = Task.Run(async () =>
                {
                    await go.WaitAsync();
                    return HistoryLock.HeldHere(root);
                });
            }

            Assert.False(HistoryLock.HeldHere(root));
            go.Release();
            Assert.False(await stray.WaitAsync(TimeSpan.FromMinutes(1)), "a task that was started under the lock still passes as its holder");
        }
        finally
        {
            TakeFixtures.Cleanup(root);
        }
    }

    // A clean-up of takes beside a long write or clean-up of the history waits once, not once per file.
    [Fact]
    public async Task A_clean_up_of_many_files_waits_once_for_the_history_and_leaves_the_rest_at_once()
    {
        (string root, Takebank bank) = await TakeFixtures.NewBankAsync();
        try
        {
            List<string> ids = [];
            for (int i = 0; i < 6; i++)
            {
                TakeRecord dropped = await (await bank.BeginAsync(TakeFixtures.Plan("block:b" + i, "{\"v\":1}"))).CommitAsync([("audio", TakeFixtures.Bytes("sound " + i))]);
                bank.Tombstone(dropped.TakeId, "test");
                ids.Add(dropped.Data[0].DataId);
            }

            List<string> removed = [], left = [];
            using (new OtherWriter(root))
            {
                long from = Environment.TickCount64;
                bank.RemoveDataOfDroppedTakesMany(ids, null, removed, left);
                long took = Environment.TickCount64 - from;
                Assert.True(took < 2 * Takebank.HistoryWaitMs, $"six files took {took} ms: each waited for the history");   // test-pattern-ok: one wait of 2 s against six
                Assert.Empty(removed);
                Assert.Equal(ids, left);   // and the result says how many stay for later
            }

            bank.RemoveDataOfDroppedTakesMany(ids, null, removed);   // the history is free: nothing waits, though a wait in vain was a moment ago
            Assert.Equal(ids, removed);
        }
        finally
        {
            TakeFixtures.Cleanup(root);
        }
    }

    // The segment cache never waits for the history. Its miss is no wait in vain: a clean-up of takes right after it still waits its two seconds.
    [Fact]
    public async Task A_miss_of_the_segment_cache_does_not_take_the_wait_of_a_clean_up_away()
    {
        (string root, Takebank bank) = await TakeFixtures.NewBankAsync();
        try
        {
            bank.PutSegment("pulse:key", 0, 100, 2, Encoding.UTF8.GetBytes("a segment of the cache"));
            TakeRecord dropped = await TakeOfAsync(bank, Text);
            bank.Tombstone(dropped.TakeId, "test");
            using (new OtherWriter(root))
            {
                Assert.Equal(0, bank.ForgetSegments("pulse:key").Blobs);   // the history is busy: the cache leaves its file, without waiting
                long from = Environment.TickCount64;
                Assert.Equal([dropped.Data[0].DataId], CleanTakes(bank, dropped.Data[0].DataId).Left);
                long took = Environment.TickCount64 - from;
                Assert.True(took >= Takebank.HistoryWaitMs - 300, $"the clean-up of takes waited {took} ms: the miss of the cache took its wait away");   // test-pattern-ok: 2 s against none
            }
        }
        finally
        {
            TakeFixtures.Cleanup(root);
        }
    }

    // Where no lock file can be made (a folder stands where the file must come), that is not "busy": every write of the history says so with its own code, also the
    // checkpoint nobody asked for. Swallowed there, every save would go on without a checkpoint and nothing would say so.
    [Fact]
    public async Task Where_the_lock_file_cannot_be_made_a_checkpoint_says_so_also_one_nobody_asked_for()
    {
        using HistoryRig r = await HistoryRig.CreateAsync(("song.amplet", "base"));
        string head = r.History.LineOf("garage").Head;
        r.Write("song.amplet", Text);
        string file = HistoryLock.FileOf(r.Root);
        File.Delete(file);
        Directory.CreateDirectory(file);
        foreach (Func<Task> write in new Func<Task>[] { async () => await r.History.CheckpointAsync("asked for"), async () => await r.History.TryCheckpointAsync("autosave") })
        {
            AmpleException cannot = await Assert.ThrowsAsync<AmpleException>(write);
            Assert.Equal("AMP5614", cannot.DiagnosticCode);
            Assert.StartsWith("AMPLE cannot make its lock file in " + Path.GetDirectoryName(file) + ", so the history was not changed.", cannot.Message, StringComparison.Ordinal);
            Assert.StartsWith("No checkpoint: AMPLE cannot make its lock file in " + Path.GetDirectoryName(file) + ".", r.History.WhyNoCheckpoint(), StringComparison.Ordinal);
        }

        Assert.Equal(head, r.History.LineOf("garage").Head);
        Assert.Equal(Text, r.Read("song.amplet"));
        Directory.Delete(file);
        Assert.Null(r.History.WhyNoCheckpoint());   // said for as long as it holds, and not after
        Assert.True(await r.History.TryCheckpointAsync("autosave"));
        using (new OtherWriter(r.Root)) Assert.Null(r.History.WhyNoCheckpoint());   // somebody else has the lock: busy, not broken
    }

    // a lock file holds nothing, but who can open it can hold the lock: it is made for this account only
    [LinuxFact("the mode of a new lock file")]
    public async Task The_lock_files_are_made_for_this_account_only()
    {
        (string root, Takebank bank) = await TakeFixtures.NewBankAsync();
        try
        {
            string locks = Path.Combine(root, ".ample", "locks");
            if (Directory.Exists(Path.Combine(locks, "data"))) Directory.Delete(Path.Combine(locks, "data"), true);
            File.Delete(HistoryLock.FileOf(root));
            TakeRecord take = await TakeOfAsync(bank, Text);
            bank.Tombstone(take.TakeId, "test");
            CleanTakes(bank, take.Data[0].DataId);   // takes the lock of the history and the one of the data
            string[] files = [HistoryLock.FileOf(root), .. Directory.GetFiles(Path.Combine(locks, "data"))];
            Assert.True(files.Length >= 2);
            Assert.All(files, f => Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, ModeOf(f)));
        }
        finally
        {
            TakeFixtures.Cleanup(root);
        }
    }

    private static UnixFileMode ModeOf(string file) => OperatingSystem.IsWindows() ? UnixFileMode.None : File.GetUnixFileMode(file);

    // What the lock costs when nobody else is there. The numbers go to the file named in AMPLE_MEASURE_OUT (or the temp folder).
    [MeasureFact("the cost of the lock of the history per write")]
    [Trait("Category", "Benchmark")]
    public async Task The_lock_of_the_history_costs_a_small_part_of_a_checkpoint()
    {
        const int Rounds = 100;
        using HistoryRig r = await HistoryRig.CreateAsync(("song.amplet", "base"));
        long start = System.Diagnostics.Stopwatch.GetTimestamp();
        for (int i = 0; i < Rounds; i++)
        {
            r.Write("song.amplet", "text " + i);
            await r.History.CheckpointAsync("round " + i);
        }

        double checkpoint = System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds / Rounds;
        start = System.Diagnostics.Stopwatch.GetTimestamp();
        for (int i = 0; i < Rounds; i++) await r.History.TagAsync("tag" + i, "garage", "measure");
        double tag = System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds / Rounds;
        start = System.Diagnostics.Stopwatch.GetTimestamp();
        for (int i = 0; i < Rounds * 10; i++) HistoryLock.Take(r.Root, 1000).Dispose();
        double taken = System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds / (Rounds * 10);
        string said = FormattableString.Invariant(
            $"{Rounds} checkpoints of one changed file: {checkpoint:0.00} ms each; {Rounds} tags: {tag:0.00} ms each; taking and letting go of the lock: {taken:0.000} ms");
        File.WriteAllText(Environment.GetEnvironmentVariable("AMPLE_MEASURE_OUT") ?? Path.Combine(Path.GetTempPath(), "ample-history-lock-cost.txt"), said + "\n");
    }
}
