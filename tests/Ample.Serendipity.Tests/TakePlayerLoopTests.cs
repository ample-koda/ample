using Ample.Serendipity.Playback;

namespace Ample.Serendipity.Tests;

/// <summary>The loop of a take swapped in (F7, the step loop): a new take of another length loops over its own length, not the old one's.</summary>
public sealed class TakePlayerLoopTests
{
    private const int Rate = 44100;

    [Fact]
    public void A_whole_take_loop_follows_the_length_of_the_new_take()
    {
        (TimeSpan, TimeSpan) old = (TimeSpan.Zero, TimeSpan.FromSeconds(2));
        ((long From, long To)? frames, (TimeSpan From, TimeSpan To)? kept) = TakePlayer.LoopOfSwap(old, wholeTake: true, nextFrames: 3 * Rate, Rate);
        Assert.Equal((0L, 3L * Rate), frames);   // the new take is three seconds: it loops over three, not two
        Assert.Equal((TimeSpan.Zero, TimeSpan.FromSeconds(3)), kept);
    }

    [Fact]
    public void A_region_loop_stays_the_region_and_no_loop_stays_none()
    {
        (TimeSpan, TimeSpan) region = (TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2));
        ((long From, long To)? frames, (TimeSpan From, TimeSpan To)? kept) = TakePlayer.LoopOfSwap(region, wholeTake: false, nextFrames: 3 * Rate, Rate);
        Assert.Equal((1L * Rate, 2L * Rate), frames);
        Assert.Equal(region, kept);
        Assert.Equal((null, null), TakePlayer.LoopOfSwap(null, wholeTake: true, nextFrames: 3 * Rate, Rate));
    }
}
