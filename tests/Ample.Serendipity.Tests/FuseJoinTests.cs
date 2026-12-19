using System.IO;
using Ample.Language;
using Ample.Serendipity.Playback;
using NAudio.Wave;

namespace Ample.Serendipity.Tests;

/// <summary>
/// The join block in the live tree: three synths (2, 3 and 1 bars) one after the other with a gap of a quarter second and a beat, so the join is longer than the song. The live voice
/// plays Build's take bit for bit: 16-bit in ample 2, floats in ample 3 (also from a 16-bit input, <c>takes 16</c>), with the channel mode mono, with a live effect on an input, and
/// from a take when an input is a sum (the reason is given).
/// </summary>
public sealed class FuseJoinTests : IAsyncLifetime
{
    private readonly string folder = Path.Combine(Path.GetTempPath(), "ample-join-" + Guid.NewGuid().ToString("N"));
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

    private const string Two = "  from one.audio -> audio1\n  from two.audio -> audio2\n";
    private const string Three = "  from one.audio -> audio1\n  from two.audio -> audio2\n  from three.audio -> audio3\n";
    private const string Skipped = "  from one.audio -> audio2\n  from three.audio -> audio5\n";

    // `middle` sits between the first synth and the join (an effect, a mixer); `first` is then the block name the join reads for in1
    private static string Song(int ample, string takes, string ports, string channels = "", string middle = "") => $$"""
        composition "join" { ample {{ample}}  tempo 120  master-seed 7 }

        midi-clip low at 1 for 4 {
          notes 1:0:1:48:110 1:2:1:55:100 2:0:2:43:120 3:1:2:50:110
        }

        midi-clip high at 1 for 4 {
          notes 1:0.5:0.5:79:90 1:1.5:0.5:76:100 1:3:1:84:110 2:1:1:72:100 4:0:3:67:100
        }

        synth one at 1 for 2 {
          wave saw
          {{takes}}
          from low.notes -> notes
        }

        synth two at 1 for 3 {
          wave square
          from high.notes -> notes
        }

        synth three at 1 for 1 {
          wave triangle
          from low.notes -> notes
        }
        {{middle}}
        join sequence {
          seconds 0.25s
          beats 1
          {{channels}}
        {{ports}}}

        master final {
          from sequence.audio -> audio
        }
        """;

    [Theory]
    [InlineData(Two, "", "")]
    [InlineData(Three, "", "")]
    [InlineData(Skipped, "", "")]   // in2 and in5: the ports decide the order, not their numbers
    [InlineData(Three, "", "channels mono")]
    public async Task The_join_of_an_ample_2_song_plays_the_16_bit_take(string ports, string takes, string channels)
    {
        (bool wasFloat, FuseChainVoice? live, string diff, IReadOnlyDictionary<string, string> toTake) = await Compare(Song(2, takes, ports, channels), "sequence");
        Assert.False(wasFloat);
        Assert.NotNull(live);
        Assert.IsType<JoinSource>(live.Input);   // live, not its take
        Assert.Empty(toTake);
        Assert.False(live.GiveFloat());
        Assert.True(diff.Length == 0, diff);
    }

