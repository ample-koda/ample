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
        queue.Write("a", 1);
        queue.Write("b", 2);
        queue.Write("a", 3);
        Assert.False(queue.IsEmpty);

        List<(string, double)> got = [];
        while (queue.TryRead(out string key, out double value)) got.Add((key, value));

        Assert.Equal([("a", 1.0), ("b", 2.0), ("a", 3.0)], got);
        Assert.True(queue.IsEmpty);
        Assert.False(queue.TryRead(out _, out _));
    }

    [Fact]
    public void A_full_queue_keeps_the_newest_value_of_each_parameter_and_counts_the_ones_in_between()
    {
        PluginParamChanges queue = new(4);
        for (int i = 0; i < 4; i++) queue.Write("k", i);
        queue.Write("k", 99);
        queue.Write("other", 7);
        queue.Write("k", 100);
        Assert.Equal(1, queue.Dropped);
        Assert.Equal(["k", "other"], queue.Waiting().Order());

        Assert.Equal([("k", 0.0), ("k", 1.0), ("k", 2.0), ("k", 3.0), ("other", 7.0), ("k", 100.0)], All(queue));
        Assert.True(queue.IsEmpty);
        Assert.Empty(queue.Waiting());
        queue.Write("k", 5);   // room again
        Assert.Equal([("k", 5.0)], All(queue));
    }

    [Fact]
    public void A_value_written_while_something_waits_behind_the_queue_comes_out_after_it()
    {
        PluginParamChanges queue = new(2);
        queue.Write("k", 1);
        queue.Write("k", 2);
        queue.Write("k", 3);   // behind the queue
        Assert.True(queue.TryRead(out _, out double first));
        queue.Write("k", 4);   // there is a place in the queue now: it must not go in front of the 3
        Assert.Equal(1, first);
        Assert.Equal([("k", 2.0), ("k", 4.0)], All(queue));
    }

    [Fact]
    public void A_queue_that_fills_up_after_the_reader_saw_it_empty_is_read_before_what_waits_behind_it()
    {
        PluginParamChanges queue = new(2);
        queue.SeenEmpty = () =>
        {
            queue.SeenEmpty = null;
            for (int i = 1; i <= 3; i++) queue.Write("k", i);   // two in the queue, the newest behind it
        };
        Assert.Equal([("k", 1.0), ("k", 2.0), ("k", 3.0)], All(queue));
    }

    [Fact]
    public async Task The_last_value_of_every_writer_comes_out_last_while_the_queue_is_read()
    {
        PluginParamChanges queue = new(4);
        using Barrier start = new(5);
        Task[] writers = [.. Enumerable.Range(0, 4).Select(t => Task.Factory.StartNew(
            () =>
            {
                start.SignalAndWait();
                for (int i = 0; i < 20000; i++) queue.Write("t" + t, i);
            },
            TaskCreationOptions.LongRunning))];
        Dictionary<string, double> last = [];
        start.SignalAndWait();
        while (!Task.WhenAll(writers).IsCompleted || !queue.IsEmpty)
        {
            foreach ((string key, double value) in All(queue))
            {
                Assert.True(value > last.GetValueOrDefault(key, -1), "an older value came out after a newer one");
                last[key] = value;
            }
        }

        await Task.WhenAll(writers);
        Assert.Equal([19999.0, 19999.0, 19999.0, 19999.0], last.Values);
    }

    private static List<(string Key, double Value)> All(PluginParamChanges queue)
    {
        List<(string Key, double Value)> got = [];
        while (queue.TryRead(out string key, out double value)) got.Add((key, value));
        return got;
    }

    [Fact]
    public void The_ring_wraps_many_times_without_losing_order()
    {
        PluginParamChanges queue = new(3);
        for (int i = 0; i < 100; i++)
        {
            queue.Write("k" + i, i);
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
                for (int i = 0; i < 1000; i++) queue.Write("t" + t, i);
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
