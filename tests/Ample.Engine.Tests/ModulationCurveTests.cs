using Ample.Audio.Engine;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>A period curve on a phaser, flanger or chorus changes the output against the fixed period, more and more as the two periods diverge (the null test of curve minus fixed).</summary>
public sealed class ModulationCurveTests
{
    private const int Rate = 16000;

    private static byte[] Saw()
    {
        short[] samples = new short[8 * Rate];
        for (int i = 0; i < samples.Length; i++)
        {
            samples[i] = (short)(6000 * Math.Sin(2 * Math.PI * 1000.0 * i / Rate));
        }

        return Wav.Encode(samples, Rate);
    }

    private static async Task<short[]> RenderAsync(string type, string lines, byte[]? input = null)
    {
        string song = "composition \"x\" { ample 1  tempo 120  master-seed 7 }\n\n" + type + " b {\n" + lines + "}\n";
        BlockNode block = Parser.Parse(song, EngineRig.Spec).Blocks.Single(b => b.Name == "b");
        RenderRequest request = new(block, EngineRig.Spec.Templates[type], Rate, 2 * Rate, 1, 4, new HashSet<int> { 1, 2, 3, 4 },
            new Dictionary<string, byte[]> { ["in"] = input ?? Saw() }, 1, Path.GetTempPath());
        IReadOnlyList<RenderOutput> outputs = await BuiltInRenderers.All.Single(r => r.BlockType == type).RenderAsync(request, CancellationToken.None);
        return ChannelAudio.Decode(outputs.First(o => o.Role == "out").Data).Buffer.Left;
    }

    // how many times per second the brightness (the energy) of 10 ms frames crosses its own mean: the speed of the sweep over a steady 1 kHz tone
    private static double SweepRate(short[] sound, int from, int count)
    {
        int step = Rate / 100, frames = count / step;
        double[] bright = new double[frames];
        for (int k = 0; k < frames; k++)
        {
            double all = 0;
            for (int i = from + (k * step); i < from + ((k + 1) * step); i++)
            {
                all += Math.Pow(sound[i], 2);
            }

            bright[k] = all;
        }

        double mean = bright.Average();
        int crossings = 0;
        for (int k = 1; k < frames; k++)
        {
            if ((bright[k] > mean) != (bright[k - 1] > mean))
            {
                crossings++;
            }
        }

        return crossings / 2.0 / (count / (double)Rate);
    }

    [Fact]
    public async Task A_chorus_period_curve_changes_the_output()
    {
        // a chorus leaves a steady tone almost steady, so its sweep rate is not measurable on a tone; the curve must still change the output against the fixed period
        short[] fixedSlow = await RenderAsync("chorus", "  depth 12 ms\n  mix 100\n  period 1500\n");
        short[] curved = await RenderAsync("chorus", "  depth 12 ms\n  mix 100\n  period auto(1:1500, 5:300)\n");
        Assert.NotEqual(fixedSlow, curved);
    }

    [Theory]
    [InlineData("phaser", "  stages 6\n  mix 100\n")]
    [InlineData("flanger", "  feedback 60\n  mix 100\n")]
    public async Task A_period_curve_makes_the_sweep_faster_along_the_curve(string type, string others)
    {
        short[] fixedSlow = await RenderAsync(type, others + "  period 1500\n");
        short[] curved = await RenderAsync(type, others + "  period auto(1:1500, 5:300)\n");
        Assert.NotEqual(fixedSlow, curved);
        double early = SweepRate(curved, Rate / 4, 3 * Rate), late = SweepRate(curved, 5 * Rate, 3 * Rate), fixedRate = SweepRate(fixedSlow, 5 * Rate, 3 * Rate);
        Assert.True(late > 1.4 * early && late > 1.4 * fixedRate, $"{type}: the sweep rate is {early} Hz early and {late} Hz late (fixed 1500 ms: {fixedRate} Hz)");
    }


