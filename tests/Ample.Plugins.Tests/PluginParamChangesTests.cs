using Ample.Plugins.Standard;

namespace Ample.Plugins.Tests;

/// <summary>The queue of parameter changes between the writers (UI, MIDI) and the pump of a live plugin. Fails on main: the type does not exist there.</summary>
[Trait("Category", "Plugins")]
public sealed class PluginParamChangesTests
{
    [Fact]
    public void Changes_come_out_in_the_order_they_went_in()
    {
        PluginParamChanges queue = new(8);
        Assert.True(queue.IsEmpty);
        Assert.True(queue.TryWrite("a", 1));
        Assert.True(queue.TryWrite("b", 2));
        Assert.True(queue.TryWrite("a", 3));
        Assert.False(queue.IsEmpty);

        List<(string, double)> got = [];
        while (queue.TryRead(out string key, out double value)) got.Add((key, value));

        Assert.Equal([("a", 1.0), ("b", 2.0), ("a", 3.0)], got);
        Assert.True(queue.IsEmpty);
        Assert.False(queue.TryRead(out _, out _));
    }

    [Fact]
    public void A_full_queue_drops_the_new_change_counts_it_and_keeps_the_old_ones()
    {
        PluginParamChanges queue = new(4);
        for (int i = 0; i < 4; i++) Assert.True(queue.TryWrite("k", i));
        Assert.False(queue.TryWrite("k", 99));
        Assert.False(queue.TryWrite("k", 100));
        Assert.Equal(2, queue.Dropped);

        List<double> got = [];
        while (queue.TryRead(out _, out double value)) got.Add(value);
        Assert.Equal([0.0, 1.0, 2.0, 3.0], got);

        // room again after reading
        Assert.True(queue.TryWrite("k", 5));
        Assert.Equal(2, queue.Dropped);
    }

    [Fact]
    public void The_ring_wraps_many_times_without_losing_order()
    {
        PluginParamChanges queue = new(3);
        for (int i = 0; i < 100; i++)
        {
            Assert.True(queue.TryWrite("k" + i, i));
            Assert.True(queue.TryRead(out string key, out double value));
            Assert.Equal("k" + i, key);
            Assert.Equal(i, value);
        }

        Assert.Equal(0, queue.Dropped);
    }

    [Fact]
    public async Task Writers_on_several_threads_lose_nothing_that_was_accepted()
    {
        PluginParamChanges queue = new(1 << 14);
        Task[] writers = [.. Enumerable.Range(0, 4).Select(t => Task.Factory.StartNew(
            () =>
            {
                for (int i = 0; i < 1000; i++) Assert.True(queue.TryWrite("t" + t, i));
            },
            TaskCreationOptions.LongRunning))];
        await Task.WhenAll(writers);

        int[] last = [-1, -1, -1, -1];
        int count = 0;
        while (queue.TryRead(out string key, out double value))
        {
            int t = int.Parse(key[1..], System.Globalization.CultureInfo.InvariantCulture);
            Assert.True(value > last[t], "the changes of one writer keep their order");
            last[t] = (int)value;
            count++;
        }

        Assert.Equal(4000, count);
        Assert.Equal(0, queue.Dropped);
    }
}
