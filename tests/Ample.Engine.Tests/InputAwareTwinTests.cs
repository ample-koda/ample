using Ample.Audio.Engine;
using Ample.Audio.Streaming;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>
/// A5: reverse, trim, rewind and chop read their whole input, so a frame-by-frame twin cannot play them (they play from their take, with a reason). The two cases
/// where Build gives the input back as it is are live and bit-equal: a block that is off, and a rewind with no event. Each test below fails on main, where none of the four had a twin.
/// </summary>
public sealed class InputAwareTwinTests
{
    private const int Rate = 8000, Bar = 800, Bars = 2, Frames = Bar * Bars, Chunk = 333;

    private static readonly StreamTiming Timing = new(1, Bar, Rate, Rate, 4, 4, true, true);

    private static float[] Signal(double phase) =>
        [.. Enumerable.Range(0, Frames).Select(i => (float)((0.5 * Math.Sin((0.05 * i) + phase)) + ((i % 7) * 1e-6) + (i == 10 ? 1.6 : 0)))]; // sample-math-ok: test input

    private static short[] Steps(double phase) =>
        [.. Enumerable.Range(0, Frames).Select(i => (short)(12000 * Math.Sin((0.05 * i) + phase)))]; // sample-math-ok: test input

    private static Func<string, string> Reader(string type, params (string Name, string Value)[] values) =>
        name => values.Where(v => v.Name == name).Select(v => v.Value).LastOrDefault() ?? EngineRig.Spec.Templates[type].Parameters.GetValueOrDefault(name) ?? string.Empty;

    private static BlockNode Block(string type, params (string Name, string Value)[] values)
    {
        BlockNode block = new() { Type = type, Name = "b" };
        foreach ((string name, string value) in values) block.Parameters.Add(new Parameter(name, value, 0));
        return block;
    }

    private static async Task<byte[]> BuildAsync(BlockNode block, byte[] input, bool floats)
    {
        RenderRequest request = new(
            block, EngineRig.Spec.Templates[block.Type], Rate, Bar, 1, Bars, new HashSet<int> { 1, 2 }, new Dictionary<string, byte[]> { ["in"] = input }, 0, Path.GetTempPath())
        {
            AmpleVersion = floats ? 4 : 2,
            FloatTakes = floats,
            FloatAll = floats,
        };
        IReadOnlyList<RenderOutput> outputs = await BuiltInRenderers.All.Single(r => r.BlockType == block.Type).RenderAsync(request, CancellationToken.None);
        return outputs.First(o => o.Role == "out").Data;
    }

    private static (float[] Left, float[] Right) Live(IStreamingEffect twin, float[] left, float[] right)
    {
        IFloatStreamingEffect floating = Assert.IsAssignableFrom<IFloatStreamingEffect>(twin);
        Assert.True(floating.TakesFloat(true));
        Assert.True(floating.GivesFloat);
        float[] live = new float[Frames * 2];
        for (int i = 0; i < Frames; i++)
        {
            live[2 * i] = left[i];
            live[(2 * i) + 1] = right[i];
        }

        for (int at = 0; at < Frames; at += Chunk)
        {
            int n = Math.Min(Chunk, Frames - at);
            floating.ProcessFloat(live.AsSpan(2 * at, 2 * n), n, at);
        }

        return ([.. Enumerable.Range(0, Frames).Select(i => live[2 * i])], [.. Enumerable.Range(0, Frames).Select(i => live[(2 * i) + 1])]);
    }

    private static void SameBits(float[] expected, float[] got, string what)
    {
        Assert.Equal(expected.Length, got.Length);
        int first = Enumerable.Range(0, expected.Length).FirstOrDefault(i => BitConverter.SingleToInt32Bits(expected[i]) != BitConverter.SingleToInt32Bits(got[i]), -1);
        Assert.True(first < 0, first < 0 ? string.Empty : $"{what}: live {got[first]:R} and the build {expected[first]:R} differ first at frame {first}");
    }

