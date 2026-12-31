using System.Collections;
using System.Text;
using Ample.Audio.IO;
using Ample.Core.Abstractions;
using Ample.Storage.Takes;
using Ample.Testing;
using Microsoft.Data.Sqlite;

namespace Ample.Core.Tests;

/// <summary>
/// A commit writes its data first and the rows that name it after, and a write that finds a file there does not write it again. So no removal may take a file a
/// commit counts on, whichever object of the project commits and whichever cleans up; what may not go now stays for the next clean-up and is not counted.
/// </summary>
[Trait("Category", "Takebank")]
public sealed class TakebankCleanUpDuringCommitTests
{
    private static readonly byte[] Sound = Encoding.UTF8.GetBytes("the same sound " + new string('s', 400));

    // a stream that gives its bytes only when it may: a commit with it as its last output waits between the data of the outputs before it and its rows
    private sealed class HeldStream(byte[] bytes) : MemoryStream(bytes, writable: false)
    {
        public TaskCompletionSource Reached { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource Go { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            Reached.TrySetResult();
            await Go.Task.ConfigureAwait(false);
            return await base.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
        }
    }

    // the data ids one by one, with work done between two of them
    private sealed class Between(string[] ids, int at, Action work) : IReadOnlyList<string>
    {
        public int Count => ids.Length;

        public string this[int index] => ids[index];

        public IEnumerator<string> GetEnumerator()
        {
            for (int i = 0; i < ids.Length; i++)
            {
                if (i == at) work();
                yield return ids[i];
            }
        }

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    private static Takebank Another(string root) => Takebank.Open(new PhysicalFileSystem(), new SystemClock(), root);

    private static async Task<TakeRecord> MakeAsync(Takebank bank, byte[] sound, string settings = "{\"v\":1}") =>
        await (await bank.BeginAsync(TakeFixtures.Plan("block:lead", settings))).CommitAsync([("audio", new MemoryStream(sound))]);

    private static byte[] Read(Takebank bank, string dataId)
    {
        using Stream s = bank.OpenData(dataId);
        using MemoryStream all = new();
        s.CopyTo(all);
        return all.ToArray();
    }

    private static long Removed(Takebank bank, string dataId)
    {
        using SqliteConnection c = bank.OpenConnection();
        using SqliteCommand cmd = c.CreateCommand();
        cmd.CommandText = "SELECT removed FROM data WHERE data_id = $id";
        cmd.Parameters.AddWithValue("$id", dataId);
        return (long)cmd.ExecuteScalar()!;
    }

    private static async Task WholeAsync(Takebank bank, TakeRecord take, string dataId, byte[] sound)
    {
        Assert.Contains(take.Data, d => d.DataId == dataId);
        Assert.False(bank.GetTake(take.TakeId).Tombstoned);
        Assert.Equal(sound, Read(bank, dataId));
        Assert.Equal(0, Removed(bank, dataId));
        Assert.Empty(await bank.VerifyAsync(take.TakeId));
        Assert.NotNull(bank.FindTakeForPlan(take.PlanId));
    }

