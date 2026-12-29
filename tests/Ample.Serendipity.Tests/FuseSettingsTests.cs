using Ample.Serendipity.Playback;

namespace Ample.Serendipity.Tests;

/// <summary>The Fuse budget (W8): the blocks nearest the source go to the take first, until the rest fits.</summary>
public sealed class FuseBudgetTests
{
    [Fact]
    public void The_lowest_blocks_go_to_the_take_until_the_rest_fits()
    {
        int[] latencies = [480, 0, 4800, 240];   // from the source to the target, frames at 48 kHz
        Assert.Equal(0, FuseSettings.Cut(latencies, 48000, 200));   // 116 ms fits in 200
        Assert.Equal(3, FuseSettings.Cut(latencies, 48000, 50));    // 5 ms is left
        Assert.Equal(4, FuseSettings.Cut(latencies, 48000, 0));     // nothing with look-ahead stays live
        FusePlan plan = new("t", "src", ["a", "b", "c", "t"], string.Empty);
        FusePlan cut = FuseSettings.Cut(plan, 3, "over");
        Assert.Equal("c", cut.Source);
        Assert.Equal(["t"], cut.Live);
        Assert.Equal("t", FuseSettings.Cut(plan, 4, "over").Source);
        Assert.Contains(250, FuseSettings.Presets);
        // Z70: a block that stays live keeps its strategy: an approximation stays one after the cut, the cut blocks leave the list
        FusePlan near = new("t", "src", ["a", "b", "c", "t"], string.Empty, Approximate: ["b", "t"]);
        Assert.Equal(["t"], FuseSettings.Cut(near, 3, "over").Approximate);
    }
}

public sealed class FuseSettingsTests
{
    [Fact]
    public void Look_ahead_over_the_limit_gives_a_reason()
    {
        string? reason = FuseSettings.LimitReason(4800, 48000, 50);   // 100 ms against 50
        Assert.NotNull(reason);
        Assert.Contains("100 ms", reason, StringComparison.Ordinal);
        Assert.Null(FuseSettings.LimitReason(2400, 48000, 50));   // exactly at the limit runs live
        Assert.Null(FuseSettings.LimitReason(0, 48000, 0));
    }

    [Fact]
    public void A_take_plan_has_nothing_live_and_keeps_the_reason()
    {
        FusePlan slow = new("echo", "tone", ["tone", "echo"], string.Empty);
        FusePlan take = FuseSettings.FromTake(slow, "too slow");
        Assert.Empty(take.Live);
        Assert.Equal("echo", take.Source);
        Assert.Equal("too slow", take.Why);
    }

    [Fact]
    public void The_settings_stay_inside_their_limits()
    {
        FuseSettings s = new() { MaxLatencyMs = double.NaN };
        s.Normalize();
        Assert.Equal(100, s.MaxLatencyMs);
        s.MaxLatencyMs = 99999;
        s.Normalize();
        Assert.Equal(FuseSettings.MaxLatencyMsLimit, s.MaxLatencyMs);
    }

    [Fact]
    public void Koda_says_one_sentence_for_live_and_take_blocks()
    {
        Assert.Equal(string.Empty, KodaExplain.FuseSentence(null, "x", 5));
        Assert.Contains("runs live", KodaExplain.FuseSentence(FuseKind.Realtime, string.Empty, 12), StringComparison.Ordinal);
        Assert.Contains("12 ms", KodaExplain.FuseSentence(FuseKind.Realtime, string.Empty, 12), StringComparison.Ordinal);
        string take = KodaExplain.FuseSentence(FuseKind.Cached, "It changes over time.", 0);
        Assert.Contains("from its take", take, StringComparison.Ordinal);
        Assert.Contains("changes over time", take, StringComparison.Ordinal);
        Assert.Contains("approximation", KodaExplain.FuseSentence(FuseKind.Approximation, string.Empty, 0), StringComparison.Ordinal);
        Assert.Contains("being made", KodaExplain.FuseSentence(FuseKind.Rendering, string.Empty, 0), StringComparison.Ordinal);
        Assert.Contains("older than the text", KodaExplain.FuseSentence(FuseKind.Stale, string.Empty, 0), StringComparison.Ordinal);
    }

