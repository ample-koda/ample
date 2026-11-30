namespace Ample.Stairway.Tests;

/// <summary>
/// The play modes in this source tree: Build and Fuse. Pulse is compiled but cannot be switched on (<see cref="Experimental.Enabled"/> is false), so no button, no menu item and no command
/// leads to it, and a request for it keeps the mode that was on.
/// </summary>
public sealed class PlayModeTransitionTests
{
    [Fact]
    public void Pulse_is_not_switched_on_in_this_build()
    {
        Assert.False(Experimental.Enabled);
        Assert.Equal([PlayMode.Build, PlayMode.Fuse], PlayModes.Available);
    }

    [Fact]
    public void No_setting_of_an_unfinished_feature_is_listed_and_no_play_mode_is_kept_in_the_settings()
    {
        Assert.DoesNotContain(SettingsCatalog.Items, i => Experimental.SettingTitles.Contains(i.Title));   // the settings that belong to Pulse and Perform are not offered
        Assert.DoesNotContain(SettingsCatalog.Items, i => i.Title.Contains("Pulse", StringComparison.OrdinalIgnoreCase) || i.Title.Contains("Perform", StringComparison.OrdinalIgnoreCase));
        // the play mode is chosen at run time only: a settings file cannot name Pulse, whatever it holds
        Assert.DoesNotContain(
            typeof(StudioSettings).GetProperties(),
            p => p.Name.Contains("PlayMode", StringComparison.OrdinalIgnoreCase) || p.Name.Contains("Pulse", StringComparison.OrdinalIgnoreCase));
    }

    // (mode now, toggle pressed, mode after)
    public static TheoryData<PlayMode, PlayMode, PlayMode> Toggles => new()
    {
        { PlayMode.Build, PlayMode.Fuse, PlayMode.Fuse },       // Fuse on
        { PlayMode.Build, PlayMode.Pulse, PlayMode.Build },     // Pulse cannot be pressed
        { PlayMode.Fuse, PlayMode.Fuse, PlayMode.Build },       // Fuse off
        { PlayMode.Fuse, PlayMode.Pulse, PlayMode.Fuse },       // Pulse cannot be pressed: Fuse stays on
    };

    [Theory]
    [MemberData(nameof(Toggles))]
    public void A_toggle_moves_between_build_and_fuse_by_the_table(PlayMode now, PlayMode pressed, PlayMode expected) =>
        Assert.Equal(expected, PlayModes.Toggle(now, pressed));

    [Theory]
    [InlineData(PlayMode.Build, false)]
    [InlineData(PlayMode.Fuse, true)]
    public void Pulse_is_never_enabled_and_the_toggles_read_back_to_the_same_mode(PlayMode mode, bool fuseOn)
    {
        Assert.Equal((fuseOn, false, false), (PlayModes.FuseOn(mode), PlayModes.PulseOn(mode), PlayModes.PulseEnabled(mode)));
        Assert.Equal(mode, PlayModes.Of(PlayModes.FuseOn(mode), PlayModes.PulseOn(mode)));
    }

    [Fact]
    public void Both_toggles_on_still_give_fuse()
    {
        Assert.Equal(PlayMode.Fuse, PlayModes.Of(fuse: true, pulse: true));
        Assert.Equal(PlayMode.Fuse, PlayModes.Of(fuse: false, pulse: true));
    }

    [Theory]
    [InlineData(PlayMode.Build, PlayMode.Build, PlayMode.Build)]
    [InlineData(PlayMode.Build, PlayMode.Fuse, PlayMode.Fuse)]
    [InlineData(PlayMode.Build, PlayMode.Pulse, PlayMode.Build)]   // the menu item is hidden, and even a click does not get there
    [InlineData(PlayMode.Fuse, PlayMode.Pulse, PlayMode.Fuse)]
    public void The_play_menu_follows_the_same_rule(PlayMode now, PlayMode chosen, PlayMode expected) => Assert.Equal(expected, PlayModes.Choose(now, chosen));

    [Fact]
    public void Next_mode_goes_round_build_and_fuse()
    {
        Assert.Equal(PlayMode.Fuse, PlayModes.Next(PlayMode.Build));
        Assert.Equal(PlayMode.Build, PlayModes.Next(PlayMode.Fuse));
    }
}
