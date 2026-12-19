using Ample.Plugins.Standard;

namespace Ample.Plugins.Tests;

/// <summary>B3: the adaptive lead and block size of a live plugin. Fails on main: neither type nor method exists.</summary>
[Trait("Category", "Plugins")]
public sealed class PluginLatencyTests
{
    [Theory]
    [InlineData(64, 128)]
    [InlineData(128, 128)]
    [InlineData(256, 128)]
    [InlineData(512, 256)]
    [InlineData(2048, 256)]
    public void A_small_device_buffer_gets_blocks_of_128_frames_and_a_bigger_one_256(int device, int block) =>
        Assert.Equal(block, PluginLead.BlockFor(device));

    [Fact]
    public void The_lead_starts_at_three_blocks_grows_after_an_underrun_and_stops_at_sixteen()
    {
        FakeClock clock = new();
        PluginLead lead = new(256, clock);
        Assert.Equal(3, lead.Blocks);
        Assert.Equal(768, lead.LeadFrames);
        lead.Underrun();
        Assert.Equal(4, lead.Blocks);
        for (int i = 0; i < 50; i++) lead.Underrun();
        Assert.Equal(16, lead.Blocks);
        Assert.Equal(4096, lead.LeadFrames);
    }

    [Fact]
    public void The_lead_shrinks_one_block_after_ten_quiet_seconds_and_stops_at_two()
    {
        FakeClock clock = new();
        PluginLead lead = new(128, clock);
        lead.Underrun();
        lead.Underrun();   // 5 blocks

        clock.Advance(TimeSpan.FromSeconds(9.9));
        lead.Tick();
        Assert.Equal(5, lead.Blocks);

        clock.Advance(TimeSpan.FromSeconds(0.2));
        lead.Tick();
        Assert.Equal(4, lead.Blocks);

        lead.Tick();   // the ten seconds count from the last change
        Assert.Equal(4, lead.Blocks);

        for (int i = 0; i < 10; i++)
        {
            clock.Advance(TimeSpan.FromSeconds(10));
            lead.Tick();
        }

        Assert.Equal(2, lead.Blocks);
    }

    [Fact]
    public void An_underrun_resets_the_quiet_time()
    {
        FakeClock clock = new();
        PluginLead lead = new(128, clock);
        clock.Advance(TimeSpan.FromSeconds(9));
        lead.Underrun();   // 4 blocks, quiet time starts again
        clock.Advance(TimeSpan.FromSeconds(9));
        lead.Tick();
        Assert.Equal(4, lead.Blocks);
    }

    [Theory]
    [InlineData(256, 128)]
    [InlineData(1024, 256)]
    public async Task The_adaptive_pump_asks_for_blocks_of_the_chosen_size(int device, int block)
    {
        using FakePluginBlocks fake = new(gated: true);
        using PluginLiveInstrument twin = PluginLiveInstrument.Over("fake", _ => fake, [], 1 << 22, device, new FakeClock());
        Assert.True(await fake.NextAskedAsync());
        fake.Let(1);
        Assert.True(await fake.NextAskedAsync());
        fake.Let(100);
        Assert.True(await fake.NextAskedAsync());

        Assert.All(fake.Calls, c => Assert.Equal(block, c.Frames));
        Assert.Equal(3, twin.LeadBlocks);
    }

    [Fact]
    public async Task An_underrun_of_the_audio_thread_makes_the_pump_keep_a_block_more_lead()
    {
        using FakePluginBlocks fake = new(gated: false);
        using PluginLiveInstrument twin = PluginLiveInstrument.Over("fake", _ => fake, [], 1 << 22, 512, new FakeClock());
        Assert.Equal(3, twin.LeadBlocks);

        Assert.True(await fake.NextAskedAsync());
        int[] pcm = new int[20000 * 2];
        twin.Render(pcm, 20000, 2);   // far more than the ring holds: an underrun

        Assert.True(twin.Underruns >= 1);
        Assert.True(SpinWait.SpinUntil(() => twin.LeadBlocks >= 4, TimeSpan.FromSeconds(20)), "the lead did not grow after an underrun");
    }
}
