using System.Text;
using Ample.Audio.IO;
using Ample.Core.Abstractions;
using Ample.Storage.Disks;
using Ample.Storage.Takes;

namespace Ample.Core.Tests;

/// <summary>Extra take folders on other disks (plan D step 8): writes spread over them, reads find every one, a missing one is a miss.</summary>
[Trait("Category", "Takebank")]
public sealed class DataRootsTests
{
    private static byte[] Bytes(string text) => Encoding.UTF8.GetBytes(text);

    private static string Hex(string dataId) => dataId["sha256:".Length..];

    private static byte[] ReadAll(Stream s)
    {
        using (s)
        {
            using MemoryStream ms = new();
            s.CopyTo(ms);
            return ms.ToArray();
        }
    }

    /// <summary>A pool where every folder is a disk of its own, so a write held on one folder makes its queue the longer one.</summary>
    private static TakeWriterPool OwnLanes() => new(folder => (Path.GetFullPath(folder), 1));

    private static void AddExtra(string root, string extra, double capGb = 0) =>
        (StorageSettings.Load(root) with { ExtraRoots = [new DataRoot(extra, capGb)] }).Save(root);

    /// <summary>Holds a write on the project's own take folder until the returned source is set.</summary>
    private static (TaskCompletionSource Release, Task Held) Hold(TakeWriterPool pool, string root)
    {
        TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Task held = pool.RunAsync(Path.Combine(root, ".ample", "data"), async () => { await release.Task.ConfigureAwait(false); return 0; }, CancellationToken.None);
        return (release, held);
    }

    [Fact]
    public void The_folder_with_the_fewest_writes_waiting_wins_among_those_with_room_and_the_first_on_a_tie()
    {
        Assert.Equal("b", DataRoots.Pick([new("a", true, 2), new("b", true, 1), new("c", true, 1)]));
        Assert.Equal("a", DataRoots.Pick([new("a", true, 0), new("b", true, 0)]));
        Assert.Equal("a", DataRoots.Pick([new("a", true, 3), new("b", false, 0)]));
        Assert.Equal("a", DataRoots.Pick([new("a", false, 3), new("b", false, 0)]));
    }

    [Fact]
    public async Task Writes_land_in_both_folders_and_another_takebank_object_reads_both()
    {
        (string root, Takebank bank) = await TakeFixtures.NewBankAsync();
        string extra = Path.Combine(Path.GetDirectoryName(root)!, "cache");
        try
        {
            Directory.CreateDirectory(extra);
            AddExtra(root, extra);
            TakeWriterPool pool = OwnLanes();
            bank.Writers = pool;
            (TaskCompletionSource release, Task held) = Hold(pool, root);
            string there = await bank.PutBufferAsync(Bytes("goes to the extra folder while the own one is busy"));
            release.SetResult();
            await held;
            string here = await bank.PutBufferAsync(Bytes("goes to the own folder when both are free"));

            string slot = DataRoots.FolderOf(new DataRoot(extra, 0), root);
            Assert.True(File.Exists(Path.Combine(slot, Hex(there)[..2], Hex(there))));
            Assert.True(File.Exists(Path.Combine(root, ".ample", "data", Hex(here)[..2], Hex(here))));
            Assert.False(File.Exists(Path.Combine(root, ".ample", "data", Hex(there)[..2], Hex(there))));

            Takebank other = Takebank.Open(new PhysicalFileSystem(), new SystemClock(), root);
            Assert.Equal(Bytes("goes to the extra folder while the own one is busy"), ReadAll(other.OpenData(there)));
            Assert.Equal(Bytes("goes to the own folder when both are free"), ReadAll(other.OpenData(here)));
        }
        finally { TakeFixtures.Cleanup(root); }
    }

    [Fact]
    public async Task A_take_committed_behind_its_build_goes_to_the_extra_folder_when_the_own_disk_is_busy()
    {
        (string root, Takebank bank) = await TakeFixtures.NewBankAsync();
        string extra = Path.Combine(Path.GetDirectoryName(root)!, "cache");
        try
        {
            Directory.CreateDirectory(extra);
            AddExtra(root, extra);
            TakeWriterPool pool = OwnLanes();
            bank.Writers = pool;
            (TaskCompletionSource release, Task held) = Hold(pool, root);
            byte[] audio = Bytes("a take written by the writer of the extra folder");
            TakeTicket ticket = await bank.BeginAsync(TakeFixtures.Plan());
            PendingCommit pending = ticket.CommitBehind([("audio", new MemoryStream(audio, 0, audio.Length, false, true))], "{}", TakeStore.AsConfigured, null,
                CancellationToken.None)!;
            TakeRecord written = await pending.Written.WaitAsync(TimeSpan.FromMinutes(1));
            release.SetResult();
            await held;
            string id = written.Data[0].DataId;
            Assert.True(File.Exists(Path.Combine(DataRoots.FolderOf(new DataRoot(extra, 0), root), Hex(id)[..2], Hex(id))));
            Assert.Equal(audio, ReadAll(bank.OpenData(id)));
        }
        finally { TakeFixtures.Cleanup(root); }
    }

