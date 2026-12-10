using Ample.Audio.Engine;
using Ample.Audio.Voice;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>
/// The STK flavour of Freeverb (<c>freeverb { flavour stk }</c>) against the STK sources (thestk/stk 6aacd35: FreeVerb, Delay, OnePole, Stk) compiled with
/// g++: the doubles of both sides of every frame give the pinned checksums bit for bit, at 44.1, 48 and 22.05 kHz, with and without freeze.
/// </summary>
public sealed class ReverbFreeverbStkTests
{
    // the test signal of the reference driver (the same as ReverbFreeverbTests): a 16-bit noise burst on each side, then silence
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

    // FNV-1a 64 over the bits of the left and the right double (full scale 1.0) of every frame, as the driver does
    private static string Hash(double[] l, double[] r)
    {
        ulong h = 14695981039346656037;
        void Add(double v)
        {
            ulong b = BitConverter.DoubleToUInt64Bits(v);
            for (int k = 0; k < 8; k++)
            {
                h ^= (b >> (8 * k)) & 0xff;
                h *= 1099511628211;
            }
        }

        for (int i = 0; i < l.Length; i++)
        {
            Add(l[i] / 32768);
            Add(r[i] / 32768);
        }

        return h.ToString("x16", System.Globalization.CultureInfo.InvariantCulture);
    }

    // the numbers come from FreeVerb.cpp/.h, Delay.cpp, OnePole.cpp and Stk.cpp of STK 6aacd35 built with g++ 13 (-O0 and -O2, -ffp-contract=off) and a
    // driver that sets the rate, makes one FreeVerb, sets the knobs (none for the constructor's start values), and ticks the signal frame by frame
    [Theory]
    [InlineData(44100, 0.75, 0.25, 0.75, 1.0, 0, "32272831acb14317", 0.084617405862010053, -0.0084006202628707002, 0.00041272988729044232)]
    [InlineData(44100, 0.5, 0.5, 0.75, 1.0, 0, "cef3e1a7a4bca6b2", 0.091091989715553462, 0.00059924692676785593, -6.5563749958288917e-06)]
    [InlineData(44100, 0.9, 0.2, 0.4, 0.3, 0, "be09934d3a9de7ec", 0.10444643722749847, -0.0003986766826984834, 0.00020956302543465163)]
    [InlineData(44100, 0.7, 0.6, 1.0, 0.8, 30000, "1cd14776fca03af3", 0.06451999286709019, -0.021970158284575814, 0.020810836482808633)]
    [InlineData(48000, 0.75, 0.25, 0.75, 1.0, 0, "8adad6543c0e291b", -0.13160330167417744, 0.038389877639314368, 0.0036667507747974357)]
    [InlineData(22050, 0.6, 0.3, 0.5, 0.5, 0, "bc3ec61a9c2d5555", 0.18963976814287362, -0.00043825012605518501, -2.1340972923475545e-07)]
    public void The_stk_flavour_gives_the_doubles_of_STK_bit_for_bit(
        int rate, double room, double damp, double mix, double width, int freezeAt, string hash, double at12345, double right50000, double last)
    {
        (double[] l, double[] r) = Signal();
        FreeverbKnobs k = new(room, damp, width, Flavour: "stk", Mix: mix);
        (double[] yl, double[] yr) = ReverbFreeverbStk.Process(k, l, r, rate, i => freezeAt > 0 && i >= freezeAt ? 1 : 0);
        Assert.Equal(hash, Hash(yl, yr));
        Assert.Equal(at12345, yl[12345] / 32768);
        Assert.Equal(right50000, yr[50000] / 32768);
        Assert.Equal(last, yl[^1] / 32768);
    }

    [Fact]
    public void The_lengths_are_floored_at_other_rates_and_the_spread_is_not_scaled()
    {
        Assert.Equal(1617, ReverbFreeverbStk.Length(1617, 44100));
        Assert.Equal(1760, ReverbFreeverbStk.Length(1617, 48000));   // 1759.99...
        Assert.Equal(112, ReverbFreeverbStk.Length(225, 22050));     // 112.5
        Assert.Equal([225, 556, 441, 341], ReverbFreeverbStk.AllPasses);
    }

    [Fact]
    public void The_mix_divides_the_dry_level_by_the_new_wet_one_as_update_does()
    {
        // wet 3 x 0.5 = 1.5, dry 2 x 0.5 = 1: wet = 1.5 / 2.5 = 0.6, dry = 1 / (0.6 + 1) = 0.625 (not 0.4)
        ReverbFreeverbStk.Coefficients c = ReverbFreeverbStk.Update(0.5, 0.5, 1, 0.5, false);
        Assert.Equal(0.6, c.Wet1, 15);
        Assert.Equal(0.625, c.Dry, 15);
        Assert.Equal(0.84, c.Feedback, 15);
        ReverbFreeverbStk.Coefficients held = ReverbFreeverbStk.Update(0.5, 0.5, 1, 0.5, true);
        Assert.Equal((1.0, 1.0, 0.0), (held.Feedback, held.B0, held.Gain));
    }

    private const int Rate = 44100;

