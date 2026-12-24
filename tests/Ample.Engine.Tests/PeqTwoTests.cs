using Ample.Audio.Engine;
using Ample.Core.Abstractions;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>The peq 2.0 (plan instrument-depth M13): slopes, band-pass, tilt, bands 7 and 8, a stereo part per band, dynamic bands and the output gain, as measured gains.</summary>
public sealed class PeqTwoTests
{
    private const int Rate = 16000;
    private const int Frames = 2 * Rate;

    private static string Song(string body) =>
        "composition \"x\" { ample 1  tempo 120  master-seed 7 }\n\npeq p {\n" + body + "}\n\nmaster out {\n  from p.audio -> audio\n}\n";

    private static short[] Tone(double hz, double amp, double sign = 1)
    {
        short[] x = new short[Frames];
        for (int i = 0; i < Frames; i++) x[i] = (short)Math.Round(sign * amp * Math.Sin(2 * Math.PI * hz * i / Rate));
        return x;
    }

    private static async Task<StereoBuffer> Render(string body, short[] left, short[] right)
    {
        using IDisposable gate = SyntaxGate.Use(SyntaxGate.Implemented);
        AmpleDocument doc = Parser.Parse(Song(body), EngineRig.Spec);
        Assert.DoesNotContain(doc.Diagnostics, d => d.Severity == Severity.Error);
        BlockNode block = doc.Blocks.Single(b => b.Name == "p");
        Dictionary<string, byte[]> inputs = new() { ["in"] = StereoWav.Encode(new StereoBuffer(left, right), Rate) };
        RenderRequest request = new(block, EngineRig.Spec.Templates["peq"], Rate, Frames, 1, 1, new HashSet<int> { 1 }, inputs, 1, Path.GetTempPath());
        byte[] audio = (await BuiltInRenderers.All.First(r => r.BlockType == "peq").RenderAsync(request, CancellationToken.None)).Single(o => o.Role == "out").Data;
        return StereoWav.Decode(audio).Buffer;
    }

    private static double Rms(short[] x)
    {
        double sum = 0;
        for (int i = Frames / 2; i < Frames; i++) sum += (double)x[i] * x[i];
        return Math.Sqrt(sum / (Frames / 2));
    }

    private static double Db(short[] output, short[] input) => 20 * Math.Log10(Rms(output) / Rms(input));

    private static async Task<double> GainDb(string body, double hz, double amp = 8000)
    {
        short[] tone = Tone(hz, amp);
        StereoBuffer o = await Render(body, tone, tone);
        return Db(o.Left, tone);
    }

    [Theory]
    [InlineData(6, -7.27, 0.3)]
    [InlineData(12, -12.97, 0.3)]
    [InlineData(18, -19.16, 0.3)]
    [InlineData(24, -25.50, 0.3)]
    [InlineData(36, -38.22, 0.3)]
    [InlineData(48, -50.88, 0.3)]
    public async Task A_low_cut_falls_by_its_slope_an_octave_below_the_corner(int slope, double expected, double tolerance)
    {
        double db = await GainDb($"  band1_type lowcut\n  band1_hz 2000 Hz\n  band1_q 0.7071\n  band 1 {{ slope {slope} }}\n", 1000);
        Assert.InRange(db, expected - tolerance, expected + tolerance);
    }

    [Fact]
    public async Task A_high_cut_of_36_dB_falls_an_octave_above_the_corner_and_passes_below_it()
    {
        string body = "  band1_type highcut\n  band1_hz 1000 Hz\n  band1_q 0.7071\n  band 1 { slope 36 }\n";
        Assert.InRange(await GainDb(body, 2000), -39, -33);
        Assert.InRange(await GainDb(body, 200), -0.3, 0.1);
    }

    [Fact]
    public async Task A_band_pass_passes_its_frequency_and_takes_the_sides_down_and_a_steeper_slope_takes_them_further()
    {
        string one = "  band 1 { type bandpass  hz 1000 Hz  q 2 }\n", two = "  band 1 { type bandpass  hz 1000 Hz  q 2  slope 24 }\n";
        Assert.InRange(await GainDb(one, 1000), -0.5, 0.2);
        double a = await GainDb(one, 4000), b = await GainDb(two, 4000);
        Assert.True(a < -10, $"{a}");
        Assert.True(b < (2 * a) + 1, $"{b} vs {a}");
    }

