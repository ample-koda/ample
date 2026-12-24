using System.Diagnostics;
using Ample.Audio.Engine;
using Ample.Core.Abstractions;
using Ample.Testing;

namespace Ample.Cli.Tests;

/// <summary>Alone: a test sets AMPLE_FFMPEG for the whole process.</summary>
[CollectionDefinition("AMPLE_FFMPEG env", DisableParallelization = true)]
public sealed class FfmpegSettingRunsAlone;

/// <summary>A test that encodes: skipped with the reason where there is no ffmpeg.</summary>
public sealed class FfmpegTheoryAttribute : TheoryAttribute
{
    /// <inheritdoc/>
    public override string? Skip { get => base.Skip ?? (ProgramSearch.Ffmpeg() is null ? "ffmpeg is not on the PATH of this computer" : null); set => base.Skip = value; }
}

/// <summary><c>ample tracker render</c> to mp3 and flac on every path that the core renders itself (TEST-MATRIX-product.md, C-16).</summary>
[Collection("AMPLE_FFMPEG env")]
public sealed class TrackerEncodeTests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("ample-cli-encode-").FullName;

    public TrackerEncodeTests() => TrackerSongs.CopyTo(folder, "tiny");

    public void Dispose() => Directory.Delete(folder, recursive: true);

    private string At(string name) => Path.Combine(folder, name);

    // exact: the length of the module; rate: another rate; song: a block in a song
    private string[] Way(string way)
    {
        if (way != "song") return [Path.Combine(folder, "trackers", "tiny.ampletracker"), .. way == "exact" ? new[] { "--exact" } : ["--rate", "48000"]];
        File.WriteAllText(At("song.amplet"), TrackerSongs.Song("tiny") + "master m {\n  from t.audio -> audio\n}\n");
        return [At("song.amplet")];
    }

    private static (int Code, string Output) Render(string[] way, string file, params string[] more)
    {
        using StringWriter output = new();
        string root = RepoRoot.Folder;
        int code = CliApplication.Run(
            ["tracker", "render", .. way, "--out", file, .. more, "--spec", Path.Combine(root, "spec"), "--docs", Path.Combine(root, "docs")], output);
        return (code, output.ToString());
    }

    [FfmpegTheory]
    [Trait("Tracker", "C-16")]
    [InlineData("exact", "16")]
    [InlineData("rate", "16")]
    [InlineData("song", "16")]
    [InlineData("exact", "float")]
    public void A_flac_has_the_samples_of_the_wav(string way, string bits)
    {
        string[] from = Way(way);
        string wav = At("a.wav"), flac = At("a.flac");
        (int code, string output) = Render(from, wav, "--bits", bits);
        Assert.True(code == 0, output);
        (code, output) = Render(from, flac, "--bits", bits);
        Assert.True(code == 0, output);
        Assert.Equal("fLaC"u8.ToArray(), File.ReadAllBytes(flac)[..4]);
        int[] want = Decoded(wav), got = Decoded(flac);
        Assert.Equal(want.Length, got.Length);
        // a flac has at most 24 bits, so of a float wav the nearest step of that is left
        int within = bits == "16" ? 0 : 256;
        for (int i = 0; i < want.Length; i++)
        {
            if (Math.Abs((long)want[i] - got[i]) > within) Assert.Fail($"sample {i}: {got[i]}, not {want[i]}");
        }

        Assert.Contains(want, v => v != 0);
        Assert.Empty(Directory.GetFiles(folder, "*.ample-tmp"));
    }

    [FfmpegTheory]
    [Trait("Tracker", "C-16")]
    [InlineData("exact", 44_100, 84_672)]
    [InlineData("rate", 48_000, 92_160)]
    [InlineData("song", 44_100, 84_672)]
    public void An_mp3_has_the_rate_and_the_length(string way, int rate, int frames)
    {
        string mp3 = At("a.mp3");
        (int code, string output) = Render(Way(way), mp3);
        Assert.True(code == 0, output);
        Assert.Contains($"at {rate} Hz", output, StringComparison.Ordinal);
        Assert.Equal(rate, BitConverter.ToInt32(File.ReadAllBytes(Wav(mp3)), 24));
        int[] samples = Decoded(mp3);
        Assert.InRange(samples.Length / 2, frames, frames + (3 * 1152));   // whole mp3 frames, and what the encoder needs before the first
        Assert.True(samples.Max() > int.MaxValue / 100);
    }

    [Theory]
    [Trait("Tracker", "C-16")]
    [InlineData("mp3")]
    [InlineData("flac")]
    public void An_encoder_that_fails_leaves_the_old_file_and_nothing_else(string kind)
    {
        string file = At("old." + kind), program = Failing();
        File.WriteAllText(file, "the old file");
        HashSet<string> stages = Stages();
        string? before = Environment.GetEnvironmentVariable("AMPLE_FFMPEG");
        try
        {
            Environment.SetEnvironmentVariable("AMPLE_FFMPEG", program);
            (int code, string output) = Render(Way("exact"), file);
            Assert.Equal(1, code);
            Assert.Contains("ffmpeg could not write old." + kind, output, StringComparison.Ordinal);
        }
        finally
        {
            Environment.SetEnvironmentVariable("AMPLE_FFMPEG", before);
        }

        Assert.Equal("the old file", File.ReadAllText(file));
        Assert.Empty(Directory.GetFiles(folder, "*.ample-tmp"));
        Assert.Empty(Stages().Except(stages));
    }

    [Fact]
    [Trait("Tracker", "C-16")]
    public void A_cancel_ends_the_encoder_and_leaves_the_old_file()
    {
        string file = At("old.flac"), wav = At("in.wav");
        File.WriteAllText(file, "the old file");
        File.WriteAllBytes(wav, Ample.Audio.Engine.Wav.Encode(new short[100], 44_100));
        string? before = Environment.GetEnvironmentVariable("AMPLE_FFMPEG");
        try
        {
            Environment.SetEnvironmentVariable("AMPLE_FFMPEG", Failing());
            using CancellationTokenSource stop = new();
            stop.Cancel();
            Assert.ThrowsAny<OperationCanceledException>(() => AudioFile.EncodeTo(wav, file, stop.Token));
        }
        finally
        {
            Environment.SetEnvironmentVariable("AMPLE_FFMPEG", before);
        }

        Assert.Equal("the old file", File.ReadAllText(file));
        Assert.Empty(Directory.GetFiles(folder, "*.ample-tmp"));
    }

    private static HashSet<string> Stages() => [.. Directory.GetDirectories(Path.GetTempPath(), "ample-tracker-encode-*")];

    // a program that says something is wrong, as ffmpeg does
    private string Failing()
    {
        string file = At(OperatingSystem.IsWindows() ? "ffmpeg.cmd" : "ffmpeg");
        File.WriteAllText(file, OperatingSystem.IsWindows() ? "@echo broken 1>&2\r\n@exit /b 1\r\n" : "#!/bin/sh\necho broken >&2\nexit 1\n");
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(file, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        return file;
    }

    // a wav of 16 bits, whose header has the rate at byte 24
    private static string Wav(string file)
    {
        string to = file + ".wav";
        ProcessStartInfo start = new(ProgramSearch.Ffmpeg()!) { UseShellExecute = false, CreateNoWindow = true };
        foreach (string argument in new[] { "-v", "error", "-nostdin", "-y", "-i", file, "-c:a", "pcm_s16le", to }) start.ArgumentList.Add(argument);
        using Process process = Process.Start(start)!;
        process.WaitForExit();
        Assert.Equal(0, process.ExitCode);
        return to;
    }

    // the samples as steps of 32 bits, from the bare data that ffmpeg writes
    private static int[] Decoded(string file)
    {
        string raw = file + ".raw";
        ProcessStartInfo start = new(ProgramSearch.Ffmpeg()!) { UseShellExecute = false, CreateNoWindow = true };
        foreach (string argument in new[] { "-v", "error", "-nostdin", "-y", "-i", file, "-f", "s32le", "-c:a", "pcm_s32le", raw }) start.ArgumentList.Add(argument);
        using Process process = Process.Start(start)!;
        process.WaitForExit();
        Assert.Equal(0, process.ExitCode);
        byte[] bytes = File.ReadAllBytes(raw);
        int[] samples = new int[bytes.Length / 4];
        Buffer.BlockCopy(bytes, 0, samples, 0, bytes.Length);
        return samples;
    }
}
