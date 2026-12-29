namespace Ample.Serendipity.Tests;

/// <summary>The build state of the cards, as the web canvas shows it (statOf): waiting, building with how far, done, cache hit, failed, blocked, out of date.</summary>
public sealed class BlockBuildStatesTests
{
    [Fact]
    public void While_a_build_runs_a_card_waits_then_builds_with_how_far_it_is()
    {
        BlockBuildStates states = new();
        BlockBuildRun build = states.Start("song");
        build.Report("a", "queued", 0);
        Assert.Equal(CardBuildKind.Waiting, states.StateOf("a", "song").Kind);
        build.Report("a", "running", 0.4);
        CardBuildState running = states.StateOf("a", "song");
        Assert.Equal((CardBuildKind.Running, 0.4, "building 40%"), (running.Kind, running.Fraction, running.Text));
        Assert.Equal(CardBuildKind.None, states.StateOf("b", "song").Kind);   // nothing known of b yet
    }

    [Theory]
    [InlineData("rendered", CardBuildKind.Done)]
    [InlineData("cached", CardBuildKind.Cached)]
    [InlineData("frozen", CardBuildKind.Cached)]
    [InlineData("deferred", CardBuildKind.Cached)]
    [InlineData("failed", CardBuildKind.Failed)]
    [InlineData("skipped", CardBuildKind.Blocked)]
    public void The_result_of_a_block_is_its_kind(string status, CardBuildKind kind)
    {
        BlockBuildStates states = new();
        BlockBuildRun build = states.Start("song");
        build.Report("a", "running", 0.9);
        build.Finish("a", status, "why");
        Assert.Equal(kind, states.StateOf("a", "song").Kind);
        build.End(null);
        Assert.Equal(kind, states.StateOf("a", "song").Kind);
    }

    [Fact]
    public void A_change_of_the_song_after_the_build_makes_built_cards_out_of_date_but_keeps_a_failure()
    {
        BlockBuildStates states = new();
        BlockBuildRun build = states.Start("song");
        build.End([("a", "rendered", null), ("b", "failed", "no file")]);
        Assert.Equal(CardBuildKind.Stale, states.StateOf("a", "song changed").Kind);
        Assert.Equal(CardBuildKind.Failed, states.StateOf("b", "song changed").Kind);
        Assert.Equal("no file", states.StateOf("b", "song changed").Tip);
    }

    [Fact]
    public void A_new_build_forgets_the_old_results_and_every_report_changes_the_version()
    {
        BlockBuildStates states = new();
        BlockBuildRun build = states.Start("one");
        build.End([("a", "failed", "x")]);
        long before = states.Version;
        states.Start("two");
        Assert.True(states.Version > before);
        Assert.Equal(CardBuildKind.None, states.StateOf("a", "two").Kind);
        Assert.True(states.Running);
    }

    [Fact]
    public void Reports_from_many_threads_at_once_are_all_kept()
    {
        BlockBuildStates states = new();
        BlockBuildRun build = states.Start("song");
        Parallel.For(0, 200, i => build.Finish("b" + i, "rendered"));
        build.End(null);
        Assert.All(Enumerable.Range(0, 200), i => Assert.Equal(CardBuildKind.Done, states.StateOf("b" + i, "song").Kind));
    }

    [Fact]
    public void A_build_that_a_newer_one_overtook_changes_nothing_on_the_cards()
    {
        BlockBuildStates states = new();
        BlockBuildRun older = states.Start("one");
        older.Report("a", "running", 0.9);
        BlockBuildRun newer = states.Start("two");
        newer.Report("a", "running", 0.2);
        older.Report("a", "running", 1);   // what the engine of the older build still says before it sees the cancel
        older.Finish("a", "failed", "cancelled");
        older.End([("a", "failed", "cancelled"), ("b", "failed", "cancelled")]);
        Assert.True(states.Running, "the end of the older build ended the newer one");
        Assert.False(states.Shows(older));
        Assert.Equal((CardBuildKind.Running, 0.2), (states.StateOf("a", "two").Kind, states.StateOf("a", "two").Fraction));
        Assert.Equal(CardBuildKind.None, states.StateOf("b", "two").Kind);
        newer.End([("a", "rendered", null)]);
        Assert.False(states.Running);
        Assert.Equal(CardBuildKind.Done, states.StateOf("a", "two").Kind);
    }
}
