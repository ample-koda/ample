using Ample.Audio.Engine;
using Ample.Core.Abstractions;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>The gate 2.0 (plan instrument-depth M13): range, ratio, hysteresis, hold, look-ahead, key, mix and the reduction output.</summary>
public sealed class GateTwoTests
{
    private const int Rate = 8000;

    private static string Song(string body) =>
        "composition \"x\" { ample 1  tempo 120  master-seed 7 }\n\ngate g {\n" + body + "}\n\nmaster out {\n  from g.audio -> audio\n}\n";

    private static async Task<IReadOnlyList<RenderOutput>> RenderAll(string body, short[] left, short[]? right = null, short[]? key = null)
    {
        right ??= left;
        if (body.StartsWith("#plain", StringComparison.Ordinal)) body = body[6..];
        else if (!body.Contains('{', StringComparison.Ordinal)) body += "  curve { ratio 20 }\n";
        using IDisposable gate = SyntaxGate.Use(SyntaxGate.Implemented);
        BlockNode block = Parser.Parse(Song(body), EngineRig.Spec).Blocks.Single(b => b.Name == "g");
        Dictionary<string, byte[]> inputs = new() { ["in"] = StereoWav.Encode(new StereoBuffer(left, right), Rate) };
        if (key is not null) inputs["key"] = StereoWav.Encode(new StereoBuffer(key, key), Rate);
        RenderRequest request = new(block, EngineRig.Spec.Templates["gate"], Rate, left.Length, 1, 1, new HashSet<int> { 1 }, inputs, 1, Path.GetTempPath());
        return await BuiltInRenderers.All.First(r => r.BlockType == "gate").RenderAsync(request, CancellationToken.None);
    }

    private static async Task<short[]> Render(string body, short[] left, short[]? key = null) =>
        StereoWav.Decode((await RenderAll(body, left, null, key)).Single(o => o.Role == "out").Data).Buffer.Left;

    // a sine of 200 Hz: <loud> for the first 4000 frames, <quiet> for the next 4000, then <loud> again
    private static short[] Phrase(int loud, int quiet, int frames = 12000)
    {
        short[] x = new short[frames];
        for (int i = 0; i < frames; i++) x[i] = (short)Math.Round((i / 4000 == 1 ? quiet : loud) * Math.Sin(2 * Math.PI * 200 * i / Rate));
        return x;
    }

    private static double Peak(short[] x, int from, int to) => x.Skip(from).Take(to - from).Max(v => Math.Abs((double)v));

    private static void Near(double expected, double actual, double tolerance) =>
        Assert.True(Math.Abs(expected - actual) <= tolerance, $"expected {expected:0.##}, got {actual:0.##}");

    [Fact]
    public async Task A_closed_gate_is_silent_at_range_80_and_the_open_part_passes()
    {
        short[] take = await Render("  threshold -30 dB\n  attack 2 ms\n  hold 10 ms\n  release 20 ms\n  curve { range 80 dB }\n", Phrase(12000, 100));
        Assert.Equal(0, Peak(take, 4600, 7900));
        Near(12000, Peak(take, 1000, 3900), 40);
        Near(12000, Peak(take, 9000, 11900), 40);
    }

    [Fact]
    public async Task Range_is_how_far_the_closed_gate_turns_the_sound_down()
    {
        short[] take = await Render("  threshold -30 dB\n  attack 2 ms\n  hold 10 ms\n  release 20 ms\n  curve { range 12 dB }\n", Phrase(12000, 300));
        Near(300 * Math.Pow(10, -12 / 20.0), Peak(take, 5000, 7900), 8);
        short[] none = await Render("  threshold -30 dB\n  curve { range 0 dB }\n", Phrase(12000, 300));
        Near(300, Peak(none, 5000, 7900), 3);
    }

    [Fact]
    public async Task Ratio_sets_how_far_down_for_every_db_under_the_threshold()
    {
        // 1000 is 29.7 dB below full scale, threshold -20 dB: 9.7 dB under it; ratio 2 turns it down by 9.7 dB, ratio 1 not at all
        short[] two = await Render("  threshold -20 dB\n  curve { ratio 2  range 80 dB }\n", Phrase(12000, 1000));
        Near(1000 * Math.Pow(10, -9.7 / 20), Peak(two, 6000, 7900), 40);
        short[] one = await Render("  threshold -20 dB\n  curve { ratio 1 }\n", Phrase(12000, 1000));
        Near(1000, Peak(one, 6000, 7900), 3);
    }

