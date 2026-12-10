using Ample.Serendipity.Playback;

namespace Ample.Serendipity.Tests;

/// <summary>
/// Z84 (owner, 2026-11-27): a branch that the workers render ahead (a ring) costs warm-up time, not a wait of the audio thread, so the look-ahead limit
/// counts only what the audio thread itself waits for: a 481 ms scratch in a mixer input stays live under a 100 ms limit, the main chain still obeys it.
/// </summary>
public sealed class FuseWorkerBudgetTests
{
    private const int Rate = 48000;
    private static readonly int Limit = Rate / 10;   // 100 ms
    private static readonly int Scratch = 481 * Rate / 1000;

    private static IReadOnlyList<FuseStrategy> Strategies(FusePlan plan, string block) => block switch
    {
        "scratchy" => [new FuseStrategy("its exact twin", FuseAccuracy.Exact, Scratch), FuseStrategy.Take],
        _ => [new FuseStrategy("its exact twin", FuseAccuracy.Exact, 0), FuseStrategy.Take],
    };

    private static FusePlan WithBranch() => new(
        "final", "top", ["final"], "live", Inputs: new Dictionary<string, FusePlan> { ["in1"] = new("scratchy", "one", ["scratchy"], "live") });

    [Fact]
    public void A_slow_scratch_inside_a_worker_branch_stays_live_under_the_limit()
    {
        FuseFit fit = FuseBudget.Fit(WithBranch(), Strategies, Limit, Rate, workers: true);
        Assert.Equal(["scratchy"], fit.Plan.Inputs!["in1"].Live);
        Assert.Empty(fit.Reasons);
        Assert.Equal(0, fit.Frames);
    }

    [Fact]
    public void Without_workers_the_same_branch_still_counts_and_plays_from_its_take()
    {
        FuseFit fit = FuseBudget.Fit(WithBranch(), Strategies, Limit, Rate, workers: false);
        Assert.Empty(fit.Plan.Inputs!["in1"].Live);
        Assert.Single(fit.Reasons);
    }

    [Fact]
    public void The_main_chain_still_obeys_the_limit_with_workers()
    {
        FusePlan main = new("scratchy", "one", ["scratchy"], "live");
        FuseFit fit = FuseBudget.Fit(main, Strategies, Limit, Rate, workers: true);
        Assert.Empty(fit.Plan.Live);
        Assert.StartsWith("scratchy and the blocks before it play from their take", Assert.Single(fit.Reasons), StringComparison.Ordinal);
    }

    [Fact]
    public void A_branch_without_live_blocks_is_not_a_worker_branch()
    {
        Assert.True(FuseBudget.OnWorker(new FusePlan("a", "b", ["a"], "live")));
        Assert.False(FuseBudget.OnWorker(new FusePlan("a", "a", [], "take")));
        Assert.True(FuseBudget.OnWorker(new FusePlan("m", "m", [], "sum", Inputs: new Dictionary<string, FusePlan> { ["in1"] = new("a", "a", [], "take") })));
    }
}
