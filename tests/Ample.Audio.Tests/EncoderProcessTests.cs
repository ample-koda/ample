using System.Diagnostics;
using Ample.Audio.Engine;
using Ample.Core.Abstractions;

namespace Ample.Core.Tests;

/// <summary>Alone: a test sets AMPLE_FFMPEG for the whole process.</summary>
[CollectionDefinition("AMPLE_FFMPEG env", DisableParallelization = true)]
public sealed class FfmpegSettingRunsAlone;

/// <summary>
/// An encoder that hangs, that is cancelled at work or that writes much. A stand-in for ffmpeg starts a second program that keeps the output open, as a hanging encoder does, and
/// writes half a file first. The old file always stays, and nothing else is left.
/// </summary>
[Collection("AMPLE_FFMPEG env")]
public sealed class EncoderProcessTests : IDisposable
{
    private static readonly TimeSpan FarBelowTheHang = TimeSpan.FromSeconds(60);   // the stand-in hangs for five minutes

    private readonly string folder = Directory.CreateTempSubdirectory("ample-encoder-").FullName;
    private readonly string? before = Environment.GetEnvironmentVariable("AMPLE_FFMPEG");
    private readonly HashSet<string> wavs = [.. Wavs()];

    public void Dispose()
    {
        Environment.SetEnvironmentVariable("AMPLE_FFMPEG", before);
        Directory.Delete(folder, recursive: true);
    }

    private string At(string name) => Path.Combine(folder, name);

    private static string[] Wavs() => Directory.GetFiles(Path.GetTempPath(), "ample-encode-*.wav");

    // the input and an old file, and the stand-in in the place of ffmpeg
    private (string Wav, string Old) With(string windows, string unix)
    {
        string wav = At("in.wav"), old = At("old.flac"), program = At(OperatingSystem.IsWindows() ? "ffmpeg.cmd" : "ffmpeg");
        File.WriteAllBytes(wav, Wav.Encode(new short[100], 44_100));
        File.WriteAllText(old, "the old file");
        File.WriteAllText(program, OperatingSystem.IsWindows() ? "@echo off\r\n" + windows.ReplaceLineEndings("\r\n") : "#!/bin/sh\n" + unix.ReplaceLineEndings("\n"));
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(program, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        Environment.SetEnvironmentVariable("AMPLE_FFMPEG", program);
        return (wav, old);
    }

    private (string Wav, string Old) Hanging() => With(
        "for %%a in (%*) do set last=%%~a\necho half> \"%last%\"\necho busy\ntype nul > \"%~dp0started\"\nping -n 300 127.0.0.1\n",
        "for a in \"$@\"; do last=$a; done\necho half > \"$last\"\necho busy\n: > \"$(dirname \"$0\")/started\"\nsleep 300\n");

    private void OnlyTheOldFile(string old)
    {
        Assert.Equal("the old file", File.ReadAllText(old));
        Assert.Empty(Directory.GetFiles(folder, "*" + Ample.Audio.IO.AtomicFile.TempSuffix));
        Assert.Empty(Wavs().Except(wavs));
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void An_encoder_that_hangs_ends_at_its_limit_and_leaves_the_old_file()
    {
        (string wav, string old) = Hanging();
        Stopwatch clock = Stopwatch.StartNew();
        AmpleException late = Assert.Throws<AmpleException>(() => AudioFile.EncodeTo(wav, old, TimeSpan.FromSeconds(3), CancellationToken.None));
        Assert.Equal("AMP5351", late.DiagnosticCode);
        Assert.Contains("took too long", late.Message, StringComparison.Ordinal);
        Assert.True(clock.Elapsed < FarBelowTheHang, clock.Elapsed.ToString());
        Assert.True(File.Exists(At("started")), "the stand-in did not run");
        OnlyTheOldFile(old);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_cancel_while_it_encodes_ends_it_and_leaves_the_old_file(bool bytes)
    {
        (string wav, string old) = Hanging();
        byte[] sound = await File.ReadAllBytesAsync(wav);
        using CancellationTokenSource stop = new();
        Task work = Task.Run(() =>
        {
            if (bytes) AudioFile.WriteAs(sound, old, stop.Token);   // the way of ample build
            else AudioFile.EncodeTo(wav, old, stop.Token);   // the way of ample tracker render
        });
        Assert.True(SpinWait.SpinUntil(() => File.Exists(At("started")) || work.IsCompleted, FarBelowTheHang), "the stand-in did not start");
        Assert.False(work.IsCompleted, "it ended before the cancel");
        await stop.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => work.WaitAsync(FarBelowTheHang));
        OnlyTheOldFile(old);
    }

    [Fact]
    public void A_cancelled_build_writes_no_wav_over_the_old_one()
    {
        string old = At("old.wav");
        File.WriteAllText(old, "the old file");
        Assert.ThrowsAny<OperationCanceledException>(() => AudioFile.WriteAs(Wav.Encode(new short[100], 44_100), old, new CancellationToken(canceled: true)));
        OnlyTheOldFile(old);
    }

    [Fact]
    public void An_encoder_that_writes_much_on_both_outputs_is_heard_to_the_end()
    {
        const string Line = "a long line of a program that says a lot about what it is doing right now";
        (string wav, string old) = With(
            $"echo the first reason 1>&2\nfor /L %%i in (1,1,3000) do (\necho {Line}\necho {Line} 1>&2\n)\nexit /b 1\n",
            $"echo the first reason >&2\ni=0\nwhile [ $i -lt 3000 ]; do echo {Line}; echo {Line} >&2; i=$((i+1)); done\nexit 1\n");
        AmpleException failed = Assert.Throws<AmpleException>(() => AudioFile.EncodeTo(wav, old, FarBelowTheHang, CancellationToken.None));
        Assert.Contains("the first reason", failed.Message, StringComparison.Ordinal);
        OnlyTheOldFile(old);
    }
}