    [Fact]
    public async Task Hysteresis_keeps_a_gate_open_that_a_hovering_sound_would_close()
    {
        // 5000 is 16.3 dB below full scale: under the threshold of -12 dB, over the close level of -22 dB
        short[] without = await Render("  threshold -12 dB\n  attack 2 ms\n  hold 0 ms\n  release 20 ms\n  curve { hysteresis 0 dB }\n", Phrase(12000, 5000));
        short[] with = await Render("  threshold -12 dB\n  attack 2 ms\n  hold 0 ms\n  release 20 ms\n  curve { hysteresis 10 dB }\n", Phrase(12000, 5000));
        Assert.Equal(0, Peak(without, 5000, 7900));
        Near(5000, Peak(with, 5000, 7900), 20);
    }

    [Fact]
    public async Task Hold_keeps_the_gate_open_after_the_sound_stops()
    {
        short[] none = await Render("  threshold -30 dB\n  attack 1 ms\n  hold 0 ms\n  release 1 ms\n  curve { range 80 dB }\n", Phrase(12000, 0));
        short[] held = await Render("  threshold -30 dB\n  attack 1 ms\n  hold 300 ms\n  release 1 ms\n  curve { range 80 dB }\n", Phrase(12000, 0));
        Assert.True(Peak(none, 5000, 5100) == 0);
        Assert.True(Peak(held, 4000, 6000) == 0, "the sound itself is silent");
        // a tail after the stop: the quiet part holds a click of 400 that only the held gate lets through
        short[] input = Phrase(12000, 0);
        for (int i = 5000; i < 5100; i++) input[i] = 400;
        Assert.True(Peak(await Render("  threshold -30 dB\n  attack 1 ms\n  hold 300 ms\n  release 1 ms\n  curve { range 80 dB }\n", input), 5000, 5100) > 300);
        Assert.True(Peak(await Render("  threshold -30 dB\n  attack 1 ms\n  hold 0 ms\n  release 1 ms\n  curve { range 80 dB }\n", input), 5000, 5100) < 100);
    }

    [Fact]
    public async Task The_look_ahead_opens_before_the_transient_and_closing_is_not_earlier()
    {
        short[] input = new short[8000];
        for (int i = 3000; i < 5000; i++) input[i] = (short)Math.Round(10000 * Math.Sin(2 * Math.PI * 200 * i / Rate));
        string slow = "  threshold -30 dB\n  attack 20 ms\n  hold 0 ms\n  release 5 ms\n  curve { range 80 dB }\n";
        short[] plain = await Render(slow + "  detector { lookahead 0 ms }\n", input);
        short[] ahead = await Render(slow + "  detector { lookahead 20 ms }\n", input);
        Assert.True(Peak(ahead, 3000, 3040) > Peak(plain, 3000, 3040) * 3, $"{Peak(ahead, 3000, 3040)} against {Peak(plain, 3000, 3040)}");
        Near(Peak(plain, 4800, 5000), Peak(ahead, 4800, 5000), 400);
        Assert.Equal(Peak(plain, 5300, 8000), Peak(ahead, 5300, 8000));
    }

    [Fact]
    public async Task A_key_input_opens_the_gate_and_the_key_filter_chooses_what_it_hears()
    {
        short[] quiet = Phrase(300, 300), loud = Phrase(12000, 12000);
        short[] keyed = await Render("  threshold -30 dB\n  attack 1 ms\n  release 5 ms\n  curve { range 80 dB }\n", quiet, loud);
        Near(300, Peak(keyed, 2000, 3900), 5);
        short[] own = await Render("  threshold -30 dB\n  attack 1 ms\n  release 5 ms\n  curve { range 80 dB }\n", quiet);
        Assert.Equal(0, Peak(own, 2000, 3900));
        // a 200 Hz sound with a low-cut of 3000 Hz does not open the gate; with a high-cut of 3000 Hz it does
        short[] low = await Render("  threshold -30 dB\n  attack 1 ms\n  release 5 ms\n  curve { range 80 dB }\n  key { low-cut 3000 Hz }\n", loud);
        short[] high = await Render("  threshold -30 dB\n  attack 1 ms\n  release 5 ms\n  curve { range 80 dB }\n  key { high-cut 3000 Hz }\n", loud);
        Assert.True(Peak(low, 2000, 3900) < 100, $"{Peak(low, 2000, 3900)}");
        Assert.True(Peak(high, 2000, 3900) > 11000);
    }

