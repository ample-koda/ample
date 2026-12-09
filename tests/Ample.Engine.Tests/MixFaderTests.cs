using Ample.Audio.Engine;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>
/// The fader of a bus and a mixer: the knob and curve of the volume block (Fader; the nectar insert fader is the same law, #2168) times the gain of the whole mix,
/// after the sum and before the limiter. The numbers are worked out by hand; the JS twin (web/lib/test/clientside-mix-fader.test.mjs) has the same cases.
/// </summary>
public sealed class MixFaderTests
{
    private const int Rate = 16000;   // one bar is one second (Bar = Rate below)

    private static async Task<byte[]> MixAsync(string type, Dictionary<string, string> parameters, int version = 1, int firstBar = 1, int bars = 2)
    {
        BlockNode block = new() { Type = type, Name = "scene" };
        foreach ((string name, string value) in parameters) block.Parameters.Add(new Parameter(name, value, 0));
        short[] constant = [.. Enumerable.Repeat((short)8000, bars * Rate)];
        Dictionary<string, byte[]> inputs = new() { ["in1"] = Wav.Encode(constant, Rate) };
        RenderRequest request = new(block, EngineRig.Spec.Templates[type], Rate, Rate, firstBar, bars, new HashSet<int>(Enumerable.Range(firstBar, bars)), inputs, 1, Path.GetTempPath())
        {
            AmpleVersion = version,
            FloatTakes = version >= 2,
        };
        IReadOnlyList<RenderOutput> outputs = await BuiltInRenderers.All.Single(r => r.BlockType == type).RenderAsync(request, CancellationToken.None);
        return outputs.Single(o => o.Role == "mix").Data;
    }

    private static async Task<short[]> RunAsync(string type, Dictionary<string, string> parameters, int firstBar = 1, int bars = 2) =>
        Wav.Decode(await MixAsync(type, parameters, 1, firstBar, bars)).Samples;

    private static async Task<float[]> FloatAsync(string type, Dictionary<string, string> parameters) =>
        FloatTake.Decode(await MixAsync(type, parameters, 2)).Left;

    [Theory]
    [InlineData("bus")]
    [InlineData("mixer")]
    public async Task A_fixed_fader_gives_the_samples_worked_out_by_hand(string type)
    {
        // 54 of 128 is 42.1875 %, written 42.19 % (knob 4219): nectar 32768 * (11^0.4219 - 1) / 10 = 5735 (-15.14 dB), linear (4219 * 32768 + 5000) / 10000 = 13825 (-7.50 dB)
        Assert.Equal(5735, Fader.Gain(4219, true));
        Assert.Equal(13825, Fader.Gain(4219, false));
        Assert.Equal(-15.14, 20 * Math.Log10(5735 / 32768.0), 2);
        Assert.Equal(1400, (await RunAsync(type, new() { ["fader"] = "42.19 %", ["fader-curve"] = "nectar" }))[100]);   // 8000 * 5735 / 32768 = 1400.1
        Assert.Equal(3375, (await RunAsync(type, new() { ["fader"] = "42.19" }))[100]);                                // 8000 * 13825 / 32768 = 3375.2
    }

    [Fact]
    public async Task The_fader_of_a_bus_multiplies_its_gain()
    {
        // -6 dB is 16423; with the fader at 75 % linear (24576): 16423 * 24576 / 32768 = 12317, then 8000 * 12317 / 32768 = 3007.1
        Assert.Equal(3007, (await RunAsync("bus", new() { ["gain"] = "-6", ["fader"] = "75 %" }))[100]);
        // a bus gain curve and a fixed fader: each sample of the curve times the fader (a quarter into the ramp the curve is 28682: 28682 * 24576 / 32768 = 21511)
        Assert.Equal(5251, (await RunAsync("bus", new() { ["gain"] = "auto(1:0, 2:-6)", ["fader"] = "75 %" }))[4000]);   // 8000 * 21511 / 32768 = 5251.7
    }