    [Theory]
    [InlineData(Two, "", "")]
    [InlineData(Three, "", "")]
    [InlineData(Skipped, "", "")]
    [InlineData(Three, "takes 16", "")]   // a 16-bit input of a float join: its steps / 32768, as Build decodes them
    [InlineData(Three, "", "channels mono")]
    public async Task The_join_of_an_ample_3_song_plays_the_float_take(string ports, string takes, string channels)
    {
        (bool wasFloat, FuseChainVoice? live, string diff, IReadOnlyDictionary<string, string> toTake) = await Compare(Song(3, takes, ports, channels), "sequence");
        Assert.True(wasFloat);
        Assert.NotNull(live);
        Assert.IsType<JoinSource>(live.Input);
        Assert.Empty(toTake);
        Assert.True(live.GiveFloat());
        Assert.True(diff.Length == 0, diff);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public async Task A_live_effect_on_an_input_of_the_join_is_followed(int ample)
    {
        const string Fade = "\nfade soft {\n  from one.audio -> audio\n}\n";
        string ports = "  from soft.audio -> audio1\n  from two.audio -> audio2\n  from three.audio -> audio3\n";
        (bool wasFloat, FuseChainVoice? live, string diff, IReadOnlyDictionary<string, string> toTake) = await Compare(Song(ample, string.Empty, ports, middle: Fade), "sequence");
        Assert.Equal(ample == 3, wasFloat);
        Assert.NotNull(live);
        Assert.IsType<JoinSource>(live.Input);
        Assert.Empty(toTake);
        Assert.True(diff.Length == 0, diff);
    }

    [Fact]
    public async Task A_join_with_a_sum_on_an_input_says_why_it_plays_from_its_take()
    {
        const string Mix = "\nmixer sum {\n  inputs 1\n  from one.audio -> audio1\n}\n";
        string ports = "  from sum.audio -> audio1\n  from two.audio -> audio2\n";
        (_, FuseChainVoice? live, string diff, IReadOnlyDictionary<string, string> toTake) = await Compare(Song(3, string.Empty, ports, middle: Mix), "sequence");
        Assert.NotNull(live);
        Assert.IsNotType<JoinSource>(live.Input);
        Assert.Contains("sequence", toTake.Keys);
        Assert.Contains("sum", toTake["sequence"], StringComparison.Ordinal);
        Assert.True(diff.Length == 0, diff);   // the take is Build's
    }

    [Fact]
    public void A_join_that_is_off_plays_from_its_take_with_the_reason()
    {
        string song = Song(3, string.Empty, Two + "  enabled off\n");
        AmpleDocument parsed = session!.Parse(song);
        int rate = FuseChainHost.ChainRate(parsed);
        FusePlan plan = FuseChainHost.PlayedPlan(parsed, session.Spec, "sequence", new FuseChainHost.Played(rate, 0), new FuseSettings())!.Plan;
        Assert.Null(plan.Inputs);
        Assert.Contains("off", plan.Why, StringComparison.Ordinal);
    }

    // the live voice of the block against its take: whether the take is float, the voice (null: no live twin, the take plays) and the first difference
    private async Task<(bool Float, FuseChainVoice? Live, string Diff, IReadOnlyDictionary<string, string> ToTake)> Compare(string song, string target)
    {
        AmpleDocument parsed = session!.Parse(song);
        Assert.DoesNotContain(parsed.Diagnostics, d => d.Severity == Severity.Error);
        int rate = FuseChainHost.ChainRate(parsed);
        FusePlan plan = FuseChainHost.PlayedPlan(parsed, session.Spec, target, new FuseChainHost.Played(rate, 0), new FuseSettings())!.Plan;
        (int[][] expected, bool wasFloat) = await TakeOf(song, target);
        List<Stream> opened = [];
        Dictionary<string, string> toTake = new(StringComparer.Ordinal);
        FuseChainVoice? pulled = await FuseChainHost.SubVoiceAsync(session, songPath, song, parsed, plan, rate, 2, opened, toTake);
        if (pulled is null) return (wasFloat, null, string.Empty, toTake);
        bool gives = pulled.GiveFloat();   // asked before the first pull: from then on the pull gives float bit patterns when the chain ends in float
        bool waiting = FuseWorkers.BeginWait();
        try
        {
            int frames = expected[0].Length;
            int[] got = new int[frames * 2];
            for (int at = 0; at < frames; at += 441)
            {
                int n = Math.Min(441, frames - at), done = 0;
                while (done < n)
                {
                    // Ready is the rest of the take's current chunk: a pull over a chunk border may come back short, and the next pull goes on
                    Assert.True(SpinWait.SpinUntil(pulled.Ready, 5000), $"the takes did not read ahead at frame {at + done}");
                    done += pulled.Pull(got.AsSpan((at + done) * 2, (n - done) * 2), n - done);
                }
            }

            Assert.Contains(expected[0], s => wasFloat ? Math.Abs(BitConverter.Int32BitsToSingle(s)) > 0.01 : Math.Abs(s) > 300);   // a sound, not silence
            int diff = Enumerable.Range(0, frames).FirstOrDefault(i => got[2 * i] != expected[0][i] || got[(2 * i) + 1] != expected[^1][i], -1);
            IEnumerable<string> tree = pulled.Tree().Select(v => $"{v.SourceBlock}:{v.Input?.GetType().Name}");
            string shape = $"stages {pulled.StageCount}, tree {string.Join(" | ", tree)}: ";
            return (wasFloat, pulled, diff < 0 ? string.Empty
                : shape + $"{target} differs from the build first at frame {diff}: live {got[2 * diff]} {got[(2 * diff) + 1]}, build {expected[0][diff]} {expected[^1][diff]}", toTake);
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
