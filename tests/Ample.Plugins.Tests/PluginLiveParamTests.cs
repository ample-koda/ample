using System.Text.Json.Nodes;
using Ample.Plugins.Standard;

namespace Ample.Plugins.Tests;

/// <summary>B2: a changed parameter reaches the running plugin as a <c>param</c> event in the next block that is sent, with no new process. Fails on main: no SetParam.</summary>
[Trait("Category", "Plugins")]
public sealed class PluginLiveParamTests
{
    private const long Length = 1 << 22;

    private static PluginLiveInstrument Make(FakePluginBlocks fake, int[] opened) =>
        PluginLiveInstrument.Over("fake", _ =>
        {
            opened[0]++;
            return fake;
        }, [], Length);

    private static List<(string Id, double Value, int At)> Params(JsonArray events) =>
        [.. events.OfType<JsonObject>().Where(e => (string?)e["type"] == "param").Select(e => ((string)e["id"]!, (double)e["value"]!, (int)e["at"]!))];

    [Fact]
    public async Task A_change_reaches_the_next_unsent_block_in_the_same_process()
    {
        using FakePluginBlocks fake = new(gated: true);
        int[] opened = [0];
        using PluginLiveInstrument twin = Make(fake, opened);

        Assert.True(await fake.NextAskedAsync());   // block 1 is in the plugin
        fake.Let(1);
        Assert.True(await fake.NextAskedAsync());   // block 2 is in the plugin: its events were made already
        Assert.True(twin.SetParam("cutoff", 0.25));
        Assert.True(twin.SetParam("cutoff", 0.5));
        Assert.True(twin.SetParam("drive", 1));
        fake.Let(1);
        Assert.True(await fake.NextAskedAsync());   // block 3
        fake.Let(100);

        IReadOnlyList<(int Frames, JsonArray Events)> calls = fake.Calls;
        Assert.Empty(Params(calls[0].Events));
        Assert.Empty(Params(calls[1].Events));
        Assert.Equal([("cutoff", 0.25, 0), ("cutoff", 0.5, 0), ("drive", 1.0, 0)], Params(calls[2].Events));
        Assert.Equal(1, opened[0]);   // the same plugin process: it was never started again
        Assert.True(twin.Changes.IsEmpty);
    }

    [Fact]
    public async Task A_change_is_sent_once_and_the_blocks_after_it_carry_none()
    {
        using FakePluginBlocks fake = new(gated: true);
        int[] opened = [0];
        using PluginLiveInstrument twin = Make(fake, opened);
        Assert.True(await fake.NextAskedAsync());
        twin.SetParam("gain", 0.7);
        fake.Let(1);
        Assert.True(await fake.NextAskedAsync());
        fake.Let(1);
        Assert.True(await fake.NextAskedAsync());
        fake.Let(100);

        int blocksWithIt = fake.Calls.Count(c => Params(c.Events).Count > 0);
        Assert.Equal(1, blocksWithIt);
    }

    [Fact]
    public async Task The_last_value_of_a_knob_reaches_the_plugin_when_the_queue_is_full()
    {
        using FakePluginBlocks fake = new(gated: true);
        int[] opened = [0];
        using PluginLiveInstrument twin = Make(fake, opened);
        Assert.True(await fake.NextAskedAsync());   // the pump is held inside block 1: nothing drains the queue
        for (int i = 0; i < 300; i++) Assert.True(twin.SetParam("k", i));
        Assert.Equal(43, twin.Changes.Dropped);   // 256 in the queue, one behind it
        fake.Let(100);
        Assert.True(await fake.NextAskedAsync());
        Assert.True(SpinWait.SpinUntil(() => twin.Changes.IsEmpty, TimeSpan.FromSeconds(20)));
        Assert.True(SpinWait.SpinUntil(() => fake.Calls.Any(c => Params(c.Events).Count > 0), TimeSpan.FromSeconds(20)));
        Assert.Equal(("k", 299.0, 0), Params(fake.Calls.First(c => Params(c.Events).Count > 0).Events)[^1]);
        Assert.False(twin.Failed);
    }

    // Pins: reading the place of a state and writing the later one were two steps, so of two states at once the older place could stay
    [Fact]
    public void Of_two_states_at_once_the_later_place_stays()
    {
        for (int round = 0; round < 20_000; round++)
        {
            PluginParamChanges changes = new();
            changes.Write("k", 1, 5);
            using Barrier start = new(2);
            Parallel.Invoke(() => Drop(9), () => Drop(2));
            Assert.False(changes.TryRead(out _, out _), $"round {round}: a value of before the later state came out");

            void Drop(long place)
            {
                start.SignalAndWait();
                changes.DropBefore(place);
            }
        }
    }
}
