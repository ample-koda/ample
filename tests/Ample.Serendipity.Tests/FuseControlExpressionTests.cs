using System.IO;
using Ample.Language;
using Ample.Serendipity.Playback;
using NAudio.Wave;

namespace Ample.Serendipity.Tests;

/// <summary>
/// A parameter that is an expression of a control (<c>cutoff 110 Hz + 1100 * env.level</c>, Transcendence's bass) plays live as Build renders it,
/// or from its take; never with only the leading number (main before #2888 played 110 Hz live and dropped the follow).
/// </summary>
public sealed class FuseControlExpressionTests : IAsyncLifetime
{
    private readonly string folder = Path.Combine(Path.GetTempPath(), "ample-float-mode-" + Guid.NewGuid().ToString("N"));
    private StudioSession? session;
    private string songPath = string.Empty;

    public async Task InitializeAsync()
    {
        session = await StudioSession.OpenAsync(Path.Combine(folder, "project"), global::Ample.Testing.RepoRoot.Folder);
        songPath = session.FirstSong;
    }

    public Task DisposeAsync()
    {
        session?.Dispose();
        if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        return Task.CompletedTask;
    }

    [Theory]
    [InlineData("3")]
    [InlineData("1")]
    public async Task A_cutoff_that_follows_an_envelope_plays_as_the_build(string version)
    {
        string song = @"composition ""envcut"" { ample 3  tempo 120  master-seed 7 }

midi-clip notes at 1 for 2 {
  notes 1:0:0.5:36:120 1:1:0.5:36:120 1:2:0.5:43:120 1:3:0.5:36:120 2:0:1:36:120 2:2:1:41:120
}

synth src {
  wave saw
  from notes.notes -> notes
}

follow env {
  band full
  baseline off
  attack 1 ms
  release 30 ms
  from src.audio -> audio
}

filter tone {
  type lowpass
  slope 24
  cutoff 110 Hz + 1100 * env.level
  from src.audio -> audio
}

master final {
  from tone.audio -> audio
}
".Replace("ample 3", "ample " + version);
        (bool wasFloat, FuseChainVoice? live, string diff) = await Compare(song, "tone");
        // ample 1 plays it live; ample 3 may play its take (a float filter that follows a control has no live form yet)
        Assert.True(live is not null || version == "3", "no live twin: the take plays");
        Assert.True(diff.Length == 0, diff);
    }

    // the live voice of the block against its take: whether the take is float, the voice (null: no live twin, the take plays) and the first difference
    private async Task<(bool Float, FuseChainVoice? Live, string Diff)> Compare(string song, string target, bool sidesDiffer = false)
    {
        AmpleDocument parsed = session!.Parse(song);
        Assert.DoesNotContain(parsed.Diagnostics, d => d.Severity == Severity.Error);
        int rate = FuseChainHost.ChainRate(parsed);
        FusePlan plan = FuseChainHost.PlayedPlan(parsed, session.Spec, target, new FuseChainHost.Played(rate, 0), new FuseSettings())!.Plan;
        (int[][] expected, bool wasFloat) = await TakeOf(song, target);
        if (sidesDiffer)
        {
            // the input of the fold: the duo's two sides are not the same (else a fold is a copy and proves nothing)
            (int[][] duo, _) = await TakeOf(song, "duo");
            Assert.Contains(Enumerable.Range(0, duo[0].Length), i => duo[0][i] != duo[^1][i]);
        }

        List<Stream> opened = [];
        FuseChainVoice? pulled = await FuseChainHost.SubVoiceAsync(session, songPath, song, parsed, plan, rate, 2, opened);
        if (pulled is null) return (wasFloat, null, string.Empty);
        bool gives = pulled.GiveFloat();   // asked before the first pull: from then on the pull gives float bit patterns when the chain ends in float
        bool waiting = FuseWorkers.BeginWait();
        try
        {
            int frames = expected[0].Length;
            int[] got = new int[frames * 2];
            for (int at = 0; at < frames; at += 441)
            {
                Assert.True(SpinWait.SpinUntil(pulled.Ready, 5000), "the takes did not read ahead");
                int n = Math.Min(441, frames - at);
                Assert.Equal(n, pulled.Pull(got.AsSpan(at * 2, n * 2), n));
            }

            Assert.Contains(expected[0], s => wasFloat ? Math.Abs(BitConverter.Int32BitsToSingle(s)) > 0.01 : Math.Abs(s) > 300);   // a sound, not silence
            int diff = Enumerable.Range(0, frames).FirstOrDefault(i => got[2 * i] != expected[0][i] || got[(2 * i) + 1] != expected[^1][i], -1);
            IEnumerable<string> tree = pulled.Tree().Select(v => $"{v.SourceBlock}:{v.Input?.GetType().Name}");
            string shape = $"stages {pulled.StageCount}, tree {string.Join(" | ", tree)}: ";
            return (wasFloat, pulled, diff < 0 ? string.Empty
                : shape + $"{target} differs from the build first at frame {diff}: live {got[2 * diff]} {got[(2 * diff) + 1]}, build {expected[0][diff]} {expected[^1][diff]}");
        }
        finally
        {
            FuseWorkers.EndWait(waiting);
            pulled.RetireAll();
            foreach (Stream s in opened) s.Dispose();
        }
    }

    private async Task<(int[][] Channels, bool Float)> TakeOf(string song, string block)
    {
        (WaveSource? sound, string message) = await session!.BuildBlockAsync(songPath, song, block);
        Assert.True(sound is not null, message);
        using Stream wav = session.OpenBlockSound(sound!, CancellationToken.None);
        using WaveFileReader reader = new(wav);
        int channels = reader.WaveFormat.Channels;
        bool isFloat = reader.WaveFormat.Encoding == WaveFormatEncoding.IeeeFloat;
        int width = isFloat ? 4 : 2;
        byte[] bytes = new byte[reader.Length];
        int got = reader.Read(bytes, 0, bytes.Length);
        int frames = got / (width * channels);
        int[][] result = [.. Enumerable.Range(0, channels).Select(_ => new int[frames])];
        for (int f = 0; f < frames; f++)
        {
            for (int c = 0; c < channels; c++)
            {
                int at = ((f * channels) + c) * width;
                result[c][f] = isFloat ? BitConverter.ToInt32(bytes, at) : BitConverter.ToInt16(bytes, at);
            }
        }

        return (result, isFloat);
    }
}
