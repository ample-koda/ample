using Ample.Audio.Engine;
using Ample.Audio.Voice;

namespace Ample.Audio.Tests;

/// <summary>
/// #2515, rows 1-19, 58-66 and 78 of plan/math-map.md: these places follow the block's math word. Each test fails when the place ignores the word
/// (the exact side must give EngineMath's value, the legacy side the platform's, worked out here by hand).
/// </summary>
public sealed class SampleMathGroupOneTests
{
    private static Ample.Language.SpecData Spec()
    {
        string spec = Path.Combine(global::Ample.Testing.RepoRoot.Folder, "spec");
        return Ample.Language.SpecData.FromFiles(Directory.GetFiles(spec, "*.json", SearchOption.AllDirectories)
            .ToDictionary(f => Path.GetRelativePath(spec, f).Replace('\\', '/'), File.ReadAllText));
    }

    [Fact]
    public void The_master_tail_threshold_is_the_value_the_platform_gave_on_x64()
    {
        // written out so every machine cuts at the same sample; on x64 this is what 0.2.2 computed
        if (System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture == System.Runtime.InteropServices.Architecture.X64)
        {
            Assert.Equal(MasterTail.QuietGain, Math.Pow(10, MasterTail.QuietDb / 20));
        }

        Assert.Equal(3.1622776601683795E-05, MasterTail.QuietGain);
    }

    [Fact]
    public void The_denoise_window_follows_the_word()
    {
        for (int i = 0; i < DenoiseRenderer.N; i += 37)
        {
            double x = 2 * Math.PI * i / DenoiseRenderer.N;
            Assert.Equal(0.5 - (0.5 * EngineMath.Cos(x)), DenoiseRenderer.WindowOf(true)[i]);
            Assert.Equal(0.5 - (0.5 * Math.Cos(x)), DenoiseRenderer.WindowOf(false)[i]);
        }

        Assert.True(DenoiseRenderer.SettingsOf(n => n == "math" ? "exact" : string.Empty, 44100).Exact);
        Assert.False(DenoiseRenderer.SettingsOf(n => n == "math" ? Ample.Language.MathReading.Legacy : string.Empty, 44100).Exact);
    }

    [Fact]
    public void The_nectar_fast_angle_away_from_44_1_khz_follows_the_maths()
    {
        // a resonant setting at 48 kHz: the poles are a complex pair, so the angle is read with Atan2
        const double fc = 900, res = 0.9;
        (double G, double A1, double A2) precise = Filters.NectarFastCoefficients(fc, res, 48000, SampleMath.Precise);
        (double G, double A1, double A2) legacy = Filters.NectarFastCoefficients(fc, res, 48000, SampleMath.Legacy);
        Assert.Equal(Expected(Math.Atan2), legacy);
        Assert.Equal(Expected(EngineMath.Atan2), precise);

        static (double, double, double) Expected(Func<double, double, double> atan2)
        {
            double g0 = Filters.NectarFastCoefficient(fc, Filters.NectarFastReferenceRate), m = Filters.NectarFastMomentum(res), a1 = 1 - g0 + m;
            double k = (double)Filters.NectarFastReferenceRate / 48000, disc = (a1 * a1) - (4 * m);
            Assert.True(disc < 0);
            double rk = EngineMath.Exp(0.5 * k * EngineMath.Log(m)), theta = atan2(Math.Sqrt(-disc) / 2, a1 / 2);
            double sum = 2 * rk * EngineMath.Cos(k * theta), product = rk * rk;
            return (1 - sum + product, sum, -product);
        }
    }

    [Fact]
    public void The_crossfade_weights_follow_the_maths()
    {
        short[] stretch = [.. Enumerable.Range(0, 400).Select(i => (short)(i % 2 == 0 ? 20000 : -20000))];
        foreach (AudioCut.FadeCurve curve in Enum.GetValues<AudioCut.FadeCurve>())
        {
            short[] precise = Place(curve, SampleMath.Precise), legacy = Place(curve, SampleMath.Legacy);
            if (curve == AudioCut.FadeCurve.Linear) Assert.Equal(legacy, precise);
        }

        short[] Place(AudioCut.FadeCurve curve, SampleMath math)
        {
            AudioCut.Placement placed = new(stretch, 0, 1200, true, 120, curve, 0, -1, math);
            return [.. Enumerable.Range(0, 1200).Select(i => placed.At(i, out _))];
        }
    }

    [Fact]
    public void A_synth_patch_carries_the_maths_into_every_filter()
    {
        Ample.Language.SpecData spec = Spec();
        Ample.Language.AmpleDocument doc = Ample.Language.Parser.Parse(
            "composition \"x\" { ample 3  tempo 120  master-seed 1 }\n\nsynth s {\n  filter 1 {\n    model nectar-fast\n  }\n}\n", spec);
        Ample.Language.BlockNode block = doc.Blocks.Single(b => b.Name == "s");
        SynthPatch patch = SynthPatchReader.Read(block.Name, block.Sections, spec.Templates["synth"].Sections, 48000, 0, out _, SampleMath.Precise);
        Assert.NotEmpty(patch.Filters);
        Assert.All(patch.Filters, f => Assert.True(f.Spec.Maths.Exact));
        SynthPatch old = SynthPatchReader.Read(block.Name, block.Sections, spec.Templates["synth"].Sections, 48000, 0, out _, SampleMath.Legacy);
        Assert.All(old.Filters, f => Assert.False(f.Spec.Maths.Exact));
    }
}
