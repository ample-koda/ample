using Ample.Storage.Takes;
using Ample.Testing;

namespace Ample.Core.Tests;

/// <summary>
/// The clean-up removes data in batches (review of #2888): what its progress calls freed is what left the data folder, never a blob that stayed (a Pulse
/// segment owns it too, a stop came first, the archive refused it), also when the data lives in a folder outside the project.
/// </summary>
[Trait("Category", "Takebank")]
public sealed class StorageCleanBatchTests
{
    private static readonly DateTimeOffset Later = new(2026, 10, 3, 9, 0, 0, TimeSpan.Zero);

    private static StorageService Service(string root, Takebank bank) =>
        new(bank, root, Path.Combine(root, ".ample", "history.db"), new FakeClock(Later));

    private static async Task<string> MakeAsync(Takebank bank, string block, string settings, string sound)
    {
        TakeTicket ticket = await bank.BeginAsync(TakeFixtures.Plan(block, settings));
        return (await ticket.CommitAsync([("audio", TakeFixtures.Bytes(sound))])).TakeId;
    }

    // blocks with an old and a new take each; the clean-up drops the old ones (which one is old depends on the id order when the clock stands still)
    private static async Task VictimsAsync(Takebank bank, int blocks)
    {
        for (int i = 0; i < blocks; i++)
        {
            await MakeAsync(bank, $"block:b{i}", "{\"v\":1}", $"old {i} " + new string('o', 300));
            await MakeAsync(bank, $"block:b{i}", "{\"v\":2}", $"new {i} " + new string('n', 300));
        }
    }

    private sealed class SyncProgress<T>(Action<T> action) : IProgress<T>
    {
        public void Report(T value) => action(value);
    }

    // the blobs of the plan that are on disk now, with their sizes
    private static Dictionary<string, long> OnDisk(Takebank bank, StorageCleanPlan plan) =>
        plan.DataIds.Where(bank.DataExists).ToDictionary(d => d, bank.DiskSizeOfData);

    [Fact]
    public async Task A_blob_a_segment_owns_too_stays_and_is_not_counted_as_freed()
    {
        (string root, Takebank bank) = await TakeFixtures.NewBankAsync();
        try
        {
            await VictimsAsync(bank, 2);
            StorageService service = Service(root, bank);
            StorageCleanPlan plan = service.Plan();
            Dictionary<string, long> before = OnDisk(bank, plan);
            Assert.Equal(2, before.Count);
            string shared = before.Keys.First();
            string sound = bank.GetTake(service.Classify().Single(t => !t.Protected && bank.GetTake(t.TakeId).Data[0].DataId == shared).TakeId).Data[0].DataId;
            Assert.Equal(shared, sound);
            Assert.Equal(shared, bank.PutSegment("pulse:key", 0, 100, 2, File.ReadAllBytes(BlobFile(root, shared))).DataId);   // Pulse keeps the same content
            StorageProgress end = await service.RunAsync(plan, null, CancellationToken.None);
            Assert.True(bank.DataExists(shared));
            Assert.Equal(before.Where(b => b.Key != shared).Sum(b => b.Value), end.Bytes);   // before the fix: both blobs counted as freed
            Assert.Equal(end.Bytes, end.TotalBytes);
        }
        finally
        {
            TakeFixtures.Cleanup(root);
        }
    }

    [Fact]
    public async Task A_stop_between_batches_counts_only_what_left_and_keeps_the_rest()
    {
        (string root, Takebank bank) = await TakeFixtures.NewBankAsync();
        try
        {
            await VictimsAsync(bank, 101);   // one batch more than fits in one
            StorageService service = Service(root, bank);
            StorageCleanPlan plan = service.Plan();
            Dictionary<string, long> before = OnDisk(bank, plan);
            Assert.Equal(101, before.Count);
            using CancellationTokenSource stop = new();
            StorageProgress? last = null;
            SyncProgress<StorageProgress> progress = new(p =>
            {
                last = p;
                if (p.Bytes > 0) stop.Cancel();   // after the first batch of files
            });
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.RunAsync(plan, progress, stop.Token));
            Dictionary<string, long> gone = before.Where(b => !bank.DataExists(b.Key)).ToDictionary();
            Assert.Equal(100, gone.Count);
            Assert.Equal(gone.Values.Sum(), last!.Bytes);
        }
        finally
        {
            TakeFixtures.Cleanup(root);
        }
    }

    [Fact]
    public async Task An_archive_that_refuses_a_file_halfway_reports_only_the_files_it_took()
    {
        (string root, Takebank bank) = await TakeFixtures.NewBankAsync();
        string archive = Path.Combine(Directory.CreateTempSubdirectory("ample-arch-").FullName, "a");
        try
        {
            await VictimsAsync(bank, 3);
            new StorageSettings(10, 0, 60, null, archive, "compressed", true).Save(root);
            StorageService service = Service(root, bank);
            StorageCleanPlan plan = service.Plan();
            Dictionary<string, long> before = OnDisk(bank, plan);
            string refused = before.Keys.ElementAt(1);
            string hex = refused["sha256:".Length..];
            Directory.CreateDirectory(Path.Combine(archive, hex[..2], hex));   // a folder where the file must go: the move fails
            StorageProgress? last = null;
            Exception? failed = await Record.ExceptionAsync(() => service.RunAsync(plan, new SyncProgress<StorageProgress>(p => last = p), CancellationToken.None));
            Assert.True(failed is IOException or UnauthorizedAccessException, failed?.ToString());
            Assert.True(bank.DataExists(refused));
            Dictionary<string, long> gone = before.Where(b => !bank.DataExists(b.Key)).ToDictionary();
            Assert.Single(gone);   // the one before the refused file; the one after it was not tried
            Assert.Equal(gone.Values.Sum(), last!.Bytes);   // before the fix: the batch failed before its progress, so the moved file was not counted
        }
        finally
        {
            Directory.Delete(Path.GetDirectoryName(archive)!, true);
            TakeFixtures.Cleanup(root);
        }
    }

    [Fact]
    public async Task Data_in_a_folder_outside_the_project_is_removed_there_and_counted()
    {
        (string root, Takebank bank) = await TakeFixtures.NewBankAsync();
        string outside = Path.Combine(Directory.CreateTempSubdirectory("ample-takes-").FullName, "takes");
        try
        {
            new StorageSettings(10, 0, 60, outside, null, "compressed", true).Save(root);
            await VictimsAsync(bank, 2);
            StorageService service = Service(root, bank);
            StorageCleanPlan plan = service.Plan();
            Dictionary<string, long> before = OnDisk(bank, plan);
            Assert.Equal(2, before.Count);
            Assert.All(before.Keys, d => Assert.True(File.Exists(BlobFile(root, d)) && BlobFile(root, d).StartsWith(outside, StringComparison.Ordinal)));
            StorageProgress end = await service.RunAsync(plan, null, CancellationToken.None);
            Assert.All(before.Keys, d => Assert.False(bank.DataExists(d)));
            Assert.Equal(before.Values.Sum(), end.Bytes);
        }
        finally
        {
            Directory.Delete(Path.GetDirectoryName(outside)!, true);
            TakeFixtures.Cleanup(root);
        }
    }

    // the file of a blob where the bank keeps it (the project's data folder, or the folder the settings name)
    private static string BlobFile(string root, string dataId)
    {
        string hex = dataId["sha256:".Length..];
        string folder = StorageSettings.Load(root).DataPath is { Length: > 0 } outside ? outside : Path.Combine(root, ".ample", "data");
        return Directory.GetFiles(folder, hex + "*", SearchOption.AllDirectories).Single();
    }
}
