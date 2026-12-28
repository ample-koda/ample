using Ample.Engine.Engine;

namespace Ample.Core.Tests;

/// <summary>
/// The memory budget of a build (owner, 2026-12-19: a 7-minute song of 142 blocks took 21 GB): a long song renders fewer blocks at the same time so their
/// buffers fit; a short song keeps one block per core; the number never changes what a build makes.
/// </summary>
[Collection("Build memory budget (process-wide environment variable)")]
public sealed class BuildMemoryBudgetTests
{
    private const long Gb = 1024L * 1024 * 1024;

    // 7 minutes at 44.1 kHz, the song of the report
    private const long SevenMinutes = 7 * 60 * 44_100;

    [Fact]
    public void A_seven_minute_song_in_8_GB_renders_a_few_blocks_at_a_time()
    {
        int n = BuildParallelism.ByMemory(SevenMinutes, 8 * Gb);
        Assert.InRange(n, 2, 6);
        Assert.True(n * SevenMinutes * BuildParallelism.BytesPerFrame <= 8 * Gb);
    }

    [Fact]
    public void A_short_song_keeps_one_block_per_core()
    {
        long thirtySeconds = 30 * 44_100;
        Assert.True(BuildParallelism.ByMemory(thirtySeconds, 8 * Gb) >= 64);
    }

    [Fact]
    public void A_budget_too_small_for_one_block_still_builds_one_at_a_time()
    {
        Assert.Equal(1, BuildParallelism.ByMemory(SevenMinutes, 1));
    }

    // under a heap limit the runtime reports the limit as the total and the machine's load (measured 2026-12-22: 8.59 GB and 18.85 GB): the free part is
    // the limit less the heap, not the limit less the machine, which left a tenth of it and one block at a time
    [Fact]
    public void Under_a_heap_limit_the_free_memory_is_the_limit_less_the_heap()
    {
        long limit = 8 * Gb, machineLoad = 19 * Gb, heap = Gb / 2;
        Assert.Equal((long)((limit - heap) * BuildParallelism.MemoryShare), BuildParallelism.FreeBudget(limit, machineLoad, heap, limit));
        Assert.True(BuildParallelism.ByMemory(SevenMinutes, BuildParallelism.FreeBudget(limit, machineLoad, heap, limit)) > 1);
    }

    [Fact]
    public void Without_a_heap_limit_the_free_memory_is_the_machine_less_its_load()
    {
        Assert.Equal((long)(15 * Gb * BuildParallelism.MemoryShare), BuildParallelism.FreeBudget(34 * Gb, 19 * Gb, Gb, 0));
        Assert.Equal((long)(34 * Gb / 10 * BuildParallelism.MemoryShare), BuildParallelism.FreeBudget(34 * Gb, 33 * Gb, Gb, 0));
        Assert.Equal(0, BuildParallelism.FreeBudget(0, 0, 0, 0));
        Assert.Equal((long)(7.5 * Gb), BuildParallelism.FreeBudget(34 * Gb, 19 * Gb, Gb, 0, BuildParallelism.StudioMemoryShare));   // half of the 15 GB that are free
    }

    [Theory]
    [InlineData(0L)]
    [InlineData(-5L)]
    public void Without_a_budget_there_is_no_limit(long budget)
    {
        Assert.Equal(int.MaxValue, BuildParallelism.ByMemory(SevenMinutes, budget));
    }

    [Fact]
    public void The_project_sets_the_budget_and_the_variable_wins()
    {
        string root = Path.Combine(Path.GetTempPath(), "ample-memgb-" + Guid.NewGuid().ToString("N"));
        string? before = Environment.GetEnvironmentVariable("AMPLE_BUILD_MEMORY_GB");
        try
        {
            Directory.CreateDirectory(Path.Combine(root, ".ample"));
            File.WriteAllText(Path.Combine(root, ".ample", "project.json"), "{\"settings\":{\"build\":{\"memoryGb\":3}}}");
            Environment.SetEnvironmentVariable("AMPLE_BUILD_MEMORY_GB", null);
            Assert.Equal(3 * Gb, BuildParallelism.MemoryBudget(root));
            Environment.SetEnvironmentVariable("AMPLE_BUILD_MEMORY_GB", "5");
            Assert.Equal(5 * Gb, BuildParallelism.MemoryBudget(root));
        }
        finally
        {
            Environment.SetEnvironmentVariable("AMPLE_BUILD_MEMORY_GB", before);
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public void The_variable_sets_the_budget_and_zero_switches_it_off()
    {
        string? before = Environment.GetEnvironmentVariable("AMPLE_BUILD_MEMORY_GB");
        try
        {
            Environment.SetEnvironmentVariable("AMPLE_BUILD_MEMORY_GB", "2.5");
            Assert.Equal((long)(2.5 * Gb), BuildParallelism.MemoryBudget());
            Environment.SetEnvironmentVariable("AMPLE_BUILD_MEMORY_GB", "0");
            Assert.Equal(0, BuildParallelism.MemoryBudget());
            Environment.SetEnvironmentVariable("AMPLE_BUILD_MEMORY_GB", null);
            Assert.True(BuildParallelism.MemoryBudget() > 0, "the runtime knows the memory of this machine");
        }
        finally
        {
            Environment.SetEnvironmentVariable("AMPLE_BUILD_MEMORY_GB", before);
        }
    }
}

/// <summary>An input is read into one array of its size (no doubling buffer and no second copy).</summary>
public sealed class BuildInputReadTests
{
    [Fact]
    public async Task A_stream_with_a_length_is_read_into_an_array_of_that_length()
    {
        byte[] data = [.. Enumerable.Range(0, 100_003).Select(i => (byte)(i * 7))];
        Assert.Equal(data, await BuildEngine.ReadAllAsync(new MemoryStream(data)));
    }

    [Fact]
    public async Task A_decoded_take_is_taken_without_a_copy_and_a_hidden_buffer_is_copied()
    {
        byte[] data = [.. Enumerable.Range(0, 4096).Select(i => (byte)i)];
        Assert.Same(data, await BuildEngine.ReadAllAsync(new MemoryStream(data, 0, data.Length, writable: false, publiclyVisible: true)));
        byte[] copied = await BuildEngine.ReadAllAsync(new MemoryStream(data, writable: false));
        Assert.NotSame(data, copied);
        Assert.Equal(data, copied);
    }

    [Fact]
    public async Task A_stream_without_a_length_gives_the_same_bytes()
    {
        byte[] data = [.. Enumerable.Range(0, 70_001).Select(i => (byte)(i * 3))];
        using System.IO.Compression.BrotliStream unseekable = new(new MemoryStream(Compress(data)), System.IO.Compression.CompressionMode.Decompress);
        Assert.Equal(data, await BuildEngine.ReadAllAsync(unseekable));
    }

    private static byte[] Compress(byte[] data)
    {
        using MemoryStream packed = new();
        using (System.IO.Compression.BrotliStream b = new(packed, System.IO.Compression.CompressionLevel.Fastest, leaveOpen: true)) b.Write(data);
        return packed.ToArray();
    }
}
