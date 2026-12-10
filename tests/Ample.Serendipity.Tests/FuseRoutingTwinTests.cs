using System.IO;
using Ample.Audio.Streaming;
using Ample.Language;
using Ample.Serendipity.Playback;
using NAudio.Wave;

namespace Ample.Serendipity.Tests;

/// <summary>
/// The routing variants of the volume twin (W25, agent OT 2026-11-27): <c>mono on</c>, a side that is off, other gains per side and the left and right
/// outputs, which played from their take before; and the stereo the engine always writes for a volume, so a pan after a volume on a mono input uses the
/// balance table as the build does. Every case is compared bit for bit with a take built by the Studio.
/// </summary>
public sealed class FuseRoutingTwinTests : IAsyncLifetime
{
    private const string Song = """
        composition "routing twins" { ample 1  tempo 120  master-seed 7 }

        midi-clip melody at 1 for 2 {
          notes 1:0:1:60:110 1:2:1:67:100 2:0:2:72:120
        }

        synth lead {
          from melody.notes -> notes
        }

        pan spread {
          pan 40
          from lead.audio -> audio
        }

        volume folded {
          mono on
          gain -3
          from spread.audio -> audio
        }

        volume lefty {
          right off
          left_gain 2
          from spread.audio -> audio
        }

        volume righty {
          left off
          from spread.audio -> audio
        }

        volume sides {
          left_gain -6
          right_gain 3
          from spread.audio -> audio
        }

        volume taken {
          gain -2
          right_gain -5
          from spread.audio -> audio
        }

        volume resting {
          enabled off
          from spread.audio -> audio
        }

        eq onleft {
          low 4
          from taken.left -> audio
        }

        eq onright {
          high -6
          from taken.right -> audio
        }

        eq onrest {
          mid 3
          from resting.right -> audio
        }

        volume plain {
          gain -4
          from lead.audio -> audio
        }

        pan after {
          pan 30
          from plain.audio -> audio
        }

        master out {
          from after.audio -> audio
        }
        """;

    private readonly string folder = Path.Combine(Path.GetTempPath(), "ample-routing-twins-" + Guid.NewGuid().ToString("N"));
    private StudioSession? session;
    private string songPath = string.Empty;

    public async Task InitializeAsync()
    {
        session = await StudioSession.OpenAsync(Path.Combine(folder, "project"), RepoRoot());
        songPath = session.FirstSong;
    }

    public Task DisposeAsync()
    {
        session?.Dispose();
        if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        return Task.CompletedTask;
    }

    [Theory]
    [InlineData("folded")]   // mono on: the mean of both sides, then the gain
    [InlineData("lefty")]   // right off: silence on the right
    [InlineData("righty")]   // left off
    [InlineData("sides")]   // another gain per side
    public async Task A_volume_routing_variant_gives_the_engines_samples(string block)
    {
        (short[][] input, int rate) = await TakeOf("spread");
        Assert.Equal(2, input.Length);   // the case must be able to fail: the input is stereo with two different sides
        Assert.NotEqual(input[0], input[1]);
        (short[][] expected, _) = await TakeOf(block);
        Assert.Equal(2, expected.Length);
        IStreamingEffect twin = StreamingEffects.Create("volume", Reader(block), rate, 2, monoInput: false, FusePlan.TimingOf(Parse(), rate))
            ?? throw new InvalidOperationException("no twin for " + block);
        Assert.True(twin.Exact);
        short[][] got = Run(twin, input);
        Assert.Equal(expected[0], got[0]);
        Assert.Equal(expected[1], got[1]);
    }

