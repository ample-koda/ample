using Ample.Audio.Engine;
using Ample.Core.Abstractions;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>The compressor 2.0 (plan instrument-depth M13): gains of steady levels as numbers, and the order of the effects of the options.</summary>
public sealed class CompressorTwoTests
{
    private const int Rate = 8000;
    private const string Nl = "\n";

    private static string Song(string body) =>
        "composition \"x\" { ample 1  tempo 120  master-seed 7 }\n\ncompressor c {\n" + body + "}\n\nmaster out {\n  from c.audio -> audio\n}\n";

    private static async Task<StereoBuffer> Render(string body, short[] left, short[]? right = null, short[]? key = null)
    {
        right ??= left;
        if (!body.Contains("curve {", StringComparison.Ordinal)) body += "  curve { type clean }\n";
        using IDisposable gate = SyntaxGate.Use(SyntaxGate.Implemented);
        BlockNode block = Parser.Parse(Song(body), EngineRig.Spec).Blocks.Single(b => b.Name == "c");
        Dictionary<string, byte[]> inputs = new() { ["in"] = StereoWav.Encode(new StereoBuffer(left, right), Rate) };
        if (key is not null) inputs["key"] = StereoWav.Encode(new StereoBuffer(key, key), Rate);
        RenderRequest request = new(block, EngineRig.Spec.Templates["compressor"], Rate, left.Length, 1, 1, new HashSet<int> { 1 }, inputs, 1, Path.GetTempPath());
        byte[] audio = (await BuiltInRenderers.All.First(r => r.BlockType == "compressor").RenderAsync(request, CancellationToken.None)).Single(o => o.Role == "out").Data;
        return StereoWav.Decode(audio).Buffer;
    }

    private static async Task RenderOld(string body)
    {
        using IDisposable gate = SyntaxGate.Use(SyntaxGate.Implemented);
        BlockNode block = Parser.Parse(Song(body), EngineRig.Spec).Blocks.Single(b => b.Name == "c");
        Dictionary<string, byte[]> inputs = new() { ["in"] = StereoWav.Encode(new StereoBuffer(Dc(100), Dc(100)), Rate) };
        RenderRequest request = new(block, EngineRig.Spec.Templates["compressor"], Rate, 100, 1, 1, new HashSet<int> { 1 }, inputs, 1, Path.GetTempPath());
        await BuiltInRenderers.All.First(r => r.BlockType == "compressor").RenderAsync(request, CancellationToken.None);
    }

    private static short[] Dc(int value, int frames = 4000) => [.. Enumerable.Repeat((short)value, frames)];

    private static double Db(double v) => 20 * Math.Log10(Math.Abs(v) / 32768.0);

    private static double Lin(double db) => Math.Pow(10, db / 20);

    private static void Near(double expected, double actual, double tolerance = 2) =>
        Assert.True(Math.Abs(expected - actual) <= tolerance, $"expected {expected:0.##}, got {actual:0.##}");

    private const string Plain = "  threshold -18 dB\n  ratio 4\n  attack 0 ms\n  release 100 ms\n";

    [Fact]
    public async Task A_hard_curve_turns_a_steady_level_down_by_the_ratio()
    {
        StereoBuffer take = await Render(Plain + "  curve { type clean }\n", Dc(16384));
        double level = Db(16384), over = level + 18;
        Near(16384 * Lin((-18 + (over / 4)) - level), take.Left[3999]);
        Near(take.Left[3999], take.Right[3999]);
    }

    [Fact]
    public async Task A_knee_rounds_the_curve_around_the_threshold()
    {
        double level = Db(16384);
        string body = $"  threshold {level.ToString("0.####", System.Globalization.CultureInfo.InvariantCulture)} dB\n  ratio 4\n  attack 0 ms\n  release 100 ms\n";
        StereoBuffer sharp = await Render(body + "  curve { knee 0 dB }\n", Dc(16384));
        StereoBuffer soft = await Render(body + "  curve { knee 12 dB }\n", Dc(16384));
        Near(16384, sharp.Left[3999], 3);
        Near(16384 * Lin((0.25 - 1) * 12 / 8), soft.Left[3999], 3);
        StereoBuffer smooth = await Render(body + "  curve { type smooth }\n", Dc(16384));
        Near(16384 * Lin((0.25 - 1) * 6 / 8), smooth.Left[3999], 3);
        StereoBuffer ofType = await Render(body + "  curve { type soft  knee type }\n", Dc(16384));
        Near(16384 * Lin((0.25 - 1) * 15 / 8), ofType.Left[3999], 3);
    }

