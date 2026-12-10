using Ample.Audio.Engine;
using Ample.Audio.Voice;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>The reverb 2.0 types, colour, early and late, width, modulation and freeze, with exact numbers.</summary>
public sealed class ReverbTypesTests
{
    private const int Rate = 44100;
    private const int Frames = Rate;

    private static readonly ReverbPatch Plain = new(1, 0, 0, 0, 1, 0, 0);

    private static readonly string[] Types = ["room", "hall", "plate", "chamber", "spring"];

    private static double[] Impulse()
    {
        double[] x = new double[Frames];
        x[0] = 10000;
        return x;
    }

    private static int First(double[] x) => Array.FindIndex(x, v => v != 0);

    [Theory]
    [InlineData("room", 1.0, 0)]
    [InlineData("hall", 1.8, 0)]
    [InlineData("plate", 0.55, 0)]
    [InlineData("chamber", 1.25, 0)]
    [InlineData("spring", 0.35, 0)]
    public void A_type_sets_the_length_of_the_combs_and_the_spring_adds_its_chain(string type, double scale, int chain)
    {
        double[] wet = ReverbTwo.Wet(Plain with { Type = type }, Impulse(), Rate, 50, false);
        int comb = ReverbTwo.CombLength(0, Rate, 50, false, scale);
        Assert.Equal(comb + 556 + 441 + 341 + 225 + chain, First(wet));
        Assert.Equal(scale, ReverbTwo.Shape(type).Length);
    }

    [Fact]
    public void The_types_differ_from_each_other_and_from_the_room()
    {
        double[][] all = [.. Types.Select(t => ReverbTwo.Wet(Plain with { Type = t, Damping = 0.3, Diffusion = 0.7 }, Impulse(), Rate, 50, false))];
        for (int a = 0; a < all.Length; a++)
        {
            for (int b = a + 1; b < all.Length; b++) Assert.NotEqual(all[a], all[b]);
        }

        Assert.Equal(ReverbTwo.Wet(Plain, Impulse(), Rate, 50, false), ReverbTwo.Wet(Plain with { Type = "room" }, Impulse(), Rate, 50, false));
    }

    [Fact]
    public void Colour_tilts_the_tail_by_the_difference_with_a_low_pass()
    {
        double[] flat = ReverbTwo.Wet(Plain with { Diffusion = 0.7 }, Impulse(), Rate, 50, false);
        double[] bright = ReverbTwo.Wet(Plain with { Diffusion = 0.7, Colour = 0.5 }, Impulse(), Rate, 50, false);
        double coefficient = 1 - EngineMath.Exp(-2 * Math.PI * 2000 / Rate), lp = 0;
        for (int i = 0; i < flat.Length; i++)
        {
            lp += coefficient * (flat[i] - lp);
            Assert.Equal(flat[i] + (0.5 * (flat[i] - lp)), bright[i], 9);
        }

        double[] dark = ReverbTwo.Wet(Plain with { Diffusion = 0.7, Colour = -1 }, Impulse(), Rate, 50, false);
        double[] high = flat.Zip(flat.Skip(1)).Select(p => p.Second - p.First).ToArray();
        double Energy(double[] x) => x.Zip(x.Skip(1)).Sum(p => (p.Second - p.First) * (p.Second - p.First));
        Assert.True(Energy(dark) < Energy(flat) && Energy(flat) < Energy(bright) && high.Length > 0);
    }

    [Fact]
    public void Early_reflections_are_six_taps_and_late_is_the_tail()
    {
        double[] early = ReverbTwo.Wet(Plain with { Early = 1, Late = 0 }, Impulse(), Rate, 50, false);
        int[] at = [309, 573, 838, 1191, 1588, 2073];
        double[] gain = [0.7, -0.55, 0.45, -0.4, 0.3, -0.25];
        for (int k = 0; k < at.Length; k++) Assert.Equal(10000 * gain[k], early[at[k]], 9);
        Assert.Equal(6, early.Count(v => v != 0));
        double[] right = ReverbTwo.Wet(Plain with { Early = 1, Late = 0 }, Impulse(), Rate, 50, true);
        Assert.Equal(10000 * 0.7, right[(int)Math.Round((7 + 1.3) * Rate / 1000.0)], 9);
        double[] tail = ReverbTwo.Wet(Plain, Impulse(), Rate, 50, false), half = ReverbTwo.Wet(Plain with { Late = 0.5 }, Impulse(), Rate, 50, false);
        for (int i = 0; i < Frames; i += 97) Assert.Equal(tail[i] * 0.5, half[i], 9);
        double[] both = ReverbTwo.Wet(Plain with { Early = 1, Late = 1 }, Impulse(), Rate, 50, false);
        Assert.Equal(tail[309] + (10000 * 0.7), both[309], 9);
    }