    [Theory]
    [InlineData("orphan", false)]
    [InlineData("one", false)]
    [InlineData("one", true)]
    [InlineData("many", false)]
    [InlineData("many", true)]
    [InlineData("segment", false)]
    [InlineData("orphan", false, true)]
    [InlineData("one", false, true)]
    [InlineData("many", false, true)]
    [InlineData("segment", false, true)]
    public async Task No_removal_takes_the_file_of_a_commit_that_has_no_rows_yet(string way, bool archived, bool sameObject = false)
    {
        (string root, Takebank bank) = await TakeFixtures.NewBankAsync();
        string? archive = archived ? Path.Combine(root, "archive") : null;
        try
        {
            string id;
            if (way == "orphan") id = await bank.PutDataAsync(new MemoryStream(Sound));
            else if (way == "segment") id = bank.PutSegment("pulse:key", 0, 100, 2, Sound).DataId;
            else
            {
                TakeRecord dropped = await MakeAsync(bank, Sound);
                id = dropped.Data[0].DataId;
                bank.Tombstone(dropped.TakeId, "test");
            }

            using HeldStream held = new(Encoding.UTF8.GetBytes("the last output"));
            TakeTicket ticket = await bank.BeginAsync(TakeFixtures.Plan("block:lead", "{\"v\":1}"));
            Task<TakeRecord> commit = ticket.CommitAsync([("audio", new MemoryStream(Sound)), ("stem", held)]).AsTask();
            await held.Reached.Task.WaitAsync(TimeSpan.FromMinutes(1));   // the sound is stored, no row names it

            Takebank cleaner = sameObject ? bank : Another(root);
            List<string> removed = [];
            if (way == "orphan") cleaner.RemoveData(id);
            else if (way == "one") cleaner.RemoveDataOfDroppedTakes(id, archive);
            else if (way == "many") cleaner.RemoveDataOfDroppedTakesMany([id], archive, removed);
            else Assert.Equal(new SegmentTrim(1, 0, 0), cleaner.ForgetSegments("pulse:key"));   // the row went, no file did
            Assert.Empty(removed);
            if (archive is not null) Assert.False(Directory.Exists(archive));

            held.Go.SetResult();
            await WholeAsync(Another(root), await commit.WaitAsync(TimeSpan.FromMinutes(1)), id, Sound);
        }
        finally
        {
            TakeFixtures.Cleanup(root);
        }
    }

