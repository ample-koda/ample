using Ample.Audio.Engine;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>The distortion of ample 3 shapes at four times the rate (oversample 4x); ample-legacy-v0.2.2 keeps the four points on a line of 0.2.2.</summary>
public sealed class DistortionOversampleTests
{
    private const int Rate = 44100;

    // 4990 Hz: 499 whole cycles in 0.1 s, so every harmonic and every folded tone falls on a bin of a 4410-point transform
    private static short[] Sine(double hz, double amplitude, int frames) =>
        [.. Enumerable.Range(0, frames).Select(i => (short)Math.Round(amplitude * 32767 * Math.Sin(2 * Math.PI * hz * i / Rate)))];

    // the block goes to the renderer as written (no AmpleVersions.ForBuild): the renderer reads the song version itself
    private static async Task<short[]> RenderAsync(string lines, short[] input, int version = AmpleVersions.Current)
    {
        string song = "composition \"x\" { ample " + version + "  tempo 120  master-seed 7 }\n\ndistortion b {\n" + lines + "}\n";
        BlockNode block = Parser.Parse(song, EngineRig.Spec).Blocks.Single(b => b.Name == "b");
        RenderRequest request = new(block, EngineRig.Spec.Templates["distortion"], Rate, Rate, 1, 1, new HashSet<int> { 1 },
            new Dictionary<string, byte[]> { ["in"] = Wav.Encode(input, Rate) }, 1, Path.GetTempPath())
        { AmpleVersion = version };
        IReadOnlyList<RenderOutput> outputs = await BuiltInRenderers.All.Single(r => r.BlockType == "distortion").RenderAsync(request, CancellationToken.None);
        return ChannelAudio.Decode(outputs.First(o => o.Role == "out").Data).Buffer.Left;
    }

    // the energy that is not on a harmonic of 4990 Hz (below 20 kHz) against the energy on them, in dB: the tones the clipping folded back
    private static double Inharmonic(short[] y)
    {
        const int N = 4410, From = 8820;
        double harmonic = 0, other = 0;
        for (int k = 1; k <= 2000; k++)
        {
            double re = 0, im = 0;
            for (int n = 0; n < N; n++)
            {
                double a = 2 * Math.PI * k * n / N;
                re += y[From + n] * Math.Cos(a);
                im -= y[From + n] * Math.Sin(a);
            }

            double power = (re * re) + (im * im);
            if (k % 499 == 0) harmonic += power;
            else other += power;
        }

        return 10 * Math.Log10(other / harmonic);
    }

    // level -3 dB: a band-limited clip rings about 1.2 dB over the clip level, and the 16-bit take would cut that again (at the base rate)
    private const string Clip = "  mode hard\n  drive 13 dB\n  tone 16000 Hz\n  level -3 dB\n  mix 100%\n";

    [Fact]
    public async Task Four_times_over_the_clipping_folds_far_less_back_than_the_old_shaping()
    {
        short[] input = Sine(4990, 0.5, Rate);
        double now = Inharmonic(await RenderAsync(Clip, input));
        double old = Inharmonic(await RenderAsync(Clip + "  oversample ample-legacy-v0.2.2\n", input));
        double written = Inharmonic(await RenderAsync(Clip + "  oversample 4x\n", input));
        Assert.True(now < -45, $"4x: folded tones {now:F1} dB under the harmonics, must be below -45 dB");
        Assert.True(old > -35, $"0.2.2: folded tones {old:F1} dB (measured about -29 dB)");
        Assert.Equal(now, written, 6);
    }

    [Fact]
    public async Task The_soft_curve_is_oversampled_too()
    {
        short[] input = Sine(4990, 0.9, Rate);
        const string Soft = "  mode soft\n  drive 24 dB\n  tone 16000 Hz\n  level -3 dB\n";
        double now = Inharmonic(await RenderAsync(Soft, input));
        double old = Inharmonic(await RenderAsync(Soft + "  oversample ample-legacy-v0.2.2\n", input));
        Assert.True(now < old - 15, $"4x {now:F1} dB against 0.2.2 {old:F1} dB");
    }

