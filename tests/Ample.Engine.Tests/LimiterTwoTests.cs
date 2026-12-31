using Ample.Audio.Engine;
using Ample.Core.Abstractions;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>The limiter 2.0 (plan instrument-depth M13): the ceiling holds in every setting, gain in, true-peak, key, mix and the reduction output.</summary>
public sealed class LimiterTwoTests
{
    private const int Rate = 8000;

    private static string Song(string body) =>
        "composition \"x\" { ample 1  tempo 120  master-seed 7 }\n\nlimiter l {\n" + body + "}\n\nmaster out {\n  from l.audio -> audio\n}\n";

    private static async Task<IReadOnlyList<RenderOutput>> RenderAll(string body, short[] left, short[]? right = null, short[]? key = null, string type = "limiter")
    {
        right ??= left;
        if (body.StartsWith("#plain", StringComparison.Ordinal)) body = body[6..];
        else if (!body.Contains('{', StringComparison.Ordinal)) body += "  input { gain 0 dB }\n";
        using IDisposable gate = SyntaxGate.Use(SyntaxGate.Implemented);
        BlockNode block = Parser.Parse(Song(body), EngineRig.Spec).Blocks.Single(b => b.Name == "l");
        Dictionary<string, byte[]> inputs = new() { ["in"] = StereoWav.Encode(new StereoBuffer(left, right), Rate) };
        if (key is not null) inputs["key"] = StereoWav.Encode(new StereoBuffer(key, key), Rate);
        RenderRequest request = new(block, EngineRig.Spec.Templates[type], Rate, left.Length, 1, 1, new HashSet<int> { 1 }, inputs, 1, Path.GetTempPath());
        return await BuiltInRenderers.All.First(r => r.BlockType == type).RenderAsync(request, CancellationToken.None);
    }

    private static async Task<StereoBuffer> Render(string body, short[] left, short[]? right = null, short[]? key = null) =>
        StereoWav.Decode((await RenderAll(body, left, right, key)).Single(o => o.Role == "out").Data).Buffer;

    private static short[] Dc(int value, int frames = 4000) => [.. Enumerable.Repeat((short)value, frames)];

    private static short[] Noise(int seed, int amplitude, int frames = 6000)
    {
        short[] x = new short[frames];
        uint state = (uint)seed;
        for (int i = 0; i < frames; i++)
        {
            state = (state * 1664525u) + 1013904223u;
            double burst = 0.25 + (0.75 * ((i / 700) % 2));
            x[i] = (short)Math.Clamp(((int)(state >> 16) - 32768) * amplitude / 32768 * burst, short.MinValue, short.MaxValue);
        }

        return x;
    }

    private static double Peak(short[] x) => x.Max(v => Math.Abs((double)v));

    private static double Ceiling(double db) => Math.Floor(32767 * Math.Pow(10, db / 20));

    private static void Near(double expected, double actual, double tolerance = 2) =>
        Assert.True(Math.Abs(expected - actual) <= tolerance, $"expected {expected:0.##}, got {actual:0.##}");

    public static TheoryData<string> Settings => new()
    {
        "  ceiling -6 dB\n  lookahead 5 ms\n  input { gain 18 dB }\n",
        "  ceiling -3 dB\n  lookahead 0 ms\n  input { gain 12 dB }\n  time { attack 0 ms }\n",
        "  ceiling -12 dB\n  lookahead 20 ms\n  release 1 ms\n  input { gain 24 dB }\n  time { attack 20 ms  curve linear }\n",
        "  ceiling -6 dB\n  input { gain 10 dB }\n  curve { knee 12 dB }\n  time { hold 30 ms  curve fast  auto-release on }\n",
        "  ceiling -9 dB\n  input { gain 30 dB }\n  detector { link 0 % }\n  time { curve slow }\n",
        "  ceiling -6 dB\n  input { gain 14 dB }\n  detector { true-peak on  oversample 8 }\n  clip { amount 60 %  shape sine }\n",
        "  ceiling -6 dB\n  input { gain 14 dB }\n  detector { link 50 % }\n  clip { amount 100 % }\n  key { low-cut 200 Hz  high-cut 3000 Hz }\n",
    };

    [Theory]
    [MemberData(nameof(Settings))]
    public async Task The_ceiling_holds_in_every_setting(string body)
    {
        double ceiling = Ceiling(double.Parse(body.Split("ceiling ")[1].Split(' ')[0], System.Globalization.CultureInfo.InvariantCulture));
        StereoBuffer take = await Render(body, Noise(3, 30000), Noise(9, 26000));
        Assert.True(Peak(take.Left) <= ceiling + 1 && Peak(take.Right) <= ceiling + 1, $"peak {Peak(take.Left)} {Peak(take.Right)} over ceiling {ceiling}");
        Assert.True(Peak(take.Left) > ceiling * 0.5, "the limiter does not mute the sound");
    }

    [Fact]
    public async Task Gain_in_raises_a_quiet_sound_and_the_ceiling_stays()
    {
        StereoBuffer quiet = await Render("  ceiling 0 dB\n  input { gain 12 dB }\n", Dc(2000));
        Near(2000 * Math.Pow(10, 12 / 20.0), quiet.Left[3000], 3);
        StereoBuffer loud = await Render("  ceiling -6 dB\n  input { gain 12 dB }\n  time { attack 0 ms }\n", Dc(8000));
        Near(Ceiling(-6), loud.Left[3999], 4);
    }

    [Fact]
    public async Task Auto_gain_takes_the_gain_in_off_again_where_nothing_is_limited()
    {
        StereoBuffer take = await Render("  ceiling 0 dB\n  input { gain 12 dB }\n  output { auto-gain on }\n", Dc(2000));
        Near(2000, take.Left[3000], 3);
    }

