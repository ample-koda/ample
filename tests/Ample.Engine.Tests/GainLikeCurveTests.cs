using Ample.Audio.Engine;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>Curves on volume left_gain/right_gain, width and the mix of a distortion (curves step 4).</summary>
public sealed class GainLikeCurveTests
{
    private const int Rate = 16000;

    private static double Energy(short[] s, int from, int count) => s.Skip(from).Take(count).Sum(x => (double)x * x);

    private static async Task<StereoBuffer> RenderAsync(string type, string lines, byte[] input)
    {
        string song = "composition \"x\" { ample 1  tempo 120  master-seed 7 }\n\n" + type + " b {\n" + lines + "}\n";
        BlockNode block = Parser.Parse(song, EngineRig.Spec).Blocks.Single(b => b.Name == "b");
        RenderRequest request = new(block, EngineRig.Spec.Templates[type], Rate, 2 * Rate, 1, 2, new HashSet<int> { 1, 2 }, new Dictionary<string, byte[]> { ["in"] = input }, 1, Path.GetTempPath());
        IReadOnlyList<RenderOutput> outputs = await BuiltInRenderers.All.Single(r => r.BlockType == type).RenderAsync(request, CancellationToken.None);
        RenderOutput audio = outputs.First(o => o.Role is "out" or "mixed");
        return ChannelAudio.Decode(audio.Data).Buffer;
    }

    private static byte[] Tone(bool stereoDifferent)
    {
        short[] left = [.. Enumerable.Range(0, 4 * Rate).Select(i => (short)(8000 * Math.Sin(2 * Math.PI * 220 * i / Rate)))];
        short[] right = stereoDifferent ? [.. Enumerable.Range(0, 4 * Rate).Select(i => (short)(-6000 * Math.Sin(2 * Math.PI * 330 * i / Rate)))] : left;
        return StereoWav.Encode(new StereoBuffer(left, right), Rate);
    }

    [Fact]
    public async Task A_curve_on_left_gain_and_right_gain_sweeps_the_balance()
    {
        StereoBuffer sweep = await RenderAsync("volume", "  left_gain auto(1:0, 3:-40)\n  right_gain auto(1:-40, 3:0)\n", Tone(false));
        Assert.True(Energy(sweep.Left, 1000, 3000) > 50 * Energy(sweep.Right, 1000, 3000), "left at the start");
        Assert.True(Energy(sweep.Right, (4 * Rate) - 5000, 3000) > 50 * Energy(sweep.Left, (4 * Rate) - 5000, 3000), "right at the end");
        int jump = Enumerable.Range(1, sweep.Left.Length - 1).Max(i => Math.Abs(sweep.Left[i] - sweep.Left[i - 1]));
        Assert.True(jump < 2200, $"no click in the sweep: largest jump {jump}");   // a 220 Hz sine of 8000 moves 0.7 a sample at most 690
    }

    [Fact]
    public async Task A_curve_on_the_width_goes_from_mono_to_wide()
    {
        StereoBuffer widening = await RenderAsync("width", "  width auto(1:0, 3:200)\n", Tone(true));
        double sideEarly = Enumerable.Range(1000, 3000).Sum(i => Math.Pow(widening.Left[i] - widening.Right[i], 2));
        double sideLate = Enumerable.Range((4 * Rate) - 5000, 3000).Sum(i => Math.Pow(widening.Left[i] - widening.Right[i], 2));
        Assert.True(sideEarly < 0.05 * sideLate, $"nearly mono at the start ({sideEarly}) and wide at the end ({sideLate})");
    }

    [Fact]
    public async Task A_curve_on_the_mix_of_a_distortion_blends_dry_to_wet()
    {
        StereoBuffer dry = await RenderAsync("distortion", "  drive 36\n  mix 0\n", Tone(false));
        StereoBuffer wet = await RenderAsync("distortion", "  drive 36\n  mix 100\n", Tone(false));
        StereoBuffer curved = await RenderAsync("distortion", "  drive 36\n  mix auto(1:0, 3:100)\n", Tone(false));
        double Diff(short[] x, short[] y, int from) => Enumerable.Range(from, 400).Sum(i => Math.Abs(x[i] - y[i])) / (double)Math.Max(1, Enumerable.Range(from, 400).Sum(i => Math.Abs(y[i])));
        Assert.True(Diff(curved.Left, dry.Left, 200) < 0.05, "dry at the start");
        Assert.True(Diff(curved.Left, wet.Left, (4 * Rate) - 3000) < 0.2, "wet at the end");
        Assert.True(Diff(dry.Left, wet.Left, 200) > 0.2, "dry and wet differ");
    }
}
