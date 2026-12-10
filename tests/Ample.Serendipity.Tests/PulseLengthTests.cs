using System.IO;

namespace Ample.Serendipity.Tests;

/// <summary>While the takes of a Pulse tree are built, the slider has the length of the song (Q18).</summary>
public sealed class PulseLengthTests
{
    [Theory]
    [InlineData(0.0, 2_764_800L, 48000, 57.6)]   // the tree has no loop yet: the song's bars
    [InlineData(30.0, 2_534_400L, 44100, 30.0)]  // the tree's own loop wins
    [InlineData(0.0, 0L, 44100, 0.0)]            // no song length known
    [InlineData(0.0, 2_534_400L, 0, 0.0)]
    public void The_slider_length_is_the_loop_of_the_tree_or_the_song(double loop, long songFrames, int rate, double expected) =>
        Assert.Equal(expected, FuseChainHost.PulseLength(loop, songFrames, rate), 6);

    [Fact]
    public void The_host_reads_the_length_through_PulseLength()
    {
        string dir = AppContext.BaseDirectory;
        while (!Directory.Exists(Path.Combine(dir, "src", "Ample.Serendipity"))) dir = Path.GetDirectoryName(dir)!;
        string host = File.ReadAllText(Path.Combine(dir, "src", "Ample.Serendipity", "FuseChainHost.cs"));
        Assert.Contains("PulseLength(SecondsOf(v.LoopFrames, v.Input.SampleRate)", host, StringComparison.Ordinal);
    }
}
