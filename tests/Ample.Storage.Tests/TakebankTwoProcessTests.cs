using System.Diagnostics;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using Ample.Audio.IO;
using Ample.Core.Abstractions;
using Ample.Storage.Takes;
using Microsoft.Data.Sqlite;

namespace Ample.Core.Tests;

/// <summary>
/// A clean-up and a commit of the same data in two real processes (the second one is tests/Ample.Storage.TestProcess): whichever comes first, the commit ends
/// with its data on the disk or with an error, never with rows that name a file that is gone.
/// </summary>
[Trait("Category", "Takebank")]
public sealed class TakebankTwoProcessTests
{
    private static readonly byte[] Sound = Encoding.UTF8.GetBytes("the sound of two processes " + new string('p', 400));

    /// <summary>The other process: it says "held" where it stops, and goes on when it is told.</summary>
    private sealed class Other : IDisposable
    {
        private readonly Process process;

        private Other(Process process) => this.process = process;

        public static Other Start(params string[] args)
        {
            string here = AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            string program = Path.Combine(here.Replace("Ample.Storage.Tests", "Ample.Storage.TestProcess", StringComparison.Ordinal), "Ample.Storage.TestProcess.dll");
            Assert.True(File.Exists(program), program + " is not built");
            ProcessStartInfo start = new("dotnet") { RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
            start.ArgumentList.Add(program);
            foreach (string arg in args) start.ArgumentList.Add(arg);
            return new Other(Process.Start(start)!);
        }

        public async Task<string> LineAsync()
        {
            string? line = await process.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromMinutes(1));   // test-pattern-ok: liveness bound
            return line ?? "ended: " + await process.StandardError.ReadToEndAsync();
        }

        public void Go() => process.StandardInput.WriteLine("go");

        public void Dispose()
        {
            try
            {
                if (!process.HasExited) process.Kill();
                process.WaitForExit(10_000);   // its files are let go of before the test deletes the project
            }
            catch (InvalidOperationException)
            {
            }

            process.Dispose();
        }
    }

    private static Takebank Another(string root) => Takebank.Open(new PhysicalFileSystem(), new SystemClock(), root);

    private static async Task<TakeRecord> MakeAsync(Takebank bank, byte[] sound, string settings = "{\"v\":1}") =>
        await (await bank.BeginAsync(TakeFixtures.Plan("block:lead", settings))).CommitAsync([("audio", new MemoryStream(sound))]);

    private static async Task<string> DroppedAsync(Takebank bank)
    {
        TakeRecord dropped = await MakeAsync(bank, Sound);
        bank.Tombstone(dropped.TakeId, "test");
        return dropped.Data[0].DataId;
    }

    private static long Removed(Takebank bank, string dataId)
    {
        using SqliteConnection c = bank.OpenConnection();
        using SqliteCommand cmd = c.CreateCommand();
        cmd.CommandText = "SELECT removed FROM data WHERE data_id = $id";
        cmd.Parameters.AddWithValue("$id", dataId);
        return (long)cmd.ExecuteScalar()!;
    }

    private static async Task WholeAsync(Takebank bank, TakeRecord take, string dataId)
    {
        Assert.Contains(take.Data, d => d.DataId == dataId);
        Assert.False(bank.GetTake(take.TakeId).Tombstoned);
        using (Stream s = bank.OpenData(dataId))
        {
            using MemoryStream all = new();
            s.CopyTo(all);
            Assert.Equal(Sound, all.ToArray());
        }

        Assert.Equal(0, Removed(bank, dataId));
        Assert.Empty(await bank.VerifyAsync(take.TakeId));
    }

