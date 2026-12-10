namespace Ample.Serendipity.Tests;

/// <summary>Z80: a take that comes from the cache never flashes RENDER; a take that is really being made says it after a moment.</summary>
public sealed class RenderBadgeGateTests
{
    [Fact]
    public void A_chain_prepared_before_the_moment_never_shows_the_badge()
    {
        RenderBadgeGate gate = new();
        int preparing = gate.Begin();
        Assert.True(gate.Wanted(preparing));   // it waits: the moment has not come
        gate.End();   // the chain was ready (the takes came from the cache)
        Assert.False(gate.Wanted(preparing));   // the moment comes and the badge is not shown
    }

    [Fact]
    public void A_chain_still_being_made_when_the_moment_comes_shows_it_and_a_newer_one_replaces_an_older_one()
    {
        RenderBadgeGate gate = new();
        int first = gate.Begin();
        Assert.True(gate.Wanted(first));
        int second = gate.Begin();   // an edit made another preparation
        Assert.False(gate.Wanted(first));
        Assert.True(gate.Wanted(second));
        Assert.InRange(FuseChainHost.RenderBadgeDelayMs, 1, 999);
    }
}
