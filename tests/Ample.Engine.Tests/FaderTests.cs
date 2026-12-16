using Ample.Audio.Engine;
using Ample.Audio.Streaming;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>
/// The fader of the volume block (laws L10 and L11 of the nectar measurements): a knob 0..100 %, linear or nectar ((11^x - 1) / 10), automated in a
/// straight line in knob space at every sample; the build and the live chain give the same samples.
/// </summary>
public sealed class FaderTests
{
    private const int Rate = 8000;
    private const int Bar = 2 * Rate;   // tempo 120, 4/4
    private const short Level = 32000;

    private static async Task<short[]> RenderAsync(string lines, int bars, int firstBar = 1)
    {
        string song = "composition \"x\" { ample 1  tempo 120  master-seed 7 }\n\nvolume b {\n" + lines + "}\n";
        BlockNode block = Parser.Parse(song, EngineRig.Spec).Blocks.Single(b => b.Name == "b");
        short[] dc = [.. Enumerable.Repeat(Level, bars * Bar)];
        byte[] input = StereoWav.Encode(new StereoBuffer(dc, (short[])dc.Clone()), Rate);
        RenderRequest request = new(block, EngineRig.Spec.Templates["volume"], Rate, Bar, firstBar, bars, new HashSet<int>(Enumerable.Range(firstBar, bars)),
            new Dictionary<string, byte[]> { ["in"] = input }, 1, Path.GetTempPath());
        IReadOnlyList<RenderOutput> outputs = await BuiltInRenderers.All.Single(r => r.BlockType == "volume").RenderAsync(request, CancellationToken.None);
        return ChannelAudio.Decode(outputs.First(o => o.Role == "mixed").Data).Buffer.Left;
    }

    private static async Task<float[]> RenderFloatAsync(string lines, float[] input)
    {
        string song = "composition \"x\" { ample 2  takes float  tempo 120  master-seed 7 }\n\nvolume b {\n" + lines + "}\n";
        BlockNode block = Parser.Parse(song, EngineRig.Spec).Blocks.Single(b => b.Name == "b");
        RenderRequest request = new(block, EngineRig.Spec.Templates["volume"], Rate, Bar, 1, 2, new HashSet<int> { 1, 2 },
            new Dictionary<string, byte[]> { ["in"] = FloatTake.Encode(input, null, Rate) }, 1, Path.GetTempPath())
        { AmpleVersion = 2, FloatTakes = true };
        IReadOnlyList<RenderOutput> outputs = await BuiltInRenderers.All.Single(r => r.BlockType == "volume").RenderAsync(request, CancellationToken.None);
        return FloatTake.Decode(outputs.First(o => o.Role == "mixed").Data).Left;
    }

    private static double Db(double ratio) => 20 * Math.Log10(ratio);

    private static double Law(double x) => (Math.Pow(11, x) - 1) / 10;

    [Fact]
    public async Task A_nectar_fader_at_37_5_percent_is_16_73_dB_down()
    {
        // L11: a fader of 128 moved to 48 (48 / 128 = 37.5 %) measured -16.72 dB; the law gives -16.73 dB
        short[] out37 = await RenderAsync("  fader 37.5 %\n  fader-curve nectar\n", 1);
        Assert.Equal(-16.73, Db(out37[100] / (double)Level), 2);
        Assert.Equal(-16.73, Db(Law(0.375)), 2);

        // linear: 50 % is half the amplitude
        short[] half = await RenderAsync("  fader 50 %\n", 1);
        Assert.Equal(Level / 2, half[100]);

        // with the gain: both multiply
        short[] both = await RenderAsync("  gain -6 dB\n  fader 37.5 %\n  fader-curve nectar\n", 1);
        Assert.Equal(Db(Law(0.375)) - 6.0, Db(both[100] / (double)Level), 2);   // gain -6 dB is exactly -6.00 in the engine
    }

    [Theory]
    [InlineData("  fader 100 %\n  fader-curve nectar\n")]
    [InlineData("  fader 100 %\n")]
    [InlineData("  fader-curve nectar\n")]
    [InlineData("  fader-curve linear\n")]
    public async Task A_fader_at_its_default_is_the_same_as_none(string lines)
    {
        short[] none = await RenderAsync("  gain -3 dB\n", 1);
        Assert.Equal(none, await RenderAsync("  gain -3 dB\n" + lines, 1));
    }