    private static string Song(string body) =>
        "composition \"x\" { ample 1  tempo 120  master-seed 7 }\n\nreverb v {\n" + body + "}\n\nmaster out {\n  from v.audio -> audio\n}\n";

    private static AmpleDocument Parse(string text)
    {
        using IDisposable gate = SyntaxGate.Use(SyntaxGate.Implemented);
        return Parser.Parse(text, EngineRig.Spec);
    }

    private static FreeverbKnobs Knobs(string body) =>
        SynthPatchReader.ReadReverb(
            "v", Parse(Song(body)).Blocks.Single(b => b.Name == "v").Sections, EngineRig.Spec.Templates["reverb"].Sections).Freeverb!;

    [Fact]
    public void A_song_with_flavour_stk_starts_at_the_STK_defaults_and_jezar_keeps_its_own()
    {
        FreeverbKnobs stk = Knobs("  room { model freeverb }\n  freeverb { flavour stk }\n");
        Assert.Equal(("stk", 0.75, 0.25, 0.75, 1.0), (stk.Flavour, stk.RoomSize, stk.Damping, stk.Mix, stk.Width));
        FreeverbKnobs written = Knobs("  room { model freeverb }\n  freeverb { flavour stk  room-size 0.4  damping 0.9  mix 0.2 }\n");
        Assert.Equal((0.4, 0.9, 0.2), (written.RoomSize, written.Damping, written.Mix));
        FreeverbKnobs jezar = Knobs("  room { model freeverb }\n");
        Assert.Equal(("jezar", 0.5, 0.5), (jezar.Flavour, jezar.RoomSize, jezar.Damping));
    }

    [Fact]
    public void The_language_names_the_knob_the_flavour_does_not_read()
    {
        // AMP2106 (an option the chosen model does not read) is a warning since #2368; the rest of the errors stay errors
        static IEnumerable<Diagnostic> Errors(string body) =>
            Parse(Song(body)).Diagnostics.Where(d => d.Severity == Severity.Error || d.Code == "AMP2106");
        Assert.Empty(Errors("  room { model freeverb }\n  freeverb { flavour stk  mix 0.5  width 0.5 }\n"));
        Assert.Contains(Errors("  room { model freeverb }\n  freeverb { flavour stk  wet 0.5 }\n"), d => d.Code == "AMP2106" && d.Message.Contains("wet", StringComparison.Ordinal));
        Assert.Contains(Errors("  room { model freeverb }\n  freeverb { flavour stk  dry 0.5 }\n"), d => d.Code == "AMP2106" && d.Message.Contains("dry", StringComparison.Ordinal));
        Assert.Contains(Errors("  room { model freeverb }\n  freeverb { mix 0.5 }\n"), d => d.Code == "AMP2106" && d.Message.Contains("mix", StringComparison.Ordinal));
        Assert.Contains(Parse(Song("  room { model freeverb }\n  freeverb { flavour moog }\n")).Diagnostics, d => d.Severity == Severity.Error);
    }

    [Fact]
    public async Task The_block_with_flavour_stk_is_the_model_rounded_to_16_bits()
    {
        short[] l = new short[Rate * 2], r = new short[Rate * 2];
        for (int i = 0; i < 8000; i++)
        {
            l[i] = (short)((i % 211) * 40 * (i % 3 == 0 ? 1 : -1));
            r[i] = (short)((i % 97) * 50);
        }

        const string body = "  room { model freeverb }\n  freeverb { flavour stk  room-size 0.8  width 0.7  mix 0.4 }\n";
        BlockNode block = Parse(Song(body)).Blocks.Single(b => b.Name == "v");
        RenderRequest request = new(block, EngineRig.Spec.Templates["reverb"], Rate, Rate, 1, 2, new HashSet<int>(Enumerable.Range(1, 8)),
            new Dictionary<string, byte[]> { ["in"] = StereoWav.Encode(new StereoBuffer(l, r), Rate) }, 1, Path.GetTempPath());
        byte[] audio = (await BuiltInRenderers.All.First(x => x.BlockType == "reverb").RenderAsync(request, CancellationToken.None))
            .Single(o => o.Role == "out").Data;
        StereoBuffer built = StereoWav.Decode(audio).Buffer;
        (double[] yl, double[] yr) = ReverbFreeverbStk.Process(
            new FreeverbKnobs(0.8, 0.25, 0.7, Flavour: "stk", Mix: 0.4), [.. l.Select(v => (double)v)], [.. r.Select(v => (double)v)], Rate, _ => 0);
        Assert.Equal(yl.Select(v => FixedAudio.Clip((long)Math.Round(v))), built.Left);
        Assert.Equal(yr.Select(v => FixedAudio.Clip((long)Math.Round(v))), built.Right);
        (double[] jl, _) = ReverbFreeverb.Process(new FreeverbKnobs(0.8, 0.25, 0.7), [.. l.Select(v => (double)v)], [.. r.Select(v => (double)v)], Rate, _ => 0);
        Assert.NotEqual(jl.Select(v => FixedAudio.Clip((long)Math.Round(v))), built.Left);
    }
}