    [Fact]
    public async Task A_commit_that_comes_while_a_slow_clean_up_of_another_process_is_at_its_data_ends_with_the_data_on_disk()
    {
        (string root, Takebank bank) = await TakeFixtures.NewBankAsync();
        try
        {
            string id = await DroppedAsync(bank);
            using Other cleaner = Other.Start("clean", root, id);
            Assert.Equal("held", await cleaner.LineAsync());   // it decided that the file goes, and has not deleted it yet
            Task<TakeRecord> commit = Task.Run(() => MakeAsync(bank, Sound));
            await Task.WhenAny(commit, Task.Delay(3000));   // test-pattern-ok: longer than a commit once waited before it went on without the lock
            cleaner.Go();
            Assert.Equal("removed 1 left 0", await cleaner.LineAsync());
            await WholeAsync(Another(root), await commit.WaitAsync(TimeSpan.FromMinutes(1)), id);
        }
        finally
        {
            TakeFixtures.Cleanup(root);
        }
    }

    // The clean-up outlasts every wait there is (a process that is suspended): no commit goes on, each fails with nothing stored. There is no other end:
    // no copy is kept beside the file and nothing is put back later.
    [Fact]
    public async Task A_clean_up_of_another_process_that_outlasts_every_wait_fails_each_commit_with_nothing_stored()
    {
        (string root, Takebank bank) = await TakeFixtures.NewBankAsync();
        try
        {
            string id = await DroppedAsync(bank);
            using Other cleaner = Other.Start("clean", root, id);
            Assert.Equal("held", await cleaner.LineAsync());
            bank.LockWaitMs = 300;
            foreach (string settings in new[] { "{\"v\":1}", "{\"v\":2}", "{\"v\":3}" })
            {
                AmpleException said = await Assert.ThrowsAsync<AmpleException>(() => MakeAsync(bank, Sound, settings));
                Assert.Equal("AMP5601", said.DiagnosticCode);
                Assert.All(bank.ListTakes(), t => Assert.True(t.Tombstoned));   // no rows that name data on its way out
                Assert.Empty(Directory.GetFiles(Path.Combine(root, ".ample", "tmp"), "*", SearchOption.AllDirectories));   // and no copy on its way in
            }

            cleaner.Go();
            Assert.Equal("removed 1 left 0", await cleaner.LineAsync());
            Assert.False(bank.DataExists(id));
            await WholeAsync(Another(root), await MakeAsync(bank, Sound), id);
        }
        finally
        {
            TakeFixtures.Cleanup(root);
        }
    }

    // A segment of the cache waits half a second for a removal and then gives up. That may not count for a take, which waits 30 s: the take still waits.
    [Fact]
    public async Task A_segment_put_that_gave_up_does_not_make_a_take_of_the_same_data_fail_at_once()
    {
        (string root, Takebank bank) = await TakeFixtures.NewBankAsync();
        try
        {
            string id = await DroppedAsync(bank);
            using Other cleaner = Other.Start("clean", root, id);
            Assert.Equal("held", await cleaner.LineAsync());
            AmpleException gaveUp = Assert.Throws<AmpleException>(() => bank.PutSegment("pulse:key", 0, 100, 2, Sound));   // the same data, so the same lock file
            Assert.Equal("AMP5601", gaveUp.DiagnosticCode);
            Task<TakeRecord> commit = Task.Run(() => MakeAsync(bank, Sound));
            await Task.Delay(1000);   // test-pattern-ok: the clean-up goes on a second later, well inside the wait of a take
            Assert.False(commit.IsCompleted, "the take did not wait: " + (commit.Exception?.GetBaseException().Message ?? "it is stored already"));
            cleaner.Go();
            Assert.Equal("removed 1 left 0", await cleaner.LineAsync());
            await WholeAsync(Another(root), await commit.WaitAsync(TimeSpan.FromMinutes(1)), id);
        }
        finally
        {
            TakeFixtures.Cleanup(root);
        }
    }

