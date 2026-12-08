namespace Ample.Stairway.Tests;

/// <summary>The play modes: Build (neither), Fuse, and Pulse (which builds on Fuse). The table of what the buttons and the Play menu do.</summary>
public sealed class PlayModeTransitionTests
{
    // (mode now, toggle pressed, mode after)
    public static TheoryData<PlayMode, PlayMode, PlayMode> Toggles => new()
    {
        { PlayMode.Build, PlayMode.Fuse, PlayMode.Fuse },       // Fuse on
        { PlayMode.Build, PlayMode.Pulse, PlayMode.Build },     // Pulse is not reachable from Build (its button is greyed)
        { PlayMode.Fuse, PlayMode.Fuse, PlayMode.Build },       // Fuse off
        { PlayMode.Fuse, PlayMode.Pulse, PlayMode.Pulse },      // Pulse on, Fuse stays on
        { PlayMode.Pulse, PlayMode.Fuse, PlayMode.Build },      // Fuse off takes Pulse off with it
        { PlayMode.Pulse, PlayMode.Pulse, PlayMode.Fuse },      // Pulse off leaves Fuse on
    };

    [Theory]
    [MemberData(nameof(Toggles))]
    public void A_toggle_moves_between_the_three_modes_by_the_table(PlayMode now, PlayMode pressed, PlayMode expected) =>
        Assert.Equal(expected, PlayModes.Toggle(now, pressed));

    [Theory]
    [InlineData(PlayMode.Build, false, false, false)]
    [InlineData(PlayMode.Fuse, true, false, true)]
    [InlineData(PlayMode.Pulse, true, true, true)]
    public void The_buttons_show_fuse_on_in_pulse_and_pulse_is_enabled_exactly_when_fuse_is_on(PlayMode mode, bool fuseOn, bool pulseOn, bool pulseEnabled)
    {
        Assert.Equal((fuseOn, pulseOn, pulseEnabled), (PlayModes.FuseOn(mode), PlayModes.PulseOn(mode), PlayModes.PulseEnabled(mode)));
        Assert.Equal(mode, PlayModes.Of(PlayModes.FuseOn(mode), PlayModes.PulseOn(mode)));   // the toggles read back to the same mode
        Assert.Equal(!pulseEnabled, PlayModes.PulseTip(mode).Contains("turn Fuse on first", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(PlayMode.Build, PlayMode.Build, PlayMode.Build)]
    [InlineData(PlayMode.Build, PlayMode.Fuse, PlayMode.Fuse)]
    [InlineData(PlayMode.Build, PlayMode.Pulse, PlayMode.Build)]   // the menu item is greyed too, and even a click does not get there
    [InlineData(PlayMode.Fuse, PlayMode.Pulse, PlayMode.Pulse)]
    [InlineData(PlayMode.Pulse, PlayMode.Build, PlayMode.Build)]
    [InlineData(PlayMode.Pulse, PlayMode.Fuse, PlayMode.Fuse)]
    public void The_play_menu_follows_the_same_rule(PlayMode now, PlayMode chosen, PlayMode expected) => Assert.Equal(expected, PlayModes.Choose(now, chosen));

    [Fact]
    public void Next_mode_goes_round_build_fuse_pulse()
    {
        Assert.Equal(PlayMode.Fuse, PlayModes.Next(PlayMode.Build));
        Assert.Equal(PlayMode.Pulse, PlayModes.Next(PlayMode.Fuse));
        Assert.Equal(PlayMode.Build, PlayModes.Next(PlayMode.Pulse));
    }
}