    [Fact]
    public async Task The_vintage_reduction_levels_off_far_above_the_threshold()
    {
        string body = "  threshold -40 dB\n  ratio 20\n  attack 0 ms\n  release 100 ms\n";
        StereoBuffer clean = await Render(body, Dc(32000));
        StereoBuffer vintage = await Render(body + "  curve { type vintage  knee 0 dB }\n", Dc(32000));
        double reduction = -((-40 + ((Db(32000) + 40) / 20)) - Db(32000));
        Near(32000 * Lin(-reduction), clean.Left[3999], 3);
        Near(32000 * Lin(-24 * (1 - Math.Exp(-reduction / 24))), vintage.Left[3999], 3);
        Assert.True(vintage.Left[3999] > clean.Left[3999] * 2);
    }

    [Fact]
    public async Task A_range_limits_the_reduction_and_a_ratio_below_one_raises()
    {
        StereoBuffer ranged = await Render(Plain + "  curve { range 3 dB }\n", Dc(16384));
        Near(16384 * Lin(-3), ranged.Left[3999]);
        StereoBuffer raised = await Render("  threshold -18 dB\n  ratio 0.5\n  attack 0 ms\n  release 100 ms\n", Dc(8192));
        double over = Db(8192) + 18;
        Near(8192 * Lin((over / 0.5) - over), raised.Left[3999], 3);
    }

    [Fact]
    public async Task Auto_gain_adds_what_a_full_scale_peak_loses_and_mix_blends_the_dry_sound()
    {
        StereoBuffer plain = await Render(Plain, Dc(16384));
        StereoBuffer auto = await Render(Plain + "  output { auto-gain on }\n", Dc(16384));
        Near(plain.Left[3999] * Lin(18 * 0.75), auto.Left[3999], 3);
        StereoBuffer half = await Render(Plain + "  output { mix 50 % }\n", Dc(16384));
        Near((16384 + plain.Left[3999]) / 2.0, half.Left[3999]);
        StereoBuffer dry = await Render(Plain + "  output { mix 0 }\n", Dc(16384));
        Assert.Equal(Dc(16384), dry.Left);
    }

    [Fact]
    public async Task Link_decides_how_far_the_quiet_channel_follows_the_loud_one()
    {
        short[] loud = Dc(16384), quiet = Dc(1000);
        StereoBuffer linked = await Render(Plain + "  detector { link 100 % }\n", loud, quiet);
        StereoBuffer apart = await Render(Plain + "  detector { link 0 % }\n", loud, quiet);
        Near(linked.Left[3999] / 16384.0, linked.Right[3999] / 1000.0, 0.01);
        Assert.True(linked.Right[3999] < 600);
        Near(1000, apart.Right[3999], 1);
        Near(linked.Left[3999], apart.Left[3999]);
    }

    [Fact]
    public async Task Mid_side_compresses_the_middle_and_the_side_apart()
    {
        // left only: the middle and the side are each 8192 (-12 dB), so each is reduced at its own level
        short[] left = Dc(16384), none = Dc(0);
        StereoBuffer take = await Render(Plain + "  detector { stereo mid-side  link 0 % }\n", left, none);
        double level = Db(8192), gain = Lin((-18 + ((level + 18) / 4)) - level);
        Near(2 * 8192 * gain, take.Left[3999], 3);
        Near(0, take.Right[3999], 2);
    }

    [Fact]
    public async Task Rms_reads_a_short_peak_lower_than_peak_does()
    {
        short[] pulses = new short[8000];
        for (int i = 0; i < pulses.Length; i += 100) pulses[i] = 30000;
        string body = "  threshold -30 dB\n  ratio 10\n  attack 0 ms\n  release 1 ms\n";
        StereoBuffer peak = await Render(body, pulses);
        StereoBuffer rms = await Render(body + "  detector { mode rms  window 20 ms }\n", pulses);
        Assert.True(Math.Abs(rms.Left[7900]) > Math.Abs(peak.Left[7900]) * 3, $"{rms.Left[7900]} {peak.Left[7900]}");
    }

