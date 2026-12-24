using System.Text.Json;
using Ample.Audio.IO;
using Ample.Storage.Projects;
using Ample.Storage.Takes;
using Ample.Testing;

namespace Ample.Core.Tests;

/// <summary>
/// The takebank kept under its soft limit (2026-12-19, <see cref="StorageSettings.AutoClean"/>): the data of dropped takes goes first, then the reclaimable takes
/// from the oldest on, only as many as it takes; protected takes never go. The settings keep what a request does not name.
/// </summary>
[Trait("Category", "Takebank")]
public sealed class StorageBudgetTests
{
    private static readonly DateTimeOffset Start = new(2026, 10, 2, 9, 0, 0, TimeSpan.Zero);

    private static async Task<(string Root, Takebank Bank, FakeClock Clock)> BankAsync()
    {
        string root = Path.Combine(Directory.CreateTempSubdirectory("ample-budget-").FullName, "proj");
        using OpenProject project = await ProjectStore.CreateAsync(new PhysicalFileSystem(), new SystemClock(), new GuidV7Generator(), root, "budget test");
        FakeClock clock = new(Start);
        return (root, Takebank.Open(new PhysicalFileSystem(), clock, root), clock);
    }

    private static StorageService Service(string root, Takebank bank) =>
        new(bank, root, Path.Combine(root, ".ample", "history.db"), new FakeClock(Start.AddDays(1)));

    [Fact]
    public async Task The_overview_stops_when_asked_and_counts_the_ai_files_once_for_its_line_and_its_limit()
    {
        (string root, Takebank bank, _) = await BankAsync();
        try
        {
            await MakeAsync(bank, "a", "{}", "one");
            string ai = Path.Combine(root, ".ample", "ai");
            Directory.CreateDirectory(ai);
            await File.WriteAllBytesAsync(Path.Combine(ai, "model.bin"), new byte[1234]);
            await File.WriteAllBytesAsync(Path.Combine(root, ".ample", "tmp", "left.bin"), new byte[5]);
            using CancellationTokenSource stop = new();
            int asked = 0;
            Assert.Equal(1234, Service(root, bank).Overview(null, stop.Token).AiBytes);
            Assert.Equal(7, Service(root, bank).Overview(() => { asked++; return 7; }, stop.Token).AiBytes);
            Assert.Equal(1, asked);
            Assert.ThrowsAny<OperationCanceledException>(() => Service(root, bank).Overview(() => { stop.Cancel(); return 0; }, stop.Token));
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            Directory.Delete(root, true);
        }
    }

    private static async Task<string> MakeAsync(Takebank bank, string block, string settings, string sound)
    {
        TakeTicket ticket = await bank.BeginAsync(TakeFixtures.Plan(block, settings));
        return (await ticket.CommitAsync([("audio", TakeFixtures.Bytes(sound))])).TakeId;
    }

    // four blocks: an old take each (made one minute apart, block 0 first), then a new take each
    private static async Task<List<string>> OldTakesAsync(Takebank bank, FakeClock clock)
    {
        List<string> old = [];
        for (int i = 0; i < 4; i++)
        {
            old.Add(await MakeAsync(bank, $"block:b{i}", "{\"v\":1}", $"old {i} " + new string('o', 300)));
            clock.Advance(TimeSpan.FromMinutes(1));
        }

        for (int i = 0; i < 4; i++)
        {
            await MakeAsync(bank, $"block:b{i}", "{\"v\":2}", $"new {i} " + new string('n', 300));
        }

        return old;
    }

    private static long SizeOf(Takebank bank, string takeId) => bank.GetTake(takeId).Data.Sum(d => bank.DiskSizeOfData(d.DataId));

