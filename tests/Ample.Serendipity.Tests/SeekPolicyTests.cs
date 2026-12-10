namespace Ample.Serendipity.Tests;

/// <summary>When a drag moves the sound, where a jump goes, and where a drag on the LCD ends.</summary>
public sealed class SeekPolicyTests
{
    [Theory]
    [InlineData(PlayMode.Build, true, true)]
    [InlineData(PlayMode.Build, false, false)]   // blocks still build: it jumps on the release
    [InlineData(PlayMode.Fuse, true, false)]
    [InlineData(PlayMode.Fuse, false, false)]
    [InlineData(PlayMode.Pulse, true, false)]
    [InlineData(PlayMode.Pulse, false, false)]
    public void The_sound_follows_the_drag_only_in_Build_with_everything_built(PlayMode mode, bool allBuilt, bool live) =>
        Assert.Equal(live, SeekPolicy.ScrubsLive(mode, allBuilt));

    [Fact]
    public void A_jump_goes_to_Fuse_while_Fuse_or_Pulse_plays_else_to_the_built_song_else_nowhere()
    {
        Assert.Equal(SeekPolicy.Route.Fuse, SeekPolicy.RouteOf(fusePlaying: true, audioPlaying: false, built: false));
        Assert.Equal(SeekPolicy.Route.Fuse, SeekPolicy.RouteOf(fusePlaying: true, audioPlaying: false, built: true));
        Assert.Equal(SeekPolicy.Route.Audio, SeekPolicy.RouteOf(fusePlaying: false, audioPlaying: true, built: true));
        Assert.Equal(SeekPolicy.Route.Audio, SeekPolicy.RouteOf(fusePlaying: true, audioPlaying: true, built: true));
        Assert.Equal(SeekPolicy.Route.None, SeekPolicy.RouteOf(fusePlaying: false, audioPlaying: false, built: false));
    }

    [Fact]
    public void A_drag_on_the_LCD_moves_by_the_song_length_and_stays_inside_the_song()
    {
        Assert.Equal(0.25, SeekPolicy.SecondsPerPixel(0));
        Assert.Equal(0.25, SeekPolicy.SecondsPerPixel(60));
        Assert.Equal(0.5, SeekPolicy.SecondsPerPixel(200));
        Assert.Equal(70, SeekPolicy.Target(50, 40, 200), 6);   // 40 px at 0.5 s a pixel is 20 s
        Assert.Equal(0, SeekPolicy.Target(5, -100, 200));
        Assert.Equal(200, SeekPolicy.Target(190, 100, 200));
        Assert.Equal(1010, SeekPolicy.Target(10, 4000, 0));   // no length known: no upper bound
    }
}
