using Ample.Audio.Engine;
using Ample.Audio.Voice;
using Ample.Core.Abstractions;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>
/// Jezar's Freeverb (<c>room { model freeverb }</c>) against the original: the public-domain sources compiled with g++ give the pinned checksums of three
/// settings bit for bit (the floats of both sides of every frame), the tuning of tuning.h, the coefficients of update(), the freeze mode, and the block in a song.
/// </summary>
public sealed class ReverbFreeverbTests
{
    private const int Rate = 44100;

    // the test signal of the reference driver: a 16-bit noise burst on each side, then silence
    private static (double[] Left, double[] Right) Signal(int length = 88200)
    {
        double[] l = new double[length], r = new double[length];
        for (int i = 0; i < l.Length; i++)
        {
            l[i] = i < 22050 ? (short)((((i * 7919) % 2001) - 1000) * 16) : 0;
            r[i] = i < 11025 ? (short)((((i * 104729) % 1999) - 999) * 9) : 0;
        }

        return (l, r);
    }

    // FNV-1a 64 over the bits of the left and the right float of every frame, as the driver does
    private static string Hash(double[] l, double[] r)
    {
        ulong h = 14695981039346656037;
        void Add(float v)
        {
            uint b = BitConverter.SingleToUInt32Bits(v);
            for (int k = 0; k < 4; k++)
            {
                h ^= (b >> (8 * k)) & 0xff;
                h *= 1099511628211;
            }
        }

        for (int i = 0; i < l.Length; i++)
        {
            Add((float)(l[i] / 32768));
            Add((float)(r[i] / 32768));
        }

        return h.ToString("x16", System.Globalization.CultureInfo.InvariantCulture);
    }

    // the numbers come from the original (revmodel.cpp, comb.hpp, allpass.hpp of Freeverb 3, June 2000) built with g++ 13 (-O0 and -O2,
    // -ffp-contract=off, SSE floats) and a driver that feeds this signal frame by frame through processreplace; web/lib/test holds the same numbers.
    // Made again with tools/freeverb-reference (README.md there)
    [Theory]
    [InlineData(0.5, 0.5, 0.333, 0.5, 1.0, 0, "e5f2148eadc3ea90", -0.0915985852, 0.000582169625, -7.70638326e-06)]
    [InlineData(0.9, 0.2, 0.8, 0.1, 0.3, 0, "3421dfaa05e9f0f6", -0.401702881, -0.00303452089, 0.000705227605)]
    [InlineData(0.7, 0.6, 0.5, 0.0, 0.8, 30000, "96828a6cb968ff29", -0.27724576, -0.0329552367, 0.0312162451)]
    // ten seconds at the shortest room: the tail reaches the denormal range, where the original sets it to 0 (without that flush: 6dd1097b30119136, last -6.5e-42)
    [InlineData(0.0, 0.0, 1.0, 0.0, 1.0, -441000, "7a392512cfa285e3", -0.492260903, -0.000568262127, 0)]
    public void The_port_gives_the_floats_of_the_original_bit_for_bit(
        double room, double damp, double wet, double dry, double width, int freezeAt, string hash, double at12345, double right50000, double last)
    {
        // a negative freezeAt is the length of a longer signal without freeze
        (double[] l, double[] r) = Signal(freezeAt < 0 ? -freezeAt : 88200);
        FreeverbKnobs k = new(room, damp, width, wet, dry);
        (double[] yl, double[] yr) = ReverbFreeverb.Process(k, l, r, Rate, i => freezeAt > 0 && i >= freezeAt ? 1 : 0);
        Assert.Equal(hash, Hash(yl, yr));
        Assert.Equal((float)at12345, (float)(yl[12345] / 32768));
        Assert.Equal((float)right50000, (float)(yr[50000] / 32768));
        Assert.Equal((float)last, (float)(yl[^1] / 32768));
    }

    [Fact]
    public void The_tuning_is_the_original_at_44100_and_the_same_times_at_other_rates()
    {
        Assert.Equal([1116, 1188, 1277, 1356, 1422, 1491, 1557, 1617], ReverbFreeverb.Combs);
        Assert.Equal([556, 441, 341, 225], ReverbFreeverb.AllPasses);
        Assert.Equal(23, ReverbFreeverb.StereoSpread);
        Assert.Equal(1116, ReverbFreeverb.Length(1116, 44100));
        Assert.Equal(1215, ReverbFreeverb.Length(1116, 48000));   // 1214.69
        Assert.Equal(558, ReverbFreeverb.Length(1116, 22050));
        Assert.Equal(2429, ReverbFreeverb.Length(1116, 96000));   // 2429.39
    }

