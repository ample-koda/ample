using Ample.Storage.Disks;

namespace Ample.Core.Tests;

/// <summary>The writers per disk (plan D step 7): a queue per disk with its own number of writers, live writes first, a cancelled wait dropped.</summary>
public sealed class TakeWriterPoolTests
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);

    /// <summary>Counts the writes that run at once, per lane and in all.</summary>
    private sealed class Meter
    {
        private readonly Dictionary<string, int> now = [];
        private int all;

        internal Dictionary<string, int> Most { get; } = [];

        internal int MostAll { get; private set; }

        internal void In(string lane)
        {
            lock (this.now)
            {
                now[lane] = now.GetValueOrDefault(lane) + 1;
                Most[lane] = Math.Max(Most.GetValueOrDefault(lane), now[lane]);
                MostAll = Math.Max(MostAll, ++all);
            }
        }

        internal void Out(string lane)
        {
            lock (this.now)
            {
                now[lane]--;
                all--;
            }
        }

        internal int All
        {
            get
            {
                lock (this.now) return all;
            }
        }
    }

    /// <summary>Starts writes on their own threads that arrive together (a barrier), each holding its writer until <paramref name="enough"/> or its patience ends.</summary>
    private static void WriteTogether(TakeWriterPool pool, string[] folders, Meter meter, Func<Meter, bool> enough)
    {
        using Barrier start = new(folders.Length);
        Thread[] threads = [.. folders.Select(folder => new Thread(() =>
        {
            start.SignalAndWait();
            pool.Run(folder, () =>
            {
                meter.In(folder);
                SpinWait.SpinUntil(() => enough(meter), TimeSpan.FromSeconds(1));
                meter.Out(folder);
                return 0;
            }, live: false);
        }) { IsBackground = true })];
        foreach (Thread t in threads) t.Start();
        foreach (Thread t in threads) Assert.True(t.Join(Patience), "a write did not end");
    }

    [Fact]
    public void Two_disks_with_one_writer_each_write_at_once_and_never_twice_on_one_disk()
    {
        TakeWriterPool pool = new(folder => (folder, 1));
        Meter meter = new();
        WriteTogether(pool, ["a", "a", "a", "a", "b", "b", "b", "b"], meter, m => m.All >= 2);
        Assert.Equal(1, meter.Most["a"]);
        Assert.Equal(1, meter.Most["b"]);
        Assert.Equal(2, meter.MostAll);
    }

    [Fact]
    public void A_disk_set_to_two_writers_writes_two_at_once_and_no_more()
    {
        TakeWriterPool pool = new(folder => (folder, folder == "fast" ? 2 : 1));
        Meter meter = new();
        WriteTogether(pool, ["fast", "fast", "fast", "fast", "fast", "fast"], meter, m => m.All >= 3);
        Assert.Equal(2, meter.Most["fast"]);
    }

    [Fact]
    public async Task A_live_write_goes_before_the_takes_that_wait_on_its_disk()
    {
        TakeWriterPool pool = new(_ => ("disk", 1));
        TaskCompletionSource hold = new(TaskCreationOptions.RunContinuationsAsynchronously);
        List<string> order = [];
        Task busy = pool.RunAsync("x", async () => { await hold.Task.ConfigureAwait(false); return 0; }, CancellationToken.None);
        Task take = pool.RunAsync("x", () => { lock (order) order.Add("take"); return Task.FromResult(0); }, CancellationToken.None);
        Task segment = pool.RunAsync("x", () => { lock (order) order.Add("segment"); return Task.FromResult(0); }, CancellationToken.None, live: true);
        Assert.Empty(order);
        hold.SetResult();
        await Task.WhenAll(busy, take, segment).WaitAsync(Patience);
        Assert.Equal(["segment", "take"], order);
    }

    [Fact]
    public async Task A_write_cancelled_while_it_waits_is_dropped_and_frees_no_writer_it_never_had()
    {
        TakeWriterPool pool = new(_ => ("disk", 1));
        TaskCompletionSource hold = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using CancellationTokenSource cancel = new();
        bool ran = false;
        Task busy = pool.RunAsync("x", async () => { await hold.Task.ConfigureAwait(false); return 0; }, CancellationToken.None);
        Task<int> dropped = pool.RunAsync("x", () => { ran = true; return Task.FromResult(0); }, cancel.Token);
        await cancel.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => dropped.WaitAsync(Patience));
        hold.SetResult();
        await busy.WaitAsync(Patience);
        Assert.False(ran);

        // one writer, and it is free: two writes after it still run one at a time
        Meter meter = new();
        WriteTogether(pool, ["x", "x"], meter, m => m.All >= 2);
        Assert.Equal(1, meter.Most["x"]);
    }
}
