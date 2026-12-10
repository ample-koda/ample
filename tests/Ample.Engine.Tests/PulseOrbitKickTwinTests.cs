using Ample.Audio.Streaming;
using Ample.Engine.Engine;
using Ample.Language;
using P = Ample.Core.Tests.PulseSegmentPlannerTests;

namespace Ample.Core.Tests;

/// <summary>
/// The streaming twin of the orbitkick block: the engine's own OrbitKickCore one frame at a time with its state, sample for sample as Build makes the take. Every case
/// builds a song fresh and compares the twin's frames with the take, bit for bit, in odd buffer sizes, after a save and restore of its state, after a retune, and
/// with the allocation measured.
/// </summary>
public sealed class PulseOrbitKickTwinTests
{
    private const int Bars = 4;

    private static string Song(string kit, bool stereo = true) =>
        P.Header() + $"midi-clip line at 1 for {Bars} {{\n  melody \"a1:1:100 a1:0.5:80 c2:0.5:100 e2:1:100 a2:1:90 g1:2:100 a1:2:100 e1:3:100 a1:1:60\"\n  bars {Bars}\n}}\n"
        + "synth bass at 1 for 4 {\n  wave saw\n  gain -10 dB\n  from line.notes -> notes\n}\n"
        + (stereo ? "pan sides {\n  pan 30\n  from bass.audio -> audio\n}\n" : string.Empty)
        + $"orbitkick kit at 1 for {Bars} {{\n{kit}  from {(stereo ? "sides" : "bass")}.audio -> audio\n}}\n"
        + "master master {\n  from kit.audio -> audio\n}\n";

    private sealed record Built(AmpleDocument Doc, short[][] Source, short[][] Kit);