    // The folder of the lock files takes no new file for this account. Neither side goes on without the lock: a commit fails, a clean-up leaves the data.
    [CanRefuseFilesFact]
    public async Task Where_no_lock_file_can_be_made_a_commit_of_another_process_fails_and_a_clean_up_here_leaves_the_data()
    {
        (string root, Takebank bank) = await TakeFixtures.NewBankAsync();
        string sound = Path.Combine(Path.GetDirectoryName(root)!, "sound.bin");
        try
        {
            string id = await DroppedAsync(bank);
            File.WriteAllBytes(sound, Sound);
            File.Delete(DataHolds.FileOf(Locks(root), id));
            using (NoNewFiles.In(Locks(root)))
            {
                using Other committer = Other.Start("commit", root, sound);
                string line = await committer.LineAsync();
                Assert.StartsWith("error AMP5601 ", line, StringComparison.Ordinal);
                Assert.Contains("AMPLE cannot make its lock file in " + Locks(root) + ".", line, StringComparison.Ordinal);
                List<string> removed = [], left = [];
                bank.RemoveDataOfDroppedTakesMany([id], null, removed, left);
                Assert.Empty(removed);
                Assert.Equal([id], left);
            }

            Assert.All(bank.ListTakes(), t => Assert.True(t.Tombstoned));
            Assert.True(bank.DataExists(id));
            await WholeAsync(Another(root), await MakeAsync(bank, Sound), id);   // with the folder as it was, both work again
        }
        finally
        {
            TakeFixtures.Cleanup(root);
        }
    }

    // One process has its lock file (it was made while that was allowed), the other cannot make the one it needs: the first is protected, the second stores nothing.
    [CanRefuseFilesFact]
    public async Task A_process_that_has_its_lock_file_is_protected_and_one_that_cannot_make_its_own_stores_nothing()
    {
        (string root, Takebank bank) = await TakeFixtures.NewBankAsync();
        string sound = Path.Combine(Path.GetDirectoryName(root)!, "sound.bin");
        try
        {
            string id = await DroppedAsync(bank);
            File.WriteAllBytes(sound, Sound);
            // a sound whose data has another lock file than the two outputs of the other process
            byte[] taken = [SHA256.HashData(Sound)[0], SHA256.HashData([1, 2, 3])[0]];
            byte[] elsewhere = Enumerable.Range(0, 1000).Select(i => Encoding.UTF8.GetBytes("another sound " + i)).First(b => !taken.Contains(SHA256.HashData(b)[0]));
            // the other process stores two outputs: the sound and three bytes. The lock file of the second is made here, while that is allowed
            string second = "sha256:" + Convert.ToHexStringLower(SHA256.HashData([1, 2, 3]));
            File.WriteAllBytes(DataHolds.FileOf(Locks(root), second), []);
            using Other committer = Other.Start("commit", root, sound);
            Assert.Equal("held", await committer.LineAsync());
            using (NoNewFiles.In(Locks(root)))
            {
                AmpleException said = await Assert.ThrowsAsync<AmpleException>(() => MakeAsync(bank, elsewhere, "{\"v\":2}"));
                Assert.Equal("AMP5601", said.DiagnosticCode);
                List<string> removed = [], left = [];
                bank.RemoveDataOfDroppedTakesMany([id], null, removed, left);   // the lock file of this data is there and the other process has it
                Assert.Empty(removed);
                Assert.Equal([id], left);
                committer.Go();
                string line = await committer.LineAsync();
                Assert.StartsWith("committed sha256:", line, StringComparison.Ordinal);
                await WholeAsync(Another(root), bank.GetTake(line["committed ".Length..]), id);
            }

            Assert.Single(bank.ListTakes(), t => !t.Tombstoned);
        }
        finally
        {
            TakeFixtures.Cleanup(root);
        }
    }

