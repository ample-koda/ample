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

    // a source check (a seek needs a playing tree): the seek of the slider asks ListenAsync for a seek, and Pulse passes it on;
    // the shape only, so a wrapper around the call (Launch) or a renamed local does not fail it (#2538)
    [Fact]
    public void The_position_seek_asks_for_a_seek_in_Fuse_and_Pulse()
    {
        string folder = Path.Combine(global::Ample.Testing.RepoRoot.Folder, "src", "Ample.Serendipity");
        string host = File.ReadAllText(Path.Combine(folder, "FuseChainHost.cs"));
        Assert.Matches(@"ListenAsync\([^;]*FrameOf\(\s*seconds\s*,[^;]*seek:\s*true\s*\)", host);
        string pulse = File.ReadAllText(Path.Combine(folder, "FuseChainHost.Pulse.cs"));
        Assert.Matches(@"ListenCoreAsync\([^;]*,\s*seek\s*\)", pulse);
    }
}
