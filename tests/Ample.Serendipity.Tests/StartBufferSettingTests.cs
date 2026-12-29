namespace Ample.Serendipity.Tests;

/// <summary>The start buffer of Pulse (owner, 2026-12-17): one second by default, held inside its limits, and the depth of a ring of the live tree.</summary>
public sealed class StartBufferSettingTests
{
    [Fact]
    public void The_start_buffer_is_one_second_by_default_and_gives_rings_of_one_second()
    {
        PlaybackSettings playback = new();
        Assert.Equal(1000, playback.StartBufferMs);
        Assert.Equal(1000, PlaybackSettings.RingMs(playback.StartBufferMs));
    }

    [Theory]
    [InlineData(0, 200)]
    [InlineData(150, 200)]
    [InlineData(200, 200)]
    [InlineData(2500, 2500)]
    [InlineData(99_999, 5000)]
    public void A_ring_is_never_shallower_than_the_old_one_nor_deeper_than_the_limit(int setting, int ring) =>
        Assert.Equal(ring, PlaybackSettings.RingMs(setting));

    [Fact]
    public void The_setting_is_read_and_written_through_the_catalog_and_held_inside_its_limits()
    {
        SettingItem item = SettingsCatalog.Items.Single(i => i.Title == "Pulse start buffer (ms)");
        Assert.Equal(SettingsCatalog.Audio, item.Category);
        StudioSettings s = new();
        Assert.Equal(1000.0, (double)item.Get(s));
        item.Set(s, 1500.0);
        Assert.Equal(1500, s.Playback.StartBufferMs);
        item.Set(s, 99_999.0);
        Assert.Equal(PlaybackSettings.MaxStartBufferMs, s.Playback.StartBufferMs);
    }
}