    // the build of 0.2.2, written out: four points on the line from the last sample, each clipped, their mean, the one-pole tone, the level
    [Fact]
    public async Task The_legacy_word_gives_the_samples_of_0_2_2()
    {
        short[] input = Sine(997, 0.7, Rate / 4);
        short[] got = await RenderAsync("  mode hard\n  drive 12 dB\n  tone 6000 Hz\n  level -3 dB\n  mix 100%\n  oversample ample-legacy-v0.2.2\n", input);
        long gain = 32768L * FixedAudio.GainFromCentiDb(1200) >> 15;
        long a = AudioEffects.CutoffCoefficientCenti(600000, Rate), state = 0;
        int level = FixedAudio.GainFromCentiDb(-300);
        for (int i = 0; i < input.Length; i++)
        {
            long previous = i > 0 ? input[i - 1] : 0, sum = 0;
            for (int k = 1; k <= 4; k++) sum += Math.Clamp((previous + ((input[i] - previous) * k >> 2)) * gain >> 15, -32767, 32767);
            state += a * ((sum >> 2) - state) >> 15;
            Assert.Equal(FixedAudio.Clip(state * level >> 15), got[i]);
        }
    }

    [Fact]
    public void A_constant_passes_the_filters_unchanged_and_nothing_moves_in_time()
    {
        int[] flat = [.. Enumerable.Repeat(1000, 400)];
        int[] driven = new int[flat.Length];
        DistortionOversampler.Run(flat, flat.Length, _ => 32768, true, driven);
        Assert.All(driven.Skip(60).Take(280), v => Assert.Equal(1000, v));

        int[] click = new int[400];
        click[200] = 20000;
        DistortionOversampler.Run(click, click.Length, _ => 32768, true, driven);
        int peak = Array.IndexOf(driven, driven.Max());
        Assert.Equal(200, peak);
        Assert.Equal(driven[199], driven[201]);   // linear phase: the same on both sides
    }

    [Fact]
    public void The_taps_are_symmetric_and_each_phase_sums_to_one()
    {
        Assert.Equal(65536, DistortionOversampler.Down.Sum());
        Assert.Equal(DistortionOversampler.Down, DistortionOversampler.Down.Reverse());
        Assert.All(DistortionOversampler.Up, phase => Assert.Equal(65536, phase.Sum()));
        Assert.Equal(DistortionOversampler.Up[0], DistortionOversampler.Up[0].Reverse());
        Assert.Equal(DistortionOversampler.Up[2], DistortionOversampler.Up[2].Reverse());
        Assert.Equal(DistortionOversampler.Up[1], DistortionOversampler.Up[3].Reverse());

        // the up phases are the down filter split in four, times four (within the rounding of a tap; the middle taps carry the rest of the sums)
        for (int j = 0; j < DistortionOversampler.Down.Length; j++)
        {
            Assert.InRange(DistortionOversampler.Up[j % 4][j / 4] - (4 * DistortionOversampler.Down[j]), -40, 40);
        }

        // at least 70 dB down from 24.5 kHz (the taps in 1/65536 set the floor) of 176.4 kHz, 0.1 dB at 16 kHz
        double Response(double hz)
        {
            double re = 0, im = 0;
            for (int j = 0; j < DistortionOversampler.Down.Length; j++)
            {
                re += DistortionOversampler.Down[j] / 65536.0 * Math.Cos(2 * Math.PI * hz * j / (4 * Rate));
                im += DistortionOversampler.Down[j] / 65536.0 * Math.Sin(2 * Math.PI * hz * j / (4 * Rate));
            }

            return 20 * Math.Log10(Math.Sqrt((re * re) + (im * im)));
        }

        Assert.InRange(Response(16000), -0.1, 0.1);
        for (int hz = 24500; hz < 2 * Rate; hz += 50) Assert.True(Response(hz) < -70, $"{hz} Hz: {Response(hz):F1} dB");
    }