    [Fact]
    public void An_instrument_that_could_not_be_made_live_shows_take()
    {
        // Z50: the plan wanted the synth live, the host had to play its take: the board says TAKE, not LIVE
        FusePlan plan = new("echo", "lead", ["echo"], string.Empty, NotesFrom: ("melody", "notes"));
        Dictionary<string, FuseKind> live = FuseChainHost.StatesOf(plan, new HashSet<string>(), new Dictionary<string, string>());
        Assert.Equal(FuseKind.Realtime, live["lead"]);
        Dictionary<string, string> fell = new(StringComparer.Ordinal) { ["lead"] = "lead has no live twin here: it plays from its take." };
        Dictionary<string, FuseKind> taken = FuseChainHost.StatesOf(plan, new HashSet<string>(), fell);
        Assert.Equal(FuseKind.Cached, taken["lead"]);
        Assert.Equal(FuseKind.Realtime, taken["echo"]);
    }

    [Fact]
    public void A_take_being_made_shows_render_and_a_take_older_than_the_text_shows_stale()
    {
        // W64: while the chain is prepared its takes are Rendering (the chain that plays on keeps its states); after an edit under the chain they are Stale
        FusePlan plan = new("echo", "tone", ["echo"], string.Empty);
        Dictionary<string, FuseKind> preparing = FuseChainHost.PreparingStates(plan, null);
        Assert.Equal(FuseKind.Rendering, preparing["tone"]);
        Assert.False(preparing.ContainsKey("echo"));
        Dictionary<string, FuseKind> old = new(StringComparer.Ordinal) { ["other"] = FuseKind.Realtime, ["tone"] = FuseKind.Cached };
        Assert.Equal(FuseKind.Realtime, FuseChainHost.PreparingStates(plan, old)["other"]);
        Dictionary<string, FuseKind> stale = FuseChainHost.StaleStates(old)!;
        Assert.Equal(FuseKind.Stale, stale["tone"]);
        Assert.Equal(FuseKind.Realtime, stale["other"]);
        Assert.Null(FuseChainHost.StaleStates(new Dictionary<string, FuseKind> { ["x"] = FuseKind.Realtime }));
        Assert.Equal("RENDER", BlockGraphView.FuseBadge(FuseKind.Rendering));
        Assert.Equal("STALE", BlockGraphView.FuseBadge(FuseKind.Stale));
        Assert.Equal("LIVE", BlockGraphView.FuseBadge(FuseKind.Realtime));
        Assert.Equal("TAKE", BlockGraphView.FuseBadge(FuseKind.Cached));
    }

    [Theory]
    [InlineData(110, false)]   // normalize v1.0: beside the button
    [InlineData(172, true)]    // a long type: in the head
    public void The_chip_on_a_card_is_clear_of_the_light_of_the_power(double used, bool inHead)
    {
        System.Windows.Point card = new(100, 50);
        double button = card.X + 180;
        (System.Windows.Rect chip, bool head) = BlockGraphView.FuseChip(card, card.X + used, button, 30, new(44, 14));
        Assert.Equal(inHead, head);
        Assert.False(chip.IntersectsWith(BlockGraphView.PowerRect(card)));
        Assert.True(head ? chip.Bottom < card.Y + BlockGraph.HeadHeight && chip.X >= card.X + 25 : chip.X >= card.X + used && chip.Right <= button && chip.Top > card.Y + BlockGraph.HeadHeight);
    }

    [Fact]
    public void The_approximation_settings_have_rows_in_the_settings_window()
    {
        // Z61: the switch and the per-block list of W11 can be changed in the settings window, not only in settings.json
        StudioSettings settings = new();
        SettingItem all = SettingsCatalog.Items.Single(i => i.Id == "fuse.approximations");
        all.Set(settings, false);
        Assert.False(settings.Fuse.Approximations);
        Assert.False((bool)all.Get(settings));
        SettingItem exact = SettingsCatalog.Items.Single(i => i.Id == "fuse.exact-blocks");
        exact.Set(settings, " echo, wall;echo  hall ");
        Assert.Equal(["echo", "wall", "hall"], settings.Fuse.ExactBlocks);
        Assert.Equal("echo, wall, hall", exact.Get(settings));
        Assert.False(settings.Fuse.Policy.Allows("wall"));
        exact.Set(settings, string.Empty);
        Assert.Empty(settings.Fuse.ExactBlocks);
    }
}
