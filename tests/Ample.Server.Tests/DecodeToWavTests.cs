using System.Diagnostics;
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

    /// <summary>A small file can hold hours of silence: an upload of one must not fill the memory (issue 3274, finding 226).</summary>
    [FfmpegFact]
    [Trait("Speed", "Slow")]
    public async Task Hours_of_silence_in_a_small_upload_are_refused()
    {
        string folder = Directory.CreateTempSubdirectory("ample-bomb-").FullName;
        try
        {
            // 2.4 hours at 8 kHz in stereo: 276 MB of sound from a file of about 26 KB
            string flac = Path.Combine(folder, "a.flac");
            ProcessStartInfo start = new(ProgramSearch.Ffmpeg()!) { UseShellExecute = false, CreateNoWindow = true };
            string[] arguments = ["-v", "error", "-y", "-f", "lavfi", "-t", "8640", "-i", "anullsrc=r=8000:cl=stereo", "-frame_size", "65535", flac];
            foreach (string argument in arguments) start.ArgumentList.Add(argument);
            using Process made = Process.Start(start)!;
            await made.WaitForExitAsync();
            Assert.Equal(0, made.ExitCode);
            byte[] small = await File.ReadAllBytesAsync(flac);
            Assert.InRange(small.Length, 1, 200_000);
            AmpleException error = await Assert.ThrowsAsync<AmpleException>(() => Routes.DecodeToWavAsync(small, ".flac", CancellationToken.None));
            Assert.Equal("AMP5290", error.DiagnosticCode);
            Assert.Contains("256 MB", error.Message, StringComparison.Ordinal);
            // the FLAC of a package comes from anyone as well
            string wav = Path.Combine(folder, "a.wav");
            error = await Assert.ThrowsAsync<AmpleException>(() => Ample.Plugins.Package.TxFlac.DecodeFromPackageAsync(flac, wav, 16, "stem.wav", CancellationToken.None));
            Assert.Equal("AMP5461", error.DiagnosticCode);
            Assert.Contains("stem.wav", error.Message, StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }
}
