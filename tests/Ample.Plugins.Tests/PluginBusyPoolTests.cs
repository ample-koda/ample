using Ample.Core.Abstractions;
using Ample.Plugins.Standard;

namespace Ample.Plugins.Tests;

/// <summary>A plugin that works is not called hung because AMPLE keeps the thread pool busy (PLA-13): its answers are read there.</summary>
[Collection("ProcessWide")]
public sealed class PluginBusyPoolTests
{
    private static PluginLiveSession Session(FakePluginEffectBlocks fake) =>
        new(new PluginSessionKey("busy", "verb", "vendor.reverb", "1.0", "in:2,out:2"), fake) { HangAfter = TimeSpan.FromMilliseconds(400) };

    [Fact]
    public async Task A_pool_that_is_busy_does_not_make_a_plugin_count_as_hung()
    {
        using CancellationTokenSource stop = new(TimeSpan.FromSeconds(60));
        FakePluginEffectBlocks fake = new(0) { Hops = 20 };
        using PluginLiveSession session = Session(fake);
        // work that comes back until the test ends: every step of anything else waits behind it
        void Hog(object? _)
        {
            Thread.Sleep(20);   // test-pattern-ok: it keeps a thread busy, it is not a wait for a result
            if (!stop.IsCancellationRequested) ThreadPool.QueueUserWorkItem(Hog);
        }

        // for every thread the pool has now: tests before this one can have made it larger than the machine
        for (int i = 0; i < Math.Max(Environment.ProcessorCount, ThreadPool.ThreadCount) * 4; i++) ThreadPool.QueueUserWorkItem(Hog);
        System.Diagnostics.Stopwatch took = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            await session.ProcessAsync(64, [], new float[128], null, CancellationToken.None);
            // some machines come through the pool so fast that the answer is there in time: more steps then, until one block takes longer than a hung one may
            while (took.Elapsed <= session.HangAfter && fake.Hops < 2000)
            {
                fake.Hops *= 2;
                took.Restart();
                await session.ProcessAsync(64, [], new float[128], null, CancellationToken.None);
            }
        }
        finally
        {
            await stop.CancelAsync();
        }

        Assert.True(took.Elapsed > session.HangAfter, $"the pool was not busy: {took.ElapsedMilliseconds} ms");
        Assert.Equal(PluginSessionState.Running, session.State);
    }

    [Fact]
    public async Task A_plugin_that_gives_no_answer_is_still_called_hung()
    {
        TaskCompletionSource never = new();
        FakePluginEffectBlocks fake = new(0) { HangUntil = never };
        using PluginLiveSession session = Session(fake);
        Task<float[]> asked = session.ProcessAsync(64, [], new float[128], null, CancellationToken.None);
        await fake.Cancelled.Task.WaitAsync(TimeSpan.FromSeconds(60));
        never.SetResult();   // the fake answers now, and its block was cancelled
        await Assert.ThrowsAsync<AmpleException>(() => asked);
        Assert.Equal(PluginSessionState.Failed, session.State);
    }
}
