using Ample.Serendipity.Playback;

namespace Ample.Serendipity.Tests;

/// <summary>What the Studio does when the PC is too slow for a live part (owner, 2026-12-17): the setting, the block that plays its take, the live rings window.</summary>
public sealed class SlowPcTests
{
    [Fact]
    public void Stutter_is_the_default_and_an_unknown_word_is_stutter()
    {
        Assert.Equal(SlowChoices.Stutter, new PlaybackSettings().WhenTooSlow);
        Assert.Equal(SlowChoices.Take, SlowChoices.Known("take"));
        Assert.Equal(SlowChoices.Stutter, SlowChoices.Known("tak"));
        Assert.Equal(SlowChoices.Stutter, SlowChoices.Known(null));
    }

    [Fact]
    public void The_heaviest_leaf_ring_plays_its_take_not_the_bus_that_waits_for_it()
    {
        Assert.Equal("piano_stabs", SlowPick.Heaviest([("music", 1.4, false), ("piano_stabs", 0.9, true), ("bass", 0.2, true)]));
        Assert.Equal("music", SlowPick.Heaviest([("music", 1.4, false), ("drums", 0.0, false)]));
        Assert.Null(SlowPick.Heaviest([("", 0.9, true), ("x", 0, true)]));
    }

    [Fact]
    public void A_block_in_the_takes_of_the_policy_plays_its_take()
    {
        FusePolicy policy = new() { Takes = ["lead"] };
        Assert.Contains("lead", policy.Takes!);
        FuseSettings settings = new();
        Assert.Null(settings.Policy.Takes);
        settings.SlowTakes.Add("lead");
        Assert.Equal(["lead"], settings.Policy.Takes!);
    }

    [Fact]
    public void A_new_stutter_asks_for_a_take_once_and_only_while_the_setting_is_take()
    {
        SlowTakeWatch watch = new();
        Assert.False(watch.Check(on: true, 4));   // the stutters before are no reason
        Assert.False(watch.Check(on: true, 4));
        Assert.True(watch.Check(on: true, 5));
        Assert.False(watch.Check(on: true, 5));   // nothing new
        Assert.False(watch.Check(on: false, 9));   // stutter is the setting
        Assert.False(watch.Check(on: true, 9));   // on again: it counts from here
        watch.Restart();
        Assert.False(watch.Check(on: true, 0));   // a new tree counts from 0
        Assert.True(watch.Check(on: true, 1));
    }

    [Fact]
    public void A_ring_is_named_by_its_block_not_by_the_stage_pulse_put_on_it()
    {
        // the take setting asks the planner for this name: "pulse share stab_reverb7" is no block
        Assert.Equal("stab_reverb7", FuseBranch.BlockOf(FuseBranch.ShareStage + "stab_reverb7"));
        Assert.Equal("kick", FuseBranch.BlockOf(FuseBranch.PulseStage + "kick"));
        Assert.Equal("hats", FuseBranch.BlockOf("hats"));
    }

    [Fact]
    public void The_live_rings_window_lists_the_most_costly_ring_first()
    {
        string text = LiveRingsWindow.Describe(
            [new("bass", 0.2, 0.9, 0, 0, true), new("piano_stabs", 0.93, 0.1, 12, 2, true), new(string.Empty, 0.4, 0.5, 3, 1, false)], pressed: true, slowed: null);
        string[] lines = text.Split('\n');
        Assert.StartsWith("Making room: yes", lines[0], StringComparison.Ordinal);
        Assert.StartsWith("piano_stabs", lines[3], StringComparison.Ordinal);
        Assert.StartsWith("(mix)", lines[4], StringComparison.Ordinal);
        Assert.EndsWith("yes", lines[4], StringComparison.Ordinal);
        Assert.EndsWith("no", lines[3], StringComparison.Ordinal);
        Assert.Equal("No live tree", LiveRingsWindow.Describe([], pressed: false, slowed: null));
        Assert.Empty(LiveRingsWindow.DescribePlugins([]));
        string plugins = LiveRingsWindow.DescribePlugins([new Ample.Plugins.Standard.PluginLiveCount("lead", 3, 1, 640, 0)]);
        Assert.Matches(@"lead +3 +1 +640 +0\n", plugins);
        string slowed = LiveRingsWindow.Describe([new("x", 0.1, 0.5, 0, 0, true)], false, ("stab_reverb7", 1.5));
        Assert.StartsWith("Slowed on purpose: stab_reverb7 (1.5 s per s)\nMaking room: no", slowed, StringComparison.Ordinal);
    }

#if DEBUG
    [Fact]
    public void Debug_slow_down_a_block_sets_and_lifts_the_slow_switch()
    {
        WpfThread.Run(() =>
        {
            System.Windows.Controls.MenuItem menu = new();
            try
            {
                MainWindow.FillSlowDown(menu, []);
                Assert.Equal(["_Off", "No live tree"], menu.Items.OfType<System.Windows.Controls.MenuItem>().Select(i => (string)i.Header));
                MainWindow.FillSlowDown(menu, ["stab_reverb7", "kick", "kick", string.Empty]);
                System.Windows.Controls.MenuItem[] items = [.. menu.Items.OfType<System.Windows.Controls.MenuItem>()];
                Assert.Equal(["_Off", "kick", "stab__reverb7"], items.Select(i => (string)i.Header));
                System.Windows.Controls.MenuItem slower = items[2].Items.OfType<System.Windows.Controls.MenuItem>().Single(i => (string)i.Header == "1.5 s per s");
                slower.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.MenuItem.ClickEvent));
                Assert.Equal(("stab_reverb7", 1.5), FuseBranch.SlowOnPurpose);
                MainWindow.FillSlowDown(menu, ["stab_reverb7"]);
                System.Windows.Controls.MenuItem again = menu.Items.OfType<System.Windows.Controls.MenuItem>().Last();
                Assert.True(again.IsChecked);
                Assert.True(again.Items.OfType<System.Windows.Controls.MenuItem>().Single(i => (string)i.Header == "1.5 s per s").IsChecked);
                menu.Items.OfType<System.Windows.Controls.MenuItem>().First().RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.MenuItem.ClickEvent));
                Assert.Null(FuseBranch.SlowOnPurpose);
            }
            finally
            {
                FuseBranch.SlowOnPurpose = null;
            }
        });
    }
#endif
}
