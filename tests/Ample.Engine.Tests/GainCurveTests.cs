using Ample.Audio.Engine;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>A curve on the gain of an instrument that plays its gain as a number is applied to its audio afterwards, per sample, relative to the default gain.</summary>
public sealed class GainCurveTests
{
    private const int Rate = 16000;

    private static (BlockNode Block, RenderRequest Request, IReadOnlyList<RenderOutput> Outputs) Setup(string type, string gain)
    {
        string song = "composition \"x\" { ample 1  tempo 120  master-seed 7 }\n\n" + type + " inst {\n  gain " + gain + "\n}\n";
        BlockNode block = Parser.Parse(song, EngineRig.Spec).Blocks.Single(b => b.Name == "inst");
        RenderRequest request = new(block, EngineRig.Spec.Templates[type], Rate, 2 * Rate, 1, 2, new HashSet<int> { 1, 2 }, new Dictionary<string, byte[]>(), 1, Path.GetTempPath());
        short[] constant = [.. Enumerable.Repeat((short)8000, 4 * Rate)];
        return (block, request, [new RenderOutput("audio", Wav.Encode(constant, Rate))]);
    }

    [Theory]
    [InlineData("piano")]
    [InlineData("bass")]
    [InlineData("gm")]
    [InlineData("midi-render")]
    public void A_curve_on_the_gain_scales_the_audio_per_sample_and_does_not_click(string type)
    {
        (BlockNode block, RenderRequest request, IReadOnlyList<RenderOutput> outputs) = Setup(type, "auto(1:-30, 3:0)");
        Assert.True(GainCurve.Has(block));
        short[] audio = Wav.Decode(GainCurve.Apply(outputs, request, block)[0].Data).Samples;
        Assert.True(Math.Abs(audio[100]) < Math.Abs(audio[3 * Rate]), "quiet at the start, louder later");
        int jump = Enumerable.Range(1, audio.Length - 1).Max(i => Math.Abs(audio[i] - audio[i - 1]));
        Assert.True(jump <= 16, $"the largest sample jump is {jump}");   // the curve moves in hundredths of a dB: 0.1 % of 8000 is 9
    }

    [Fact]
    public void A_plain_number_is_not_a_curve_and_the_block_without_the_line_is_the_default()
    {
        (BlockNode block, _, _) = Setup("piano", "-3");
        Assert.False(GainCurve.Has(block));
        (BlockNode curved, _, _) = Setup("piano", "auto(1:-3, 3:-3)");
        Assert.DoesNotContain(GainCurve.Without(curved).Parameters, p => p.Name == "gain");
    }

    [Theory]
    [InlineData("piano", "auto(1:-3, 3:-3)", "-3")]
    [InlineData("sampler", "auto(1:-7.5, 2:-7.5)", "-7.5")]
    [InlineData("sequencer", "lfo(2, 4, 4)", "4")]
    [InlineData("midi-render", "auto(1:-4.5, 3:-4.5)", "-4.5")]
    public void A_flat_curve_is_the_fixed_value_so_the_renderer_plays_the_same_samples(string type, string curve, string value)
    {
        (BlockNode block, RenderRequest request, _) = Setup(type, curve);
        BlockNode settled = GainCurve.Settle(block, request.Template, request.SamplesPerBar, Rate, 1, 2 * request.SamplesPerBar);
        Assert.False(GainCurve.Has(settled));
        Assert.Equal(value, settled.Parameters.Single(p => p.Name == "gain").Value);
        Assert.Equal(block.Parameters.Count, settled.Parameters.Count);
        (BlockNode moving, _, _) = Setup(type, "auto(1:-3, 3:0)");
        Assert.Same(moving, GainCurve.Settle(moving, request.Template, request.SamplesPerBar, Rate, 1, 2 * request.SamplesPerBar));
        (BlockNode plain, _, _) = Setup(type, "-3");
        Assert.Same(plain, GainCurve.Settle(plain, request.Template, request.SamplesPerBar, Rate, 1, 2 * request.SamplesPerBar));
    }
}
