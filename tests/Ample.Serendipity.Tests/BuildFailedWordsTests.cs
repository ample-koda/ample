namespace Ample.Serendipity.Tests;

/// <summary>A build that ended well and a playing that failed are told apart. No window is made.</summary>
public sealed class BuildFailedWordsTests
{
    // Pins: with no sound device a good build was reported as "Build or playback failed"
    [Theory]
    [InlineData(true, "Playback failed: No sound device could be opened.")]
    [InlineData(false, "Build failed: No sound device could be opened.")]
    public void The_line_says_which_of_the_two_failed(bool playing, string expected) =>
        Assert.Equal(expected, MainWindow.FailedWords(playing, "No sound device could be opened."));
}
