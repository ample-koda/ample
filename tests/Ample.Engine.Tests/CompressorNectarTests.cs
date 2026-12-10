using Ample.Audio.Engine;
using Ample.Core.Abstractions;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>
/// The compressor <c>mode nectar</c> against the numbers measured in kit 38 (plan/flp-import/compressor-nectar.md): a 220 Hz tone at RMS -18 dBFS,
/// threshold -24 dB, ratio 4, through the 1.x path (no sections) and the 2.0 path (with sections).
/// </summary>
public sealed class CompressorNectarTests
{
    private const int Rate = 44100;
    private const double Tolerance = 0.3;
    private static readonly double Amplitude = Math.Pow(10, -18 / 20.0) * Math.Sqrt(2) * 32768;

    private static string Song(string body) =>
        "composition \"x\" { ample 1  tempo 120  master-seed 7 }\n\ncompressor c {\n" + body + "}\n\nmaster out {\n  from c.audio -> audio\n}\n";

    private static string Body(double attack, double release, string extra = "", double threshold = -24) =>
        FormattableString.Invariant($"  threshold {threshold} dB\n  ratio 4\n  attack {attack} ms\n  release {release} ms\n  mode nectar\n{extra}");

    // the tone, louder part first; after `loud` frames the tone is at `quietDb` (RMS)
    private static short[] Tone(int frames, int loud, double quietDb = -18)
    {
        double quiet = Math.Pow(10, quietDb / 20) * Math.Sqrt(2) * 32768;
        return [.. Enumerable.Range(0, frames).Select(i => (short)Math.Round((i < loud ? Amplitude : quiet) * Math.Sin(2 * Math.PI * 220 * i / Rate)))];
    }

    private static async Task<short[]> Render(string body, short[] wave)
    {
        using IDisposable gate = SyntaxGate.Use(SyntaxGate.Implemented);
        BlockNode block = Parser.Parse(Song(body), EngineRig.Spec).Blocks.Single(b => b.Name == "c");
        bool sections = block.Sections.Count > 0;
        Dictionary<string, byte[]> inputs = new() { ["in"] = sections ? StereoWav.Encode(new StereoBuffer(wave, wave), Rate) : Wav.Encode(wave, Rate) };
        RenderRequest request = new(block, EngineRig.Spec.Templates["compressor"], Rate, wave.Length, 1, 1, new HashSet<int> { 1 }, inputs, 1, Path.GetTempPath());
        byte[] audio = (await BuiltInRenderers.All.First(r => r.BlockType == "compressor").RenderAsync(request, CancellationToken.None)).Single(o => o.Role == "out").Data;
        return sections ? StereoWav.Decode(audio).Buffer.Left : Wav.Decode(audio).Samples;
    }

    // the gain in dB as the ratio of the RMS of output and input over [from, to)
    private static double RmsGainDb(short[] input, short[] output, int from, int to)
    {
        double i = 0, o = 0;
        for (int n = from; n < to; n++)
        {
            i += (double)input[n] * input[n];
            o += (double)output[n] * output[n];
        }

        return 10 * Math.Log10(o / i);
    }

    // the gain in dB at the frame nearest `ms` where the input is near a peak (so the rounding of the samples hardly counts)
    private static double GainAtDb(short[] input, short[] output, double ms)
    {
        int at = (int)Math.Round(ms * Rate / 1000), peak = input.Skip(at).Take(Rate / 220).Max(v => Math.Abs((int)v));
        for (int d = 0; ; d++)
        {
            foreach (int n in new[] { at - d, at + d })
            {
                if (n >= 0 && n < input.Length && Math.Abs((int)input[n]) >= 0.9 * peak) return 20 * Math.Log10((double)output[n] / input[n]);
            }
        }
    }

    [Theory]
    [InlineData(2, 54, -6.50)]
    [InlineData(16, 54, -5.44)]
    [InlineData(50, 54, -4.43)]
    [InlineData(16, 200, -6.14)]
    public async Task A_steady_tone_is_turned_down_as_measured(double attack, double release, double expected)
    {
        short[] tone = Tone(Rate, Rate);
        short[] flat = await Render(Body(attack, release), tone);
        double gain = RmsGainDb(tone, flat, Rate - (Rate / 5), Rate);
        Assert.InRange(gain, expected - Tolerance, expected + Tolerance);

        // the 2.0 path (a block with sections) gives the same gain
        short[] sections = await Render(Body(attack, release, "  curve { knee type }\n"), tone);
        Assert.InRange(RmsGainDb(tone, sections, Rate - (Rate / 5), Rate) - gain, -0.02, 0.02);
    }