    // The history of another process (the web server beside the command line): its checkpoint is stopped with a file put and no row that names it yet.
    [Fact]
    public async Task A_clean_up_here_between_the_put_of_a_checkpoint_of_another_process_and_its_row_leaves_the_data()
    {
        (string root, Takebank bank) = await TakeFixtures.NewBankAsync();
        try
        {
            string id = await DroppedAsync(bank);
            File.WriteAllBytes(Path.Combine(root, "a.amplet"), Sound);   // a file of the project with the bytes of the dropped take's data
            File.WriteAllText(Path.Combine(root, "b.amplet"), "another file");
            using Other history = Other.Start("checkpoint", root, "b.amplet");
            bool held = false;
            List<string> removed = [], left = [];
            string line = await history.LineAsync();
            while (line == "held")
            {
                // stopped before it reads the second file: when the first one is put, its lock file is taken
                if (!held && !CanHaveAlone(root, id))
                {
                    held = true;
                    bank.RemoveDataOfDroppedTakesMany([id], null, removed, left);
                }

                history.Go();
                line = await history.LineAsync();
            }

            Assert.StartsWith("checkpointed node:", line, StringComparison.Ordinal);
            Assert.True(held, "the checkpoint never held the data it had put");
            Assert.Empty(removed);
            Assert.Equal([id], left);
            // its row is in: the history owns the data, the clean-up here sees that and leaves it
            Assert.Contains(id, Another(root).HistoryData());
            bank.RemoveDataOfDroppedTakesMany([id], null, removed);
            Assert.Empty(removed);
            using Stream s = bank.OpenData(id);
            Assert.Equal(Sound.Length, s.Length);
        }
        finally
        {
            TakeFixtures.Cleanup(root);
        }
    }

