using Ample.Audio.Engine;
using Ample.Core.Abstractions;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>The delay 2.0 (plan instrument-depth M13): echo places and levels as exact numbers.</summary>
public sealed class DelayTwoTests
{
    private const int Rate = 8000;
    private const int Frames = 2 * Rate;
    private const int A = 80;    // 10 ms
    private const int B = 200;   // 25 ms

    private static string Song(string body, string head = "delay d") =>
        "composition \"x\" { ample 1  tempo 120  master-seed 7 }\n\n" + head + " {\n" + body + "}\n\nmaster out {\n  from d.audio -> audio\n}\n";

    private static AmpleDocument Parse(string text)
    {
        using IDisposable gate = SyntaxGate.Use(SyntaxGate.Implemented);
        return Parser.Parse(text, EngineRig.Spec);
    }

    // an impulse of 10000 on the left and 6000 on the right, into a delay of 10 ms with feedback 50 % and mix 100 %
    private static async Task<(short[] Left, short[] Right)> Render(string sections, string flat = "  time 10 ms\n  feedback 50 %\n  mix 100 %\n",
        short inLeft = 10000, short inRight = 6000)
    {
        short[] left = new short[Frames], right = new short[Frames];
        left[0] = inLeft;
        right[0] = inRight;
        BlockNode block = Parse(Song(flat + sections)).Blocks.Single(b => b.Name == "d");
        RenderRequest request = new(block, EngineRig.Spec.Templates["delay"], Rate, Frames, 1, 1, new HashSet<int> { 1 },
            new Dictionary<string, byte[]> { ["in"] = StereoWav.Encode(new StereoBuffer(left, right), Rate) }, 1, Path.GetTempPath());
        byte[] audio = (await BuiltInRenderers.All.First(r => r.BlockType == "delay").RenderAsync(request, CancellationToken.None)).Single(o => o.Role == "out").Data;
        StereoBuffer take = StereoWav.Decode(audio).Buffer;
        return (take.Left, take.Right);
    }

    private static short[] At(params (int Frame, int Value)[] hits)
    {
        short[] take = new short[Frames];
        foreach ((int frame, int value) in hits) take[frame] = (short)value;
        return take;
    }

    private static void Starts(short[] take, params (int Frame, int Value)[] hits) => Assert.Equal(At(hits)[..(4 * A)], take[..(4 * A)]);

    [Fact]
    public async Task Stereo_keeps_each_side_with_its_own_time()
    {
        (short[] l, short[] r) = await Render("  echo { mode stereo  left 10 ms  right 25 ms  count 2 }\n");
        Assert.Equal(At((0, 10000), (A, 10000), (2 * A, 5000)), l);
        Assert.Equal(At((0, 6000), (B, 6000), (2 * B, 3000)), r);
    }

    [Fact]
    public async Task Mono_pingpong_inverted_and_cross_route_the_sides()
    {
        (short[] l, short[] r) = await Render("  echo { mode mono  count 2 }\n");
        Assert.Equal(At((0, 10000), (A, 8000), (2 * A, 4000)), l);
        Assert.Equal(At((0, 6000), (A, 8000), (2 * A, 4000)), r);

        (l, r) = await Render("  echo { mode pingpong  count 3 }\n");
        Assert.Equal(At((0, 10000), (A, 8000), (3 * A, 2000)), l);
        Assert.Equal(At((0, 6000), (2 * A, 4000)), r);

        (l, r) = await Render("  echo { mode inverted  count 2 }\n");
        Assert.Equal(At((0, 10000), (A, 6000), (2 * A, 3000)), l);
        Assert.Equal(At((0, 6000), (A, 10000), (2 * A, 5000)), r);

        (l, r) = await Render("  echo { mode cross  count 2 }\n");
        Assert.Equal(At((0, 10000), (A, 10000), (2 * A, 3000)), l);
        Assert.Equal(At((0, 6000), (A, 6000), (2 * A, 5000)), r);
    }

