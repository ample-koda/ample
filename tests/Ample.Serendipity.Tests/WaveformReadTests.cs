using System.IO;
using Ample.Core.Abstractions;

namespace Ample.Serendipity.Tests;

public sealed class WaveformReadTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public async Task A_take_that_is_gone_or_damaged_shows_nothing_and_throws_nothing(int which)
    {
        Exception failure = which == 0 ? new AmpleException("AMP5221", "The data is not on disk.") : new InvalidDataException("Damaged.");
        int shown = 0;
        WavePeaks? last = null;
        await new WaveformRead().ReadFineAsync(_ => throw failure, peaks => { shown++; last = peaks; });
        Assert.Equal(1, shown);
        Assert.Null(last);
    }

    [Fact]
    public async Task Replacing_a_read_cancels_it_without_detaching_the_new_read()
    {
        WaveformRead reads = new();
        TaskCompletionSource releaseFirst = new();
        TaskCompletionSource releaseSecond = new();
        CancellationToken firstToken = default;
        CancellationToken secondToken = default;

        Task first = reads.RunAsync(async stop =>
        {
            firstToken = stop;
            await releaseFirst.Task;
            stop.ThrowIfCancellationRequested();
        });
        Task second = reads.RunAsync(async stop =>
        {
            secondToken = stop;
            await releaseSecond.Task;
            stop.ThrowIfCancellationRequested();
        });

        Assert.True(firstToken.IsCancellationRequested);
        releaseFirst.SetResult();
        await first;
        Assert.False(secondToken.IsCancellationRequested);

        reads.Cancel();
        Assert.True(secondToken.IsCancellationRequested);
        releaseSecond.SetResult();
        await second;
    }
}