    [Theory]
    [InlineData("onleft")]   // an eq on the left output of a volume: one side of it, as a mono sound
    [InlineData("onright")]   // and on the right output (its own gain per side)
    [InlineData("onrest")]   // the right output of a volume that is off
    [InlineData("after")]   // a pan after a volume on a mono input: the volume writes stereo, so the balance table
    public async Task A_chain_through_a_volume_gives_the_builds_samples(string target)
    {
        AmpleDocument parsed = Parse();
        FusePlan plan = FusePlan.For(parsed, session!.Spec, target)!;
        Assert.Equal("lead", plan.Source);   // the whole chain runs live, the synth too
        (short[][] lead, _) = await TakeOf("lead");
        Assert.Single(lead);   // the synth's take is mono: the pan after the volume is the case of WidensMono
        (short[][] expected, int rate) = await TakeOf(target);
        List<Stream> opened = [];
        FuseChainVoice voice = (await FuseChainHost.SubVoiceAsync(session, songPath, Song, parsed, plan, rate, 2, opened))!;
        try
        {
            int frames = expected[0].Length;
            int[] got = new int[frames * 2];
            for (int at = 0; at < frames; at += 480)
            {
                Assert.True(SpinWait.SpinUntil(voice.Ready, 5000), "the take did not read ahead");
                int n = Math.Min(480, frames - at);
                Assert.Equal(n, voice.Pull(got.AsSpan(at * 2, n * 2), n));
            }

            int diff = -1;
            for (int i = 0; i < frames && diff < 0; i++)
            {
                if (got[2 * i] != expected[0][i] || got[(2 * i) + 1] != expected[^1][i]) diff = i;
            }

            Assert.True(diff < 0, $"{target} differs from the build first at frame {diff}");
        }
        finally
        {
            voice.RetireAll();
            foreach (Stream s in opened) s.Dispose();
        }
    }

    [Fact]
    public void The_volume_widens_a_mono_input_and_its_sides_narrow_it()
    {
        Assert.True(StreamingEffects.WidensMono("volume"));
        Assert.False(StreamingEffects.MonoAfter("volume", _ => string.Empty, "mixed", monoInput: true));
        Assert.True(StreamingEffects.MonoAfter("volume", _ => string.Empty, "left", monoInput: false));
        Assert.True(StreamingEffects.MonoAfter("volume", _ => string.Empty, "right", monoInput: false));
        Assert.Null(StreamingEffects.Create("volume", _ => string.Empty, 44100, 2, output: "render"));   // a render recipe is not a live sound
        Func<string, string> leftOff = n => n == "left" ? "off" : string.Empty;
        Assert.Null(StreamingEffects.Create("volume", leftOff, 44100, 1));   // a mono chain cannot hold a sound whose sides differ
        Assert.NotNull(StreamingEffects.Create("volume", leftOff, 44100, 1, output: "right"));   // its right output is one side: it can
    }

    private static short[][] Run(IStreamingEffect twin, short[][] input)
    {
        int frames = input[0].Length;
        int[] buffer = new int[2 * 377];   // an odd buffer size: the state must carry over between buffers
        short[] left = new short[frames], right = new short[frames];
        for (int at = 0; at < frames; at += 377)
        {
            int n = Math.Min(377, frames - at);
            for (int f = 0; f < n; f++)
            {
                buffer[2 * f] = input[0][at + f];
                buffer[(2 * f) + 1] = input[^1][at + f];
            }

            twin.Process(buffer, n, at);
            for (int f = 0; f < n; f++)
            {
                left[at + f] = (short)buffer[2 * f];
                right[at + f] = (short)buffer[(2 * f) + 1];
            }
        }

        return [left, right];
    }

    private AmpleDocument Parse() => session!.Parse(Song);

    private Func<string, string> Reader(string name) => FuseParameters.Of(Parse().Blocks.Single(b => b.Name == name), session!.Spec);

    private async Task<(short[][] Channels, int Rate)> TakeOf(string block)
    {
        (WaveSource? sound, string message) = await session!.BuildBlockAsync(songPath, Song, block);
        Assert.True(sound is not null, message);
        using Stream wav = session.OpenBlockSound(sound!, CancellationToken.None);
        using WaveFileReader reader = new(wav);
        int channels = reader.WaveFormat.Channels;
        byte[] bytes = new byte[reader.Length];
        int got = reader.Read(bytes, 0, bytes.Length);
        int frames = got / (2 * channels);
        short[][] result = [.. Enumerable.Range(0, channels).Select(_ => new short[frames])];
        for (int f = 0; f < frames; f++)
        {
            for (int c = 0; c < channels; c++) result[c][f] = BitConverter.ToInt16(bytes, ((f * channels) + c) * 2);
        }

        return (result, reader.WaveFormat.SampleRate);
    }

    private static string RepoRoot()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !Directory.Exists(Path.Combine(dir, "spec"))) dir = Path.GetDirectoryName(dir);
        return dir ?? throw new DirectoryNotFoundException("spec");
    }
}
