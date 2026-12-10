namespace Ample.Serendipity.Tests;

/// <summary>The build state of the cards, as the web canvas shows it (statOf): waiting, building with how far, done, cache hit, failed, blocked, out of date.</summary>
public sealed class BlockBuildStatesTests
{
    [Fact]
    public void While_a_build_runs_a_card_waits_then_builds_with_how_far_it_is()
    {
        BlockBuildStates states = new();
        states.Start("song");
        states.Report("a", "queued", 0);
        Assert.Equal(CardBuildKind.Waiting, states.StateOf("a", "song").Kind);
        states.Report("a", "running", 0.4);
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
        states.Start("song");
        states.Report("a", "running", 0.9);
        states.Finish("a", status, "why");
        Assert.Equal(kind, states.StateOf("a", "song").Kind);
        states.End(null);
        Assert.Equal(kind, states.StateOf("a", "song").Kind);
    }

    [Fact]
    public void A_change_of_the_song_after_the_build_makes_built_cards_out_of_date_but_keeps_a_failure()
    {
        BlockBuildStates states = new();
        states.Start("song");
        states.End([("a", "rendered", null), ("b", "failed", "no file")]);
        Assert.Equal(CardBuildKind.Stale, states.StateOf("a", "song changed").Kind);
        Assert.Equal(CardBuildKind.Failed, states.StateOf("b", "song changed").Kind);
        Assert.Equal("no file", states.StateOf("b", "song changed").Tip);
    }

    [Fact]
    public void A_new_build_forgets_the_old_results_and_every_report_changes_the_version()
    {
        BlockBuildStates states = new();
        states.Start("one");
        states.End([("a", "failed", "x")]);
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
        states.Start("song");
        Parallel.For(0, 200, i => states.Finish("b" + i, "rendered"));
        states.End(null);
        Assert.All(Enumerable.Range(0, 200), i => Assert.Equal(CardBuildKind.Done, states.StateOf("b" + i, "song").Kind));
    }
}