    [Theory]
    [InlineData(2, -0.69)]
    [InlineData(5, -1.88)]
    [InlineData(10, -3.16)]
    [InlineData(20, -4.56)]
    public async Task The_attack_follows_the_measured_curve(double ms, double expected)
    {
        short[] tone = Tone(Rate / 4, Rate / 4);
        short[] output = await Render(Body(16, 54), tone);
        Assert.InRange(GainAtDb(tone, output, ms), expected - Tolerance, expected + Tolerance);
    }

    [Theory]
    [InlineData(54, -0.40)]
    [InlineData(200, -0.45)]
    public async Task The_release_is_90_percent_back_at_the_written_time(double release, double expected)
    {
        int loud = Rate / 2;
        short[] tone = Tone(Rate, loud, -40);
        short[] output = await Render(Body(16, release), tone);
        Assert.InRange(GainAtDb(tone, output, (loud * 1000.0 / Rate) + release), expected - 0.1, expected + 0.1);
    }

    [Fact]
    public async Task A_written_knee_counts_and_no_knee_is_the_5_5_db_knee()
    {
        short[] tone = Tone(Rate / 2, Rate / 2);
        // threshold -14 dB: the tone sits at the corner, where only a knee reduces
        short[] standard = await Render(Body(16, 54, threshold: -14), tone), hard = await Render(Body(16, 54, "  knee 0 dB\n", -14), tone);
        Assert.True(RmsGainDb(tone, standard, Rate / 4, Rate / 2) - RmsGainDb(tone, hard, Rate / 4, Rate / 2) < -0.1, "the 5.5 dB knee reduces at the corner");

        // the 1.x path without a knee is the same as knee 5.5 dB written, and not the same as 3 dB (the law before kit 38)
        Assert.Equal(standard, await Render(Body(16, 54, "  knee 5.5 dB\n", -14), tone));
        Assert.NotEqual(standard, await Render(Body(16, 54, "  knee 3 dB\n", -14), tone));
        short[] sectionsHard = await Render(Body(16, 54, "  curve { knee 0 dB }\n", -14), tone);
        Assert.InRange(RmsGainDb(tone, sectionsHard, Rate / 4, Rate / 2) - RmsGainDb(tone, hard, Rate / 4, Rate / 2), -0.02, 0.02);
    }

    [Theory]
    [InlineData("")]
    [InlineData("  curve { knee type }\n")]
    public async Task Mode_nectar_still_takes_every_option_it_has(string form)
    {
        // a preset that is still adjusted by its options: each one changes the sound, without and with sections
        short[] tone = Tone(Rate / 4, Rate / 4);
        string Nectar(string threshold = "-24 dB", string ratio = "4", string attack = "16 ms", string release = "54 ms", string extra = "") =>
            $"  threshold {threshold}\n  ratio {ratio}\n  attack {attack}\n  release {release}\n  mode nectar\n{extra}{form}";
        short[] baseline = await Render(Nectar(), tone);
        string knee = form.Length == 0 ? Nectar(extra: "  knee 12 dB\n") : Nectar().Replace("knee type", "knee 12 dB", StringComparison.Ordinal);
        List<string> variants =
        [
            Nectar(threshold: "-30 dB"), Nectar(ratio: "8"), Nectar(attack: "2 ms"), Nectar(release: "300 ms"), Nectar(extra: "  makeup 3 dB\n"), knee,
        ];
        if (form.Length > 0) variants.Add(Nectar(extra: "  output { mix 50 % }\n"));
        foreach (string variant in variants) Assert.NotEqual(baseline, await Render(variant, tone));
    }

    [Theory]
    [InlineData("  detector { mode rms }\n", "detector mode")]
    [InlineData("  time { hold 5 ms }\n", "time hold")]
    [InlineData("  curve { type vintage }\n", "curve type")]
    [InlineData("  curve { range 6 dB }\n", "curve range")]
    public async Task Mode_nectar_refuses_what_it_does_not_use(string extra, string named)
    {
        AmpleException e = await Assert.ThrowsAsync<AmpleException>(() => Render(Body(16, 54, extra), Tone(4410, 4410)));
        Assert.Contains($"mode nectar does not use {named}", e.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Mode_nectar_refuses_a_ratio_under_1()
    {
        AmpleException e = await Assert.ThrowsAsync<AmpleException>(
            () => Render("  ratio 0.5\n  mode nectar\n  curve { knee type }\n", Tone(4410, 4410)));
        Assert.Contains("(mode nectar)", e.Message, StringComparison.Ordinal);
    }
}