    [Theory]
    [InlineData("bus")]
    [InlineData("mixer")]
    public async Task A_moving_fader_is_a_straight_line_in_knob_space_at_every_sample(string type)
    {
        // auto(1:100, 2:0): the knob at sample i of bar 1 is 10000 - 10000 * i / 16000 (truncated); the curve after
        short[] linear = await RunAsync(type, new() { ["fader"] = "auto(1:100, 2:0)" });
        Assert.Equal(8000, linear[0]);
        Assert.Equal(7383, linear[1234]);    // knob 9229: 30242, 8000 * 30242 / 32768 = 7383.3
        Assert.Equal(6000, linear[4000]);    // knob 7500: 24576
        Assert.Equal(1827, linear[12345]);   // knob 2285: 7487
        Assert.Equal(0, linear[Rate + 10]);  // the last point holds
        short[] nectar = await RunAsync(type, new() { ["fader"] = "auto(1:100, 2:0)", ["fader-curve"] = "nectar" });
        Assert.Equal(6514, nectar[1234]);    // knob 9229: 26684
        Assert.Equal(4031, nectar[4000]);    // knob 7500: 16515
        Assert.Equal(583, nectar[12345]);    // knob 2285: 2391
        // a take that starts at bar 2 reads the fader from bar 2 of the song
        Assert.Equal(0, (await RunAsync(type, new() { ["fader"] = "auto(1:100, 2:0)" }, firstBar: 2, bars: 1))[0]);
    }

    [Fact]
    public async Task A_moving_fader_on_a_bus_rides_on_its_gain()
    {
        // -6 dB (16423) times knob 7500 linear (24576): 12317, then 8000 * 12317 / 32768 = 3007.1
        Assert.Equal(3007, (await RunAsync("bus", new() { ["gain"] = "-6", ["fader"] = "auto(1:100, 2:0)" }))[4000]);
    }

    [Theory]
    [InlineData("bus", "fader", "100 %")]
    [InlineData("bus", "fader", "100")]
    [InlineData("bus", "fader-curve", "nectar")]
    [InlineData("bus", "fader-curve", "linear")]
    [InlineData("mixer", "fader", "100 %")]
    [InlineData("mixer", "fader-curve", "nectar")]
    public async Task Writing_the_default_is_the_same_as_leaving_it_out(string type, string name, string value)
    {
        Dictionary<string, string> plain = type == "bus" ? new() { ["gain"] = "-3" } : [];
        Assert.Equal(await MixAsync(type, plain), await MixAsync(type, new(plain) { [name] = value }));
        Assert.Equal(await MixAsync(type, plain, 2), await MixAsync(type, new(plain) { [name] = value }, 2));
    }

    [Fact]
    public async Task A_muted_bus_stays_silent_whatever_the_fader()
    {
        Assert.All(await RunAsync("bus", new() { ["mute"] = "on", ["fader"] = "auto(1:0, 2:100)" }), v => Assert.Equal(0, v));
    }

    [Theory]
    [InlineData("bus")]
    [InlineData("mixer")]
    public async Task Under_float_takes_the_fader_gives_the_float_samples_worked_out_by_hand(string type)
    {
        float[] still = await FloatAsync(type, new() { ["fader"] = "42.19 %", ["fader-curve"] = "nectar" });
        Assert.Equal((float)(8000 / 32768.0 * 5735 / 32768), still[100]);   // folded into the gain, as the 16-bit mix
        float[] moving = await FloatAsync(type, new() { ["fader"] = "auto(1:100, 2:0)" });
        Assert.Equal((float)(8000 / 32768.0 * 24576 / 32768), moving[4000]);   // knob 7500 at sample 4000
        Assert.Equal((float)(8000 / 32768.0 * 30242 / 32768), moving[1234]);
    }

    [Fact]
    public async Task A_fade_on_the_fader_is_refused()
    {
        Ample.Core.Abstractions.AmpleException refused = await Assert.ThrowsAsync<Ample.Core.Abstractions.AmpleException>(() => RunAsync("bus", new() { ["fader"] = "fadeout(1, 2)" }));
        Assert.Equal("AMP5371", refused.DiagnosticCode);
    }

    [Theory]
    [InlineData("75 %", "linear", 24576)]
    [InlineData(null, "nectar", 32768)]
    [InlineData("42.19 %", "nectar", 5735)]
    [InlineData("auto(1:100, 2:0)", "linear", null)]
    [InlineData("fadein(1, 2)", "linear", null)]
    [InlineData("50 + 50 * wobble.level", "linear", null)]
    public void The_paths_that_play_a_fixed_fader_only_read_it_from_one_rule(string? text, string curve, int? expected)
    {
        Assert.Equal(expected, MixFader.Fixed(text, curve));
    }
}