    [Fact]
    public async Task True_peak_holds_the_ceiling_between_the_samples()
    {
        // a sine at a quarter of the sample rate with its peaks between the samples: every sample is 0.7071 of the true peak
        short[] sine = new short[6000];
        for (int i = 0; i < sine.Length; i++) sine[i] = (short)Math.Round(30000 * Math.Sin((Math.PI / 2 * i) + (Math.PI / 4)));
        double ceiling = Ceiling(-6);
        StereoBuffer plain = await Render("  ceiling -6 dB\n  lookahead 5 ms\n  detector { true-peak off }\n", sine);
        StereoBuffer exact = await Render("  ceiling -6 dB\n  lookahead 5 ms\n  detector { true-peak on  oversample 4 }\n", sine);
        double Between(StereoBuffer b) => TruePeak.Levels([.. b.Left.Skip(1000).Select(v => (double)v)], 8, TruePeak.LongTaps).Max();
        Assert.True(Peak(plain.Left.Skip(1000).ToArray()) <= ceiling + 1);
        Assert.True(Between(plain) > ceiling * 1.3, $"without true-peak the sound goes over between the samples: {Between(plain)}");
        Assert.True(Between(exact) <= ceiling * 1.02, $"with true-peak it stays within 0.1 dB: {Between(exact)} against {ceiling}");
    }

    [Fact]
    public void The_true_peak_of_a_known_wave_is_found()
    {
        double[] sine = new double[200];
        for (int i = 0; i < sine.Length; i++) sine[i] = 10000 * Math.Sin((Math.PI / 2 * i) + (Math.PI / 4));
        foreach (int factor in new[] { 2, 4, 8 })
        {
            double[] level = TruePeak.Levels(sine, factor, TruePeak.LongTaps);
            Assert.True(level.Skip(20).Take(150).Max() > 9900 && level.Skip(20).Take(150).Max() < 10100, $"factor {factor}: {level.Skip(20).Take(150).Max()}");
            Assert.True(level.Skip(20).Take(150).All(v => v >= 0));
        }

        Assert.Throws<ArgumentOutOfRangeException>(() => TruePeak.Levels(sine, 3, TruePeak.LongTaps));
    }

    [Fact]
    public async Task A_soft_clip_rounds_the_peaks_before_the_limiter()
    {
        short[] input = Noise(5, 32000);
        StereoBuffer hard = await Render("  ceiling -6 dB\n  clip { amount 0 % }\n", input);
        StereoBuffer soft = await Render("  ceiling -6 dB\n  clip { amount 100 %  shape tanh }\n", input);
        Assert.NotEqual(hard.Left, soft.Left);
        Assert.True(Peak(soft.Left) <= Ceiling(-6) + 1);
    }

    [Fact]
    public async Task A_key_input_drives_the_limiter_and_without_one_the_sound_does()
    {
        short[] quiet = Dc(4000), loud = Dc(30000);
        StereoBuffer keyed = await Render("  ceiling -12 dB\n  input { gain 0 dB }\n", quiet, quiet, loud);
        Assert.True(keyed.Left[3000] < 4000 * 0.3, $"the loud key turns the quiet sound down: {keyed.Left[3000]}");
        StereoBuffer own = await Render("  ceiling -12 dB\n  input { gain 0 dB }\n", quiet);
        Near(4000, own.Left[3000], 2);
    }

    [Fact]
    public async Task Mix_zero_is_the_sound_itself()
    {
        short[] input = Noise(7, 30000);
        StereoBuffer take = await Render("  ceiling -20 dB\n  output { mix 0 % }\n", input);
        Assert.Equal(input, take.Left);
    }

    [Fact]
    public async Task The_reduction_output_says_how_far_the_sound_is_down()
    {
        IReadOnlyList<RenderOutput> outputs = await RenderAll("  ceiling -6 dB\n  lookahead 5 ms\n  release 100 ms\n  time { attack 5 ms }\n", Dc(32000, 8000));
        RenderOutput reduction = outputs.Single(o => o.Role == "reduction");
        ControlCurve curve = ControlCurve.Decode(reduction.Data);
        int last = curve.Values[^200];
        Near(20 * Math.Log10(32000 / Ceiling(-6)) * 1000, last, 120);
        IReadOnlyList<RenderOutput> off = await RenderAll("  enabled off\n  input { gain 0 dB }\n", Dc(32000, 4000));
        Assert.All(ControlCurve.Decode(off.Single(o => o.Role == "reduction").Data).Values, v => Assert.Equal(0, v));
    }

    [Fact]
    public async Task Without_sections_the_old_ranges_hold()
    {
        await Assert.ThrowsAsync<AmpleException>(async () => await RenderAll("#plain  lookahead 0 ms\n", Dc(100)));
        await Assert.ThrowsAsync<AmpleException>(async () => await RenderAll("#plain  release 2000 ms\n", Dc(100)));
        await RenderAll("  lookahead 30 ms\n  release 2000 ms\n  input { gain 0 dB }\n", Dc(100));
    }

    [Theory]
    [InlineData("3 dB")]
    [InlineData("-30 dB")]
    public async Task A_ceiling_outside_minus_24_to_0_dB_is_refused_with_sections(string ceiling)
    {
        const string Rest = "\n  input { gain 0 dB }\n";
        AmpleException refused = await Assert.ThrowsAsync<AmpleException>(async () => await RenderAll("  ceiling " + ceiling + Rest, Dc(100)));
        Assert.Equal("AMP5351", refused.DiagnosticCode);
        await RenderAll("  ceiling -24 dB" + Rest, Dc(100));
        await RenderAll("  ceiling 0 dB" + Rest, Dc(100));
    }
}
