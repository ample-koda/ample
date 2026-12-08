using Ample.Audio.Engine;
using Ample.Audio.Streaming;
using Ample.Engine.Pulse;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>
/// A live twin never stands in for a block whose options it does not read (lesson hunt of #2041): a filter 2.0 (a written model) is not the 1.x filter
/// stream, and a loudness normalize with limit on is not a plain gain. Each either has a twin that gives the build's samples, or no twin and a reason.
/// </summary>
public sealed class LiveTwinIgnoredOptionsTests
{
    private const int Rate = 16000;

    private static BlockNode Block(string type, string settings)
    {
        BlockNode block = new() { Type = type, Name = "b" };
        foreach (string[] pair in settings.Split(';', StringSplitOptions.RemoveEmptyEntries).Select(s => s.Split('=', 2))) block.Parameters.Add(new Parameter(pair[0], pair[1], 0));
        return block;
    }

    private static Func<string, string> Reader(BlockNode block, string type) =>
        name => block.Parameters.LastOrDefault(p => p.Name == name)?.Value ?? EngineRig.Spec.Templates[type].Parameters.GetValueOrDefault(name) ?? string.Empty;

    private static short[] Signal(int frames) => [.. Enumerable.Range(0, frames).Select(i => (short)((i * 7919 % 20000) - 10000))];

    private static async Task<short[]> Build(BlockNode block, short[] input)
    {
        Dictionary<string, byte[]> inputs = new() { ["in"] = Wav.Encode(input, Rate) };
        RenderRequest request = new(block, EngineRig.Spec.Templates[block.Type], Rate, Rate, 1, 1, new HashSet<int>([.. Enumerable.Range(1, 8)]), inputs, 1, Path.GetTempPath());
        IReadOnlyList<RenderOutput> outputs = await AudioEffects.All.Single(r => r.BlockType == block.Type).RenderAsync(request, CancellationToken.None);
        return Wav.Decode(outputs.Single(o => o.Role == "out").Data).Samples;
    }

    [Theory]
    [InlineData("model=clean;type=lowpass;cutoff=800 Hz")]
    [InlineData("model=ladder;type=lowpass;slope=24;cutoff=700 Hz;resonance=60 %;drive=40 %")]
    [InlineData("model=diode;type=bandpass;cutoff=500 Hz")]
    [InlineData("model=clean;type=formant;vowel=2.5;resonance=50 %")]
    [InlineData("model=clean;type=peak;cutoff=1000 Hz;gain=6 dB;resonance=30 %")]
    public async Task A_filter_2_0_has_no_1x_twin_and_says_why(string settings)
    {
        BlockNode block = Block("filter", settings);
        short[] input = Signal(Rate);
        short[] built = await Build(block, input);
        IStreamingEffect? twin = StreamingEffects.Create("filter", Reader(block, "filter"), Rate, 1);
        if (twin is not null && twin.Exact)
        {
            int[] live = [.. input.Select(v => (int)v)];
            twin.Process(live, live.Length);
            Assert.Equal(built, live.Select(v => (short)Math.Clamp(v, short.MinValue, short.MaxValue)).ToArray());   // an exact twin must be the build
        }

        Assert.Null(twin);
        Assert.Null(StreamingEffects.Create("filter", Reader(block, "filter"), Rate, 1, approximate: true));
        Assert.Contains("model", StreamingEffects.TakeReason("filter", Reader(block, "filter")), StringComparison.Ordinal);
        TwinFact fact = new StreamingBlockFacts(Rate).TwinOf(block, EngineRig.Spec.Templates["filter"])!;
        Assert.False(fact.Exists);
        Assert.NotNull(fact.Why);
    }

    [Fact]
    public async Task A_filter_without_a_model_keeps_its_exact_twin()
    {
        BlockNode block = Block("filter", "type=lowpass;cutoff=800 Hz");
        short[] input = Signal(Rate);
        IStreamingEffect twin = StreamingEffects.Create("filter", Reader(block, "filter"), Rate, 1)!;
        Assert.True(twin.Exact);
        int[] live = [.. input.Select(v => (int)v)];
        twin.Process(live, live.Length);
        Assert.Equal(await Build(block, input), live.Select(v => (short)v).ToArray());
        Assert.Null(StreamingEffects.TakeReason("filter", Reader(block, "filter")));
    }

    [Fact]
    public void A_loudness_normalize_with_limit_on_is_no_live_twin_in_the_facts_and_in_the_plan()
    {
        BlockNode limited = Block("normalize", "mode=loudness;limit=on;loudness=-10");
        TwinFact fact = new StreamingBlockFacts(Rate, hasAnalysis: _ => true).TwinOf(limited, EngineRig.Spec.Templates["normalize"])!;
        Assert.False(fact.Exists);
        Assert.Contains("limit", fact.Why, StringComparison.Ordinal);
        Assert.NotNull(StreamingEffects.MeasuredReason("normalize", Reader(limited, "normalize"), false, Rate));

        // without the limiter (or in the peak mode) the measured gain is the build's: a twin
        foreach (string plain in new[] { "mode=loudness;limit=off;loudness=-10", "mode=peak;limit=on" })
        {
            BlockNode block = Block("normalize", plain);
            Assert.True(new StreamingBlockFacts(Rate, hasAnalysis: _ => true).TwinOf(block, EngineRig.Spec.Templates["normalize"])!.Exists, plain);
            Assert.Null(StreamingEffects.MeasuredReason("normalize", Reader(block, "normalize"), false, Rate));
        }
    }
}