    private static async Task<Built> BuildAsync(string song, string source)
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        AmpleDocument doc = EngineRig.Parse(song);
        BuildReport report = await rig.Engine.BuildAsync(doc);
        foreach (BlockResult bad in report.Blocks.Where(b => b.TakeId is null)) Assert.Fail($"{bad.Block}: {bad.Status} {bad.Message}");
        return new Built(doc, P.Take(rig, report, source), P.Take(rig, report, "kit"));
    }

    private static Func<string, string> Text(Built built)
    {
        BlockNode node = built.Doc.Blocks.Single(b => b.Name == "kit");
        return name => node.Parameters.LastOrDefault(p => p.Name == name)?.Value.Trim().Trim('"') is { Length: > 0 } v
            ? v
            : EngineRig.Spec.Templates["orbitkick"].Parameters.GetValueOrDefault(name) ?? string.Empty;
    }

    private static int[] Interleave(short[][] channels, int count)
    {
        int[] x = new int[count * channels.Length];
        for (int f = 0; f < count; f++)
        {
            for (int c = 0; c < channels.Length; c++) x[(f * channels.Length) + c] = channels[c][f];
        }

        return x;
    }

    private static short[][] Play(IStreamingEffect twin, int[] input, int channels, int buffer)
    {
        int frames = input.Length / channels;
        short[][] y = [.. Enumerable.Range(0, channels).Select(_ => new short[frames])];
        int[] work = new int[buffer * channels];
        for (int at = 0; at < frames; at += buffer)
        {
            int n = Math.Min(buffer, frames - at);
            Array.Copy(input, at * channels, work, 0, n * channels);
            twin.Process(work, n, at);
            for (int f = 0; f < n; f++)
            {
                for (int c = 0; c < channels; c++) y[c][at + f] = (short)work[(f * channels) + c];
            }
        }

        return y;
    }

    public static TheoryData<string> Shapes => new()
    {
        string.Empty,
        "  drop 20 %\n  shape 80 %\n  start 90 %\n  finish 70 %\n  threshold 10 %\n  mix 60 %\n",
        "  drop 100 %\n  shape 0 %\n  start 30 %\n  mix 20 %\n",
        "  threshold 0 %\n  mix 100 %\n",
        "  enabled off\n",
    };

    [Theory]
    [MemberData(nameof(Shapes))]
    public async Task The_twin_plays_the_take_of_the_block_bit_for_bit_in_any_buffer_size(string kit)
    {
        Built built = await BuildAsync(Song(kit), "sides");
        int length = built.Kit[0].Length;
        Assert.Equal(Bars * P.Bar, length);
        int[] input = Interleave(built.Source, length);
        foreach (int buffer in new[] { 777, 1, 4410 })
        {
            IStreamingEffect twin = StreamingEffects.Create("orbitkick", Text(built), P.Rate, 2) ?? throw new InvalidOperationException("no twin");
            int n = buffer == 1 ? 3000 : length;
            short[][] got = Play(twin, input[..(n * 2)], 2, buffer);
            Assert.Equal(0, P.Differ(got, built.Kit, 0, n));
        }

        if (!kit.Contains("enabled off", StringComparison.Ordinal)) Assert.NotEqual(built.Source[0], built.Kit[0]);
    }

    [Fact]
    public async Task A_mono_chain_stays_mono_and_equals_the_take()
    {
        Built built = await BuildAsync(Song("  drop 30 %\n  start 80 %\n  mix 70 %\n", stereo: false), "bass");
        int length = built.Kit[0].Length;
        short[][] source = [built.Source[0]];
        IStreamingEffect twin = StreamingEffects.Create("orbitkick", Text(built), P.Rate, 1) ?? throw new InvalidOperationException("no twin");
        short[][] got = Play(twin, Interleave(source, length), 1, 600);
        Assert.Single(got);
        Assert.Equal(0, P.Differ([got[0], got[0]], [built.Kit[0], built.Kit[0]], 0, length));   // Differ wants two channels
    }

    [Fact]
    public async Task A_saved_state_continues_exactly_a_retune_keeps_it_and_a_reset_starts_again()
    {
        Built built = await BuildAsync(Song("  drop 30 %\n  start 80 %\n  mix 70 %\n"), "sides");
        int length = built.Kit[0].Length, half = length / 2;
        int[] input = Interleave(built.Source, length);
        Func<string, string> text = Text(built);
        IStreamingEffect a = StreamingEffects.Create("orbitkick", text, P.Rate, 2)!;
        int[] first = input[..(half * 2)];
        a.Process(first, half, 0);
        long[] state = ((IStatefulEffect)a).SaveState();
        int[] want = input[(half * 2)..];
        a.Process(want, length - half, half);
        IStreamingEffect b = StreamingEffects.Create("orbitkick", text, P.Rate, 2)!;
        ((IStatefulEffect)b).RestoreState(state);
        int[] got = input[(half * 2)..];
        b.Process(got, length - half, half);
        Assert.True(want.AsSpan().SequenceEqual(got));

        // a retune to the same values changes nothing; a new value goes on from the state
        IStreamingEffect c = StreamingEffects.Create("orbitkick", text, P.Rate, 2)!;
        int[] head = input[..(half * 2)];
        c.Process(head, half, 0);
        Assert.True(((IRetunableEffect)c).TryRetune(StreamingEffects.Create("orbitkick", text, P.Rate, 2)!));
        int[] same = input[(half * 2)..];
        c.Process(same, length - half, half);
        Assert.True(want.AsSpan().SequenceEqual(same));
        Func<string, string> other = name => name == "start" ? "20 %" : text(name);
        Assert.True(((IRetunableEffect)c).TryRetune(StreamingEffects.Create("orbitkick", other, P.Rate, 2)!));
        int[] changed = input[(half * 2)..];
        c.Process(changed, length - half, half);
        Assert.False(want.AsSpan().SequenceEqual(changed));

        // a reset plays the take again from its start
        IStreamingEffect d = StreamingEffects.Create("orbitkick", text, P.Rate, 2)!;
        int[] junk = input[..(half * 2)];
        d.Process(junk, half, 0);
        d.Reset();
        Assert.Equal(0, P.Differ(Play(d, input, 2, 480), built.Kit, 0, length));
    }

    [Fact]
    public async Task A_curve_on_a_knob_plays_the_take()
    {
        Built built = await BuildAsync(Song("  drop 60 %\n"), "sides");
        Func<string, string> text = name => name == "start" ? "auto(1:0, 3:80)" : Text(built)(name);
        Assert.Null(StreamingEffects.Create("orbitkick", text, P.Rate, 2));
    }

    [Fact]
    public void The_twin_allocates_nothing_while_it_plays()
    {
        IStreamingEffect twin = StreamingEffects.Create("orbitkick", _ => string.Empty, 44100, 2)!;
        int[] block = new int[2 * 480];
        for (int i = 0; i < block.Length; i++) block[i] = (int)(9000 * Math.Sin(i * 0.011)) + (i % 13 * 40);
        for (int i = 0; i < 100; i++) twin.Process(block, 480, i * 480);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 400; i++) twin.Process(block, 480, i * 480);
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
        Assert.True(twin.Exact);
    }
}
