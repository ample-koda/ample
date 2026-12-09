using Ample.Audio.Engine;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>
/// Curves step 8 (part 3): duck depth, follow threshold, trim threshold, granular grain, density and scatter, and distortion tone follow curves.
/// Two bars of 2 s at 16 kHz (tempo 120): bar 1 starts at 0 s, bar 2 at 2 s, bar 3 at 4 s (the end).
/// </summary>
public sealed class CurvesStep8Tests
{
    private const int Rate = 16000;
    private const int Bar = 2 * Rate;

    private static byte[] Mono(Func<int, double> sample, int seconds = 4) =>
        Wav.Encode([.. Enumerable.Range(0, seconds * Rate).Select(i => (short)Math.Round(sample(i)))], Rate);

    private static double Sine(int i, double hz) => Math.Sin(2 * Math.PI * hz * i / Rate);

    private static async Task<IReadOnlyList<RenderOutput>> RenderAsync(string type, string lines, byte[] input)
    {
        string song = "composition \"x\" { ample 1  tempo 120  master-seed 7 }\n\n" + type + " b {\n" + lines + "}\n";
        BlockNode block = Parser.Parse(song, EngineRig.Spec).Blocks.Single(b => b.Name == "b");
        RenderRequest request = new(block, EngineRig.Spec.Templates[type], Rate, Bar, 1, 2, new HashSet<int> { 1, 2 }, new Dictionary<string, byte[]> { ["in"] = input }, 7, Path.GetTempPath());
        return await BuiltInRenderers.All.Single(r => r.BlockType == type).RenderAsync(request, CancellationToken.None);
    }

    private static async Task<short[]> AudioAsync(string type, string lines, byte[] input) =>
        ChannelAudio.Decode((await RenderAsync(type, lines, input)).First(o => o.Role == "out").Data).Buffer.Left;

    private static double Energy(short[] s, int from, int count) => s.Skip(from).Take(count).Sum(x => (double)x * x);

    [Fact]
    public async Task A_duck_depth_curve_dips_deeper_along_the_curve()
    {
        // one hit per bar (at 0 s and at 2 s); the depth goes from 0 dB at bar 1 to 40 dB at bar 3, so it is about 20 dB at the second hit
        byte[] tone = Mono(i => 8000 * Sine(i, 440));
        string others = "  pattern \"x...............\"\n  release 500 ms\n";
        short[] none = await AudioAsync("duck", others + "  depth 0 dB\n", tone);
        short[] curved = await AudioAsync("duck", others + "  depth auto(1:0, 3:40)\n", tone);
        int window = Rate / 20;
        Assert.True(Energy(curved, 200, window) > 0.9 * Energy(none, 200, window), "the first hit hardly dips: the depth is near 0 dB");
        Assert.True(Energy(curved, Bar + 200, window) < 0.05 * Energy(none, Bar + 200, window), "the second hit dips by about 20 dB");
    }

    [Fact]
    public async Task A_duck_with_a_fixed_depth_is_unchanged_by_the_curve_reader()
    {
        // a curve that holds one value and the fixed value give the same dip
        byte[] tone = Mono(i => 8000 * Sine(i, 440));
        short[] fixedDepth = await AudioAsync("duck", "  depth 12 dB\n", tone);
        short[] flat = await AudioAsync("duck", "  depth auto(1:12, 3:12)\n", tone);
        Assert.Equal(fixedDepth, flat);
    }

    [Fact]
    public async Task A_trim_threshold_curve_ignores_the_sound_while_the_threshold_is_above_it()
    {
        // a tone at about -20 dBFS from 0 to 1 s and from 2 to 3 s; the threshold is -10 dB until 1.8 s and -45 dB from 2 s
        byte[] input = Mono(i => (i < Rate || (i >= Bar && i < Bar + Rate)) ? 3300 * Sine(i, 300) : 0);
        short[] plain = await AudioAsync("trim", "  threshold -45 dB\n  sections all\n  padding 0 ms\n", input);
        short[] curved = await AudioAsync("trim", "  threshold auto(1:-10, 1.9:-10, 2:-45)\n  sections all\n  padding 0 ms\n", input);
        Assert.InRange(plain.Length, (3 * Rate) - 100, (3 * Rate) + 100);
        Assert.InRange(curved.Length, Rate - 100, Rate + 100);
    }

    [Fact]
    public async Task A_granular_density_curve_fills_the_sound_along_the_curve()
    {
        byte[] tone = Mono(i => 8000 * Sine(i, 330));
        string others = "  grain 10 ms\n  scatter 0\n";
        short[] dense = await AudioAsync("granular", others + "  density 400\n", tone);
        short[] curved = await AudioAsync("granular", others + "  density auto(1:1, 3:400)\n", tone);
        int window = Rate / 2;
        Assert.True(Energy(curved, 0, window) < 0.1 * Energy(dense, 0, window), "few grains at the start");
        double late = Energy(curved, (4 * Rate) - window - 100, window), lateDense = Energy(dense, (4 * Rate) - window - 100, window);
        Assert.True(late > 0.5 * lateDense, $"many grains at the end ({late:0} against {lateDense:0})");
    }