    // The clean-up of the history has the lock of the history for its whole run, also against another process: a checkpoint there does not land in the middle.
    // The clean-up here is stopped just before its file goes; the checkpoint of the other process has the same content as that file.
    [Fact]
    public async Task A_checkpoint_of_another_process_waits_for_a_clean_up_of_the_history_here_and_lands_whole()
    {
        using SemaphoreSlim reached = new(0), go = new(0);
        string? stopAt = null;
        using HistoryRig r = await HistoryRig.CreateWithBankAsync(
            disk => new Ample.Testing.HookedFileSystem(disk)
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
        const string Text = "what the dropped branch held, and what the other process saves again\n";
        await r.History.ForkAsync("experiment");
        await r.History.GoAsync("experiment");
        r.Write("song.amplet", Text);
        await r.History.CheckpointAsync("experiment work");
        await r.History.GoAsync("garage");
        await r.History.DropLineAsync("experiment", "done");
        string shared = r.History.PlanCleanup().Blobs.Single();
        Volatile.Write(ref stopAt, shared["sha256:".Length..]);
        // the clean-up itself, without its record in the journal: a project has one writer of the journal, and here that is the other process
        Ample.Storage.History.CleanupPlan plan = r.History.PlanCleanup();
        Task clean = Task.Run(() => r.History.ExecuteCleanup(plan, "space"));
        Assert.True(await reached.WaitAsync(TimeSpan.FromMinutes(1)));

        r.Write("song.amplet", Text);
        using Other history = Other.Start("checkpoint", r.Root, "-");   // it stops nowhere of its own
        Task<string> line = history.LineAsync();
        await Task.Delay(1500);   // test-pattern-ok: a checkpoint that does not wait is done long before this
        Assert.False(line.IsCompleted, "the checkpoint of the other process landed in the middle of the clean-up");
        go.Release();
        await clean.WaitAsync(TimeSpan.FromMinutes(1));
        Assert.StartsWith("checkpointed node:", await line, StringComparison.Ordinal);
        Assert.Equal(Text, await r.History.ReadFileAsync("garage", "song.amplet"));   // put again after the clean-up removed the file
        Assert.Contains(shared, Another(r.Root).HistoryData());
    }

    private static bool CanHaveAlone(string root, string dataId)
    {
        try
        {
            using FileStream alone = new(DataHolds.FileOf(Locks(root), dataId), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            return true;
        }
        catch (IOException)
        {
            return false;
        }
    }

    private static string Locks(string root) => Path.Combine(root, ".ample", "locks", "data");

    /// <summary>A folder that takes no new file for this account, until it is disposed. On Windows a deny rule, elsewhere the mode of the folder.</summary>
    private sealed class NoNewFiles : IDisposable
    {
        private readonly string folder;
        private readonly Action restore;

        private NoNewFiles(string folder, Action restore)
        {
            this.folder = folder;
            this.restore = restore;
        }

        public static NoNewFiles In(string folder)
        {
            Directory.CreateDirectory(folder);
            return new NoNewFiles(folder, OperatingSystem.IsWindows() ? Deny(folder) : ReadOnly(folder));
        }

        /// <summary>Gets whether this account can be refused: an administrator of Linux (root) writes in every folder.</summary>
        public static bool Works()
        {
            string folder = Directory.CreateTempSubdirectory("ample-refuse-").FullName;
            try
            {
                using (In(folder))
                {
                    try
                    {
                        File.WriteAllText(Path.Combine(folder, "new"), "x");
                        return false;
                    }
                    catch (UnauthorizedAccessException)
                    {
                        return true;
                    }
                }
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        [SupportedOSPlatform("windows")]
        private static Action Deny(string folder)
        {
            DirectoryInfo info = new(folder);
            FileSystemAccessRule rule = new(WindowsIdentity.GetCurrent().User!, FileSystemRights.CreateFiles, AccessControlType.Deny);
            DirectorySecurity security = info.GetAccessControl();
            security.AddAccessRule(rule);
            info.SetAccessControl(security);
            return () =>
            {
                DirectorySecurity now = info.GetAccessControl();
                now.RemoveAccessRule(rule);
                info.SetAccessControl(now);
            };
        }

        [UnsupportedOSPlatform("windows")]
        private static Action ReadOnly(string folder)
        {
            UnixFileMode was = File.GetUnixFileMode(folder);
            File.SetUnixFileMode(folder, UnixFileMode.UserRead | UnixFileMode.UserExecute);
            return () => RestoreMode(folder, was);
        }

        [UnsupportedOSPlatform("windows")]
        private static void RestoreMode(string folder, UnixFileMode was) => File.SetUnixFileMode(folder, was);

        public void Dispose()
        {
            restore();
            _ = folder;
        }
    }

    /// <summary>A test that needs a folder that refuses new files for this account.</summary>
    private sealed class CanRefuseFilesFactAttribute : FactAttribute
    {
        private static readonly Lazy<bool> Can = new(NoNewFiles.Works);

        public CanRefuseFilesFactAttribute()
        {
            if (!Can.Value) Skip = "this account writes in every folder (root), so a folder cannot refuse it a lock file";
        }
    }

    [Fact]
    public async Task A_clean_up_that_comes_while_a_commit_of_another_process_has_no_rows_yet_leaves_its_data()
    {
        (string root, Takebank bank) = await TakeFixtures.NewBankAsync();
        string sound = Path.Combine(Path.GetDirectoryName(root)!, "sound.bin");
        try
        {
            string id = await DroppedAsync(bank);
            File.WriteAllBytes(sound, Sound);
            using Other committer = Other.Start("commit", root, sound);
            Assert.Equal("held", await committer.LineAsync());   // the sound is stored (found there), no row names it
            List<string> removed = [], left = [];
            bank.RemoveDataOfDroppedTakesMany([id], null, removed, left);
            bank.RemoveDataOfDroppedTakes(id, null);
            Assert.Empty(removed);
            Assert.Equal([id], left);
            committer.Go();
            string line = await committer.LineAsync();
            Assert.StartsWith("committed sha256:", line, StringComparison.Ordinal);
            await WholeAsync(Another(root), bank.GetTake(line["committed ".Length..]), id);
        }
        finally
        {
            TakeFixtures.Cleanup(root);
        }
    }
}