    [Fact]
    public async Task An_automated_nectar_fader_moves_in_knob_space_and_stays_flat_against_the_law_over_35_dB()
    {
        // L10: 100 % at bar 1 to 6.82 % at bar 9 is a fall of 35 dB; the per-bar level of the render follows the law of a knob that moves in a straight line
        // at every sample to 0.01 dB (a line in gain or in dB is several dB off in the middle)
        const int bars = 9;
        short[] ramp = await RenderAsync("  fader auto(1:100, 9:6.82)\n  fader-curve nectar\n", bars);
        Assert.InRange(Db(ramp[(8 * Bar) + 10] / (double)Level), -35.1, -34.9);
        List<double> errors = [];
        for (int b = 0; b < 8; b++)
        {
            double rendered = 0, predicted = 0;
            for (int i = b * Bar; i < (b + 1) * Bar; i++)
            {
                double x = (100 + ((6.82 - 100) * i / (8.0 * Bar))) / 100;
                rendered += (double)ramp[i] * ramp[i];
                predicted += Level * Law(x) * Level * Law(x);
            }

            errors.Add(10 * Math.Log10(rendered / predicted));
        }

        Assert.True(errors.Max() - errors.Min() <= 0.01, $"flat to 0.01 dB: {string.Join(", ", errors.Select(e => e.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)))}");
        Assert.All(errors, e => Assert.InRange(e, -0.02, 0.01));
    }

    [Fact]
    public async Task A_take_that_starts_at_bar_3_is_the_same_bars_of_the_take_from_bar_1()
    {
        short[] full = await RenderAsync("  fader auto(1:100, 5:20)\n  fader-curve nectar\n", 5);
        short[] late = await RenderAsync("  fader auto(1:100, 5:20)\n  fader-curve nectar\n", 3, firstBar: 3);
        Assert.Equal(full[(2 * Bar)..], late);
    }

    [Fact]
    public async Task A_fade_on_the_fader_is_refused()
    {
        await Assert.ThrowsAsync<Ample.Core.Abstractions.AmpleException>(() => RenderAsync("  fader fadein(1, 1)\n", 1));
    }

    [Theory]
    [InlineData("auto(1:100, 3:6.82)", "nectar", "0 dB")]
    [InlineData("auto(1:100, 3:6.82)", "nectar", "auto(1:0, 3:-12)")]
    [InlineData("37.5 %", "nectar", "auto(1:0, 3:-12)")]
    [InlineData("37.5 %", "nectar", "-4 dB")]
    [InlineData("auto(1:20, 2:90, 3:50)", "linear", "-2 dB")]
    public async Task The_live_chain_gives_the_samples_of_the_build(string fader, string curve, string gain)
    {
        const int bars = 3;
        short[] built = await RenderAsync($"  gain {gain}\n  fader {fader}\n  fader-curve {curve}\n", bars);
        string Text(string n) => n switch { "gain" => gain, "fader" => fader, "fader-curve" => curve, _ => string.Empty };
        IStreamingEffect live = StreamingEffects.Create("volume", Text, Rate, 2, timing: Ample.Testing.TwinTimings.Sixteen(1, Bar, Rate, Rate))!;
        Assert.NotNull(live);
        int[] frames = new int[2 * bars * Bar];
        for (int i = 0; i < bars * Bar; i++) frames[2 * i] = frames[(2 * i) + 1] = Level;
        for (int start = 0; start < bars * Bar; start += 480)
        {
            int count = Math.Min(480, (bars * Bar) - start);
            live.Process(frames.AsSpan(2 * start, 2 * count), count, start);
        }

        short[] heard = [.. Enumerable.Range(0, bars * Bar).Select(i => (short)frames[2 * i])];
        Assert.Equal(built, heard);
    }

    [Fact]
    public async Task Float_takes_fold_a_fixed_fader_into_the_gain_and_apply_a_moving_one_per_sample_without_a_clip()
    {
        // the twin of the float test in clientside-volume.test.mjs, numbers worked out by hand:
        // nectar 37.5 % = round(32768 * (11^0.375 - 1) / 10) = round(4776.47) = 4776 in Q15; gain 0 dB is 32768
        float[] input = [.. Enumerable.Repeat(1.5f, 2 * Bar)];
        float[] plain = await RenderFloatAsync("  gain 0 dB\n", input);
        Assert.Equal(1.5f, plain[100]);   // above full scale and not clipped
        float[] fixedFader = await RenderFloatAsync("  fader 37.5 %\n  fader-curve nectar\n", input);
        Assert.Equal((float)(1.5 * 4776 / 32768.0), fixedFader[100]);

        // linear auto(1:100, 2:0): at sample i of bar 1 the knob is 10000 - 10000 * i / Bar (truncated), the gain (knob * 32768 + 5000) / 10000
        float[] moving = await RenderFloatAsync("  fader auto(1:100, 2:0)\n", input);
        foreach (int i in new[] { 0, 1, Bar / 4, Bar / 2, 3 * Bar / 4 + 7, Bar - 1 })
        {
            long knob = 10000 - (10000L * i / Bar);
            long q = ((knob * 32768) + 5000) / 10000;
            Assert.Equal((float)(1.5 * q * 32768 / (32768.0 * 32768.0)), moving[i]);
        }

        Assert.Equal(0f, moving[Bar + 10]);   // after the last point the knob stays at 0
    }
}
