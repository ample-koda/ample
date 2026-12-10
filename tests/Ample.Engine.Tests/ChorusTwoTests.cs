using Ample.Audio.Engine;
using Ample.Core.Abstractions;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>The chorus 2.0 (plan instrument-depth M13): the places and levels of the copies as exact numbers.</summary>
public sealed class ChorusTwoTests
{
    private const int Rate = 8000;
    private const int Frames = 2 * Rate;
    private const string Nl = "\n";

    private static string Song(string body) =>
        "composition \"x\" { ample 1  tempo 120  master-seed 7 }\n\nchorus c {\n" + body + "}\n\nmaster out {\n  from c.audio -> audio\n}\n";

    private static async Task<StereoBuffer> Render(string body)
    {
        short[] left = new short[Frames], right = new short[Frames];
        left[0] = 10000;
        right[0] = 10000;
        using IDisposable gate = SyntaxGate.Use(SyntaxGate.Implemented);
        BlockNode block = Parser.Parse(Song(body), EngineRig.Spec).Blocks.Single(b => b.Name == "c");
        Dictionary<string, byte[]> inputs = new() { ["in"] = StereoWav.Encode(new StereoBuffer(left, right), Rate) };
        RenderRequest request = new(block, EngineRig.Spec.Templates["chorus"], Rate, Frames, 1, 1, new HashSet<int> { 1 }, inputs, 1, Path.GetTempPath());
        byte[] audio = (await BuiltInRenderers.All.First(r => r.BlockType == "chorus").RenderAsync(request, CancellationToken.None)).Single(o => o.Role == "out").Data;
        return StereoWav.Decode(audio).Buffer;
    }

    private static short[] At(params (int Frame, int Value)[] hits)
    {
        short[] take = new short[Frames];
        foreach ((int frame, int value) in hits) take[frame] = (short)value;
        return take;
    }

    private const string Wet = "  depth 0 ms\n  mix 100 %\n";

    [Fact]
    public async Task One_copy_with_no_depth_is_a_plain_delay_and_dry_is_its_own_level()
    {
        StereoBuffer take = await Render(Wet + "  voices { delay 10 ms  dry 0 % }" + Nl);
        Assert.Equal(At((80, 10000)), take.Left);
        Assert.Equal(At((80, 10000)), take.Right);
        StereoBuffer half = await Render(Wet + "  voices { delay 10 ms  dry 50 % }" + Nl);
        Assert.Equal(At((0, 5000), (80, 10000)), half.Left);
    }

    [Fact]
    public async Task Feedback_sends_the_copy_round_again_and_a_negative_feedback_flips_it()
    {
        StereoBuffer take = await Render(Wet + "  voices { delay 10 ms  dry 0 % }" + Nl + "  feedback { amount 50 % }" + Nl);
        Assert.Equal(At((80, 10000), (160, 5000), (240, 2500), (320, 1250), (400, 625)), take.Left[..401].Concat(new short[Frames - 401]).ToArray());
        StereoBuffer flipped = await Render(Wet + "  voices { delay 10 ms  dry 0 % }" + Nl + "  feedback { amount -50 % }" + Nl);
        Assert.Equal(-5000, flipped.Left[160]);
        Assert.Equal(2500, flipped.Left[240]);
    }

    [Fact]
    public async Task Copies_move_around_the_delay_and_spread_puts_them_on_the_sides()
    {
        // a square movement of 1 s: the first copy is 2 ms late, the second (half a cycle on) 2 ms early
        string body = "  depth 2 ms\n  mix 100 %\n  voices { count 2  delay 10 ms  dry 0 % }\n  lfo { rate 1 Hz  shape square }\n";
        StereoBuffer together = await Render(body + "  stereo { spread 0 %  phase 0 deg }" + Nl);
        Assert.Equal(At((64, 5000), (96, 5000)), together.Left);
        Assert.Equal(together.Left, together.Right);
        StereoBuffer apart = await Render(body + "  stereo { spread 100 %  phase 0 deg }" + Nl);
        Assert.Equal(At((96, 10000)), apart.Left);
        Assert.Equal(At((64, 10000)), apart.Right);
    }

    [Fact]
    public async Task A_speed_in_hz_a_note_value_and_the_period_are_the_same_movement()
    {
        string body = "  depth 3 ms\n  mix 100 %\n  voices { count 3 }\n";
        StereoBuffer period = await Render(body.Replace("mix 100 %", "period 500 ms\n  mix 100 %", StringComparison.Ordinal) + "  lfo { shape sine }" + Nl);
        StereoBuffer hz = await Render(body + "  lfo { rate 2 Hz  shape sine }" + Nl);
        StereoBuffer synced = await Render(body + "  lfo { rate 1/4  shape sine }" + Nl);
        Assert.Equal(period.Left, hz.Left);
        Assert.Equal(hz.Left, synced.Left);
        Assert.Equal(hz.Right, synced.Right);
        Assert.NotEqual(hz.Left, (await Render(body + "  lfo { rate 3 Hz  shape sine }" + Nl)).Left);
    }

