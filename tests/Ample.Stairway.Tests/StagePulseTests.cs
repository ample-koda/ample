using Ample.Stairway.Performance;

namespace Ample.Stairway.Tests;

/// <summary>The beat of the stage: the kick of the visuals and the flash of a drop.</summary>
public sealed class StagePulseTests
{
    [Fact]
    public void The_kick_is_full_on_the_beat_and_falls_until_the_next_one()
    {
        LaunchGrid grid = new(96000, 4);   // 24000 frames a beat
        Assert.Equal(1.0, StagePulse.Kick(0, grid), 6);
        Assert.InRange(StagePulse.Kick(24000, grid), 0.69, 0.71);   // a beat that is not the first of a bar hits softer
        Assert.True(StagePulse.Kick(12000, grid) < StagePulse.Kick(2000, grid));
        Assert.True(StagePulse.Kick(23999, grid) < 0.1);
        Assert.Equal(1.0, StagePulse.Kick(96000, grid), 6);
    }

    [Fact]
    public void The_flash_is_full_at_the_drop_and_gone_after_its_time_and_a_drop_is_a_countdown_that_reached_zero()
    {
        Assert.Equal(1.0, StagePulse.Flash(0), 6);
        Assert.Equal(0.0, StagePulse.Flash(StagePulse.FlashSeconds + 0.01));
        Assert.Equal(0.0, StagePulse.Flash(-1));
        Assert.True(StagePulse.IsDrop(1, 0));
        Assert.False(StagePulse.IsDrop(0, 0));
        Assert.False(StagePulse.IsDrop(3, 2));
    }
}