    [Fact]
    public async Task A_granular_grain_curve_makes_the_grains_longer_along_the_curve()
    {
        byte[] tone = Mono(i => 8000 * Sine(i, 330));
        string others = "  density 4\n  scatter 0\n";
        short[] shortGrains = await AudioAsync("granular", others + "  grain 10 ms\n", tone);
        short[] curved = await AudioAsync("granular", others + "  grain auto(1:10, 3:1000)\n", tone);
        int window = Rate;
        Assert.True(Energy(curved, (3 * Rate) - 100, window) > 10 * Energy(shortGrains, (3 * Rate) - 100, window), "long grains late");
        Assert.True(Energy(curved, 0, Rate / 4) < 3 * Energy(shortGrains, 0, Rate / 4), "short grains early");
    }

    [Fact]
    public async Task A_granular_scatter_curve_takes_grains_from_farther_away_along_the_curve()
    {
        // silence for 2 s, then a tone: with no scatter the first second takes its grains from the silence and the last second from the tone;
        // the scatter goes from 0 (until 1 s) to 100 % (from 2 s), so late grains also come from the silence
        byte[] input = Mono(i => i >= Bar ? 8000 * Sine(i, 330) : 0);
        string others = "  grain 50 ms\n  density 100\n";
        short[] still = await AudioAsync("granular", others + "  scatter 0\n", input);
        short[] curved = await AudioAsync("granular", others + "  scatter auto(1:0, 1.5:0, 2:100)\n", input);
        Assert.Equal(0, Energy(still, 0, Rate));
        Assert.Equal(0, Energy(curved, 0, Rate));
        Assert.True(Energy(curved, 3 * Rate, Rate - 100) < 0.9 * Energy(still, 3 * Rate, Rate - 100), "late grains also come from the silence far before them");
    }

    [Fact]
    public async Task A_granular_block_without_curves_is_unchanged_by_the_curve_reader()
    {
        byte[] tone = Mono(i => 8000 * Sine(i, 330));
        short[] fixedValues = await AudioAsync("granular", "  grain 80 ms\n  density 30\n  scatter 40\n", tone);
        short[] flat = await AudioAsync("granular", "  grain auto(1:80, 3:80)\n  density auto(1:30, 3:30)\n  scatter auto(1:40, 3:40)\n", tone);
        Assert.Equal(fixedValues, flat);
    }

    [Fact]
    public async Task A_follow_threshold_curve_closes_the_gate_along_the_curve()
    {
        // full level for 2 s, then 40 % of it: a threshold of 20 % keeps the gate open, one of 50 % from bar 2 closes it
        byte[] input = Mono(i => (i < Bar ? 9000 : 3600) * Sine(i, 200));
        string others = "  baseline off\n  attack 5 ms\n  release 50 ms\n  hold 100 ms\n";
        int[] open = ControlCurve.Decode((await RenderAsync("follow", others + "  threshold 20\n", input)).First(o => o.Role == "gate").Data).Values;
        int[] curved = ControlCurve.Decode((await RenderAsync("follow", others + "  threshold auto(1:20, 1.9:20, 2:50)\n", input)).First(o => o.Role == "gate").Data).Values;
        Assert.Equal(1000, open[3500]);
        Assert.Equal(1000, curved[1000]);
        Assert.Equal(0, curved[3500]);
    }

    [Fact]
    public async Task A_distortion_tone_curve_opens_the_tone_along_the_curve()
    {
        byte[] saw = Mono(i => 6000 * (((i * 220.0 / Rate) % 1) * 2 - 1));
        string others = "  drive 6\n  mix 100\n";
        short[] dark = await AudioAsync("distortion", others + "  tone 500\n", saw);
        short[] bright = await AudioAsync("distortion", others + "  tone 16000\n", saw);
        short[] curved = await AudioAsync("distortion", others + "  tone auto(1:500, 1.5:500, 3:16000)\n", saw);
        double Distance(short[] x, short[] y, int from) => Enumerable.Range(from, 2000).Sum(i => Math.Abs(x[i] - y[i]));
        Assert.Equal(0, Distance(curved, dark, 500));   // the curve holds 500 Hz for the first second: the same samples as the fixed tone
        int late = (4 * Rate) - 2500;
        Assert.True(Distance(curved, bright, late) < 0.2 * Distance(curved, dark, late), "bright at the end");
    }
}
