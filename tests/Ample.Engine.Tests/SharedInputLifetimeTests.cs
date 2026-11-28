using Ample.Engine.Engine;

namespace Ample.Core.Tests;

/// <summary>The shared input cache: a caller that is cancelled stops waiting on its own, and the bytes of one key are never handed out for another.</summary>
[Trait("Category", "Engine")]
public sealed class SharedInputLifetimeTests
{
    [Fact]
    public async Task A_cancelled_caller_stops_waiting_and_another_caller_of_the_same_load_still_gets_the_bytes()
    {
        InputBlobs blobs = new(1024);
        TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        int opened = 0;
        async Task<byte[]> Load()
        {
            Interlocked.Increment(ref opened);
            await release.Task;
            return [7];
        }

        using CancellationTokenSource first = new();
        Task<byte[]> cancelled = blobs.GetAsync("p1|take", Load, first.Token);
        Task<byte[]> other = blobs.GetAsync("p1|take", Load);
        await first.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cancelled);
        release.SetResult();
        Assert.Equal([7], await other);
        Assert.Equal([7], await blobs.GetAsync("p1|take", Load));   // kept: the cancelled wait did not drop the load
        Assert.Equal(1, opened);
    }

    [Fact]
    public async Task The_same_data_in_two_projects_is_read_from_each_project()
    {
        InputBlobs blobs = new(1024);
        int opened = 0;
        Task<byte[]> Load() { Interlocked.Increment(ref opened); return Task.FromResult<byte[]>([1]); }
        await blobs.GetAsync("C:/a|sha256:1", Load);
        await blobs.GetAsync("C:/b|sha256:1", Load);
        Assert.Equal(2, opened);
    }

    [Fact]
    public async Task A_load_that_ends_after_a_clear_does_not_push_out_a_later_load_of_the_same_key()
    {
        InputBlobs blobs = new(100);
        TaskCompletionSource<byte[]> slow = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<byte[]> first = blobs.GetAsync("a", () => slow.Task);
        blobs.Clear();                                  // the cache is emptied while that load still runs
        slow.SetResult(new byte[40]);
        await first;
        await blobs.GetAsync("a", () => Task.FromResult(new byte[40]));   // a new load of the same key, kept
        await blobs.GetAsync("b", () => Task.FromResult(new byte[40]));   // 80 bytes held: within the budget, nothing has to go
        int made = blobs.LoadsMade;
        await blobs.GetAsync("a", () => Task.FromResult(new byte[40]));
        Assert.Equal(made, blobs.LoadsMade);            // still cached: the cleared load left nothing behind that pushes it out
    }

    [Fact]
    public async Task The_count_of_loads_is_right_when_many_keys_load_at_once()
    {
        InputBlobs blobs = new(1 << 20);
        await Task.WhenAll(Enumerable.Range(0, 2000).Select(i => Task.Run(() => blobs.GetAsync("k" + i, () => Task.FromResult(new byte[1])))));
        Assert.Equal(2000, blobs.LoadsMade);
    }
}