    [Fact]
    public void The_coefficients_are_those_of_update()
    {
        var c = ReverbFreeverb.Coefficients(new FreeverbKnobs(), false);
        Assert.Equal((0.5f * 0.28f) + 0.7f, c.Feedback);
        Assert.Equal(0.5f * 0.4f, c.Damp1);
        Assert.Equal(1 - (0.5f * 0.4f), c.Damp2);
        Assert.Equal(0.015f, c.Gain);
        Assert.Equal(0.333f * 3, c.Wet1);
        Assert.Equal(0f, c.Wet2);
        Assert.Equal(1f, c.Dry);   // dry 0.5 is the sound as it is
        var narrow = ReverbFreeverb.Coefficients(new FreeverbKnobs(Width: 0), false);
        Assert.Equal(narrow.Wet1, narrow.Wet2);
        var frozen = ReverbFreeverb.Coefficients(new FreeverbKnobs(), true);
        Assert.Equal((1f, 0f, 1f, 0f), (frozen.Feedback, frozen.Damp1, frozen.Damp2, frozen.Gain));
    }

    [Fact]
    public void The_room_answers_at_the_first_comb_and_the_right_side_23_samples_later()
    {
        double[] x = new double[3000];
        x[0] = 16384;
        (double[] l, double[] r) = ReverbFreeverb.Process(new FreeverbKnobs(Dry: 0), x, x, Rate, _ => 0);
        Assert.Equal(1116, Array.FindIndex(l, v => v != 0));
        Assert.Equal(1139, Array.FindIndex(r, v => v != 0));
    }

    [Fact]
    public void Freeze_holds_the_tail_and_lets_no_new_sound_in()
    {
        double[] x = new double[Rate * 4];
        for (int i = 0; i < 4410; i++) x[i] = ((i * 7919) % 2001) - 1000;
        x[Rate * 2] = 30000;   // a click while frozen: not heard
        FreeverbKnobs k = new(Dry: 0);
        (double[] held, _) = ReverbFreeverb.Process(k, x, x, Rate, i => i >= 8820 ? 1 : 0);
        double Rms(double[] y, int from, int to) => Math.Sqrt(y[from..to].Sum(v => v * v) / (to - from));
        double early = Rms(held, Rate, 2 * Rate), late = Rms(held, 3 * Rate, 4 * Rate);   // a second each: the combs beat against each other
        Assert.True(early > 50, $"early {early}, late {late}");
        Assert.True(Math.Abs(20 * Math.Log10(late / early)) < 1.5, $"held tail moved {20 * Math.Log10(late / early):0.00} dB");
        double[] withoutClick = (double[])x.Clone();
        withoutClick[Rate * 2] = 0;
        Assert.Equal(ReverbFreeverb.Process(k, withoutClick, withoutClick, Rate, i => i >= 8820 ? 1 : 0).Left, held);
        (double[] free, _) = ReverbFreeverb.Process(k, withoutClick, withoutClick, Rate, _ => 0.49);   // below 0.5 is not frozen
        Assert.True(Rms(free, 3 * Rate, 4 * Rate) < late / 10);
    }

    [Fact]
    public void Wet_0_and_dry_half_pass_the_sound_unchanged()
    {
        double[] x = [.. Enumerable.Range(0, 5000).Select(i => (double)((((i * 31) % 601) - 300) * 50))];
        (double[] l, double[] r) = ReverbFreeverb.Process(new FreeverbKnobs(Wet: 0, Dry: 0.5), x, x, Rate, _ => 0);
        Assert.Equal(x, l);
        Assert.Equal(x, r);
    }

    private static string Song(string body) =>
        "composition \"x\" { ample 1  tempo 120  master-seed 7 }\n\nreverb v {\n" + body + "}\n\nmaster out {\n  from v.audio -> audio\n}\n";

    private static AmpleDocument Parse(string text)
    {
        using IDisposable gate = SyntaxGate.Use(SyntaxGate.Implemented);
        return Parser.Parse(text, EngineRig.Spec);
    }

    private static async Task<StereoBuffer> Render(string body, short[] left, short[] right, int firstBar, int bars)
    {
        BlockNode block = Parse(Song(body)).Blocks.Single(b => b.Name == "v");
        RenderRequest request = new(block, EngineRig.Spec.Templates["reverb"], Rate, Rate, firstBar, bars, new HashSet<int>(Enumerable.Range(1, 8)),
            new Dictionary<string, byte[]> { ["in"] = StereoWav.Encode(new StereoBuffer(left, right), Rate) }, 1, Path.GetTempPath());
        byte[] audio = (await BuiltInRenderers.All.First(r => r.BlockType == "reverb").RenderAsync(request, CancellationToken.None)).Single(o => o.Role == "out").Data;
        return StereoWav.Decode(audio).Buffer;
    }