    [Fact]
    public async Task A_tilt_lifts_the_highs_and_lowers_the_lows_by_half_the_gain_each()
    {
        string body = "  band 1 { type tilt  hz 1000 Hz  gain 6 dB  q 0.7071 }\n";
        Assert.InRange(await GainDb(body, 100), -3.4, -2.6);
        Assert.InRange(await GainDb(body, 6000), 2.6, 3.4);
        Assert.InRange(await GainDb(body, 1000), -0.4, 0.4);
    }

    [Fact]
    public async Task Bands_seven_and_eight_work_as_the_first_six()
    {
        Assert.InRange(await GainDb("  band 7 { hz 3000 Hz  gain 6 dB  q 1 }\n", 3000), 5.7, 6.3);
        Assert.InRange(await GainDb("  band 8 { type lowshelf  hz 500 Hz  gain -9 dB }\n", 50), -9.4, -8.6);
        Assert.InRange(await GainDb("  band 7 { hz 3000 Hz  gain 6 dB  enabled off }\n", 3000), -0.01, 0.01);
    }

    [Fact]
    public async Task A_section_overrides_the_flat_parameters_of_a_band_and_a_band_curve_moves_it()
    {
        Assert.InRange(await GainDb("  band2_hz 500 Hz\n  band2_gain 3 dB\n  band 2 { gain 6 dB  hz 2000 Hz }\n", 2000), 5.7, 6.3);
        double swept = await GainDb("  band 7 { hz 2000 Hz  gain auto(1:0, 2:0) }\n", 2000);
        Assert.InRange(swept, -0.05, 0.05);
    }

    [Fact]
    public async Task The_mid_part_leaves_a_side_only_sound_alone_and_the_side_part_leaves_a_middle_only_sound_alone()
    {
        short[] l = Tone(1000, 8000), r = Tone(1000, 8000, -1);
        StereoBuffer mid = await Render("  band 1 { type peak  hz 1000 Hz  gain 6 dB  stereo mid }\n", l, r);
        Assert.InRange(Db(mid.Left, l), -0.05, 0.05);
        StereoBuffer side = await Render("  band 1 { type peak  hz 1000 Hz  gain 6 dB  stereo side }\n", l, r);
        Assert.InRange(Db(side.Left, l), 5.7, 6.3);
        StereoBuffer both = await Render("  band 1 { type peak  hz 1000 Hz  gain 6 dB  stereo side }\n", l, l);
        Assert.InRange(Db(both.Left, l), -0.05, 0.05);
    }

    [Fact]
    public async Task The_left_part_and_the_right_part_work_on_one_channel()
    {
        short[] t = Tone(1000, 8000);
        StereoBuffer o = await Render("  band 1 { type peak  hz 1000 Hz  gain 6 dB  stereo left }\n", t, t);
        Assert.InRange(Db(o.Left, t), 5.7, 6.3);
        Assert.Equal(t, o.Right);
    }

    [Fact]
    public async Task A_dynamic_band_comes_in_only_above_its_threshold_and_follows_the_ratio()
    {
        string body = "  band 1 { type peak  hz 1000 Hz  gain 12 dB  q 1  dynamic above  threshold -30 dB  ratio 20  attack 1 ms  release 50 ms }\n";
        double quiet = await GainDb(body, 1000, 200), loud = await GainDb(body, 1000, 12000);
        Assert.InRange(quiet, -0.2, 0.2);
        Assert.InRange(loud, 9, 12.2);
        string below = "  band 1 { type peak  hz 1000 Hz  gain 12 dB  q 1  dynamic below  threshold -30 dB  ratio 20  attack 1 ms  release 50 ms }\n";
        Assert.InRange(await GainDb(below, 1000, 200), 9, 12.2);
        Assert.InRange(await GainDb(below, 1000, 12000), -0.2, 0.2);
    }

    [Fact]
    public async Task The_detector_of_a_dynamic_band_follows_a_Q_curve_like_a_written_Q()
    {
        // the detector is a band-pass at the band's frequency and Q: a tone beside the band is seen by a wide detector and hardly by a narrow one
        short[] t = Tone(1400, 4000);
        string band(string q) => $"  band 1 {{ type peak  hz 1000 Hz  gain 12 dB  q {q}  dynamic above  threshold -30 dB  ratio 20  attack 1 ms  release 50 ms }}\n";
        StereoBuffer fixedQ = await Render(band("8"), t, t), curveQ = await Render(band("auto(1:8, 2:8)"), t, t), wide = await Render(band("1"), t, t);
        Assert.NotEqual(fixedQ.Left, wide.Left);   // the Q of the detector matters for this tone
        Assert.Equal(fixedQ.Left, curveQ.Left);
    }

