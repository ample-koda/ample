using System.IO;

namespace Ample.Serendipity.Tests;

/// <summary>A seek to the start while Fuse or Pulse plays jumps at once; a remake from the start still hands over on the bar line (Q16).</summary>
public sealed class SeekToZeroTests
{
    [Theory]
    [InlineData(0, false, false, true)]    // a remake from the start: the old chain plays on until the new one is ready
    [InlineData(0, true, false, false)]    // a seek to 0 (Home, PageDown at the start, a click at the left edge): jumps now
    [InlineData(48000, true, false, false)]
    [InlineData(48000, false, false, false)]
    [InlineData(48000, false, true, true)]  // a remake that is due soon
    [InlineData(0, true, true, false)]   // a seek never hands over
    public void A_seek_never_waits_for_a_bar_line(long startFrame, bool seek, bool soon, bool expected) =>
        Assert.Equal(expected, FuseChainHost.HandsOver(startFrame, seek, soon));

    [Fact]
    public void The_position_seek_asks_for_a_seek_in_Fuse_and_Pulse()
    {
        string dir = AppContext.BaseDirectory;
        while (!Directory.Exists(Path.Combine(dir, "src", "Ample.Serendipity"))) dir = Path.GetDirectoryName(dir)!;
        string host = File.ReadAllText(Path.Combine(dir, "src", "Ample.Serendipity", "FuseChainHost.cs"));
        Assert.Contains("FrameOf(seconds, v.Input.SampleRate), seek: true);", host, StringComparison.Ordinal);
        string pulse = File.ReadAllText(Path.Combine(dir, "src", "Ample.Serendipity", "FuseChainHost.Pulse.cs"));
        Assert.Contains("ListenCoreAsync(song, block, limitReason, startFrame, cut, soon, seek)", pulse, StringComparison.Ordinal);
    }
}