    [Fact]
    public void Freeze_keeps_new_sound_out_and_holds_the_tail()
    {
        ReverbPatch quick = Plain with { Seconds = 0.1, Diffusion = 0.7 };
        double[] free = ReverbTwo.Wet(quick, Impulse(), Rate, 50, false);
        double[] held = ReverbTwo.Wet(quick, Impulse(), Rate, 50, false, i => i >= 4000 ? 1 : 0);
        double Late(double[] x) => x.Skip(Rate / 2).Sum(v => v * v);
        Assert.True(Late(held) > 1000 * Late(free), $"{Late(held)} against {Late(free)}");
        Assert.Equal(free[..4000], held[..4000]);
        Assert.All(ReverbTwo.Wet(quick, Impulse(), Rate, 50, false, _ => 1), v => Assert.Equal(0, v));
    }

    [Fact]
    public void Modulation_moves_the_comb_times_and_still_gives_the_same_bytes()
    {
        ReverbPatch still = Plain with { Diffusion = 0.7 };
        double[] a = ReverbTwo.Wet(still, Impulse(), Rate, 50, false);
        Assert.Equal(a, ReverbTwo.Wet(still with { ModRateHz = 0.5, ModDepthMs = 0 }, Impulse(), Rate, 50, false));
        Assert.Equal(a, ReverbTwo.Wet(still with { ModRateHz = 0, ModDepthMs = 2 }, Impulse(), Rate, 50, false));
        double[] moved = ReverbTwo.Wet(still with { ModRateHz = 0.5, ModDepthMs = 2 }, Impulse(), Rate, 50, false);
        Assert.NotEqual(a, moved);
        Assert.Equal(moved, ReverbTwo.Wet(still with { ModRateHz = 0.5, ModDepthMs = 2 }, Impulse(), Rate, 50, false));
    }

    private static string Song(string body) =>
        "composition \"x\" { ample 1  tempo 120  master-seed 7 }\n\nreverb v {\n" + body + "}\n\nmaster out {\n  from v.audio -> audio\n}\n";

    private static async Task<(short[] Left, short[] Right)> Render(string sections)
    {
        short[] left = new short[Frames], right = new short[Frames];
        left[0] = 10000;
        right[0] = -6000;
        AmpleDocument doc;
        using (IDisposable gate = SyntaxGate.Use(SyntaxGate.Implemented)) doc = Parser.Parse(Song("  mix 100 %\n" + sections), EngineRig.Spec);
        Assert.DoesNotContain(doc.Diagnostics, d => d.Severity == Severity.Error);
        RenderRequest request = new(doc.Blocks.Single(b => b.Name == "v"), EngineRig.Spec.Templates["reverb"], Rate, Frames, 1, 1, new HashSet<int> { 1 },
            new Dictionary<string, byte[]> { ["in"] = StereoWav.Encode(new StereoBuffer(left, right), Rate) }, 1, Path.GetTempPath());
        byte[] audio = (await BuiltInRenderers.All.First(r => r.BlockType == "reverb").RenderAsync(request, CancellationToken.None)).Single(o => o.Role == "out").Data;
        StereoBuffer take = StereoWav.Decode(audio).Buffer;
        return (take.Left, take.Right);
    }

    [Fact]
    public async Task Width_scales_the_side_signal_of_the_room_and_the_block_reads_every_option()
    {
        (short[] l0, short[] r0) = await Render("  room { dry 0 % }\n  image { width 0 % }\n");
        Assert.Equal(l0, r0);
        (short[] l1, short[] r1) = await Render("  room { dry 0 % }\n");
        (short[] l100, short[] r100) = await Render("  room { dry 0 % }\n  image { width 100 % }\n");
        Assert.Equal(l1, l100);
        Assert.Equal(r1, r100);
        (short[] l2, short[] r2) = await Render("  room { dry 0 % }\n  image { width 200 % }\n");
        for (int i = 0; i < Frames; i += 101)
        {
            double mid = (l1[i] + r1[i]) / 2.0, side = (l1[i] - r1[i]) / 2.0;
            Assert.InRange(l2[i], Math.Round(mid + (2 * side)) - 2, Math.Round(mid + (2 * side)) + 2);
        }

        (short[] lt, _) = await Render("  room { dry 0 %  type spring  freeze 50 % }\n  tone { colour -30 % }\n  reflections { early 40 %  late 80 % }\n  modulation { rate 0.4 Hz  depth 1 ms }\n");
        Assert.Contains(lt, v => v != 0);
        await Assert.ThrowsAnyAsync<Exception>(() => Render("  room { type cathedral }\n"));
    }
}
