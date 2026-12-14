using Ample.Audio.IO;
using Ample.Storage.Takes;
using Ample.Testing;

namespace Ample.Core.Tests;

/// <summary>#2555: a take data move that stops or fails at any step, between any two folders, keeps every take readable and finishes when run again.</summary>
public sealed class StorageMoveTests
{
    private sealed class SyncProgress<T>(Action<T> action) : IProgress<T>
    {
        public void Report(T value) => action(value);
    }

    private static async Task<string> MakeAsync(Takebank bank, string block, char fill)
    {
        TakeTicket ticket = await bank.BeginAsync(TakeFixtures.Plan(block, "{\"v\":1}"));
        return (await ticket.CommitAsync([("audio", TakeFixtures.Bytes(new string(fill, 5000)))])).TakeId;
    }

    private static StorageService Service(string root, Takebank bank, Ample.Core.Abstractions.IFileSystem? fs = null) =>
        new(bank, root, Path.Combine(root, ".ample", "history.db"), new SystemClock()) { FileSystem = fs ?? new PhysicalFileSystem() };

    private static int DataFiles(string folder) =>
        Directory.Exists(folder) ? Directory.GetFiles(folder, "*", SearchOption.AllDirectories).Count(f => !f.EndsWith(".moving", StringComparison.Ordinal)) : 0;

    [Fact]
    public async Task A_move_between_two_external_folders_that_is_stopped_keeps_every_take_readable_and_finishes_when_run_again()
    {
        (string root, Takebank bank) = await TakeFixtures.NewBankAsync();
        string outside = Directory.CreateTempSubdirectory("ample-move-").FullName;
        string first = Path.Combine(outside, "first"), second = Path.Combine(outside, "second");
        try
        {
            string[] takes = [await MakeAsync(bank, "block:a", 'a'), await MakeAsync(bank, "block:b", 'b'), await MakeAsync(bank, "block:c", 'c')];
            StorageService service = Service(root, bank);
            await service.MoveAsync(first, null, CancellationToken.None);
            Assert.Equal(3, DataFiles(first));

            using CancellationTokenSource stop = new();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
                await service.MoveAsync(second, new SyncProgress<StorageProgress>(_ => stop.Cancel()), stop.Token));
            Assert.Equal(2, DataFiles(first));
            foreach (string take in takes) Assert.Empty(await bank.VerifyAsync(take));

            await service.MoveAsync(second, null, CancellationToken.None);
            Assert.Equal(0, DataFiles(first));
            Assert.Equal(3, DataFiles(second));
            Assert.Empty(StorageSettings.Load(root).MovingFrom);
            foreach (string take in takes) Assert.Empty(await bank.VerifyAsync(take));
        }
        finally
        {
            Directory.Delete(outside, true);
            TakeFixtures.Cleanup(root);
        }
    }

    [Fact]
    public async Task A_move_that_fails_at_any_write_move_or_flush_keeps_every_take_readable_and_finishes_when_run_again()
    {
        int steps = 0;
        for (int failAt = 1; failAt < 40; failAt++)
        {
            (string root, Takebank bank) = await TakeFixtures.NewBankAsync();
            string outside = Directory.CreateTempSubdirectory("ample-move-").FullName;
            string first = Path.Combine(outside, "first"), second = Path.Combine(outside, "second");
            try
            {
                string[] takes = [await MakeAsync(bank, "block:a", 'a'), await MakeAsync(bank, "block:b", 'b'), await MakeAsync(bank, "block:c", 'c')];
                await Service(root, bank).MoveAsync(first, null, CancellationToken.None);

                FaultyFileSystem faulty = new(new PhysicalFileSystem(), failAt);
                Exception? failed = await Record.ExceptionAsync(async () => await Service(root, bank, faulty).MoveAsync(second, null, CancellationToken.None));
                if (!faulty.Failed)
                {
                    Assert.Null(failed);
                    steps = failAt - 1;
                    break;
                }

                Assert.NotNull(failed);
                foreach (string take in takes) Assert.True((await bank.VerifyAsync(take)).Count == 0, $"take unreadable after a failure at step {failAt}");

                await Service(root, bank).MoveAsync(second, null, CancellationToken.None);
                Assert.Equal(0, DataFiles(first));
                Assert.Equal(3, DataFiles(second));
                foreach (string take in takes) Assert.True((await bank.VerifyAsync(take)).Count == 0, $"take unreadable after the rerun of step {failAt}");
            }
            finally
            {
                Directory.Delete(outside, true);
                TakeFixtures.Cleanup(root);
            }
        }

        Assert.True(steps >= 9, $"a move of three takes has a write, a move and a flush per take; {steps} steps were seen");
    }
}
