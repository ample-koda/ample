using Ample.Serendipity.Playback;

namespace Ample.Serendipity.Tests;

/// <summary>The Live switch of a block is hidden: Pulse plays it, and the switch would replace Pulse by the Fuse chain.</summary>
public sealed class LiveSwitchTests
{
    [Fact]
    public void The_strip_has_a_Live_switch_that_is_not_shown_and_the_meters_follow_the_chain()
    {
        BlockMeter? playing = null;
        WpfThread.Run(() =>
        {
            LiveMeterStrip strip = new(() => playing, () => { }, false);
            Assert.Equal(System.Windows.Visibility.Collapsed, strip.LiveSwitch!.Visibility);
            playing = new BlockMeter();
            strip.Update();
            Assert.True(strip.IsLive);
            Assert.Equal(System.Windows.Visibility.Collapsed, strip.LiveSwitch.Visibility);
        });
    }
}
