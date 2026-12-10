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

    [Fact]
    public void A_seek_in_Pulse_sets_the_target_and_the_new_clock_clears_it()
    {
        string dir = AppContext.BaseDirectory;
        while (!Directory.Exists(Path.Combine(dir, "src", "Ample.Serendipity"))) dir = Path.GetDirectoryName(dir)!;
        string host = File.ReadAllText(Path.Combine(dir, "src", "Ample.Serendipity", "FuseChainHost.cs")).Replace("\r\n", "\n", StringComparison.Ordinal);
        Assert.Contains("if (pulse) seekTarget = seconds;", host, StringComparison.Ordinal);
        Assert.Contains("public double PositionSeconds => HeldPosition(seekTarget, listening, LivePositionSeconds);", host, StringComparison.Ordinal);
        Assert.Contains("seekTarget = null;   // the clock runs from the new place now", host, StringComparison.Ordinal);
    }
}
