using Ample.Audio.Engine;
using Ample.Audio.Streaming;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>
/// The Pulse twin of the tape block (plan/pulse): fed the build's input in buffers of an odd size, it gives the build's samples one for one, from a
/// stereo and from a mono input, with knobs and dust; its state saves and restores bit for bit (StateWalk, on Linux too), a seek starts the tape
/// again, and a turned knob keeps the state.
/// </summary>
public sealed class TapeTwinTests
{
    private const int Rate = 44100;
    private const int Frames = Rate;

    private static BlockNode Block(string body) =>
        Parser.Parse($"composition \"x\" {{ ample 1  tempo 120  master-seed 7 }}\n\ntape e {{\n{body}}}\n\nmaster out {{\n  from e.audio -> audio\n}}\n", EngineRig.Spec)
            .Blocks.Single(b => b.Name == "e");

    private static StereoBuffer Input() => new(
        [.. Enumerable.Range(0, Frames).Select(i => (short)Math.Round((14000 * Math.Sin(i * 0.0157)) + (i * 7919 % 4000) - 2000))],
        [.. Enumerable.Range(0, Frames).Select(i => (short)Math.Round(16000 * Math.Sin(i * 0.0041 * (1 + (i / 20000.0)))))]);

    private static Func<string, string> Reader(BlockNode block) =>
        name => block.Parameters.LastOrDefault(p => p.Name == name)?.Value ?? EngineRig.Spec.Templates["tape"].Parameters.GetValueOrDefault(name) ?? string.Empty;

    private static async Task<StereoBuffer> Build(BlockNode block, StereoBuffer input, bool mono)
    {
        Dictionary<string, byte[]> inputs = new() { ["in"] = mono ? Wav.Encode(input.Left, Rate) : StereoWav.Encode(input, Rate) };
        RenderRequest request = new(block, EngineRig.Spec.Templates["tape"], Rate, Frames, 1, 1, new HashSet<int> { 1 }, inputs, 1, Path.GetTempPath());
        byte[] audio = (await ExtraEffects.All.Single(r => r.BlockType == "tape").RenderAsync(request, CancellationToken.None)).Single(o => o.Role == "out").Data;
        return ChannelAudio.Decode(audio).Buffer;
    }

    private static int[] Interleave(StereoBuffer input, bool mono)
    {
        int[] x = new int[Frames * 2];
        for (int i = 0; i < Frames; i++)
        {
            x[i * 2] = input.Left[i];
            x[(i * 2) + 1] = mono ? input.Left[i] : input.Right[i];
        }

        return x;
    }

    private static void Run(IStreamingEffect twin, int[] live, int from, int to)
    {
        for (int at = from; at < to; at += 333)
        {
            int n = Math.Min(333, to - at);
            twin.Process(live.AsSpan(at * 2, n * 2), n, at);
        }
    }

    [Theory]
    [InlineData("", false)]
    [InlineData("", true)]
    [InlineData("  input 80 %\n  tilt 30 %\n  shape 70 %\n  flutter 90 %\n  flutter-speed 80 %\n  bias 20 %\n  head-bump 90 %\n  head-frequency 30 %\n  output 60 %\n", false)]
    [InlineData("  input 100 %\n  bias 100 %\n  dust 60 %\n", false)]
    [InlineData("  dust 30 %\n  flutter 70 %\n", true)]
    public async Task The_twin_gives_the_samples_of_the_build(string body, bool mono)
    {
        BlockNode block = Block(body);
        StereoBuffer input = Input(), built = await Build(block, input, mono);
        IStreamingEffect twin = StreamingEffects.Create("tape", Reader(block), Rate, 2)!;
        Assert.True(twin.Exact);
        int[] live = Interleave(input, mono);
        Run(twin, live, 0, Frames);
        for (int i = 0; i < Frames; i++)
        {
            if (live[i * 2] != built.Left[i] || live[(i * 2) + 1] != built.Right[i])
            {
                Assert.Fail($"frame {i}: build {built.Left[i]} {built.Right[i]}, twin {live[i * 2]} {live[(i * 2) + 1]}");
            }
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData("  flutter 90 %\n  dust 50 %\n  head-bump 80 %\n")]
    public void The_twin_saves_and_restores_its_state_and_goes_on_the_same(string body)
    {
        BlockNode block = Block(body);
        IStreamingEffect Make() => StreamingEffects.Create("tape", Reader(block), Rate, 2)!;
        int[] input = Interleave(Input(), false);
        IStreamingEffect a = Make();
        int[] want = [.. input];
        Run(a, want, 0, Frames / 2);
        long[] state = ((IStatefulEffect)a).SaveState();
        Run(a, want, Frames / 2, Frames);
        IStreamingEffect b = Make();
        ((IStatefulEffect)b).RestoreState(state);
        int[] got = [.. input];
        Run(b, got, Frames / 2, Frames);
        Assert.True(want.AsSpan(Frames).SequenceEqual(got.AsSpan(Frames)));
    }

    [Fact]
    public void A_seek_starts_the_tape_again_and_a_turned_knob_keeps_the_state()
    {
        BlockNode block = Block("  dust 40 %\n  flutter 80 %\n");
        int[] input = Interleave(Input(), false);
        IStreamingEffect fresh = StreamingEffects.Create("tape", Reader(block), Rate, 2)!, used = StreamingEffects.Create("tape", Reader(block), Rate, 2)!;
        Run(used, [.. input], 0, 9000);
        used.Reset();
        int[] a = [.. input], b = [.. input];
        Run(fresh, a, 0, Frames);
        Run(used, b, 0, Frames);
        Assert.Equal(a, b);

        // a retune to other knobs is taken in place; one to another block type is not
        IRetunableEffect live = (IRetunableEffect)StreamingEffects.Create("tape", Reader(block), Rate, 2)!;
        Assert.True(live.TryRetune(StreamingEffects.Create("tape", Reader(Block("  input 90 %\n")), Rate, 2)!));
        Assert.False(live.TryRetune(StreamingEffects.Create("width", _ => string.Empty, Rate, 2)!));
        Assert.Null(StreamingEffects.Create("tape", Reader(Block("  input 90 %\n")), Rate, 1));
    }
}