    [Fact]
    public async Task The_output_gain_is_applied_after_the_bands()
    {
        Assert.InRange(await GainDb("  output { gain 6 dB }\n", 1000, 4000), 5.95, 6.05);
        Assert.InRange(await GainDb("  band2_gain 6 dB\n  band2_hz 1000 Hz\n  output { gain -6 dB }\n", 1000, 4000), -0.3, 0.3);
    }

    [Theory]
    [InlineData("  band 1 { type bandpass  slope 18 }\n")]
    [InlineData("  band 1 { hz 10 Hz }\n")]
    [InlineData("  band 1 { gain 30 dB }\n")]
    [InlineData("  band 1 { q 0 }\n")]
    public async Task A_value_outside_its_range_is_refused(string body)
    {
        short[] t = Tone(1000, 8000);
        await Assert.ThrowsAnyAsync<Exception>(() => Render(body, t, t));
    }

    [Fact]
    public async Task A_ninth_band_is_refused()
    {
        short[] t = Tone(1000, 8000);
        await Assert.ThrowsAnyAsync<Exception>(() => Render("  band 9 { gain 3 dB }\n", t, t));
    }

    private const string Linear = "  phase { mode linear  quality low }\n";

    [Fact]
    public async Task Linear_phase_with_flat_bands_gives_back_the_input_sample_for_sample()
    {
        short[] l = Tone(700, 9000), r = Tone(1900, 5000);
        l[5000] = 20000;
        r[12345] = -17000;
        foreach (string body in new[] { Linear, Linear + "  band 7 { hz 3000 Hz  gain 0 dB }\n", Linear + "  band 1 { type tilt  hz 1000 Hz  gain 0 dB  stereo mid }\n" })
        {
            StereoBuffer o = await Render(body, l, r);
            Assert.Equal(l, o.Left);
            Assert.Equal(r, o.Right);
        }
    }

    [Fact]
    public async Task Linear_phase_has_the_gain_of_the_band_and_its_response_is_the_minimum_phase_one()
    {
        string band = "  band 7 { hz 1000 Hz  gain 6 dB  q 1 }\n";
        foreach (double hz in new[] { 1000.0, 300.0, 3000.0 })
        {
            double minimum = await GainDb(band, hz), linear = await GainDb(Linear + band, hz);
            Assert.InRange(linear - minimum, -0.4, 0.4);
        }
    }

    [Theory]
    [InlineData("  band 1 { type highshelf  hz 2000 Hz  gain 9 dB }\n")]
    [InlineData("  band1_type lowcut\n  band1_hz 300 Hz\n  band 1 { slope 24 }\n")]
    public async Task Linear_phase_keeps_an_impulse_where_it_was(string band)
    {
        short[] impulse = new short[Frames];
        impulse[5000] = 20000;
        StereoBuffer o = await Render(Linear + band, impulse, impulse);
        int at = 0;
        for (int i = 0; i < Frames; i++) if (Math.Abs(o.Left[i]) > Math.Abs(o.Left[at])) at = i;
        Assert.Equal(5000, at);
        Assert.Equal(o.Left, o.Right);
    }

    [Fact]
    public async Task Linear_phase_works_on_the_mid_part_alone_and_refuses_a_curve_and_a_dynamic_band()
    {
        short[] l = Tone(1000, 8000), r = Tone(1000, 8000, -1);
        StereoBuffer mid = await Render(Linear + "  band 1 { type peak  hz 1000 Hz  gain 6 dB  stereo mid }\n", l, r);
        Assert.InRange(Db(mid.Left, l), -0.1, 0.1);
        StereoBuffer side = await Render(Linear + "  band 1 { type peak  hz 1000 Hz  gain 6 dB  stereo side }\n", l, r);
        Assert.InRange(Db(side.Left, l), 5.5, 6.5);
        await Assert.ThrowsAnyAsync<Exception>(() => Render(Linear + "  band 7 { hz 1000 Hz  gain auto(1:0, 2:6) }\n", l, r));
        await Assert.ThrowsAnyAsync<Exception>(() => Render(Linear + "  band 7 { hz 1000 Hz  gain 6 dB  dynamic above }\n", l, r));
    }