    [Fact]
    public async Task Look_ahead_turns_the_gain_down_before_the_peak()
    {
        short[] steps = new short[4000];
        for (int i = 0; i < steps.Length; i++) steps[i] = (short)(i < 2000 ? 1000 : 20000);
        string body = "  threshold -10 dB\n  ratio 10\n  attack 0 ms\n  release 10 ms\n";
        StereoBuffer without = await Render(body, steps);
        StereoBuffer with = await Render(body + "  detector { lookahead 10 ms }\n", steps);
        Assert.Equal(1000, without.Left[1950]);
        Near(1000 * 20000 * 0 / 1 + with.Left[1950], with.Left[1950]);
        Assert.True(with.Left[1950] < 1000, "the gain is down 50 frames before the step");
        Assert.Equal(1000, with.Left[1900]);
    }

    [Fact]
    public async Task Hold_keeps_the_gain_down_and_auto_release_lets_a_short_peak_go_sooner()
    {
        short[] burst = new short[4000];
        for (int i = 0; i < burst.Length; i++) burst[i] = (short)(i < 400 ? 20000 : 1000);
        string body = "  threshold -20 dB\n  ratio 10\n  attack 0 ms\n  release 100 ms\n";
        StereoBuffer plain = await Render(body, burst);
        StereoBuffer held = await Render(body + "  time { hold 200 ms }\n", burst);
        StereoBuffer auto = await Render(body + "  time { auto-release on }\n", burst);
        Assert.True(held.Left[1500] < plain.Left[1500] - 20, $"{held.Left[1500]} {plain.Left[1500]}");
        Assert.True(auto.Left[1000] > plain.Left[1000], $"{auto.Left[1000]} {plain.Left[1000]}");
    }

    [Fact]
    public async Task A_key_filter_and_listen_work_on_the_sound_the_detector_hears()
    {
        StereoBuffer listened = await Render(Plain + "  key { low-cut 1000 Hz  listen on }\n", Dc(16384));
        Assert.True(Math.Abs(listened.Left[3999]) < 5, $"{listened.Left[3999]}");
        StereoBuffer both = await Render(Plain + "  key { listen on }\n", Dc(16384));
        Near(16384, both.Left[3999], 1);
        // a loud bass in the key does not trigger the compressor when it is cut
        StereoBuffer bassKey = await Render(Plain + "  key { low-cut 1000 Hz }\n", Dc(16384), null, Dc(20000));
        Near(16384, bassKey.Left[3999], 40);
    }

    [Fact]
    public async Task Without_sections_a_value_of_the_new_range_is_refused()
    {
        await Assert.ThrowsAsync<AmpleException>(() => RenderOld("  ratio 0.5" + Nl));
        await Assert.ThrowsAsync<AmpleException>(() => RenderOld("  makeup 20 dB" + Nl));
        await Assert.ThrowsAsync<AmpleException>(() => RenderOld("  attack 0 ms" + Nl));
        await RenderOld("  ratio 20" + Nl + "  makeup 12 dB" + Nl);
    }

    [Fact]
    public async Task With_sections_a_value_outside_the_new_range_is_refused_too()
    {
        await Assert.ThrowsAsync<AmpleException>(() => RenderOld("  ratio 31" + Nl + "  curve { type clean }" + Nl));
        await Assert.ThrowsAsync<AmpleException>(() => RenderOld("  makeup 31 dB" + Nl + "  curve { type clean }" + Nl));
        await Assert.ThrowsAsync<AmpleException>(() => RenderOld("  release 5000 ms" + Nl + "  curve { type clean }" + Nl));
        await RenderOld("  ratio 25" + Nl + "  attack 0 ms" + Nl + "  makeup -3 dB" + Nl + "  curve { type clean }" + Nl);
    }

    private static async Task<(StereoBuffer Audio, ControlCurve Reduction)> RenderWithReduction(string body, short[] left)
    {
        if (!body.Contains("curve {", StringComparison.Ordinal)) body += "  curve { type clean }" + Nl;
        using IDisposable gate = SyntaxGate.Use(SyntaxGate.Implemented);
        BlockNode block = Parser.Parse(Song(body), EngineRig.Spec).Blocks.Single(b => b.Name == "c");
        Dictionary<string, byte[]> inputs = new() { ["in"] = StereoWav.Encode(new StereoBuffer(left, left), Rate) };
        RenderRequest request = new(block, EngineRig.Spec.Templates["compressor"], Rate, left.Length, 1, 1, new HashSet<int> { 1 }, inputs, 1, Path.GetTempPath());
        IReadOnlyList<RenderOutput> outputs = await BuiltInRenderers.All.First(r => r.BlockType == "compressor").RenderAsync(request, CancellationToken.None);
        return (StereoWav.Decode(outputs.Single(o => o.Role == "out").Data).Buffer, ControlCurve.Decode(outputs.Single(o => o.Role == "reduction").Data));
    }