    // a loud tone from 6.0 s to 6.5 s, then a very quiet one (-47 dBFS), so a gate that stays open after the loud tone lets the quiet one through
    private static byte[] Burst()
    {
        short[] samples = new short[8 * Rate];
        for (int i = 6 * Rate; i < samples.Length; i++)
        {
            double level = i < 6 * Rate + (Rate / 2) ? 6000 : 150;
            samples[i] = (short)(level * Math.Sin(2 * Math.PI * 1000.0 * i / Rate));
        }

        return Wav.Encode(samples, Rate);
    }

    [Fact]
    public async Task A_gate_threshold_curve_closes_the_gate_along_the_curve()
    {
        // the tone is about -15 dBFS: a threshold of -60 dB lets it through, a threshold of -5 dB closes the gate
        short[] open = await RenderAsync("gate", "  threshold -60 dB\n  attack 2 ms\n  release 50 ms\n");
        short[] curved = await RenderAsync("gate", "  threshold auto(1:-60, 5:-5)\n  attack 2 ms\n  release 50 ms\n");
        Assert.True(Rms(curved, Rate / 4, Rate) > 0.8 * Rms(open, Rate / 4, Rate), "early the threshold is low: the tone passes");
        // from 7.6 s the threshold is above -9 dB, over the level of the tone
        int late = (int)(7.6 * Rate), lateCount = (int)(0.39 * Rate);
        Assert.True(Rms(curved, late, lateCount) < 0.1 * Rms(open, late, lateCount), "late the threshold is above the tone: the gate is closed");
    }

    [Fact]
    public async Task A_gate_hold_curve_keeps_the_gate_open_longer_along_the_curve()
    {
        // the tone ends at 6.5 s; a hold of 750 ms at that moment keeps the gate open until about 7.2 s, a hold of nothing closes it at once
        string others = "  threshold -30 dB\n  attack 2 ms\n  release 20 ms\n";
        short[] shortHold = await RenderAsync("gate", others + "  hold 0 ms\n", Burst());
        short[] curved = await RenderAsync("gate", others + "  hold auto(1:0, 5:1000)\n", Burst());
        int from = (int)(6.8 * Rate), count = Rate / 4;
        Assert.True(Rms(curved, from, count) > 0.0 && Rms(shortHold, from, count) <= 0.01 * Rms(curved, 6 * Rate, Rate / 4), "the long hold lets the gate sound after the tone is over");
    }

    private static double Rms(short[] a, int from, int count) => Math.Sqrt(Enumerable.Range(from, count).Sum(i => Math.Pow(a[i], 2)) / count);

    [Fact]
    public async Task A_compressor_ratio_curve_compresses_more_and_more()
    {
        string others = "  threshold -30 dB\n  attack 5 ms\n  release 50 ms\n";
        short[] flat = await RenderAsync("compressor", others + "  ratio 1\n");
        short[] curved = await RenderAsync("compressor", others + "  ratio auto(1:1, 5:20)\n");
        // the curve starts at ratio 1 and reaches 1.3 after 0.12 s, so the first moments hardly compress, and the middle compresses in between
        double early = Rms(curved, Rate / 50, Rate / 12), mid = Rms(curved, 3 * Rate, Rate), late = Rms(curved, 6 * Rate, 2 * Rate - 1);
        Assert.True(early > 0.75 * Rms(flat, Rate / 50, Rate / 12), $"early the ratio is about 1: little is compressed ({early})");
        Assert.True(mid > late && early > mid, $"more and more compression: {early} > {mid} > {late}");
        Assert.True(Rms(curved, 6 * Rate, 2 * Rate - 1) < 0.6 * Rms(flat, 6 * Rate, 2 * Rate - 1), "late the ratio is high: the level drops");
    }

    [Fact]
    public async Task A_compressor_makeup_curve_raises_the_level_along_the_curve()
    {
        short[] flat = await RenderAsync("compressor", "  threshold 0 dB\n  makeup 0 dB\n");
        short[] curved = await RenderAsync("compressor", "  threshold 0 dB\n  makeup auto(1:0, 5:6)\n");
        Assert.True(Rms(curved, 6 * Rate, 2 * Rate - 1) > 1.6 * Rms(flat, 6 * Rate, 2 * Rate - 1), "late: about +6 dB");
        Assert.True(Rms(curved, Rate / 4, Rate) < 1.15 * Rms(flat, Rate / 4, Rate), "early: no make-up");
    }
}
