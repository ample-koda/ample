using Ample.Core.Abstractions;

namespace Ample.Server.Tests;

[Collection("AMPLE_FFMPEG env")]
public sealed class DecodeToWavTests
{
    [Theory]
    [InlineData(".sh")]
    [InlineData(".wav")]
    [InlineData("")]
    [InlineData("/../x")]
    [InlineData(".mp3 -f lavfi")]
    public async Task An_extension_that_is_not_an_allowed_audio_type_is_refused_before_anything_is_started(string extension)
    {
        AmpleException error = await Assert.ThrowsAsync<AmpleException>(() => Routes.DecodeToWavAsync([1, 2, 3], extension, CancellationToken.None));
        Assert.Equal("AMP5290", error.DiagnosticCode);
    }

    [Fact]
    public async Task An_unusable_AMPLE_FFMPEG_is_ignored_and_an_allowed_extension_goes_on_to_the_decoder()
    {
        string? before = Environment.GetEnvironmentVariable("AMPLE_FFMPEG");
        try
        {
            Environment.SetEnvironmentVariable("AMPLE_FFMPEG", "sh -c \"echo bad\"");
            AmpleException error = await Assert.ThrowsAnyAsync<AmpleException>(() => Routes.DecodeToWavAsync([1, 2, 3], ".MP3", CancellationToken.None));
            Assert.Equal("AMP5290", error.DiagnosticCode);
        }
        finally
        {
            Environment.SetEnvironmentVariable("AMPLE_FFMPEG", before);
        }
    }
}