    [Fact]
    public async Task A_missing_extra_folder_gets_no_writes_and_its_takes_are_misses_not_errors_of_another_kind()
    {
        (string root, Takebank bank) = await TakeFixtures.NewBankAsync();
        string extra = Path.Combine(Path.GetDirectoryName(root)!, "cache");
        try
        {
            Directory.CreateDirectory(extra);
            AddExtra(root, extra);
            TakeWriterPool pool = OwnLanes();
            bank.Writers = pool;
            (TaskCompletionSource release, Task held) = Hold(pool, root);
            string there = await bank.PutBufferAsync(Bytes("on the drive that will be unplugged"));
            Directory.Move(extra, extra + "-unplugged");
            string here = await bank.PutBufferAsync(Bytes("written while the extra drive is gone, so to the own folder"));
            release.SetResult();
            await held;

            Assert.True(File.Exists(Path.Combine(root, ".ample", "data", Hex(here)[..2], Hex(here))));
            Assert.False(bank.DataExists(there));
            AmpleException miss = Assert.Throws<AmpleException>(() => bank.OpenData(there));
            Assert.Equal("AMP5221", miss.DiagnosticCode);
        }
        finally { TakeFixtures.Cleanup(root); }
    }

    [Fact]
    public async Task An_extra_folder_over_its_cap_gets_no_new_data()
    {
        (string root, Takebank bank) = await TakeFixtures.NewBankAsync();
        string extra = Path.Combine(Path.GetDirectoryName(root)!, "cache");
        try
        {
            Directory.CreateDirectory(extra);
            File.WriteAllBytes(Path.Combine(extra, "already-there.bin"), new byte[4096]);
            AddExtra(root, extra, capGb: 1024.0 / (1024 * 1024 * 1024));   // 1 KB, and 4 KB are there
            TakeWriterPool pool = OwnLanes();
            bank.Writers = pool;
            (TaskCompletionSource release, Task held) = Hold(pool, root);
            string id = await bank.PutBufferAsync(Bytes("no room in the extra folder, so to the own one even while it is busy"));
            release.SetResult();
            await held;
            Assert.True(File.Exists(Path.Combine(root, ".ample", "data", Hex(id)[..2], Hex(id))));
        }
        finally { TakeFixtures.Cleanup(root); }
    }

    [Fact]
    public void Two_projects_that_share_an_extra_folder_get_a_folder_each_and_a_project_always_the_same_one()
    {
        DataRoot extra = new(Path.Combine(Path.GetTempPath(), "shared-cache"), 0);
        string a = DataRoots.FolderOf(extra, Path.Combine(Path.GetTempPath(), "songs", "a"));
        Assert.Equal(a, DataRoots.FolderOf(extra, Path.Combine(Path.GetTempPath(), "songs", "a") + Path.DirectorySeparatorChar));
        Assert.NotEqual(a, DataRoots.FolderOf(extra, Path.Combine(Path.GetTempPath(), "other", "a")));
        Assert.Equal(extra.Path, Path.GetDirectoryName(a));
        Assert.StartsWith("a-", Path.GetFileName(a), StringComparison.Ordinal);
        Assert.Equal(extra.Path, Path.GetDirectoryName(DataRoots.FolderOf(extra, Path.Combine(Path.GetTempPath(), "x", "..", "..", "evil name & co"))));
    }

    [Fact]
    public async Task Old_settings_read_the_same_and_only_full_paths_become_extra_folders()
    {
        (string root, Takebank _) = await TakeFixtures.NewBankAsync();
        try
        {
            string file = Path.Combine(root, ".ample", "storage.json");
            string moved = Path.Combine(Path.GetDirectoryName(root)!, "moved");
            File.WriteAllText(file, $$"""{ "softLimitGb": 3, "dataPath": {{System.Text.Json.JsonSerializer.Serialize(moved)}}, "movingFrom": ["x"] }""");
            StorageSettings old = StorageSettings.LoadProject(root);   // what the file says; StorageFoldersTests has what counts here
            Assert.Equal(moved, old.DataPath);
            Assert.Equal(["x"], old.MovingFrom);
            Assert.Empty(old.ExtraRoots);

            string full = Path.Combine(Path.GetDirectoryName(root)!, "cache");
            string json = System.Text.Json.JsonSerializer.Serialize(full);
            File.WriteAllText(file, $$"""
                { "extraRoots": [ { "path": {{json}}, "capGb": 9e9 }, { "path": "..\\climb" }, { "path": "relative" }, { "path": {{json}} }, 5, { "capGb": 2 } ] }
                """);
            StorageSettings read = StorageSettings.LoadProject(root);
            Assert.Equal([new DataRoot(full, 100_000)], read.ExtraRoots);
            read.Save(root);
            Assert.Equal(read.ExtraRoots, StorageSettings.LoadProject(root).ExtraRoots);
        }
        finally { TakeFixtures.Cleanup(root); }
    }

    [Fact]
    public async Task A_move_into_an_extra_folder_is_refused()
    {
        (string root, Takebank bank) = await TakeFixtures.NewBankAsync();
        string extra = Path.Combine(Path.GetDirectoryName(root)!, "cache");
        try
        {
            Directory.CreateDirectory(extra);
            AddExtra(root, extra);
            StorageService service = new(bank, root, Path.Combine(root, ".ample", "history.db"), new SystemClock());
            AmpleException refused = await Assert.ThrowsAsync<AmpleException>(() => service.MoveAsync(Path.Combine(extra, "inside"), null, CancellationToken.None));
            Assert.Equal("AMP5603", refused.DiagnosticCode);
        }
        finally { TakeFixtures.Cleanup(root); }
    }
}
