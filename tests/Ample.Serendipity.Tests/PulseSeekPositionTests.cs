using System.IO;

namespace Ample.Serendipity.Tests;

/// <summary>Right after a seek in Pulse the position is the place that was asked for, not 0 (Q14).</summary>
public sealed class PulseSeekPositionTests
{
    [Theory]
    [InlineData(15.3, 1, 0.0, 15.3)]    // the tree is made again: the old voice is gone and reports 0
    [InlineData(15.3, 2, 0.02, 15.3)]
    [InlineData(15.3, 0, 15.5, 15.5)]   // nothing is being made: the live place
    [InlineData(0.0, 1, 0.0, 0.0)]      // a seek to the start holds 0, as asked
    public void The_position_holds_the_seek_target_until_the_new_tree_plays(double target, int listening, double live, double expected) =>
        Assert.Equal(expected, FuseChainHost.HeldPosition(target, listening, live));

    [Fact]
    public void Without_a_seek_the_live_position_is_shown() => Assert.Equal(7.5, FuseChainHost.HeldPosition(null, 1, 7.5));

    // a source check (a seek needs a playing tree, which a unit test cannot make): the shape of the three steps, never their comments or spacing (#2538)
    [Fact]
    public void A_seek_in_Pulse_sets_the_target_and_the_new_clock_clears_it()
    {
        string host = File.ReadAllText(Path.Combine(global::Ample.Testing.RepoRoot.Folder, "src", "Ample.Serendipity", "FuseChainHost.cs"));
        Assert.Matches(@"if\s*\(\s*pulse\s*\)\s*seekTarget\s*=\s*seconds\s*;", host);
        Assert.Matches(@"PositionSeconds\s*=>\s*HeldPosition\(\s*seekTarget\s*,", host);
        Assert.Matches(@"seekTarget\s*=\s*null\s*;", host);
    }
}
