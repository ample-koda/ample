using System.IO;
using Ample.Audio.Streaming;
using Ample.Language;
using Ample.Serendipity.Playback;
using NAudio.Wave;

namespace Ample.Serendipity.Tests;

/// <summary>
/// The streaming twin of the galactic block against Build (plan/pulse): the engine builds each block, its input take runs through the twin in buffers of an odd
/// size, and the result must be the build's take sample for sample, from a mono and from a stereo input, with the options moved off their defaults, and
/// bypassed. The state also saves and restores, a seek forgets what rang, and a knob that turns keeps the lines.
/// </summary>
public sealed class GalacticTwinTests : IAsyncLifetime
{
    private const string Song = """
        composition "galactic twins" { ample 1  tempo 120  master-seed 7 }

        midi-clip melody at 1 for 2 {
          notes 1:0:1:60:110 1:2:1:67:100 2:0:2:72:120
        }

        synth lead {
          from melody.notes -> notes
        }

        pan spread {
          pan 25
          from lead.audio -> audio
        }

        galactic room {
          from lead.audio -> audio
        }

        galactic roomy {
          replace 80 %
          brightness 70 %
          detune 90 %
          bigness 45 %
          mix 55 %
          from spread.audio -> audio
        }

        galactic tiny {
          replace 20 %
          brightness 15 %
          detune 0 %
          bigness 5 %
          mix 100 %
          from lead.audio -> audio
        }

        galactic bypass {
          enabled off
          from lead.audio -> audio
        }

        galactic bypassed {
          enabled off
          from spread.audio -> audio
        }

        master out {
          from room.audio -> audio
        }
        """;

    private readonly string folder = Path.Combine(Path.GetTempPath(), "ample-galactic-twin-" + Guid.NewGuid().ToString("N"));
    private StudioSession? session;

    public async Task InitializeAsync() => session = await StudioSession.OpenAsync(Path.Combine(folder, "project"), RepoRoot());

    public Task DisposeAsync()
    {
        session?.Dispose();
        if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        return Task.CompletedTask;
    }

    [Theory]
    [InlineData("room", "lead")]   // a mono input: the room is stereo
    [InlineData("roomy", "spread")]   // a stereo input, every option moved, a dry share
    [InlineData("tiny", "lead")]   // a short, dark room with the drift held still
    [InlineData("bypass", "lead")]   // enabled off hands a mono take on as it is
    [InlineData("bypassed", "spread")]
    public async Task The_twin_gives_the_builds_samples_from_the_same_input(string block, string source)
    {
        (short[][] input, int rate) = await TakeOf(source);
        (short[][] expected, _) = await TakeOf(block);
        IStreamingEffect twin = Make(block, rate);
        Assert.True(twin.Exact);
        int frames = input[0].Length;
        bool mono = expected.Length == 1;
        short[] left = new short[frames], right = new short[frames];
        int[] buffer = new int[2 * 377];   // an odd buffer size: the state must carry over between buffers
        for (int at = 0; at < frames; at += 377)
        {
            int n = Math.Min(377, frames - at);
            for (int f = 0; f < n; f++)
            {
                buffer[2 * f] = input[0][at + f];
                buffer[(2 * f) + 1] = input[^1][at + f];
            }

            twin.Process(buffer, n);
            for (int f = 0; f < n; f++)
            {
                left[at + f] = (short)buffer[2 * f];
                right[at + f] = (short)buffer[(2 * f) + 1];
            }
        }

        Assert.Equal(expected[0].Length, frames);
        int firstDiff = Enumerable.Range(0, frames).FirstOrDefault(i => left[i] != expected[0][i], -1);
        Assert.True(firstDiff < 0, $"left differs first at frame {firstDiff}");
        if (!mono) Assert.Equal(expected[^1], right);
    }

