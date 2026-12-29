using System.Diagnostics;
using Ample.Audio.Engine;
using Ample.Core.Abstractions;

namespace Ample.Core.Tests;

/// <summary>A few megabytes of a packed audio file can hold hours of silence: decoding it must not fill the memory (issue 3274, finding 226).</summary>
[Trait("Category", "Sampler")]
public sealed class AudioFileBombTests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("ample-bomb-").FullName;

    public void Dispose() => Directory.Delete(folder, true);

    // Made by ffmpeg itself: silence as FLAC. The frames of silence are a few bytes each.
    private string Flac(string source, int seconds)
    {
        string path = Path.Combine(folder, "a.flac");
        ProcessStartInfo start = new(ProgramSearch.Ffmpeg()!) { RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
        string[] arguments = ["-v", "error", "-y", "-f", "lavfi", "-t", $"{seconds}", "-i", source, "-ac", "2", "-ar", "8000", "-frame_size", "65535", path];
        foreach (string argument in arguments) start.ArgumentList.Add(argument);
        using Process made = Process.Start(start)!;
        string error = made.StandardError.ReadToEnd();
        made.WaitForExit();
        Assert.True(made.ExitCode == 0, error);
        return path;
    }

    [FfmpegFact]
    [Trait("Speed", "Slow")]
    public void Hours_of_silence_in_a_small_file_are_refused_before_they_fill_the_memory()
    {
        // 2.4 hours at 8 kHz in stereo: 276 MB of sound from a file of under 200 KB
        string path = Flac("anullsrc=r=8000:cl=stereo", 8640);
        Assert.InRange(new FileInfo(path).Length, 1, 200_000);
        AmpleException refused = Assert.Throws<AmpleException>(() => AudioFile.ReadWav(path));
        Assert.Equal("AMP5350", refused.DiagnosticCode);
        Assert.Contains("a.flac", refused.Message, StringComparison.Ordinal);
    }

    [FfmpegFact]
    [Trait("Speed", "Slow")]
    public void A_long_recording_just_under_the_limit_is_read()
    {
        // 262.4 MB of the 268.4 MB that every file may unpack to, all of it silence: the worst an honest file can be
        string path = Flac("anullsrc=r=8000:cl=stereo", 8200);
        Assert.True(AudioFile.ReadWav(path).Length > 8200 * 32_000);
        using CancellationTokenSource stop = new();
        stop.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() => AudioFile.ReadWav(path, stop.Token));
    }

    [Theory]
    [InlineData(0, 268_435_456)]
    [InlineData(1_048_576, 268_435_456)]
    [InlineData(1_048_577, 268_435_712)]
    [InlineData(3_600_000, 921_600_000)]   // an hour of speech at 8 kbit/s; at 48 kHz in stereo it is 691 MB of WAV
    [InlineData(57_600_000, 2_147_483_591)]   // an hour of mp3 at 128 kbit/s
    [InlineData(long.MaxValue, 2_147_483_591)]
    public void The_limit_follows_the_size_of_the_file(long packed, long most) => Assert.Equal(most, PackedAudio.MostBytes(packed));
}