    [Fact]
    public async Task Alternate_puts_each_echo_on_the_other_side_than_the_one_before()
    {
        // echo 1 swapped, then each echo crosses over: echo k is input x feedback^(k-1) on the side the one before was not on
        (short[] l, short[] r) = await Render("  echo { mode alternate  count 3 }\n");
        Assert.Equal(At((0, 10000), (A, 6000), (2 * A, 5000), (3 * A, 1500)), l);
        Assert.Equal(At((0, 6000), (A, 10000), (2 * A, 3000), (3 * A, 2500)), r);

        // a sound on one side only: right, left, right, left, also without a count
        (l, r) = await Render("  echo { mode alternate }\n", inRight: 0);
        Starts(l, (0, 10000), (2 * A, 5000));
        Starts(r, (A, 10000), (3 * A, 2500));
        Assert.Equal(1250, l[4 * A]);   // echo 4: 10000 x 0.5^3, back on the left
        Assert.Equal(0, r[4 * A]);
        Assert.Equal(625, r[5 * A]);    // echo 5 on the right
        Assert.Equal(0, l[5 * A]);

        // feedback 25 %: -12 dB per echo, still alternating
        (l, r) = await Render("  echo { mode alternate  count 3 }\n", "  time 10 ms\n  feedback 25 %\n  mix 100 %\n", 8000, 0);
        Assert.Equal(At((0, 8000), (2 * A, 2000)), l);
        Assert.Equal(At((A, 8000), (3 * A, 500)), r);
    }

    [Fact]
    public async Task Without_a_count_the_feedback_goes_on()
    {
        (short[] l, _) = await Render("  echo { mode stereo }\n");
        Starts(l, (0, 10000), (A, 10000), (2 * A, 5000), (3 * A, 2500));
        Assert.Equal(1250, l[4 * A]);
    }

    [Fact]
    public async Task Dry_input_pan_and_note_values()
    {
        (short[] l, short[] r) = await Render("  echo { dry 0 %  count 1  pan 50 % }\n  loop { input 50 % }\n");
        Assert.Equal(At((A, 2500)), l);
        Assert.Equal(At((A, 3000)), r);
        (l, _) = await Render("  echo { left 1/16  count 1 }\n");   // 125 ms at 120 BPM
        Assert.Equal(At((0, 10000), (1000, 10000)), l);
    }

    [Fact]
    public async Task The_cuts_and_the_saturation_work_on_what_goes_round_again()
    {
        double low = 1 - EngineMath.Exp(-2 * Math.PI * 1000 / Rate);
        (short[] l, _) = await Render("  echo { count 2 }\n  loop { high-cut 1000 Hz }\n");
        Assert.Equal(10000, l[A]);
        Assert.Equal((short)Math.Round(10000 * low * 0.5), l[2 * A]);
        (l, _) = await Render("  echo { count 2 }\n  loop { low-cut 1000 Hz }\n");
        Assert.Equal((short)Math.Round((10000 - (10000 * low)) * 0.5), l[2 * A]);
        (l, _) = await Render("  echo { count 2 }\n  loop { saturation 100 % }\n");
        double u = 10000 / 32768.0;
        Assert.Equal((short)Math.Round(32768 * u / Math.Sqrt(1 + (u * u)) * 0.5), l[2 * A]);
    }

    [Fact]
    public async Task Wobble_and_ducking_change_the_echoes_and_the_same_input_gives_the_same_bytes()
    {
        (short[] plain, _) = await Render("  echo { }\n");
        (short[] moved, _) = await Render("  echo { }\n  wobble { rate 5 Hz  depth 3 ms }\n");
        (short[] ducked, _) = await Render("  echo { }\n  duck { amount 100 % }\n");
        Assert.NotEqual(plain, moved);
        Assert.True(Math.Abs((int)ducked[A]) < Math.Abs((int)plain[A]));
        Assert.Equal(moved, (await Render("  echo { }\n  wobble { rate 5 Hz  depth 3 ms }\n")).Left);
    }

    [Fact]
    public async Task Freeze_keeps_new_sound_out_and_holds_what_goes_round()
    {
        (short[] l, _) = await Render("  echo { }\n  loop { freeze on }\n");
        Assert.Equal(At((0, 10000)), l);
        // half frozen: half the sound goes in and the feedback is 0.5 + 0.5 * 0.5
        (l, _) = await Render("  echo { }\n  loop { freeze 50 % }\n");
        Starts(l, (0, 10000), (A, 5000), (2 * A, 3750), (3 * A, 2812));
        // a curve that reaches 100 % when the first echo comes round: that echo is held without fading
        (l, _) = await Render("  echo { }\n  loop { freeze auto(0s:0, 0.01s:100) }\n");
        Assert.Equal(10000, l[A]);
        Assert.Equal(10000, l[2 * A]);
        Assert.Equal(10000, l[3 * A]);
        (l, _) = await Render("  echo { }\n  loop { freeze off }\n");
        Starts(l, (0, 10000), (A, 10000), (2 * A, 5000), (3 * A, 2500));
    }