    [Fact]
    public async Task The_saved_state_continues_exactly_and_a_seek_forgets_what_rang()
    {
        (short[][] input, int rate) = await TakeOf("lead");
        int frames = input[0].Length, cut = (frames / 3) + 11;
        int[] whole = Interleave(input, 0, frames), split = (int[])whole.Clone(), resumed = (int[])whole.Clone();
        IStreamingEffect a = Make("roomy", rate), b = Make("roomy", rate), c = Make("roomy", rate);
        a.Process(whole, frames);
        b.Process(split.AsSpan(0, cut * 2), cut);
        long[] saved = ((IStatefulEffect)b).SaveState();
        ((IStatefulEffect)c).RestoreState(saved);
        c.Process(resumed.AsSpan(cut * 2), frames - cut);
        Assert.Equal(whole[(cut * 2)..], resumed[(cut * 2)..]);

        // a seek: after Reset the twin plays as one made new
        int[] again = Interleave(input, 0, frames), fresh = Interleave(input, 0, frames);
        b.Process(split.AsSpan(cut * 2), frames - cut);
        b.Reset();
        b.Process(again, frames);
        Make("roomy", rate).Process(fresh, frames);
        Assert.Equal(fresh, again);
    }

    [Fact]
    public async Task The_same_values_change_nothing_and_new_values_keep_the_lines()
    {
        (short[][] input, int rate) = await TakeOf("lead");
        int frames = input[0].Length, cut = (frames / 2) + 5;
        int[] plain = Interleave(input, 0, frames), retuned = (int[])plain.Clone(), moved = (int[])plain.Clone(), remade = (int[])plain.Clone();
        Make("roomy", rate).Process(plain, frames);
        IStreamingEffect b = Make("roomy", rate);
        b.Process(retuned.AsSpan(0, cut * 2), cut);
        Assert.True(((IRetunableEffect)b).TryRetune(Make("roomy", rate)));
        b.Process(retuned.AsSpan(cut * 2), frames - cut);
        Assert.Equal(plain, retuned);

        IStreamingEffect m = Make("roomy", rate), fresh = Make("tiny", rate);
        m.Process(moved.AsSpan(0, cut * 2), cut);
        Assert.True(((IRetunableEffect)m).TryRetune(Make("tiny", rate)));
        m.Process(moved.AsSpan(cut * 2), frames - cut);
        fresh.Process(remade.AsSpan(cut * 2), frames - cut);
        int differ = Enumerable.Range(cut * 2, 4000).Count(i => moved[i] != remade[i]);
        Assert.True(differ > 0, "the retuned twin sounds like one made again: its lines were dropped");
        Assert.False(((IRetunableEffect)m).TryRetune(Make("bypass", rate)));   // another type or a bypass needs another twin
    }

    [Fact]
    public async Task A_mono_chain_a_curve_and_a_values_only_twin_have_no_playing_twin()
    {
        (_, int rate) = await TakeOf("lead");
        Assert.Null(StreamingEffects.Create("galactic", _ => string.Empty, rate, 1));
        Assert.Null(StreamingEffects.Create("galactic", n => n == "mix" ? "auto(1:0, 2:100)" : string.Empty, rate, 2));
        IStreamingEffect only = StreamingEffects.Create("galactic", _ => string.Empty, rate, 2, valuesOnly: true)!;
        Assert.Throws<InvalidOperationException>(() => only.Process(new int[8], 4));
        Assert.True(StreamingEffects.WidensMono("galactic", _ => string.Empty));
        Assert.False(StreamingEffects.WidensMono("galactic", n => n == "enabled" ? "off" : string.Empty));
        Assert.Equal(StreamingEffects.MemoryOf("reverb", _ => string.Empty, rate), StreamingEffects.MemoryOf("galactic", _ => string.Empty, rate));
    }

    private IStreamingEffect Make(string block, int rate)
    {
        AmpleDocument doc = session!.Parse(Song);
        BlockNode node = doc.Blocks.Single(b => b.Name == block);
        return StreamingEffects.Create(node.Type, FuseParameters.Of(node, session.Spec), rate, 2, false, FusePlan.TimingOf(doc, rate))
            ?? throw new InvalidOperationException("no twin for " + node.Type);
    }

    private static int[] Interleave(short[][] channels, int from, int to)
    {
        int[] result = new int[(to - from) * 2];
        for (int f = from; f < to; f++)
        {
            result[2 * (f - from)] = channels[0][f];
            result[(2 * (f - from)) + 1] = channels[^1][f];
        }

        return result;
    }

    private async Task<(short[][] Channels, int Rate)> TakeOf(string block)
    {
        (WaveSource? sound, string message) = await session!.BuildBlockAsync(session.FirstSong, Song, block);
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