    [Theory]
    [InlineData("reverse")]
    [InlineData("trim")]
    [InlineData("rewind")]
    public void A_block_that_is_off_is_live_and_hands_floats_and_steps_on_as_they_are(string type)
    {
        Func<string, string> text = Reader(type, ("enabled", "off"));
        float[] left = Signal(0), right = Signal(1);
        IStreamingEffect? twin = StreamingEffects.Create(type, text, Rate, 2, timing: Timing);
        Assert.NotNull(twin);
        (float[] liveLeft, float[] liveRight) = Live(twin, left, right);
        SameBits(left, liveLeft, type + " left");
        SameBits(right, liveRight, type + " right");

        IStreamingEffect steps = StreamingEffects.Create(type, text, Rate, 2)!;
        int[] samples = [.. Enumerable.Range(0, 2000).Select(i => (i * 37 % 60001) - 30000)];
        int[] kept = (int[])samples.Clone();
        steps.Process(kept, 1000, 0);
        Assert.True(samples.AsSpan().SequenceEqual(kept), type + ": the steps changed");
    }

    [Theory]
    [InlineData("reverse")]
    [InlineData("trim")]
    [InlineData("chop")]
    public void A_block_that_is_on_plays_from_its_take_and_says_why(string type)
    {
        Func<string, string> text = Reader(type);

        Assert.Null(StreamingEffects.Create(type, text, Rate, 2, timing: Timing));
        Assert.Null(StreamingEffects.Create(type, text, Rate, 2, timing: Timing, approximate: true));
        Assert.EndsWith("it plays from its take.", StreamingEffects.TakeReason(type, text));
    }

    [Fact]
    public void A_rewind_with_events_plays_from_its_take_and_says_why()
    {
        Func<string, string> text = Reader("rewind", ("events", "at 0.5s scratch 0.1s back 0.2s"));

        Assert.Null(StreamingEffects.Create("rewind", text, Rate, 2, timing: Timing));
        Assert.Contains("a jump forward needs the future", StreamingEffects.TakeReason("rewind", text));
    }

    [Theory]
    [InlineData("", "auto", null, true)]
    [InlineData(" ; ;", "silence", null, true)]
    [InlineData("", "fx", null, false)]   // Build refuses this block without an fx input
    [InlineData("", "auto", "region", false)]   // the scratches alone are not the input
    [InlineData("at 1s scratch 1s back 1s", "auto", null, false)]
    public void A_rewind_is_live_only_where_the_input_comes_out_as_it_is(string events, string sound, string? output, bool live)
    {
        Func<string, string> text = Reader("rewind", ("events", events), ("sound", sound));

        Assert.Equal(live, StreamingEffects.Create("rewind", text, Rate, 2, timing: Timing, output: output) is not null);
    }

    [Fact]
    public async Task A_rewind_with_no_event_gives_the_float_take_of_the_build()
    {
        BlockNode block = Block("rewind");
        float[] left = Signal(0), right = Signal(1);
        byte[] take = await BuildAsync(block, FloatTake.Encode(left, right, Rate), floats: true);
        Assert.True(FloatTake.Is(take), "the build gave a 16-bit take");
        (float[] takeLeft, float[] takeRight, _, _) = FloatTake.Decode(take);
        IStreamingEffect twin = StreamingEffects.Create("rewind", Reader("rewind"), Rate, 2, timing: Timing)!;

        (float[] liveLeft, float[] liveRight) = Live(twin, left, right);

        Assert.Contains(takeLeft, v => v != 0);
        SameBits(takeLeft, liveLeft, "rewind left");
        SameBits(takeRight, liveRight, "rewind right");
    }

    [Fact]
    public async Task A_rewind_with_no_event_gives_the_16_bit_take_of_the_build()
    {
        BlockNode block = Block("rewind");
        short[] left = Steps(0), right = Steps(1);
        byte[] take = await BuildAsync(block, StereoWav.Encode(new StereoBuffer(left, right), Rate), floats: false);
        (StereoBuffer built, _) = ChannelAudio.Decode(take);
        IStreamingEffect twin = StreamingEffects.Create("rewind", Reader("rewind"), Rate, 2)!;
        int[] live = new int[Frames * 2];
        for (int i = 0; i < Frames; i++)
        {
            live[2 * i] = left[i];
            live[(2 * i) + 1] = right[i];
        }

        for (int at = 0; at < Frames; at += Chunk)
        {
            int n = Math.Min(Chunk, Frames - at);
            twin.Process(live.AsSpan(2 * at, 2 * n), n, at);
        }

        Assert.Equal(built.Left.Select(v => (int)v), Enumerable.Range(0, Frames).Select(i => live[2 * i]));
        Assert.Equal(built.Right.Select(v => (int)v), Enumerable.Range(0, Frames).Select(i => live[(2 * i) + 1]));
    }
}
