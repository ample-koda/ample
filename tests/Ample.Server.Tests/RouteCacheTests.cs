namespace Ample.Server.Tests;

/// <summary>The process-wide caches of the routes stay bounded (#2543, F8): the peaks per take and point count, and the upload gate per file.</summary>
public sealed class RouteCacheTests
{
    [Fact]
    public void The_peak_cache_never_holds_more_than_its_cap()
    {
        int made = 0;
        for (int i = 0; i < Routes.PeakCacheCap * 3; i++)
        {
            Routes.CachedPeaks($"route-cache-test:{i}", _ => ++made);
            Assert.True(Routes.PeakCacheCount <= Routes.PeakCacheCap, $"{Routes.PeakCacheCount} entries after {i + 1} keys");
        }

        Assert.Equal(Routes.PeakCacheCap * 3, made);
        int before = made;
        Routes.CachedPeaks($"route-cache-test:{(Routes.PeakCacheCap * 3) - 1}", _ => ++made);
        Assert.Equal(before, made);   // a key that is there is served, not made again
    }

    [Fact]
    public async Task An_upload_gate_is_dropped_when_its_last_user_leaves()
    {
        KeyedGates gates = new();
        for (int i = 0; i < 100; i++)
        {
            using KeyedGates.Held held = await gates.EnterAsync($"file-{i}", CancellationToken.None);
            Assert.Equal(1, gates.Count);
        }

        Assert.Equal(0, gates.Count);
    }

    [Fact]
    public async Task Two_uploads_of_one_file_take_turns_and_leave_no_gate()
    {
        KeyedGates gates = new();
        KeyedGates.Held first = await gates.EnterAsync("same", CancellationToken.None);
        Task<KeyedGates.Held> second = gates.EnterAsync("SAME", CancellationToken.None);
        Assert.False(second.IsCompleted);   // the second waits: the key ignores case, as file names on Windows do
        Assert.Equal(1, gates.Count);
        first.Dispose();
        using (await second.WaitAsync(TimeSpan.FromSeconds(5)))
        {
            Assert.Equal(1, gates.Count);
        }

        Assert.Equal(0, gates.Count);
    }

    [Fact]
    public async Task A_cancelled_wait_leaves_no_gate()
    {
        KeyedGates gates = new();
        KeyedGates.Held first = await gates.EnterAsync("x", CancellationToken.None);
        using CancellationTokenSource cancel = new();
        Task<KeyedGates.Held> second = gates.EnterAsync("x", cancel.Token);
        await cancel.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => second);
        first.Dispose();
        Assert.Equal(0, gates.Count);
    }
}