    [Fact]
    public async Task The_reduction_output_is_the_reduction_that_was_applied()
    {
        // -6 dBFS against -18 dB with ratio 4: 12 dB over, turned down by 9 dB
        (StereoBuffer audio, ControlCurve reduction) = await RenderWithReduction("  threshold -18 dB" + Nl + "  ratio 4" + Nl + "  attack 0 ms" + Nl + "  release 100 ms" + Nl, Dc(16384));
        Assert.Equal("dB", reduction.Unit);
        Assert.Equal((4000 * ControlCurve.Rate / Rate) + 1, reduction.Values.Length);
        int last = reduction.Values.Length - 2;
        double applied = Db(16384) - Db(audio.Left[3999]);
        Assert.InRange(reduction.Values[last] / 1000.0, 8.9, 9.1);
        Assert.InRange(Math.Abs((reduction.Values[last] / 1000.0) - applied), 0, 0.01);

        // under the threshold nothing is turned down, and a ratio below 1 reports a negative value
        (_, ControlCurve quiet) = await RenderWithReduction("  threshold -18 dB" + Nl + "  ratio 4" + Nl, Dc(1000));
        Assert.All(quiet.Values, v => Assert.Equal(0, v));
        (_, ControlCurve up) = await RenderWithReduction("  threshold -18 dB" + Nl + "  ratio 0.5" + Nl + "  attack 0 ms" + Nl, Dc(16384));
        Assert.True(up.Values[up.Values.Length - 2] < -1000);
    }

    [Fact]
    public async Task The_reduction_output_is_zero_when_the_block_is_off()
    {
        (_, ControlCurve off) = await RenderWithReduction("  enabled off" + Nl + "  threshold -40 dB" + Nl, Dc(16384));
        Assert.Equal("dB", off.Unit);
        Assert.All(off.Values, v => Assert.Equal(0, v));
    }

    [Theory]
    [InlineData("clean", "", 4.0)]
    [InlineData("smooth", "", 4.0)]
    [InlineData("vintage", "", 8.0)]
    [InlineData("soft", "", 3.0)]
    [InlineData("clean", "range 3 dB", 6.0)]
    [InlineData("smooth", "knee 12 dB", 0.5)]
    public async Task The_transfer_curve_of_the_panels_is_the_level_the_engine_gives(string type, string extra, double ratio)
    {
        string body = "  threshold -18 dB" + Nl + "  ratio " + ratio.ToString(System.Globalization.CultureInfo.InvariantCulture) + Nl + "  attack 0 ms" + Nl + "  release 100 ms" + Nl
            + "  curve { type " + type + (extra.Length > 0 ? "  " + extra : string.Empty) + " }" + Nl;
        foreach (int level in ratio < 1 ? new[] { 2000, 4000, 5500, 8000 } : new[] { 2000, 8000, 16384, 30000 })
        {
            StereoBuffer audio = await Render(body, Dc(level, 16000));
            Ample.Audio.Voice.CompressorPatch patch = new(type, extra.StartsWith("knee", StringComparison.Ordinal) ? 12 : -1, extra.StartsWith("range", StringComparison.Ordinal) ? 3 : 0);
            double expected = CompressorTransfer.OutputDb(Db(level), -18, ratio, patch);
            Assert.InRange(Math.Abs(Db(audio.Left[15999]) - expected), 0, 0.05);
        }
    }

    [Theory]
    [InlineData(-10, 4, 0)]
    [InlineData(-1.5, 4, 3)]
    [InlineData(0, 4, 3)]
    [InlineData(1.4, 8, 3)]
    [InlineData(5, 2, 6)]
    [InlineData(7, 20, 24)]
    [InlineData(-11, 3, 24)]
    public void The_knee_of_the_1x_compressor_is_the_curve_of_2_0(double over, double ratio, double knee) =>
        Assert.Equal(-CompressorTwo.Curve(over, 0, ratio, knee, false, 0), AudioEffects.ReductionDb(over, ratio, knee));
}