    [Fact]
    public async Task Every_shape_gives_its_own_movement_and_the_random_one_is_the_same_every_time()
    {
        string body = "  depth 3 ms\n  mix 100 %\n  voices { count 2 }\n";
        List<short[]> takes = [];
        foreach (string shape in new[] { "triangle", "sine", "saw", "square", "random" })
        {
            takes.Add((await Render(body + $"  lfo {{ rate 5 Hz  shape {shape} }}" + Nl)).Left);
        }

        Assert.Equal(5, takes.Select(t => string.Join(',', t)).Distinct().Count());
        Assert.Equal(takes[4], (await Render(body + "  lfo { rate 5 Hz  shape random }" + Nl)).Left);
    }

    [Fact]
    public async Task Cuts_take_the_lows_or_the_highs_out_of_the_copies()
    {
        StereoBuffer low = await Render(Wet + "  voices { delay 10 ms  dry 0 % }" + Nl + "  tone { low-cut 400 Hz }" + Nl);
        StereoBuffer high = await Render(Wet + "  voices { delay 10 ms  dry 0 % }" + Nl + "  tone { high-cut 400 Hz }" + Nl);
        Assert.True(low.Left[80] is > 7000 and < 8000 && low.Left[81] < 0, $"{low.Left[80]} {low.Left[81]}");
        Assert.True(high.Left[80] < 5000 && high.Left[81] > 0, $"{high.Left[80]} {high.Left[81]}");
    }

    [Fact]
    public async Task Without_sections_a_depth_above_the_old_range_is_refused_and_a_speed_outside_the_range_too()
    {
        using IDisposable gate = SyntaxGate.Use(SyntaxGate.Implemented);
        BlockNode block = Parser.Parse(Song("  depth 20 ms\n"), EngineRig.Spec).Blocks.Single(b => b.Name == "c");
        Dictionary<string, byte[]> inputs = new() { ["in"] = StereoWav.Encode(new StereoBuffer(new short[100], new short[100]), Rate) };
        RenderRequest request = new(block, EngineRig.Spec.Templates["chorus"], Rate, 100, 1, 1, new HashSet<int> { 1 }, inputs, 1, Path.GetTempPath());
        await Assert.ThrowsAsync<AmpleException>(async () => await BuiltInRenderers.All.First(r => r.BlockType == "chorus").RenderAsync(request, CancellationToken.None));
        await Assert.ThrowsAsync<AmpleException>(() => Render("  lfo { rate 40 Hz }" + Nl));
        await Assert.ThrowsAsync<AmpleException>(() => Render("  voices { count 2.5 }" + Nl));
    }

    private static async Task<StereoBuffer> RenderSignal(string body)
    {
        short[] left = new short[Frames], right = new short[Frames];
        for (int i = 0; i < Frames; i++)
        {
            left[i] = (short)(6000 * Math.Sin(i * 0.05) + (3000 * Math.Sin(i * 0.31)));
            right[i] = (short)(5000 * Math.Sin((i * 0.07) + 1));
        }

        using IDisposable gate = SyntaxGate.Use(SyntaxGate.Implemented);
        BlockNode block = Parser.Parse(Song(body), EngineRig.Spec).Blocks.Single(b => b.Name == "c");
        Dictionary<string, byte[]> inputs = new() { ["in"] = StereoWav.Encode(new StereoBuffer(left, right), Rate) };
        RenderRequest request = new(block, EngineRig.Spec.Templates["chorus"], Rate, Frames, 1, 1, new HashSet<int> { 1 }, inputs, 1, Path.GetTempPath());
        byte[] audio = (await BuiltInRenderers.All.First(r => r.BlockType == "chorus").RenderAsync(request, CancellationToken.None)).Single(o => o.Role == "out").Data;
        return StereoWav.Decode(audio).Buffer;
    }

    [Fact]
    public async Task A_chorus_with_only_defaults_in_its_sections_sounds_like_the_1x_chorus_at_the_same_mix()
    {
        foreach (string mix in new[] { "30 %", "50 %", "100 %" })
        {
            string options = "  depth 5 ms" + Nl + "  period 1500 ms" + Nl + "  mix " + mix + Nl;
            StereoBuffer old = await RenderSignal(options);
            StereoBuffer two = await RenderSignal(options + "  voices { count 1 }" + Nl);
            double error = 0, power = 0;
            for (int i = 0; i < Frames; i++)
            {
                error += Math.Pow(old.Left[i] - two.Left[i], 2) + Math.Pow(old.Right[i] - two.Right[i], 2);
                power += Math.Pow(old.Left[i], 2) + Math.Pow(old.Right[i], 2);
            }

            double db = 10 * Math.Log10(error / power);
            Assert.True(db < -60, $"mix {mix}: the 2.0 defaults differ from 1.x by {db:0.0} dB");
        }
    }

    [Fact]
    public async Task A_value_outside_the_range_is_refused_with_sections_too()
    {
        await Assert.ThrowsAsync<AmpleException>(() => Render("  depth 31 ms" + Nl + "  voices { count 2 }" + Nl));
    }
}
