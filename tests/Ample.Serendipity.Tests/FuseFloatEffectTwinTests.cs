using System.IO;
using Ample.Language;
using Ample.Serendipity.Playback;
using NAudio.Wave;

namespace Ample.Serendipity.Tests;

/// <summary>
/// Float effects live (ample 3): an effect that keeps a float take plays live from its float twin, not from its take, and gives the build's floats
/// (the eq, the compressor and the limiter after a synth). A song with <c>takes 16</c> keeps its 16-bit live path.
/// </summary>
public sealed class FuseFloatEffectTwinTests : IAsyncLifetime
{
    private static string Song(string version, string takes, string tone = "") => $$"""
        composition "float effects" { {{version}}  {{takes}}  tempo 120  master-seed 7 }

        midi-clip melody at 1 for 2 {
          notes 1:0:1:60:110 1:2:1:67:100 2:0:2:72:120
        }

        synth lead {
          wave saw
          from melody.notes -> notes
        }

        eq tone {
          low 6
          high -9
          {{tone}}
          from lead.audio -> audio
        }

        compressor squeeze {
          threshold -24
          ratio 4
          from tone.audio -> audio
        }

        limiter wall {
          ceiling -6
          from squeeze.audio -> audio
        }

        master final {
          from wall.audio -> audio
        }
        """;

    private readonly string folder = Path.Combine(Path.GetTempPath(), "ample-float-fx-" + Guid.NewGuid().ToString("N"));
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
    [InlineData("tone", 1, false)]
    [InlineData("squeeze", 2, false)]
    [InlineData("wall", 3, false)]
    [InlineData("final", 4, false)]
    [InlineData("tone", 1, true)]   // channels mono: the fold of a float take stays float
    [InlineData("wall", 3, true)]
    public async Task A_float_effect_plays_live_and_gives_the_float_take_of_the_build(string target, int stages, bool mono) =>
        await AssertLiveIsTheTakeAsync(Song("ample 3", string.Empty, mono ? "channels mono" : string.Empty), target, stages);

    // the blocks that had a live twin without a float path (fade, shift): a synth into the block, compared with the build's float take
    // (a cut with a start is left out: its start is a look-ahead over the Fuse limit, so it plays from its take in 16 bit too)
    [Theory]
    [InlineData("fade", "direction in\n  start 1 bars\n  length 1 bars\n  shape lin")]
    [InlineData("fade", "direction out\n  start 1 bars\n  length 1 bars\n  shape exp")]
    [InlineData("shift", "seconds 0.25")]
    public async Task A_block_that_had_no_float_path_plays_live_and_gives_the_float_take_of_the_build(string type, string values)
    {
        string song = $$"""
            composition "float blocks" { ample 3  tempo 120  master-seed 7 }

            midi-clip melody at 1 for 2 {
              notes 1:0:1:60:110 1:2:1:67:100 2:0:2:72:120
            }

            synth lead {
              wave saw
              from melody.notes -> notes
            }

            {{type}} step {
              {{values}}
              from lead.audio -> audio
            }

            master final {
              from step.audio -> audio
            }
            """;
        await AssertLiveIsTheTakeAsync(song, "step", 1);
    }

    private async Task AssertLiveIsTheTakeAsync(string song, string target, int stages)
    {
        AmpleDocument parsed = session!.Parse(song);
        int rate = FuseChainHost.ChainRate(parsed);
        FusePlan plan = FuseChainHost.PlayedPlan(parsed, session.Spec, target, new FuseChainHost.Played(rate, 0), new FuseSettings())!.Plan;
        Assert.Equal(string.Empty, plan.Why);

        (int[][] expected, bool wasFloat) = await TakeOf(song, target);
        Assert.True(wasFloat);   // ample 3: every take of the chain is float, the master keeps the floats too
        int frames = expected[0].Length;
        List<Stream> opened = [];
        FuseChainVoice? pulled = await FuseChainHost.SubVoiceAsync(session, songPath, song, parsed, plan, rate, 2, opened);
        Assert.NotNull(pulled);   // null: an effect without a live twin (it would play from its take)
        Assert.Equal(stages, pulled.StageCount);
        Assert.Equal(wasFloat, pulled.GiveFloat());   // the chain gives floats (as bit patterns)
        bool waiting = FuseWorkers.BeginWait();
        try
        {
            int[] got = new int[frames * 2];
            for (int at = 0; at < frames; at += 441)
            {
                Assert.True(SpinWait.SpinUntil(pulled.Ready, 5000), "the takes did not read ahead");
                int n = Math.Min(441, frames - at);
                Assert.Equal(n, pulled.Pull(got.AsSpan(at * 2, n * 2), n));
            }

            Assert.Contains(expected[0], s => wasFloat ? Math.Abs(BitConverter.Int32BitsToSingle(s)) > 0.03 : Math.Abs(s) > 1000);   // a sound, not silence
            // the master takes its tail bars past the song, which the live master (it loops) does not play: compare to its last look-ahead before the song's end
            int seam = target == "final" ? (FuseChainHost.SongBars(parsed) * FusePlan.TimingOf(parsed, rate).SamplesPerBar) - Ample.Audio.Engine.FloatMaster.LookFrames(rate) : frames;
            int diff = Enumerable.Range(0, seam).FirstOrDefault(i => got[2 * i] != expected[0][i] || got[(2 * i) + 1] != expected[^1][i], -1);
            string where = diff < 0 ? string.Empty : $"{target} differs from the build first at frame {diff}: live {got[2 * diff]} {got[(2 * diff) + 1]}";
            Assert.True(diff < 0, where);
        }
        finally
        {
            FuseWorkers.EndWait(waiting);
            pulled.RetireAll();
            foreach (Stream s in opened) s.Dispose();
        }
    }

    [Fact]
    public async Task With_takes_16_the_same_effects_stay_16_bit_live()
    {
        string song = Song("ample 3", "takes 16");
        AmpleDocument parsed = session!.Parse(song);
        int rate = FuseChainHost.ChainRate(parsed);
        FusePlan plan = FuseChainHost.PlayedPlan(parsed, session.Spec, "wall", new FuseChainHost.Played(rate, 0), new FuseSettings())!.Plan;
        (int[][] expected, bool wasFloat) = await TakeOf(song, "wall");
        Assert.False(wasFloat);
        List<Stream> opened = [];
        FuseChainVoice? pulled = await FuseChainHost.SubVoiceAsync(session, songPath, song, parsed, plan, rate, 2, opened);
        Assert.NotNull(pulled);
        Assert.Equal(3, pulled.StageCount);
        Assert.False(pulled.GiveFloat());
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

            int diff = Enumerable.Range(0, frames).FirstOrDefault(i => got[2 * i] != expected[0][i] || got[(2 * i) + 1] != expected[^1][i], -1);
            Assert.True(diff < 0, diff < 0 ? string.Empty : $"the 16-bit limiter differs from the build first at frame {diff}");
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
