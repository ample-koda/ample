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
    public async Task A_full_queue_drops_and_counts_and_the_twin_goes_on()
    {
        using FakePluginBlocks fake = new(gated: true);
        int[] opened = [0];
        using PluginLiveInstrument twin = Make(fake, opened);
        Assert.True(await fake.NextAskedAsync());   // the pump is held inside block 1: nothing drains the queue
        int accepted = 0;
        for (int i = 0; i < 300; i++)
        {
            if (twin.SetParam("k", i)) accepted++;
        }

        Assert.Equal(256, accepted);
        Assert.Equal(44, twin.Changes.Dropped);
        Assert.False(twin.Failed);
        fake.Let(100);
    }
}
