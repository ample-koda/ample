namespace Ample.Core.Tests;

/// <summary>The default number of workers of a machine, and the same state written by many workers at once.</summary>
public sealed class PlanPoolDefaultTests
{
    [Theory]
    [InlineData(16, 32, 4)]
    [InlineData(8, 16, 4)]
    [InlineData(4, 32, 1)]
    [InlineData(16, 8, 1)]
    public void Four_workers_need_the_cores_and_the_memory(int processors, int gigabytes, int workers) =>
        Assert.Equal(workers, PlanPool.DefaultWorkers(processors, (long)gigabytes << 30));

    [Fact]
    public void The_same_state_written_at_once_is_not_a_write_failure()
    {
        string root = Path.Combine(Path.GetTempPath(), "ample-ckp-race-" + Guid.NewGuid().ToString("N"));
        CheckpointDisk disk = new(root, 1L << 30);
        for (int round = 0; round < 40; round++)
        {
            long[] state = [.. Enumerable.Range(0, 4096).Select(k => (long)((k * 7919) + round))];
            string hash = StateLedger.HashOf(state);
            Parallel.For(0, 8, new ParallelOptions { MaxDegreeOfParallelism = 8 }, _ => disk.StoreState(hash, state));
            Assert.True(disk.TryLoadState(hash, out long[] read) && read.AsSpan().SequenceEqual(state));
        }

        Assert.Equal(0, disk.Stats().WriteFailures);
        Directory.Delete(root, recursive: true);
    }
}
