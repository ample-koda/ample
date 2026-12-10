namespace Ample.Serendipity.Tests;

/// <summary>
/// The play modes: one of Build, Fuse and Pulse on the mode switch of the top bar (owner, 2026-12-08). Choosing Pulse turns Fuse on with it,
/// so Pulse is never greyed; the Play menu and the L key follow the same rules.
/// </summary>
public sealed class PlayModeTransitionTests
{
    [Theory]
    [InlineData(PlayMode.Build, PlayMode.Build, PlayMode.Build)]
    [InlineData(PlayMode.Build, PlayMode.Fuse, PlayMode.Fuse)]
    [InlineData(PlayMode.Build, PlayMode.Pulse, PlayMode.Pulse)]   // straight from Build: Pulse turns Fuse on with it
    [InlineData(PlayMode.Fuse, PlayMode.Pulse, PlayMode.Pulse)]
    [InlineData(PlayMode.Fuse, PlayMode.Build, PlayMode.Build)]
    [InlineData(PlayMode.Pulse, PlayMode.Build, PlayMode.Build)]
    [InlineData(PlayMode.Pulse, PlayMode.Fuse, PlayMode.Fuse)]
    [InlineData(PlayMode.Pulse, PlayMode.Pulse, PlayMode.Pulse)]   // the chosen segment stays chosen
    public void The_mode_switch_and_the_play_menu_give_the_mode_that_was_chosen(PlayMode now, PlayMode chosen, PlayMode expected) =>
        Assert.Equal(expected, PlayModes.Choose(now, chosen));

    [Theory]
    [InlineData(PlayMode.Build, false, false)]
    [InlineData(PlayMode.Fuse, true, false)]
    [InlineData(PlayMode.Pulse, true, true)]
    public void Pulse_runs_on_fuse_and_is_never_greyed(PlayMode mode, bool fuseOn, bool pulseOn)
    {
        Assert.Equal((fuseOn, pulseOn), (PlayModes.FuseOn(mode), PlayModes.PulseOn(mode)));
        Assert.True(PlayModes.PulseEnabled(mode));
        Assert.DoesNotContain("turn Fuse on first", PlayModes.PulseTip(mode), StringComparison.Ordinal);
    }

    [Fact]
    public void Next_mode_goes_round_build_fuse_pulse()
    {
        Assert.Equal(PlayMode.Fuse, PlayModes.Next(PlayMode.Build));
        Assert.Equal(PlayMode.Pulse, PlayModes.Next(PlayMode.Fuse));
        Assert.Equal(PlayMode.Build, PlayModes.Next(PlayMode.Pulse));
    }
}