    [Fact]
    public async Task Mix_zero_is_the_sound_itself_and_listen_gives_the_key_sound()
    {
        short[] input = Phrase(12000, 100);
        Assert.Equal(input, await Render("  threshold -30 dB\n  output { mix 0 % }\n  curve { range 80 dB }\n", input));
        short[] half = await Render("  threshold -30 dB\n  output { mix 50 % }\n  release 20 ms\n  hold 10 ms\n  curve { range 80 dB }\n", input);
        Near(50, Peak(half, 6500, 7900), 3);
        short[] listen = await Render("  threshold -30 dB\n  key { listen on  high-cut 3000 Hz }\n", input);
        Near(12000, Peak(listen, 2000, 3900), 600);
    }

    [Fact]
    public async Task The_threshold_can_be_a_curve()
    {
        short[] input = Phrase(5000, 5000);
        short[] take = await Render("  threshold auto(1:-10, 2:-10)\n  attack 1 ms\n  hold 0 ms\n  release 5 ms\n  curve { range 80 dB }\n", input);
        Assert.Equal(0, Peak(take, 5000, 7900));
        short[] low = await Render("  threshold auto(1:-30, 2:-30)\n  attack 1 ms\n  hold 0 ms\n  release 5 ms\n  curve { range 80 dB }\n", input);
        Near(5000, Peak(low, 5000, 7900), 20);
    }

    [Fact]
    public async Task The_reduction_output_says_how_far_the_sound_is_down()
    {
        IReadOnlyList<RenderOutput> outputs = await RenderAll("  threshold -30 dB\n  attack 2 ms\n  release 10 ms\n  curve { range 24 dB }\n", Phrase(12000, 10));
        ControlCurve curve = ControlCurve.Decode(outputs.Single(o => o.Role == "reduction").Data);
        Assert.Equal(0, curve.Values[200]);
        Near(24000, curve.Values[700], 50);
        IReadOnlyList<RenderOutput> off = await RenderAll("  enabled off\n  curve { ratio 20 }\n", Phrase(12000, 10));
        Assert.All(ControlCurve.Decode(off.Single(o => o.Role == "reduction").Data).Values, v => Assert.Equal(0, v));
    }

    [Fact]
    public void The_transfer_function_is_the_expander_with_its_knee()
    {
        Assert.Equal(0, GateTwo.Reduction(-10, -30, 4, 0, 80));
        Near(30, GateTwo.Reduction(-40, -30, 4, 0, 80), 1e-9);
        Near(80, GateTwo.Reduction(-90, -30, 20, 0, 80), 1e-9);
        Near(12, GateTwo.Reduction(-90, -30, 20, 0, 12), 1e-9);
        Near(3, GateTwo.Reduction(-30, -30, 4, 8, 80), 1e-9);
        Assert.Equal(0, GateTwo.Reduction(-60, -30, 1, 0, 80));
        Assert.Equal(1, GateTwo.Gain(0));
        Assert.Equal(0, GateTwo.Gain(80));
    }

    [Fact]
    public async Task Without_sections_the_old_ranges_hold_and_a_curve_threshold_is_refused()
    {
        await Assert.ThrowsAsync<AmpleException>(async () => await RenderAll("#plain  attack 0 ms\n", Phrase(100, 100, 100)));
        await Assert.ThrowsAsync<AmpleException>(async () => await RenderAll("#plain  hold 2000 ms\n", Phrase(100, 100, 100)));
        await Assert.ThrowsAsync<AmpleException>(async () => await RenderAll("#plain  release 3000 ms\n", Phrase(100, 100, 100)));
        await RenderAll("#plain  threshold auto(1:-30, 2:-30)\n", Phrase(100, 100, 100));   // a curve on threshold is accepted without sections
        await RenderAll("  attack 0 ms\n  hold 2000 ms\n  release 3000 ms\n  curve { ratio 20 }\n", Phrase(100, 100, 100));
    }
}