    [Fact]
    public async Task Only_the_oldest_takes_go_and_only_as_many_as_it_takes()
    {
        (string root, Takebank bank, FakeClock clock) = await BankAsync();
        try
        {
            List<string> old = await OldTakesAsync(bank, clock);
            StorageService service = Service(root, bank);
            long used = service.Overview().DataBytes;
            StorageCleanPlan plan = service.PlanUnder(used - SizeOf(bank, old[0]) - SizeOf(bank, old[1]));
            Assert.Equal(old.Take(2).Order(StringComparer.Ordinal), plan.TakeIds);   // the two oldest, not all four reclaimable ones
            Assert.Equal(SizeOf(bank, old[0]) + SizeOf(bank, old[1]), plan.Bytes);
            await service.RunAsync(plan, null, CancellationToken.None);
            Assert.True(Service(root, bank).Overview().DataBytes <= used - plan.Bytes);
            Assert.Empty(Service(root, bank).PlanUnder(used).TakeIds);   // under the size: nothing
            Assert.Equal(2, Service(root, bank).Plan().TakeIds.Count);   // the newer two old takes are still there
        }
        finally
        {
            Directory.Delete(Path.GetDirectoryName(root)!, recursive: true);
        }
    }

    [Fact]
    public async Task Protected_takes_never_go_however_small_the_size()
    {
        (string root, Takebank bank, FakeClock clock) = await BankAsync();
        try
        {
            List<string> old = await OldTakesAsync(bank, clock);
            StorageService service = Service(root, bank);
            StorageCleanPlan plan = service.PlanUnder(0);
            Assert.Equal(old.Order(StringComparer.Ordinal), plan.TakeIds);
            HashSet<string> kept = [.. service.Classify().Where(t => t.Protected).Select(t => t.TakeId)];
            Assert.Equal(4, kept.Count);
            Assert.DoesNotContain(plan.TakeIds, kept.Contains);
        }
        finally
        {
            Directory.Delete(Path.GetDirectoryName(root)!, recursive: true);
        }
    }

    [Fact]
    public async Task The_data_of_dropped_takes_goes_first()
    {
        (string root, Takebank bank, FakeClock clock) = await BankAsync();
        try
        {
            List<string> old = await OldTakesAsync(bank, clock);
            long droppedSize = SizeOf(bank, old[3]);
            bank.TombstoneMany([old[3]], "storage clean-up");   // a clean-up that stopped before its data went
            StorageService service = Service(root, bank);
            StorageCleanPlan plan = service.PlanUnder(service.Overview().DataBytes - droppedSize);
            Assert.Empty(plan.TakeIds);
            Assert.Equal([bank.GetTake(old[3]).Data.Single().DataId], plan.DataIds);
        }
        finally
        {
            Directory.Delete(Path.GetDirectoryName(root)!, recursive: true);
        }
    }

    [Fact]
    public void A_save_keeps_what_the_request_does_not_name()
    {
        StorageSettings now = StorageSettings.Default with { ArchivePath = "D:/archive" };
        now = now with { MovingFrom = ["E:/old-data"] };
        Assert.True(now.AutoClean);   // on unless the project turns it off
        using JsonDocument off = JsonDocument.Parse("{\"autoClean\": false, \"softLimitGb\": 4}");
        StorageSettings next = now.Merge(off.RootElement);
        Assert.False(next.AutoClean);
        Assert.Equal(4, next.SoftLimitGb);
        Assert.Equal(["E:/old-data"], next.MovingFrom);   // before the fix: a save of the options dropped it
        Assert.Equal("D:/archive", next.ArchivePath);
        using JsonDocument nothing = JsonDocument.Parse("{}");
        Assert.False(next.Merge(nothing.RootElement).AutoClean);
    }

    [Fact]
    public void Auto_clean_is_written_and_read_back()
    {
        string root = Path.Combine(Directory.CreateTempSubdirectory("ample-budget-").FullName, "proj");
        try
        {
            Directory.CreateDirectory(Path.Combine(root, ".ample"));
            (StorageSettings.Default with { AutoClean = true }).Save(root);
            Assert.True(StorageSettings.Load(root).AutoClean);
            (StorageSettings.Default with { AutoClean = false }).Save(root);
            Assert.False(StorageSettings.Load(root).AutoClean);
            File.WriteAllText(Path.Combine(root, ".ample", "storage.json"), "{\"softLimitGb\": 10}");   // a file from before the option: on
            Assert.True(StorageSettings.Load(root).AutoClean);
        }
        finally
        {
            Directory.Delete(Path.GetDirectoryName(root)!, recursive: true);
        }
    }
}