    [Theory]
    [InlineData("one")]
    [InlineData("many")]
    public async Task No_removal_takes_the_file_of_a_pending_take(string way)
    {
        (string root, Takebank bank) = await TakeFixtures.NewBankAsync();
        try
        {
            TakeRecord dropped = await MakeAsync(bank, Sound);
            string id = dropped.Data[0].DataId;
            bank.Tombstone(dropped.TakeId, "test");
            TaskCompletionSource go = new(TaskCreationOptions.RunContinuationsAsynchronously);
            TakeTicket ticket = await bank.BeginAsync(TakeFixtures.Plan("block:lead", "{\"v\":1}"));
            MemoryStream buffer = new(Sound, 0, Sound.Length, false, true);
            PendingCommit pending = ticket.CommitBehind([("audio", buffer)], "{}", TakeStore.AsConfigured, () => go.Task, CancellationToken.None)!;

            List<string> removed = [];
            long size = bank.DiskSizeOfData(id);
            if (way == "one") Another(root).RemoveDataOfDroppedTakes(id, null);
            else Another(root).RemoveDataOfDroppedTakesMany([id], null, removed);
            Assert.Empty(removed);
            Assert.Equal(size, bank.DiskSizeOfData(id));
            go.SetResult();
            await WholeAsync(Another(root), await pending.Written.WaitAsync(TimeSpan.FromMinutes(1)), id, Sound);
        }
        finally
        {
            TakeFixtures.Cleanup(root);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_take_made_again_between_two_files_of_a_clean_up_keeps_its_data(bool archived)
    {
        (string root, Takebank bank) = await TakeFixtures.NewBankAsync();
        string? archive = archived ? Path.Combine(root, "archive") : null;
        try
        {
            byte[] other = Encoding.UTF8.GetBytes("another sound");
            TakeRecord first = await MakeAsync(bank, Sound), second = await MakeAsync(bank, other, "{\"v\":2}");
            string id = first.Data[0].DataId, next = second.Data[0].DataId;
            bank.TombstoneMany([first.TakeId, second.TakeId], "test");
            TakeRecord? again = null;
            List<string> removed = [];
            // the clean-up holds a build back for one file, not for its batch: this commit is ready before the second file is looked at
            Between ids = new([id, next], 1, () => again = Task.Run(() => MakeAsync(bank, Sound)).WaitAsync(TimeSpan.FromMinutes(1)).GetAwaiter().GetResult());
            Another(root).RemoveDataOfDroppedTakesMany(ids, archive, removed);

            Assert.Equal([id, next], removed);   // both files left; the first was written again
            await WholeAsync(Another(root), again!, id, Sound);
            Assert.False(bank.DataExists(next));
            Assert.Equal(1, Removed(bank, next));
            if (archive is not null) Assert.Equal(2, Directory.GetFiles(archive, "*", SearchOption.AllDirectories).Length);
        }
        finally
        {
            TakeFixtures.Cleanup(root);
        }
    }

    // another process: only its lock file is seen here
    [Theory]
    [InlineData("orphan")]
    [InlineData("one")]
    [InlineData("many")]
    [InlineData("segment")]
    public async Task No_removal_takes_the_file_of_a_commit_in_another_process(string way)
    {
        (string root, Takebank bank) = await TakeFixtures.NewBankAsync();
        try
        {
            string id;
            if (way == "orphan") id = await bank.PutDataAsync(new MemoryStream(Sound));
            else if (way == "segment") id = bank.PutSegment("pulse:key", 0, 100, 2, Sound).DataId;
            else
            {
                TakeRecord dropped = await MakeAsync(bank, Sound);
                id = dropped.Data[0].DataId;
                bank.Tombstone(dropped.TakeId, "test");
            }

            List<string> removed = [], left = [];
            void Clean()
            {
                if (way == "orphan") bank.RemoveData(id);
                else if (way == "one") bank.RemoveDataOfDroppedTakes(id, null);
                else if (way == "many") bank.RemoveDataOfDroppedTakesMany([id], null, removed, left);
                else bank.ForgetSegments("pulse:key");
            }

            using (OtherCommit(root, id)) Clean();
            Assert.Empty(removed);
            Assert.Equal(way == "many" ? [id] : [], left);   // the clean-up says what it left
            Assert.True(bank.DataExists(id));
            Assert.Equal(0, Removed(bank, id));

            // the other process stopped without its rows: the next clean-up takes the file (a segment lost its row above, so its file is an orphan now)
            if (way == "segment") bank.RemoveData(id);
            else Clean();
            Assert.False(bank.DataExists(id));
        }
        finally
        {
            TakeFixtures.Cleanup(root);
        }
    }

    [Fact]
    public async Task A_commit_waits_for_a_removal_in_another_process_and_then_writes_the_file_again()
    {
        (string root, Takebank bank) = await TakeFixtures.NewBankAsync();
        try
        {
            string id = await bank.PutDataAsync(new MemoryStream(Sound));
            string file = Directory.GetFiles(Path.Combine(root, ".ample", "data"), id["sha256:".Length..], SearchOption.AllDirectories).Single();
            Task<TakeRecord> commit;
            using (new FileStream(LockOf(root, id), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
            {
                commit = Task.Run(() => MakeAsync(bank, Sound));
                await Task.Delay(200);   // test-pattern-ok: a commit that does not wait is ready long before this
                Assert.False(commit.IsCompleted);
                File.Delete(file);
            }

            await WholeAsync(Another(root), await commit.WaitAsync(TimeSpan.FromMinutes(1)), id, Sound);
            using FileStream alone = new(LockOf(root, id), FileMode.Open, FileAccess.ReadWrite, FileShare.None);   // the commit let go of it
        }
        finally
        {
            TakeFixtures.Cleanup(root);
        }
    }

    // a folder that cannot hold a lock file (a file stands where the folder of the locks must come): neither side goes on without the lock
    [Fact]
    public async Task Where_no_lock_file_can_be_made_a_commit_fails_and_a_clean_up_leaves_the_data()
    {
        (string root, Takebank bank) = await TakeFixtures.NewBankAsync();
        try
        {
            TakeRecord take = await MakeAsync(bank, Sound);
            string id = take.Data[0].DataId;
            bank.Tombstone(take.TakeId, "test");
            string folder = Path.Combine(root, ".ample", "locks", "data");
            Directory.Delete(folder, true);
            File.WriteAllText(folder, "not a folder");

            AmpleException said = await Assert.ThrowsAsync<AmpleException>(() => MakeAsync(bank, Sound));
            Assert.Equal("AMP5601", said.DiagnosticCode);
            Assert.StartsWith("AMPLE cannot make its lock file in " + folder + ".", said.Message, StringComparison.Ordinal);
            Assert.Contains("Check the rights of that folder.", said.Message, StringComparison.Ordinal);
            Assert.All(bank.ListTakes(), t => Assert.True(t.Tombstoned));   // nothing was stored
            List<string> removed = [], left = [];
            bank.RemoveDataOfDroppedTakesMany([id], null, removed, left);
            Assert.Empty(removed);
            Assert.Equal([id], left);
            Assert.Equal(Sound, Read(bank, id));

            File.Delete(folder);   // the folder can be made again: both work
            await WholeAsync(Another(root), await MakeAsync(bank, Sound), id, Sound);
        }
        finally
        {
            TakeFixtures.Cleanup(root);
        }
    }

    // A removal of another process keeps the lock for longer than a commit waits (a copy to an archive on a slow disk, a process that is suspended). The commit
    // fails before it stores anything: going on would count on a file that is on its way out.
    [Theory]
    [InlineData("stream")]
    [InlineData("buffer")]
    [InlineData("pending")]
    [InlineData("copy")]
    public async Task A_commit_that_cannot_get_the_lock_in_time_fails_and_stores_nothing(string way)
    {
        (string root, Takebank bank) = await TakeFixtures.NewBankAsync();
        (string otherRoot, Takebank other) = await TakeFixtures.NewBankAsync();
        try
        {
            TakeRecord first = await MakeAsync(bank, Sound);
            string id = first.Data[0].DataId;
            bank.Tombstone(first.TakeId, "test");
            TakeRecord elsewhere = await MakeAsync(other, Sound);
            bank.LockWaitMs = 2000;
            string[] before = DataFiles(root);
            using (new FileStream(LockOf(root, id), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
            {
                TakeTicket ticket = await bank.BeginAsync(TakeFixtures.Plan("block:lead", "{\"v\":1}"));
                MemoryStream buffer = new(Sound, 0, Sound.Length, false, true);
                Func<Task> commit = way switch
                {
                    "stream" => async () => await ticket.CommitAsync([("audio", new Unbuffered(Sound))]),
                    "buffer" => async () => await ticket.CommitAsync([("audio", buffer), ("stem", new Unbuffered([7]))]),
                    "pending" => async () => await ticket.CommitBehind([("audio", buffer)], "{}", TakeStore.AsConfigured, () => Task.CompletedTask, CancellationToken.None)!.Written,
                    _ => async () => await ticket.CommitCopyAsync(other, elsewhere, TakeStore.AsConfigured, CancellationToken.None),
                };
                AmpleException said = await Assert.ThrowsAsync<AmpleException>(commit);
                Assert.Equal("AMP5601", said.DiagnosticCode);
                Assert.Equal("Another AMPLE is cleaning up the take data of this project. The take was not stored. Try again when the clean-up is done.", said.Message);
                // nothing is left half: no rows for a take whose data was not protected, nothing waiting in memory, no file on its way in, the data as it was
                Assert.All(bank.ListTakes(), t => Assert.True(t.Tombstoned));
                Assert.Equal(0, bank.PendingCount);
                Assert.Empty(Directory.GetFiles(Path.Combine(root, ".ample", "tmp"), "*", SearchOption.AllDirectories));
                Assert.Equal(before, DataFiles(root));
                Assert.Equal(0, Removed(bank, id));

                // the next commit with the same wait does not wait again: a build of many takes fails once, early. Timed on the hold alone, which only opens
                // the lock file: the rest of a commit writes to the disk, and that takes as long as the disk is busy
                await Assert.ThrowsAsync<AmpleException>(() => MakeAsync(bank, Sound, "{\"v\":3}"));
                Assert.True(HoldFailsIn(root, id, 2000) < 1000, "the next hold waited the whole time again");   // test-pattern-ok: at once against 2 s
            }

            // the removal is done (here it left the file): the next commit takes the lock and is whole
            await WholeAsync(Another(root), await MakeAsync(bank, Sound), id, Sound);
            using FileStream alone = new(LockOf(root, id), FileMode.Open, FileAccess.ReadWrite, FileShare.None);   // and let go of it
        }
        finally
        {
            TakeFixtures.Cleanup(root);
            TakeFixtures.Cleanup(otherRoot);
        }
    }

    // the put holds the data before it looks whether the file is there: a removal between the look and the hold made it write a file it counted as there
    [Fact]
    public async Task A_segment_whose_file_was_removed_while_the_put_waited_is_counted()
    {
        (string root, Takebank bank) = await TakeFixtures.NewBankAsync();
        try
        {
            string id = await bank.PutDataAsync(new MemoryStream(Sound));
            string file = Directory.GetFiles(Path.Combine(root, ".ample", "data"), id["sha256:".Length..], SearchOption.AllDirectories).Single();
            Assert.Equal(0, bank.SegmentBytesOnDisk());
            // A segment put waits half a second for a removal and then gives up (it is a cache). This test holds the lock for 300 ms, which a loaded machine
            // stretched past that half second: the put gave up and the test failed, now and then. Here the put waits as long as the test needs
            bank.SegmentWaitMs = 60_000;
            Task<SegmentPut> put;
            using (new FileStream(LockOf(root, id), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
            {
                put = Task.Run(() => bank.PutSegment("pulse:key", 0, 100, 2, Sound));
                await Task.Delay(700);   // test-pattern-ok: a put that looks first has looked long before this; longer than the half second on purpose
                File.Delete(file);
            }

            Assert.True((await put.WaitAsync(TimeSpan.FromMinutes(1))).NewBlob);
            long counted = bank.SegmentBytesOnDisk();
            Assert.True(counted > 0);
            Assert.Equal(bank.RecountSegmentBytes(), counted);
        }
        finally
        {
            TakeFixtures.Cleanup(root);
        }
    }

    // a commit that does not wait at all (a wait of 0) is not one whose wait was cut: it may not write its length over a longer one that still counts
    [Fact]
    public async Task A_wait_of_zero_does_not_shorten_the_mark_of_a_longer_wait_that_ran_out()
    {
        (string root, Takebank bank) = await TakeFixtures.NewBankAsync();
        try
        {
            string id = await bank.PutDataAsync(new MemoryStream(Sound));
            using (new FileStream(LockOf(root, id), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
            {
                bank.LockWaitMs = 1500;
                await Assert.ThrowsAsync<AmpleException>(() => MakeAsync(bank, Sound));
                bank.LockWaitMs = 0;
                await Assert.ThrowsAsync<AmpleException>(() => MakeAsync(bank, Sound, "{\"v\":2}"));
                bank.LockWaitMs = 1500;
                await Assert.ThrowsAsync<AmpleException>(() => MakeAsync(bank, Sound, "{\"v\":3}"));
                Assert.True(HoldFailsIn(root, id, 1500) < 700, "the wait of 1.5 s was waited again");   // test-pattern-ok: at once against 1.5 s
            }
        }
        finally
        {
            TakeFixtures.Cleanup(root);
        }
    }

    // a hold that ended takes nothing new and says so; the caller holds for itself (Takebank: a put that still sees the hold of a flow that is done)
    [Fact]
    public void A_hold_that_ended_gives_false_and_holds_nothing()
    {
        string folder = Directory.CreateTempSubdirectory("ample-holds-").FullName;
        try
        {
            string id = "sha256:" + new string('a', 64);
            DataHolds.Commit hold = new("bank of " + folder, folder, 1000);
            Assert.True(hold.Hold(id));
            hold.Dispose();
            Assert.False(hold.Hold(id));
            using IDisposable? alone = DataHolds.TryAlone("bank of " + folder, folder, id);
            Assert.NotNull(alone);   // neither the name nor the lock file is held
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    // why the lock file does not open decides what a commit says and whether it waits: only another that has it is waited for (LockFile.HeldByAnother). Windows gives a number for it;
    // elsewhere a file that is there and does not open is held
    [Theory]
    [InlineData(32, true, true)]    // a sharing violation
    [InlineData(33, true, true)]    // a lock violation
    [InlineData(59, true, false)]   // the network broke off: nobody has it
    [InlineData(59, false, false)]
    public void Only_a_lock_that_another_has_is_a_clean_up(int code, bool there, bool held)
    {
        string folder = Directory.CreateTempSubdirectory("ample-holds-").FullName, file = Path.Combine(folder, "aa.lock");
        try
        {
            if (there) File.WriteAllText(file, string.Empty);
            int opened = 0;
            FileStream Broken(string path)
            {
                opened++;
                throw new IOException("the open failed", unchecked((int)0x80070000) | code);
            }

            AmpleException said = Assert.Throws<AmpleException>(() => DataHolds.Share(file, 30, Broken));
            Assert.Equal("AMP5601", said.DiagnosticCode);
            bool waits = held || (there && !OperatingSystem.IsWindows());
            Assert.StartsWith(waits ? "Another AMPLE is cleaning up" : "AMPLE cannot make its lock file in " + folder, said.Message, StringComparison.Ordinal);
            Assert.Equal(waits, opened > 1);
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    // a segment is a cache: its put does not wait long for a removal, and fails without a row
    [Fact]
    public async Task A_segment_put_does_not_wait_long_for_a_removal_of_another_process()
    {
        (string root, Takebank bank) = await TakeFixtures.NewBankAsync();
        try
        {
            string id = await bank.PutDataAsync(new MemoryStream(Sound));
            using (new FileStream(LockOf(root, id), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
            {
                long from = Environment.TickCount64;
                AmpleException said = Assert.Throws<AmpleException>(() => bank.PutSegment("pulse:key", 0, 100, 2, Sound));
                Assert.Equal("AMP5601", said.DiagnosticCode);
                Assert.True(Environment.TickCount64 - from < 10_000, "the put waited as long as a commit");   // test-pattern-ok: 500 ms against 30 s
                Assert.Equal(0, bank.SegmentCount());
            }
        }
        finally
        {
            TakeFixtures.Cleanup(root);
        }
    }

    // gives its bytes like a stream that is not a buffer in memory
    private sealed class Unbuffered(byte[] bytes) : MemoryStream(bytes, writable: false)
    {
        public override bool TryGetBuffer(out ArraySegment<byte> buffer)
        {
            buffer = default;
            return false;
        }
    }

    // a lock file that a stopped process left holds nothing
    [Fact]
    public async Task A_lock_file_that_was_left_behind_holds_nothing_back()
    {
        (string root, Takebank bank) = await TakeFixtures.NewBankAsync();
        try
        {
            TakeRecord take = await MakeAsync(bank, Sound);
            string id = take.Data[0].DataId;
            Assert.True(File.Exists(LockOf(root, id)));   // from the commit above, let go of
            bank.Tombstone(take.TakeId, "test");
            List<string> removed = [];
            bank.RemoveDataOfDroppedTakesMany([id], null, removed);
            Assert.Equal([id], removed);
            await WholeAsync(Another(root), await MakeAsync(bank, Sound), id, Sound);
        }
        finally
        {
            TakeFixtures.Cleanup(root);
        }
    }

    // What the lock file costs in the ordinary case, with nobody else at the data: the time of commits of small takes, and of the hold alone with and without
    // its lock file. The numbers go to the file named in AMPLE_MEASURE_OUT (or the temp folder). Not in it: a disk that is slow to open files (a share).
    [MeasureFact("the cost of the lock file per commit")]
    [Trait("Category", "Benchmark")]
    public async Task The_lock_file_costs_a_small_part_of_a_commit()
    {
        const int Takes = 400;
        (string root, Takebank bank) = await TakeFixtures.NewBankAsync();
        try
        {
            byte[][] sounds = [.. Enumerable.Range(0, Takes).Select(i => Encoding.UTF8.GetBytes("small take " + i + " " + new string('s', 2000)))];
            string[] ids = [.. sounds.Select(b => "sha256:" + Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(b)))];
            await MakeAsync(bank, Sound);   // the first commit pays for what is loaded once
            long start = System.Diagnostics.Stopwatch.GetTimestamp();
            for (int i = 0; i < Takes; i++) await MakeAsync(bank, sounds[i], "{\"v\":" + (i + 10) + "}");
            double commit = System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds / Takes;

            string folder = Path.Combine(root, ".ample", "locks", "data");
            double Hold(string? locks)
            {
                long from = System.Diagnostics.Stopwatch.GetTimestamp();
                foreach (string id in ids)
                {
                    using DataHolds.Commit held = new("measure " + root, locks, 1000);
                    held.Hold(id);
                }

                return System.Diagnostics.Stopwatch.GetElapsedTime(from).TotalMilliseconds / Takes;
            }

            _ = Hold(folder);
            double with = Hold(folder), without = Hold(null);
            string said = FormattableString.Invariant(
                $"{Takes} commits of 2 kB: {commit:0.000} ms each; the hold with its lock file {with:0.000} ms, without {without:0.000} ms: {100 * (with - without) / commit:0.0} % of a commit");
            File.WriteAllText(Environment.GetEnvironmentVariable("AMPLE_MEASURE_OUT") ?? Path.Combine(Path.GetTempPath(), "ample-lock-cost.txt"), said + "\n");
        }
        finally
        {
            TakeFixtures.Cleanup(root);
        }
    }

    // how long a hold of the data waits before it fails, for a commit of another takebank object of the project with that wait
    private static long HoldFailsIn(string root, string dataId, int waitMs)
    {
        using DataHolds.Commit hold = new("another object of " + root, Path.Combine(root, ".ample", "locks", "data"), waitMs);
        long from = Environment.TickCount64;
        Assert.Throws<AmpleException>(() => hold.Hold(dataId));
        return Environment.TickCount64 - from;
    }

    private static string[] DataFiles(string root) =>
        [.. Directory.GetFiles(Path.Combine(root, ".ample", "data"), "*", SearchOption.AllDirectories).Select(f => f + " " + new FileInfo(f).Length).Order(StringComparer.Ordinal)];

    private static string LockOf(string root, string dataId) => DataHolds.FileOf(Path.Combine(root, ".ample", "locks", "data"), dataId);

    private static FileStream OtherCommit(string root, string dataId)
    {
        Directory.CreateDirectory(Path.Combine(root, ".ample", "locks", "data"));
        return new FileStream(LockOf(root, dataId), FileMode.OpenOrCreate, FileAccess.Read, FileShare.Read);
    }

    [Fact]
    public async Task Data_that_became_live_stays_and_the_rest_of_the_clean_up_goes_on()
    {
        (string root, Takebank bank) = await TakeFixtures.NewBankAsync();
        try
        {
            TakeRecord live = await MakeAsync(bank, Sound), dropped = await MakeAsync(bank, Encoding.UTF8.GetBytes("another sound"), "{\"v\":2}");
            bank.Tombstone(dropped.TakeId, "test");
            List<string> removed = [];
            bank.RemoveDataOfDroppedTakesMany([live.Data[0].DataId, dropped.Data[0].DataId], null, removed);
            Assert.Equal([dropped.Data[0].DataId], removed);
            await WholeAsync(bank, live, live.Data[0].DataId, Sound);
        }
        finally
        {
            TakeFixtures.Cleanup(root);
        }
    }

    [Fact]
    public async Task What_a_commit_held_back_goes_with_the_next_clean_up_when_the_commit_stops()
    {
        (string root, Takebank bank) = await TakeFixtures.NewBankAsync();
        try
        {
            TakeRecord dropped = await MakeAsync(bank, Sound);
            string id = dropped.Data[0].DataId;
            bank.Tombstone(dropped.TakeId, "test");
            using HeldStream held = new([1, 2, 3]);
            TakeTicket ticket = await bank.BeginAsync(TakeFixtures.Plan("block:lead", "{\"v\":1}"));
            Task<TakeRecord> commit = ticket.CommitAsync([("audio", new MemoryStream(Sound)), ("stem", held)]).AsTask();
            await held.Reached.Task.WaitAsync(TimeSpan.FromMinutes(1));
            List<string> removed = [];
            bank.RemoveDataOfDroppedTakesMany([id], null, removed);
            Assert.Empty(removed);
            held.Go.SetException(new IOException("the disk is gone"));
            await Assert.ThrowsAnyAsync<Exception>(() => commit.WaitAsync(TimeSpan.FromMinutes(1)));
            bank.RemoveDataOfDroppedTakesMany([id], null, removed);
            Assert.Equal([id], removed);
            Assert.Equal(1, Removed(bank, id));
        }
        finally
        {
            TakeFixtures.Cleanup(root);
        }
    }
}