    private const string Follow = "  phase { mode linear  quality low  follow-curves on }\n";

    // the gain in dB over a quarter of the sound (the sound is a tone of one frequency)
    private static double QuarterDb(short[] output, short[] input, int quarter)
    {
        double a = 0, b = 0;
        for (int i = quarter * Frames / 4; i < (quarter + 1) * Frames / 4; i++)
        {
            a += (double)output[i] * output[i];
            b += (double)input[i] * input[i];
        }

        return 10 * Math.Log10(a / b);
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task Linear_phase_refuses_a_curve_and_a_dynamic_band_unless_follow_curves_is_on_and_says_which_option()
    {
        short[] t = Tone(1000, 8000);
        Exception e = await Assert.ThrowsAnyAsync<Exception>(() => Render(Linear + "  band 7 { hz 1000 Hz  gain auto(1:0, 2:6) }\n", t, t));
        Assert.Contains("follow-curves", e.Message, StringComparison.Ordinal);
        StereoBuffer ok = await Render(Follow + "  band 7 { hz 1000 Hz  gain auto(1:0, 2:6) }\n", t, t);
        Assert.Equal(Frames, ok.Left.Length);
    }

    [Fact]
    public async Task Following_linear_phase_gives_the_fixed_filter_byte_for_byte_when_the_curve_does_not_move()
    {
        short[] l = Tone(700, 9000), r = Tone(1900, 5000);
        l[5000] = 20000;
        r[12345] = -17000;
        foreach (string band in new[] { "  band 7 { hz 1000 Hz  gain 6 dB }\n", "  band 7 { hz 1000 Hz  gain 6 dB  stereo mid }\n  band 8 { type highshelf  hz 4000 Hz  gain -4 dB  stereo left }\n" })
        {
            string moving = band.Replace("gain 6 dB", "gain auto(1:6 dB, 2:6 dB)", StringComparison.Ordinal).Replace("gain -4 dB", "gain auto(1:-4 dB, 2:-4 dB)", StringComparison.Ordinal);
            StereoBuffer fixedFilter = await Render(Linear + band, l, r), followed = await Render(Follow + moving, l, r);
            Assert.Equal(fixedFilter.Left, followed.Left);
            Assert.Equal(fixedFilter.Right, followed.Right);
        }
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task Following_linear_phase_moves_the_gain_with_the_curve_and_keeps_the_sound_in_time()
    {
        short[] t = Tone(1000, 8000);
        StereoBuffer o = await Render(Follow + "  band 7 { hz 1000 Hz  gain auto(1:0 dB, 2:12 dB)  q 1 }\n", t, t);
        StereoBuffer minimum = await Render("  band 7 { hz 1000 Hz  gain auto(1:0 dB, 2:12 dB)  q 1 }\n", t, t);
        foreach (int quarter in new[] { 1, 2, 3 })
        {
            double linear = QuarterDb(o.Left, t, quarter), reference = QuarterDb(minimum.Left, t, quarter);
            Assert.InRange(linear - reference, -0.8, 0.8);
        }

        Assert.InRange(QuarterDb(o.Left, t, 3) - QuarterDb(o.Left, t, 1), 4, 8);   // 12 dB over the bar: 3 dB, 6 dB, 9 dB and 12 dB in the quarters
        short[] impulse = new short[Frames];
        impulse[5000] = 20000;
        StereoBuffer p = await Render(Follow + "  band 7 { hz 1000 Hz  gain auto(1:0 dB, 2:12 dB)  q 1 }\n", impulse, impulse);
        int at = 0;
        for (int i = 0; i < Frames; i++) if (Math.Abs(p.Left[i]) > Math.Abs(p.Left[at])) at = i;
        Assert.Equal(5000, at);
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task Following_linear_phase_reads_a_dynamic_band_at_the_grid_like_the_minimum_phase_one()
    {
        string band = "  band 7 { hz 1000 Hz  gain 6 dB  dynamic above  threshold -40 dB  ratio 4  attack 5 ms  release 50 ms }\n";
        short[] loud = Tone(1000, 8000), quiet = Tone(1000, 60);
        foreach (short[] t in new[] { loud, quiet })
        {
            StereoBuffer linear = await Render(Follow + band, t, t), minimum = await Render(band, t, t);
            Assert.InRange(Db(linear.Left, t) - Db(minimum.Left, t), -0.6, 0.6);
        }

        Assert.InRange(Db((await Render(Follow + band, loud, loud)).Left, loud), 5, 7);
        Assert.InRange(Db((await Render(Follow + band, quiet, quiet)).Left, quiet), -0.6, 0.6);
    }

    [Fact]
    public void The_cost_of_following_linear_phase_is_counted_before_the_work()
    {
        Assert.True(PeqLinearMoving.Cost(4, 10 * 60 * 44100, "high") > PeqLinearMoving.MaxCost);
        Assert.True(PeqLinearMoving.Cost(2, 5 * 60 * 44100, "medium") < PeqLinearMoving.MaxCost);
        Assert.Equal(256, PeqLinearMoving.Grid("low"));
        Assert.Equal(1024, PeqLinearMoving.Grid("medium"));
        Assert.Equal(4096, PeqLinearMoving.Grid("high"));
    }

    private static async Task<IReadOnlyList<RenderOutput>> RenderLong(string body, int frames, CancellationToken token)
    {
        using IDisposable gate = SyntaxGate.Use(SyntaxGate.Implemented);
        AmpleDocument doc = Parser.Parse(Song(body), EngineRig.Spec);
        Assert.DoesNotContain(doc.Diagnostics, d => d.Severity == Severity.Error);
        BlockNode block = doc.Blocks.Single(b => b.Name == "p");
        short[] x = new short[frames];
        for (int i = 0; i < frames; i++) x[i] = (short)Math.Round(8000 * Math.Sin(2 * Math.PI * 440 * i / Rate));
        Dictionary<string, byte[]> inputs = new() { ["in"] = StereoWav.Encode(new StereoBuffer(x, x), Rate) };
        RenderRequest request = new(block, EngineRig.Spec.Templates["peq"], Rate, Frames, 1, 1, new HashSet<int> { 1 }, inputs, 1, Path.GetTempPath());
        return await BuiltInRenderers.All.First(r => r.BlockType == "peq").RenderAsync(request, token);
    }

    [Fact]
    public void The_cost_counts_the_bands_that_move_and_one_band_costs_what_it_did()
    {
        const int Long = 5 * 60 * 44100;
        Assert.Equal(PeqLinearMoving.Cost(2, Long, "medium"), PeqLinearMoving.Cost(2, Long, "medium", 1));
        Assert.Equal(PeqLinearMoving.Cost(2, Long, "medium"), PeqLinearMoving.Cost(2, Long, "medium", 0));
        Assert.True(PeqLinearMoving.Cost(2, Long, "medium", 1) < PeqLinearMoving.MaxCost);
        Assert.Equal(8 * PeqLinearMoving.Cost(2, Long, "medium", 1), PeqLinearMoving.Cost(2, Long, "medium", 8));
        Assert.True(PeqLinearMoving.Cost(2, Long, "medium", 8) > PeqLinearMoving.MaxCost);
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task Eight_moving_bands_on_a_long_block_are_refused_before_any_work_and_one_band_is_not()
    {
        const int Long = 5_000_000;   // 312 s at 16 kHz, quality low: two parts, 19,533 filters each
        string eight = Follow + string.Concat(Enumerable.Range(1, 8).Select(n => $"  band {n} {{ hz {200 * n} Hz  gain auto(1:0, 2:6) }}\n"));
        AmpleException refused = await Assert.ThrowsAsync<AmpleException>(() => RenderLong(eight, Long, CancellationToken.None));
        Assert.Equal("AMP5351", refused.DiagnosticCode);
        Assert.True(PeqLinearMoving.Cost(2, Long, "low", 1) < PeqLinearMoving.MaxCost);
        Assert.True(PeqLinearMoving.Cost(2, Long, "low", 8) > PeqLinearMoving.MaxCost);
    }

    [Fact]
    public async Task A_cancelled_moving_linear_phase_block_stops_at_once()
    {
        string moving = Follow + "  band 7 { hz 1000 Hz  gain auto(1:0, 2:6) }\n";
        using CancellationTokenSource source = new();
        source.CancelAfter(100);
        System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => RenderLong(moving, 60 * Rate, source.Token));
        // test-pattern-ok: a liveness bound: a cancelled render of 60 s of audio must stop, 3 s against minutes; not a budget
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(3), clock.Elapsed.ToString());
    }
}