    [Theory]
    [InlineData("  echo { }\n  loop { freeze auto(0s:0, 0.01s:100) }\n")]
    [InlineData("  echo { }\n  loop { freeze auto(0s:0, 0.01s:100)  high-cut 2000 Hz  low-cut 300 Hz  saturation 60 % }\n")]
    [InlineData("  echo { count 3 }\n  loop { freeze auto(0s:0, 0.01s:100) }\n")]
    [InlineData("  echo { count 3 }\n  loop { freeze auto(0s:0, 0.01s:100)  high-cut 2000 Hz  saturation 60 % }\n")]
    public async Task A_frozen_echo_is_held_without_fading_also_with_a_count_and_with_filters(string sections)
    {
        // 100 % freeze: hold without fading (docs/instruments-2.md); the count only says how many echoes are caught, the filters and the saturation do not touch the held sound
        (short[] l, _) = await Render(sections);
        Assert.Equal(10000, l[A]);
        Assert.Equal(10000, l[100 * A]);
        Assert.Equal(10000, l[199 * A]);
    }

    [Theory]
    [InlineData("  echo { }\n  loop { freeze auto(0s:0, 0.0101s:100) }\n")]
    [InlineData("  echo { }\n  loop { freeze auto(0s:0, 0.0101s:100) }\n  wobble { rate 5 Hz  depth 3 ms }\n")]
    [InlineData("  echo { count 3 }\n  loop { freeze auto(0s:0, 0.0101s:100) }\n")]
    public async Task A_frozen_loop_at_a_fractional_time_keeps_its_peak_and_does_not_wobble(string sections)
    {
        // 10.1 ms is 80.8 samples: a read between two samples loses signal each time round, so the held echo would spread and fade (review 5, finding 10)
        (short[] l, short[] r) = await Render(sections, "  time 10.1 ms\n  feedback 50 %\n  mix 100 %\n");
        static int Peak(short[] take, int from, int to) => take[from..to].Max(v => Math.Abs((int)v));
        int early = Peak(l, 4 * A, 8 * A), late = Peak(l, Frames - (4 * A), Frames);
        Assert.True(late >= early * 0.98, $"left peak {early} -> {late}");
        Assert.True(Peak(r, Frames - (4 * A), Frames) >= Peak(r, 4 * A, 8 * A) * 0.98);
    }

    // the taps section (laws L1-L3 of plan/flp-import/knowledge.md): exactly count echoes, echo k at k x gain-step dB, at pan + k x pan-step (clamped)
    // a block with taps writes no feedback (taps has none)
    private const string TapsFlat = "  time 10 ms\n  mix 100 %\n";

    private static async Task<(short[] Left, short[] Right)> RenderInput(short[] left, short[] right, string sections, string flat, int firstBar = 1, int bars = 1)
    {
        BlockNode block = Parse(Song(flat + sections)).Blocks.Single(b => b.Name == "d");
        RenderRequest request = new(block, EngineRig.Spec.Templates["delay"], Rate, Frames, firstBar, bars, new HashSet<int>(Enumerable.Range(1, firstBar + bars - 1)),
            new Dictionary<string, byte[]> { ["in"] = StereoWav.Encode(new StereoBuffer(left, right), Rate) }, 1, Path.GetTempPath());
        byte[] audio = (await BuiltInRenderers.All.First(r => r.BlockType == "delay").RenderAsync(request, CancellationToken.None)).Single(o => o.Role == "out").Data;
        StereoBuffer take = StereoWav.Decode(audio).Buffer;
        return (take.Left, take.Right);
    }

    private static short Level(double v) => (short)Math.Round(v, MidpointRounding.ToEven);

    [Fact]
    public async Task Taps_play_exactly_count_echoes_with_a_gain_step()
    {
        (short[] l, short[] r) = await Render("  taps { count 3  gain-step -6.3 dB }\n", TapsFlat);
        double g = Math.Pow(10, -6.3 / 20);
        Assert.Equal(At((0, 10000), (A, Level(10000 * g)), (2 * A, Level(10000 * g * g)), (3 * A, Level(10000 * g * g * g))), l);
        Assert.Equal(At((0, 6000), (A, Level(6000 * g)), (2 * A, Level(6000 * g * g)), (3 * A, Level(6000 * g * g * g))), r);
    }

