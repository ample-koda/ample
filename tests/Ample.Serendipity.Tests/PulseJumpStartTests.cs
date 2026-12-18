namespace Ample.Serendipity.Tests;

public sealed class PulseJumpStartTests
{
    [Fact]
    public void A_jump_starts_its_tree_at_once_and_a_remake_while_a_tree_plays_waits_for_the_pass()
    {
        // a jump during the first notes pass of Transcendence waited for all of it (7.4 s) while the old place played on (2026-12-18)
        Assert.True(FuseChainHost.QuickStart(nothingPlays: true, jump: false));   // Play
        Assert.True(FuseChainHost.QuickStart(nothingPlays: false, jump: true));   // a jump while a tree plays
        Assert.True(FuseChainHost.QuickStart(nothingPlays: true, jump: true));
        Assert.False(FuseChainHost.QuickStart(nothingPlays: false, jump: false));   // an edit: the old tree plays on until the new one has its notes
    }
}