    [Fact]
    public void The_step_of_ample_2_writes_the_old_shaping_into_a_plain_distortion_only()
    {
        BlockNode Block(string body) =>
            Parser.Parse("composition \"x\" { ample 2  tempo 120 }\n\ndistortion d {\n" + body + "}\n", EngineRig.Spec).Blocks.Single();
        BlockNode plain = DistortionVersions.KeepOldShaping(Block("  mode hard\n"));
        Assert.Equal("ample-legacy-v0.2.2", plain.Parameters.Single(p => p.Name == "oversample").Value);
        BlockNode written = Block("  oversample 4x\n");
        Assert.Same(written, DistortionVersions.KeepOldShaping(written));
        BlockNode model = Block("  saturation { model density3 }\n");
        Assert.Same(model, DistortionVersions.KeepOldShaping(model));
    }

    [Theory]
    [InlineData(1, "  mode hard\n", "ample-legacy-v0.2.2")]
    [InlineData(2, "  mode hard\n", "ample-legacy-v0.2.2")]
    [InlineData(2, "  mode hard\n  saturation { model ample }\n", "ample-legacy-v0.2.2")]   // a section: read as ample 2, the step reaches it
    [InlineData(3, "  mode hard\n", null)]
    [InlineData(2, "  oversample 4x\n", "4x")]
    public void An_older_song_builds_its_distortion_with_the_old_shaping(int version, string body, string? expected)
    {
        AmpleDocument doc = Parser.Parse($"composition \"x\" {{ ample {version}  tempo 120 }}\n\ndistortion d {{\n{body}}}\n", EngineRig.Spec);
        BlockNode built = AmpleVersions.ForBuild(doc).Blocks.Single();
        Assert.Equal(expected, built.Parameters.LastOrDefault(p => p.Name == "oversample")?.Value);
    }

    // the same rows as clientside-distortion.test.mjs (legacyOversample)
    [Theory]
    [InlineData(null, 1, true)]
    [InlineData(null, 2, true)]
    [InlineData(null, 3, false)]
    [InlineData("", 2, true)]
    [InlineData("4x", 2, false)]
    [InlineData("ample-legacy-v0.2.2", 3, true)]
    [InlineData("\"4x\"  # written", 1, false)]
    public void The_word_decides_else_the_version(string? word, int version, bool legacy) =>
        Assert.Equal(legacy, DistortionVersions.IsLegacyOversample(word, version));

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task An_older_distortion_that_reaches_the_renderer_without_the_step_shapes_as_0_2_2(int version)
    {
        short[] input = Sine(997, 0.7, Rate / 8);
        const string Lines = "  mode hard\n  drive 18 dB\n  tone 9000 Hz\n  mix 100%\n";
        short[] raw = await RenderAsync(Lines, input, version);
        Assert.Equal(await RenderAsync(Lines + "  oversample ample-legacy-v0.2.2\n", input), raw);
        Assert.NotEqual(await RenderAsync(Lines, input), raw);
    }

    [Fact]
    public void A_block_with_sections_reads_as_ample_2_and_a_written_word_wins()
    {
        BlockNode Block(string body) => Parser.Parse("composition \"x\" { ample 1  tempo 120 }\n\ndistortion d {\n" + body + "}\n", EngineRig.Spec).Blocks.Single();
        Assert.True(DistortionVersions.IsLegacyOversample(Block("  mode hard\n"), 1));
        Assert.True(DistortionVersions.IsLegacyOversample(Block("  saturation { model ample }\n"), 2));
        Assert.False(DistortionVersions.IsLegacyOversample(Block("  mode hard\n"), 3));
        Assert.Equal("4x", DistortionVersions.OversampleOf(Block("  oversample 4x\n"), 1));
    }
}