    [Fact]
    public async Task Taps_take_their_own_time()
    {
        (short[] l, _) = await Render("  taps { count 2  gain-step 0 dB  time 25 ms }\n", TapsFlat);
        Assert.Equal(At((0, 10000), (B, 10000), (2 * B, 10000)), l);
    }

    [Theory]
    [InlineData("  time 10 ms\n  feedback 90 %\n  mix 100 %\n", "  taps { count 2 }\n", "leave feedback out")]
    [InlineData(TapsFlat, "  taps { count 2 }\n  echo { mode pingpong }\n", "echo mode")]
    [InlineData(TapsFlat, "  taps { count 2 }\n  echo { pan 50 % }\n", "echo pan")]
    [InlineData(TapsFlat, "  taps { count 2 }\n  echo { left 20 ms }\n", "echo left")]
    [InlineData(TapsFlat, "  taps { count 2 }\n  echo { right 20 ms }\n", "echo right")]
    [InlineData(TapsFlat, "  taps { count 2 }\n  echo { count 4 }\n", "echo count")]
    public async Task Taps_refuse_what_they_do_not_use(string flat, string sections, string message)
    {
        AmpleException e = await Assert.ThrowsAsync<AmpleException>(() => Render(sections, flat));
        Assert.Contains(message, e.Message, StringComparison.Ordinal);
        Assert.StartsWith("d: taps: ", e.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Taps_keep_the_dry_level_of_the_echo_section()
    {
        (short[] l, _) = await Render("  taps { count 1  gain-step 0 dB }\n  echo { dry 50 % }\n", TapsFlat);
        Assert.Equal(At((0, 5000), (A, 10000)), l);
    }

    [Theory]
    [InlineData("  taps { count 3  gain-step -3 dB  pan -20 %  pan-step 30 % }\n")]
    [InlineData("  taps { count 3  gain-step -3 dB  pitch-step 70 cents }\n")]
    public async Task A_range_build_of_taps_gives_the_samples_of_the_full_build(string sections)
    {
        // a sound in bar 3 only, so the range build (bar 3) has all the sound the full build (bars 1 to 3) has; 100.3 Hz lines up with nothing
        short[] input = new short[3 * Frames];
        for (int i = 2 * Frames; i < (2 * Frames) + (Rate / 4); i++) input[i] = (short)Math.Round(6000 * Math.Sin(2 * Math.PI * 100.3 * i / Rate));
        const string flat = "  time 130.7 ms\n  mix 100 %\n";
        (short[] fullL, short[] fullR) = await RenderInput(input, input, sections, flat, 1, 3);
        (short[] rangeL, short[] rangeR) = await RenderInput(input[(2 * Frames)..], input[(2 * Frames)..], sections, flat, 3, 1);
        Assert.Equal(fullL[(2 * Frames)..], rangeL);
        Assert.Equal(fullR[(2 * Frames)..], rangeR);
    }

    [Fact]
    public async Task Taps_pan_each_echo_one_step_further_and_clamp_at_the_side()
    {
        // equal power: left sqrt2 cos t, right sqrt2 sin t, t = (pan + 100) / 200 x pi / 2; the sound itself sits at pan too
        static (double L, double R) Pan(double percent)
        {
            double t = (Math.Clamp(percent, -100, 100) + 100) / 200 * Math.PI / 2;
            return (Math.Sqrt(2) * Math.Cos(t), Math.Sqrt(2) * Math.Sin(t));
        }

        // channel pan 46 and echo pan 139 of 0..128 (64 = centre): -28.125 % and a step of +117.1875 %
        (short[] l, short[] r) = await Render("  taps { count 3  gain-step 0 dB  pan -28.125 %  pan-step 117.1875 % }\n", TapsFlat);
        (double l0, double r0) = Pan(-28.125);
        (double l1, double r1) = Pan(-28.125 + 117.1875);
        Assert.InRange(l[0], Level(10000 * l0) - 1, Level(10000 * l0) + 1);
        Assert.InRange(r[0], Level(6000 * r0) - 1, Level(6000 * r0) + 1);
        Assert.InRange(l[A], Level(10000 * l1) - 1, Level(10000 * l1) + 1);
        Assert.InRange(r[A], Level(6000 * r1) - 1, Level(6000 * r1) + 1);
        Assert.Equal(0, l[2 * A]);   // clamped at the right side
        Assert.InRange(r[2 * A], Level(6000 * Math.Sqrt(2)) - 1, Level(6000 * Math.Sqrt(2)) + 1);
        Assert.Equal(r[2 * A], r[3 * A]);
        Assert.Equal(0, r[4 * A]);
    }

    [Fact]
    public async Task Taps_pitch_each_echo_one_step_further()
    {
        // 200 Hz for 0.25 s, taps every 500 ms, +100 cents per echo: the first echo near 211.9 Hz, the second near 224.5 Hz
        short[] input = new short[2 * Rate];
        for (int i = 0; i < Rate / 4; i++) input[i] = (short)Math.Round(8000 * Math.Sin(2 * Math.PI * 200 * i / Rate));
        (short[] l, _) = await RenderInput(input, input, "  taps { count 2  gain-step 0 dB  pitch-step 100 cents }\n", "  time 500 ms\n  mix 100 %\n");
        static double Hz(short[] take, int from, int to)
        {
            int first = -1, last = -1, crossings = 0;
            for (int i = from; i < to; i++)
            {
                if (take[i - 1] < 0 && take[i] >= 0)
                {
                    if (first < 0) first = i;
                    else crossings++;
                    last = i;
                }
            }

            return crossings * (double)Rate / (last - first);
        }

        double one = 200 * Math.Pow(2, 1 / 12.0), two = 200 * Math.Pow(2, 2 / 12.0);
        Assert.InRange(Hz(l, 1, Rate / 4), 199.5, 200.5);
        Assert.InRange(Hz(l, (Rate / 2) + 400, (Rate * 3 / 4) - 400), one - 1.5, one + 1.5);
        Assert.InRange(Hz(l, Rate + 400, (Rate * 5 / 4) - 400), two - 1.5, two + 1.5);
    }

    [Fact]
    public async Task Without_taps_a_delay_renders_as_before()
    {
        (short[] before, _) = await Render("  echo { mode stereo  count 2 }\n");
        (short[] off, _) = await Render("  echo { mode stereo  count 2 }\n  taps { count 0  gain-step -3 dB }\n");
        Assert.Equal(before, off);
    }

    [Theory]
    [InlineData("  echo { left 0 ms }\n", "outside")]
    [InlineData("  echo { left soon }\n", "not a time")]
    [InlineData("  echo { count 1.5 }\n", "whole number")]
    [InlineData("  taps { count 2.5 }\n", "whole number")]
    [InlineData("  taps { count 33 }\n", "outside")]
    [InlineData("  taps { count 3 }\n  loop { low-cut 200 Hz }\n", "taps")]
    [InlineData("  taps { count 32  time 2000 ms }\n", "longer than")]
    public async Task A_value_that_cannot_be_used_is_a_build_error(string sections, string message)
    {
        AmpleException e = await Assert.ThrowsAsync<AmpleException>(() => sections.Contains("taps", StringComparison.Ordinal) ? Render(sections, TapsFlat) : Render(sections));
        Assert.Contains(message, e.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void The_language_knows_the_sections_and_old_delays_stay()
    {
        Assert.DoesNotContain(Parse(Song("  echo { mode pingpong }\n  loop { low-cut 200 Hz }\n")).Diagnostics, d => d.Severity == Severity.Error);
        Assert.Contains(Parse(Song("  echo { modus pingpong }\n")).Diagnostics, d => d.Code == "AMP1125");
        Assert.Contains(Parse(Song("  echo { }\n", "delay d pinned@1.0")).Diagnostics, d => d.Code == "AMP1124");
        Assert.DoesNotContain(Parse(Song("  time 10 ms\n")).Diagnostics, d => d.Severity == Severity.Error);
        using IDisposable shipped = SyntaxGate.Use(SyntaxGate.Shipped & ~SyntaxFeatures.Sections);   // a gate without sections
        Assert.Contains(Parser.Parse(Song("  echo { }\n"), EngineRig.Spec).Diagnostics, d => d.Code == "AMP6020");
    }
}
