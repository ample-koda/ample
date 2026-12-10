using Ample.Audio.Streaming;

namespace Ample.Audio.Tests;

/// <summary>
/// The live compressor follows only the plain law (a peak detector, linear reduction, no knee). A compressor with mode nectar, reduction db or a knee
/// plays from its take in live playback, with a reason, so live and build agree.
/// </summary>
public sealed class CompressorLawLiveTests
{
    private static Func<string, string> Params(params (string Name, string Value)[] values) =>
        name => values.FirstOrDefault(v => v.Name == name).Value ?? string.Empty;

    [Theory]
    [InlineData("mode", "nectar")]
    [InlineData("reduction", "db")]
    [InlineData("knee", "3 dB")]
    public void A_compressor_on_the_law_path_plays_from_its_take(string name, string value)
    {
        Func<string, string> text = Params(("threshold", "-18 dB"), (name, value));
        Assert.Null(StreamingEffects.Create("compressor", text, 44100, 2));
        Assert.Contains("plays from its take", StreamingEffects.TakeReason("compressor", text), StringComparison.Ordinal);
    }

    [Fact]
    public void A_plain_compressor_and_a_switched_off_one_stay_live()
    {
        Func<string, string> plain = Params(("threshold", "-18 dB"), ("knee", "0 dB"));
        Assert.NotNull(StreamingEffects.Create("compressor", plain, 44100, 2));
        Assert.Null(StreamingEffects.TakeReason("compressor", plain));
        Func<string, string> off = Params(("mode", "nectar"), ("enabled", "off"));
        Assert.NotNull(StreamingEffects.Create("compressor", off, 44100, 2));
        Assert.Null(StreamingEffects.TakeReason("compressor", off));
    }
}
