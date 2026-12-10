using Ample.Audio.Engine;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>The gain of a bus follows a curve: one gain per sample, read as the gain of a volume, applied to the sum before the limiter.</summary>
public sealed class BusGainCurveTests
{
    private const int Rate = 16000;

    // the 16-bit bus of ample 1 (the hand-worked samples below); ample 2 keeps the sum in float (FloatTakes)
    private static async Task<short[]> RunAsync(Dictionary<string, string> parameters, int firstBar = 1, int bars = 2) =>
        Wav.Decode(await MixAsync(parameters, firstBar, bars, 1)).Samples;

    private static async Task<byte[]> MixAsync(Dictionary<string, string> parameters, int firstBar, int bars, int version)
    {
        BlockNode block = new() { Type = "bus", Name = "scene" };
        foreach ((string name, string value) in parameters) block.Parameters.Add(new Parameter(name, value, 0));
        short[] constant = [.. Enumerable.Repeat((short)8000, bars * Rate)];
        Dictionary<string, byte[]> inputs = new() { ["in1"] = Wav.Encode(constant, Rate) };
        RenderRequest request = new(block, EngineRig.Spec.Templates["bus"], Rate, Rate, firstBar, bars, new HashSet<int>(Enumerable.Range(firstBar, bars)), inputs, 1, Path.GetTempPath())
        {
            AmpleVersion = version,
            FloatTakes = version >= 2,   // the float cases ask for float takes
        };
        IReadOnlyList<RenderOutput> outputs = await BuiltInRenderers.All.Single(r => r.BlockType == "bus").RenderAsync(request, CancellationToken.None);
        return outputs.Single(o => o.Role == "mix").Data;
    }

    [Fact]
    public async Task Under_ample_2_a_moving_curve_gives_the_float_samples_worked_out_by_hand()
    {
        float[] mix = FloatTake.Decode(await MixAsync(new() { ["gain"] = "auto(1:0, 2:-6)" }, 1, 2, 2)).Left;
        Assert.Equal((float)(8000 / 32768.0), mix[0]);
        Assert.Equal((float)(8000 / 32768.0 * 28682 / 32768), mix[4000]);   // the same Q15 gains as ample 1, no rounding to a step
        Assert.Equal((float)(8000 / 32768.0 * 16423 / 32768), mix[Rate + 100]);
    }

    [Fact]
    public async Task Writing_the_default_or_a_flat_curve_gives_the_samples_of_the_fixed_gain()
    {
        short[] plain = await RunAsync([]);
        Assert.Equal(plain, await RunAsync(new() { ["gain"] = "0" }));
        Assert.Equal(plain, await RunAsync(new() { ["gain"] = "auto(1:0, 3:0)" }));
        Assert.Equal(await RunAsync(new() { ["gain"] = "-6" }), await RunAsync(new() { ["gain"] = "auto(1:-6, 3:-6)" }));
    }

    [Fact]
    public async Task A_moving_curve_matches_the_samples_worked_out_by_hand()
    {
        // -6 dB is 16423 in Q15; a quarter of the way from 0 dB to -6 dB the gain is 32768 + (16423 - 32768) * 4000 / 16000 = 32768 - 4086 = 28682
        Assert.Equal(16423, FixedAudio.GainFromCentiDb(-600));
        short[] mix = await RunAsync(new() { ["gain"] = "auto(1:0, 2:-6)" });
        Assert.Equal(8000, mix[0]);
        Assert.Equal(7002, mix[4000]);            // 8000 * 28682 / 32768 = 7002.4
        Assert.Equal(4009, mix[Rate + 100]);      // after bar 2 the last point holds: 8000 * 16423 / 32768 = 4009.5
        // a take that starts at bar 2 reads the curve from bar 2 of the song
        Assert.Equal(4009, (await RunAsync(new() { ["gain"] = "auto(1:0, 2:-6)" }, firstBar: 2, bars: 1))[0]);
    }

    [Fact]
    public async Task The_mute_wins_over_the_curve()
    {
        Assert.All(await RunAsync(new() { ["gain"] = "auto(1:0, 2:-6)", ["mute"] = "on" }), s => Assert.Equal(0, s));
    }
}
