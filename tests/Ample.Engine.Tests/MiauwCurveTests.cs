using Ample.Audio.Engine;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>Curves on the number parameters of the miauw block (before: written, never heard). Per-sample ones follow every sample; attack, decay and glide are read at each note start.</summary>
public sealed class MiauwCurveTests
{
    private const int Rate = 16000;

    private static double Energy(short[] s, int from, int count) => s.Skip(from).Take(count).Sum(x => (double)x * x);

    private static async Task<short[]> RenderAsync(string lines, string notes)
    {
        string song = "composition \"x\" { ample 1  tempo 120  master-seed 7 }\n\nmiauw cat {\n" + lines + "}\n";
        BlockNode block = Parser.Parse(song, EngineRig.Spec).Blocks.Single(b => b.Name == "cat");
        Dictionary<string, byte[]> inputs = new() { ["notes"] = System.Text.Encoding.UTF8.GetBytes(notes) };
        RenderRequest request = new(block, EngineRig.Spec.Templates["miauw"], Rate, 2 * Rate, 1, 2, new HashSet<int> { 1, 2 }, inputs, 1, Path.GetTempPath());
        IReadOnlyList<RenderOutput> outputs = await new MiauwRenderer().RenderAsync(request, CancellationToken.None);
        return Wav.Decode(outputs.Single(o => o.Role == "audio").Data).Samples;
    }

    private const string Held = "{\"notes\":[{\"bar\":1,\"beat\":0,\"beats\":8,\"pitch\":60,\"velocity\":100}]}";

    [Fact]
    public async Task A_curve_on_the_gain_fades_the_cat_in_over_the_second_bar()
    {
        short[] fade = await RenderAsync("  gain auto(1:0, 2:0.7)\n", Held);
        short[] flat = await RenderAsync("  gain 0.7\n", Held);
        Assert.NotEqual(flat, fade);
        Assert.True(Energy(fade, 2000, 4000) < 0.2 * Energy(flat, 2000, 4000));
    }

    [Fact]
    public async Task A_curve_on_the_noise_changes_the_sound_over_time()
    {
        short[] hiss = await RenderAsync("  noise auto(1:0, 2:1)\n", Held);
        short[] clean = await RenderAsync("  noise 0\n", Held);
        Assert.Equal(clean.Take(20), hiss.Take(20));
        Assert.NotEqual(clean.Skip(Rate + 2000).Take(4000), hiss.Skip(Rate + 2000).Take(4000));
    }

    [Fact]
    public async Task The_attack_is_read_at_each_note_start()
    {
        string notes = "{\"notes\":[{\"bar\":1,\"beat\":0,\"beats\":2,\"pitch\":60,\"velocity\":100},{\"bar\":1,\"beat\":2,\"beats\":2,\"pitch\":60,\"velocity\":100}]}";
        // a long attack at the first note start and a short one at the second note start (the curve changes at bar 1.5)
        short[] curved = await RenderAsync("  attack auto(1:0.9, 1.4:0.9, 1.5:0.001)\n  decay 0.5\n", notes);
        short[] slow = await RenderAsync("  attack 0.9\n  decay 0.5\n", notes);
        short[] quick = await RenderAsync("  attack 0.001\n  decay 0.5\n", notes);
        Assert.Equal(slow.Take(Rate / 2), curved.Take(Rate / 2));
        Assert.True(Energy(curved, Rate + 1500, 3000) > 1.5 * Energy(slow, Rate + 1500, 3000), "the second note comes in fast");
    }
}
