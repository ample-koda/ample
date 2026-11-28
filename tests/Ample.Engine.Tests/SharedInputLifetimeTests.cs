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
}
