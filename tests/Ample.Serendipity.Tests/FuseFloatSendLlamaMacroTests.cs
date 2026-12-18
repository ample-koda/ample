using System.IO;
using Ample.Language;
using Ample.Serendipity.Playback;
using NAudio.Wave;

namespace Ample.Serendipity.Tests;

/// <summary>
/// The send block and the delay-llama and macro instruments in the live tree of an ample 3 song: each plays the float take of Build bit for bit, whether its inputs
/// are float takes or 16-bit ones (<c>takes 16</c>: Build's send still writes floats, it decodes the 16-bit input as steps / 32768), through and send outputs;
/// an ample 2 song keeps its 16-bit send.
/// </summary>
public sealed class FuseFloatSendLlamaMacroTests : IAsyncLifetime
{
    private readonly string folder = Path.Combine(Path.GetTempPath(), "ample-float-slm-" + Guid.NewGuid().ToString("N"));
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

    // two synths into a send with levels, the send output into a mixer with the through output (a reverb would sit there): the mixer sums in float exactly
    private static string SendSong(int ample, string takesA, string takesB, string output) => $$"""
        composition "send" { ample {{ample}}  tempo 120  master-seed 7 }

        midi-clip low at 1 for 2 {
          notes 1:0:1:48:110 1:2:1:55:100 2:0:2:43:120
        }

        midi-clip high at 1 for 2 {
          notes 1:0.5:0.5:79:90 1:1.5:0.5:76:100 1:3:1:84:110 2:1:1:72:100
        }

        synth left {
          wave saw
          {{takesA}}
          from low.notes -> notes
        }

        synth right {
          wave square
          {{takesB}}
          from high.notes -> notes
        }

        send feed {
          levels -6 -14
          from left.audio -> audio1
          from right.audio -> audio2
        }

        mixer sum {
          inputs 1
          from feed.{{output}} -> audio1
        }

        master final {
          from sum.audio -> audio
        }
        """;

    private static string InstrumentSong(string block, string first, string second) => $$"""
        composition "instrument" { ample 3  tempo 120  master-seed 7 }

        midi-clip tune at 1 for 2 {
          notes 1:0:1.5:57:110 1:1:1:64:120 1:2.5:0.75:60:127 2:0:2:55:127 2:1:0.5:67:120 2:3.5:0.5:62:127
        }

        {{block}} voice {
          {{first}}
          {{second}}
          from tune.notes -> notes
        }

        master final {
          from voice.audio -> audio
        }
        """;

    [Theory]
    [InlineData("through", "", "")]   // both inputs float takes
    [InlineData("send", "", "")]
    [InlineData("through", "takes 16", "")]   // a 16-bit input and a float one
    [InlineData("send", "takes 16", "")]
    [InlineData("through", "takes 16", "takes 16")]   // both 16-bit: Build's send still writes floats
    [InlineData("send", "takes 16", "takes 16")]
    public async Task The_send_of_an_ample_3_song_plays_the_float_take(string output, string takesA, string takesB)
    {
        (bool wasFloat, FuseChainVoice? live, string diff) = await Compare(SendSong(3, takesA, takesB, output), "sum");
        Assert.True(wasFloat);
        Assert.NotNull(live);
        Assert.True(live.GiveFloat());
        Assert.True(diff.Length == 0, diff);
    }

    [Fact]
    public async Task The_send_of_an_ample_2_song_stays_16_bit()
    {
        (bool wasFloat, FuseChainVoice? live, string diff) = await Compare(SendSong(2, string.Empty, string.Empty, "send"), "sum");
        Assert.False(wasFloat);
        Assert.NotNull(live);
        Assert.False(live.GiveFloat());
        Assert.True(diff.Length == 0, diff);
    }

    [Theory]
    [InlineData("delay-llama", "", "")]
    [InlineData("delay-llama", "unison 3", "echo 40")]
    [InlineData("macro", "", "")]
    public async Task The_delay_llama_and_the_macro_of_an_ample_3_song_play_their_float_take(string type, string first, string second)
    {
        (bool wasFloat, FuseChainVoice? live, string diff) = await Compare(InstrumentSong(type, first, second), "voice");
        Assert.True(wasFloat);
        Assert.NotNull(live);   // no live twin would play the take (null)
        Assert.True(live.GiveFloat());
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
