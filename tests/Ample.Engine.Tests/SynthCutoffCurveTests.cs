using Ample.Audio.Engine;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>The cutoff and the gain of the synth block follow auto, lfo and env curves (before: read as one fixed number, the curve was ignored).</summary>
public sealed class SynthCutoffCurveTests
{
    private const int Rate = 16000;

    private static Task<short[]> RenderAsync(string cutoff) => RenderAsync(cutoff, "-6 dB");

    private static async Task<short[]> RenderAsync(string cutoff, string gain)
    {
        string song = "composition \"x\" { ample 1  tempo 120  master-seed 7 }\n\nsynth s {\n  wave saw\n  cutoff " + cutoff + "\n  gain " + gain + "\n}\n";
        BlockNode block = Parser.Parse(song, EngineRig.Spec).Blocks.Single(b => b.Name == "s");
        string notes = "{\"notes\":[{\"bar\":1,\"beat\":0,\"beats\":8,\"pitch\":45,\"velocity\":100}]}";
        Dictionary<string, byte[]> inputs = new() { ["notes"] = System.Text.Encoding.UTF8.GetBytes(notes) };
        RenderRequest request = new(block, EngineRig.Spec.Templates["synth"], Rate, 4 * Rate, 1, 2, new HashSet<int> { 1, 2 }, inputs, 1, Path.GetTempPath());
        IReadOnlyList<RenderOutput> outputs = await new SynthRenderer().RenderAsync(request, CancellationToken.None);
        return Wav.Decode(outputs.Single(o => o.Role == "audio").Data).Samples;
    }

    private static double Energy(short[] s, int from, int count) => s.Skip(from).Take(count).Sum(x => (double)x * x);

    [Fact]
    public async Task A_curve_on_the_cutoff_opens_the_sound_in_the_second_bar()
    {
        short[] open = await RenderAsync("auto(1:200, 2:6000)");
        short[] shut = await RenderAsync("200");
        Assert.NotEqual(shut, open);
        Assert.True(Energy(open, 2 * Rate + 2000, 4000) > 1.3 * Energy(shut, 2 * Rate + 2000, 4000));
        Assert.True(Energy(open, 2000, 4000) < Energy(open, 2 * Rate + 2000, 4000));
    }

    [Fact]
    public async Task A_curve_that_stays_put_equals_the_fixed_value()
    {
        Assert.Equal(await RenderAsync("1000"), await RenderAsync("auto(1:1000, 3:1000)"));
    }

    [Fact]
    public async Task A_curve_on_the_gain_fades_the_sound_in_over_the_second_bar()
    {
        short[] fade = await RenderAsync("8000 Hz", "auto(1:-40, 2:-6)");
        short[] flat = await RenderAsync("8000 Hz", "-6 dB");
        Assert.NotEqual(flat, fade);
        Assert.True(Energy(fade, 2000, 4000) < 0.05 * Energy(flat, 2000, 4000), $"early {Energy(fade, 2000, 4000)} vs {Energy(flat, 2000, 4000)}");
        Assert.True(Energy(fade, (2 * Rate) + 2000, 4000) > 20 * Energy(fade, 2000, 4000), "the sound comes up over the second bar");
    }

    [Fact]
    public async Task An_lfo_on_the_cutoff_moves_it()
    {
        short[] moving = await RenderAsync("lfo(2, 200, 6000)");
        short[] shut = await RenderAsync("200");
        Assert.NotEqual(shut, moving);
        Assert.True(Energy(moving, 0, 64000) > 1.2 * Energy(shut, 0, 64000));
    }
}