    private const string Free = "  room { model freeverb }\n  freeverb { room-size 0.8  damping 0.3  width 0.7  wet 0.4  dry 0.45 }\n";

    [Fact]
    public async Task The_block_is_the_model_rounded_to_16_bits_and_a_range_build_gives_the_bars_of_the_full_build()
    {
        short[] l = new short[Rate * 3], r = new short[Rate * 3];
        for (int i = Rate * 2; i < l.Length; i++)
        {
            l[i] = (short)((i % 211) * 40 * (i % 3 == 0 ? 1 : -1));
            r[i] = (short)((i % 97) * 50);
        }

        StereoBuffer full = await Render(Free, l, r, 1, 3);
        (double[] yl, double[] yr) = ReverbFreeverb.Process(
            new FreeverbKnobs(0.8, 0.3, 0.7, 0.4, 0.45), [.. l.Select(v => (double)v)], [.. r.Select(v => (double)v)], Rate, _ => 0);
        Assert.Equal(yl.Select(v => FixedAudio.Clip((long)Math.Round(v))), full.Left);
        Assert.Equal(yr.Select(v => FixedAudio.Clip((long)Math.Round(v))), full.Right);
        StereoBuffer range = await Render(Free, l[(2 * Rate)..], r[(2 * Rate)..], 3, 1);
        Assert.Equal(full.Left[(2 * Rate)..], range.Left);
        Assert.Equal(full.Right[(2 * Rate)..], range.Right);
    }

    [Fact]
    public async Task A_freeze_curve_holds_from_half_way_and_the_defaults_are_read_from_the_template()
    {
        short[] l = new short[Rate * 2];
        for (int i = 0; i < 4410; i++) l[i] = (short)((((i * 7919) % 2001) - 1000) * 10);
        StereoBuffer curve = await Render("  room { model freeverb }\n  freeverb { freeze auto(1:0, 2:100) }\n", l, l, 1, 2);
        double[] x = [.. l.Select(v => (double)v)];
        // the curve as the engine reads it (0..100 per frame; a bar of the render is one second); the room holds from 50
        double[] freeze = CurveReader.PerSample("auto(1:0, 2:100)", Rate, Rate, 1, x.Length, 0, 100)!;
        Assert.True(freeze[Rate / 4] < 50 && freeze[(Rate * 3) / 4] > 50);
        (double[] yl, _) = ReverbFreeverb.Process(new FreeverbKnobs(), x, x, Rate, i => freeze[i] / 100);
        Assert.Equal(yl.Select(v => FixedAudio.Clip((long)Math.Round(v))), curve.Left);
    }

    [Fact]
    public void The_language_takes_the_freeverb_section_only_with_the_model_and_names_what_the_model_does_not_read()
    {
        // AMP2106 (an option the chosen model does not read) is a warning since #2368; the rest of the errors stay errors
        static IEnumerable<Diagnostic> Errors(string body) =>
            Parse(Song(body)).Diagnostics.Where(d => d.Severity == Severity.Error || d.Code == "AMP2106");
        Assert.Empty(Errors(Free));
        Assert.Empty(Errors("  room { model freeverb }\n"));
        Assert.Contains(Errors("  freeverb { wet 0.1 }\n  room { time 1 s }\n"), d => d.Code == "AMP2106");
        Assert.Contains(Errors("  mix 30 %\n" + Free), d => d.Code == "AMP2106" && d.Message.Contains("mix", StringComparison.Ordinal));
        Assert.Contains(Errors("  size 40 %\n" + Free), d => d.Code == "AMP2106");
        Assert.Contains(Errors("  room { model freeverb  time 2 s }\n"), d => d.Code == "AMP2106");
        Assert.Contains(Errors("  room { model freeverb }\n  tone { low-cut 100 Hz }\n"), d => d.Code == "AMP2106");
        Assert.Contains(Errors("  room { model freeverb }\n  nectar { decay 0.1 }\n"), d => d.Code == "AMP2106");
        Assert.Contains(Errors("  room { model nectar }\n  freeverb { wet 0.1 }\n"), d => d.Code == "AMP2106");
        BlockNode outside = Parse(Song("  room { model freeverb }\n  freeverb { room-size 1.5 }\n")).Blocks.Single(b => b.Name == "v");
        AmpleException e = Assert.Throws<AmpleException>(() => SynthPatchReader.ReadReverb("v", outside.Sections, EngineRig.Spec.Templates["reverb"].Sections));
        Assert.Contains("room-size 1.5 is outside 0 to 1", e.Message, StringComparison.Ordinal);
    }
}
