using Ample.Audio.Engine;
using Ample.Core.Abstractions;

namespace Ample.Core.Tests;

/// <summary>The length of a silence block is a number in the song, not the bars around it, so it is checked for itself (security finding 207).</summary>
public sealed class SilenceLengthTests
{
    private const int Rate = 44100;

    private static SilenceTake Take(string length) => SilenceBlock.TakeOf(new RenderRequest(
        Sf2VoiceTests.Block("silence", "length " + length), EngineRig.Spec.Templates["silence"], Rate, Rate * 2, 1, 1,
        new HashSet<int> { 1 }, new Dictionary<string, byte[]>(), 0, Path.GetTempPath()));

    [Theory]
    [InlineData("6087 s")]            // 2^28 samples are 6086.99 seconds
    [InlineData("99999 s")]
    [InlineData("4294967296 ms")]     // 2^32: it wrapped to 0 in an int
    public void A_length_over_the_limit_is_refused_before_the_sound_is_made(string length) =>
        Assert.Equal("AMP5531", Assert.Throws<AmpleException>(() => Take(length)).DiagnosticCode);

    [Theory]
    [InlineData("6086 s", 6086 * Rate)]
    [InlineData("10 s", 10 * Rate)]
    [InlineData("auto", 2 * Rate)]
    public void A_length_up_to_the_limit_is_what_it_was(string length, int samples) => Assert.Equal(samples, Take(length).Length);
}
