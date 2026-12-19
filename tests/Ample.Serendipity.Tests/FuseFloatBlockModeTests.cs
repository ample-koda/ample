using System.IO;
using Ample.Language;
using Ample.Serendipity.Playback;
using NAudio.Wave;

namespace Ample.Serendipity.Tests;

/// <summary>
/// The take mode of one block in the live tree (review of #2891): a block's own <c>takes 16</c> or <c>takes float</c> decides the precision of its twin as it
/// decides its take in Build; a mono fold of a stereo input that differs per side (two synths panned apart, a keyed compressor) is the build in both
/// precisions; a float block whose twin has no float path plays its take.
/// </summary>
public sealed class FuseFloatBlockModeTests : IAsyncLifetime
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

    // two synths panned hard apart (a stereo input whose sides differ), an eq and a compressor keyed by a third synth, then a fade
    private static string Song(string songTakes, string toneTakes = "", string squeezeTakes = "", string channels = "") => $$"""
        composition "block modes" { ample 3  {{songTakes}}  tempo 120  master-seed 7 }

        midi-clip low at 1 for 2 {
          notes 1:0:1:48:110 1:2:1:55:100 2:0:2:43:120
        }

        midi-clip high at 1 for 2 {
          notes 1:0.5:0.5:79:90 1:1.5:0.5:76:100 1:3:1:84:110 2:1:1:72:100
        }

        midi-clip hits at 1 for 2 {
          notes 1:0:0.25:36:127 1:1:0.25:36:127 1:2:0.25:36:127 1:3:0.25:36:127 2:0:0.25:36:127 2:2:0.25:36:127
        }

        synth left {
          wave saw
          from low.notes -> notes
        }

        synth right {
          wave square
          from high.notes -> notes
        }

        synth thump {
          wave sine
          from hits.notes -> notes
        }

        mixer duo {
          inputs 2
          pan l r
          channels stereo
          from left.audio -> audio1
          from right.audio -> audio2
        }

        eq tone {
          low 6
          high -9
          {{toneTakes}}
          {{channels}}
          from duo.audio -> audio
        }

        compressor squeeze {
          threshold -30
          ratio 6
          attack 2 ms
          release 80 ms
          {{squeezeTakes}}
          {{channels}}
          from tone.audio -> audio
          from thump.audio -> key
        }

        fade out {
          direction out
          start 1
          length 2
          from squeeze.audio -> audio
        }

        master final {
          from out.audio -> audio
        }
        """;

    [Theory]
    [InlineData("tone")]
    [InlineData("squeeze")]
    public async Task A_block_with_takes_16_in_an_ample_3_song_plays_16_bit_live_as_its_take(string target)
    {
        string song = Song(string.Empty, target == "tone" ? "takes 16" : string.Empty, target == "squeeze" ? "takes 16" : string.Empty);
        (bool wasFloat, FuseChainVoice? live, string diff) = await Compare(song, target);
        Assert.False(wasFloat);   // the block's own takes 16: Build writes 16-bit steps
        Assert.NotNull(live);
        Assert.False(live.GiveFloat());   // before the fix: the twin gave floats (the song's mode)
        Assert.True(diff.Length == 0, diff);
    }

    [Theory]
    // the eq follows its input in ample 3 (as v0.3.0): its input is the 16-bit mixer of a takes 16 song, so Build writes 16-bit steps although the eq says takes float;
    // it is float by type only from AmpleVersions.FloatByTypeFrom (ample 4)
    [InlineData("tone")]
    [InlineData("squeeze")]
    public async Task A_block_with_takes_float_in_a_takes_16_song_plays_its_floats_or_its_take(string target)
    {
        string song = Song("takes 16", target == "tone" ? "takes float" : string.Empty, target == "squeeze" ? "takes float" : string.Empty);
        (bool wasFloat, FuseChainVoice? live, string diff) = await Compare(song, target);
        Assert.Equal(target == "squeeze", wasFloat);   // the compressor is float by type; the eq keeps a 16-bit take from a 16-bit input
        // no float twin (null): the take plays, as Build wrote it; a twin gives the build's floats, or its 16-bit steps for the eq
        Assert.True(live is null || live.GiveFloat() == wasFloat);
        Assert.True(diff.Length == 0, diff);
    }

    [Theory]
    [InlineData("", "tone")]
    [InlineData("", "squeeze")]
    [InlineData("takes 16", "tone")]
    [InlineData("takes 16", "squeeze")]
    [InlineData("", "tone", false)]   // the same chain in stereo: the fold is the only difference
    [InlineData("", "squeeze", false)]
    public async Task A_mono_fold_of_sides_that_differ_is_the_build(string songTakes, string target, bool mono = true)
    {
        string song = Song(songTakes, channels: mono ? "channels mono" : string.Empty);
        (bool wasFloat, FuseChainVoice? live, string diff) = await Compare(song, target, sidesDiffer: true);
        Assert.Equal(songTakes.Length == 0, wasFloat);
        Assert.NotNull(live);
        Assert.Equal(wasFloat, live.GiveFloat());
        Assert.True(diff.Length == 0, diff);
    }

    [Fact]
    public async Task A_float_block_whose_twin_has_no_float_path_plays_its_take()
    {
        string song = Song(string.Empty);
        (bool wasFloat, FuseChainVoice? live, string diff) = await Compare(song, "out");
        Assert.True(wasFloat);
        // the fade twin reads 16-bit steps: in a float song it must not play them, the take plays (null);
        // when a float path is added, the twin gives the build's floats
        Assert.True(live is null || live.GiveFloat());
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
