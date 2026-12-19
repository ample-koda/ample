using Ample.Storage.Takes;
using Ample.Testing;

namespace Ample.Core.Tests;

/// <summary>
/// A clean-up tombstones its takes first and removes their data after; a stop in between left that data on disk, and no later plan looked at it (8.0 GB in one
/// project, 2026-12-19). Every clean-up of the whole project takes the data that only dropped takes use; data a live take or a Pulse segment uses stays.
/// </summary>
[Trait("Category", "Takebank")]
public sealed class StorageDroppedDataTests
{
    private static readonly DateTimeOffset Later = new(2026, 10, 3, 9, 0, 0, TimeSpan.Zero);

    private static StorageService Service(string root, Takebank bank) =>
        new(bank, root, Path.Combine(root, ".ample", "history.db"), new FakeClock(Later));

    private static async Task<string> MakeAsync(Takebank bank, string block, string settings, string sound)
    {
        TakeTicket ticket = await bank.BeginAsync(TakeFixtures.Plan(block, settings));
        return (await ticket.CommitAsync([("audio", TakeFixtures.Bytes(sound))])).TakeId;
    }

    // blocks with an old and a new take each, and a clean-up that tombstoned the old takes but removed none of their data (it stopped there)
    private static async Task<List<string>> LeftBehindAsync(string root, Takebank bank, int blocks)
    {
        for (int i = 0; i < blocks; i++)
        {
            await MakeAsync(bank, $"block:b{i}", "{\"v\":1}", $"old {i} " + new string('o', 300));
            await MakeAsync(bank, $"block:b{i}", "{\"v\":2}", $"new {i} " + new string('n', 300));
        }

        StorageCleanPlan first = Service(root, bank).Plan();
        Assert.Equal(blocks, first.DataIds.Count);
        bank.TombstoneMany(first.TakeIds, "storage clean-up");
        Assert.All(first.DataIds, d => Assert.True(bank.DataExists(d)));
        return [.. first.DataIds];
    }

    [Fact]
    public async Task The_data_a_stopped_clean_up_left_is_found_and_removed_by_the_next()
    {
        (string root, Takebank bank) = await TakeFixtures.NewBankAsync();
        try
        {
            List<string> left = await LeftBehindAsync(root, bank, 3);
            StorageService service = Service(root, bank);
            StorageCleanPlan plan = service.Plan();
            Assert.Empty(plan.TakeIds);
            Assert.Equal(left, plan.DataIds);   // before the fix: an empty plan, the data stayed for good
            StorageLine line = Assert.Single(plan.ByReason);
            Assert.Equal(StorageService.DroppedReason, line.Name);
            Assert.Equal(3, line.Takes);
            Assert.Equal(plan.Bytes, line.Bytes);
            Assert.Equal(plan.Bytes, service.Overview().ByReason.Single(l => l.Name == StorageService.DroppedReason).Bytes);
            StorageProgress end = await service.RunAsync(plan, null, CancellationToken.None);
            Assert.All(left, d => Assert.False(bank.DataExists(d)));
            Assert.Equal(plan.Bytes, end.Bytes);
            Assert.Empty(Service(root, bank).Plan().DataIds);
        }
        finally
        {
            TakeFixtures.Cleanup(root);
        }
    }

    [Fact]
    public async Task Data_a_live_take_or_a_segment_also_uses_is_not_dropped_data()
    {
        (string root, Takebank bank) = await TakeFixtures.NewBankAsync();
        try
        {
            List<string> left = await LeftBehindAsync(root, bank, 3);
            string revived = left[0], shared = left[1];
            string other = await MakeAsync(bank, "block:other", "{\"v\":9}", "old 0 " + new string('o', 300));   // a live take with the same content as the first
            Assert.Contains(bank.GetTake(other).Data, d => d.DataId == revived);
            byte[] bytes = File.ReadAllBytes(Directory.EnumerateFiles(Path.Combine(root, ".ample", "data"), shared["sha256:".Length..], SearchOption.AllDirectories).Single());
            Assert.Equal(shared, bank.PutSegment("pulse:key", 0, 100, 2, bytes).DataId);
            StorageCleanPlan plan = Service(root, bank).Plan();
            Assert.Equal([left[2]], plan.DataIds);
            await Service(root, bank).RunAsync(plan, null, CancellationToken.None);
            Assert.True(bank.DataExists(revived));
            Assert.True(bank.DataExists(shared));
            Assert.False(bank.DataExists(left[2]));
        }
        finally
        {
            TakeFixtures.Cleanup(root);
        }
    }

    [Fact]
    public async Task A_clean_up_of_one_song_or_of_other_reasons_leaves_dropped_data()
    {
        (string root, Takebank bank) = await TakeFixtures.NewBankAsync();
        try
        {
            List<string> left = await LeftBehindAsync(root, bank, 2);
            StorageService service = Service(root, bank);
            StorageCleanPlan song = service.PlanSong(new HashSet<string>(StringComparer.Ordinal) { "voice lead" });
            Assert.NotEmpty(song.DataIds);   // the song's own takes go (the fixture names every block "voice lead")
            Assert.All(left, d => Assert.DoesNotContain(d, song.DataIds));
            Assert.Empty(service.Plan(new HashSet<string>(StringComparer.Ordinal) { "superseded" }).DataIds);
            Assert.Equal(2, service.Plan(new HashSet<string>(StringComparer.Ordinal) { StorageService.DroppedReason }).DataIds.Count);
        }
        finally
        {
            TakeFixtures.Cleanup(root);
        }
    }
}
