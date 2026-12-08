using Ample.Audio.Engine;

namespace Ample.Core.Tests;

/// <summary>Curves on the number parameters of the delay-llama (before: written, never heard). Per-sample ones follow every sample; envelope and glide times are read at each note start.</summary>
public sealed class DelayLlamaCurveTests
{
    private const int Rate = 22050;

    private static double Energy(double[] x, int from, int count) => x.Skip(from).Take(count).Sum(v => v * v);

    private static double[] Ramp(int length, double from, double to) => [.. Enumerable.Range(0, length).Select(i => from + ((to - from) * i / (length - 1)))];

    private static IReadOnlyList<DelayLlama.Note> OneNote() => [new DelayLlama.Note(0, 2 * Rate, 57, 100)];

    [Fact]
    public void A_curve_on_the_gain_fades_the_voice_in()
    {
        int length = 2 * Rate;
        DelayLlama.Settings s = new(GainDb: -6);
        (double[] flat, _) = DelayLlama.Render(OneNote(), s, Rate, length, 1);
        (double[] fade, _) = DelayLlama.Render(OneNote(), s, Rate, length, 1, curves: new DelayLlama.Curves { GainDb = Ramp(length, -40, -6) });
        Assert.NotEqual(flat, fade);
        Assert.True(Energy(fade, 3000, 4000) < 0.1 * Energy(flat, 3000, 4000), $"quiet at the start {Energy(fade, 3000, 4000)} {Energy(flat, 3000, 4000)}");
        Assert.True(Energy(fade, length - 8000, 4000) > 0.2 * Energy(flat, length - 8000, 4000), $"end {Energy(fade, length - 8000, 4000)} {Energy(flat, length - 8000, 4000)}");
    }

    [Fact]
    public void A_curve_on_the_breath_changes_the_sound()
    {
        int length = 2 * Rate;
        (double[] dry, _) = DelayLlama.Render(OneNote(), new DelayLlama.Settings(Breath: 0), Rate, length, 1);
        (double[] windy, _) = DelayLlama.Render(OneNote(), new DelayLlama.Settings(Breath: 0), Rate, length, 1, curves: new DelayLlama.Curves { Breath = Ramp(length, 0, 1) });
        Assert.NotEqual(dry, windy);
        Assert.True(Energy(windy, length - 8000, 4000) > Energy(dry, length - 8000, 4000), "more air at the end");
    }

    [Fact]
    public void The_attack_is_read_at_each_note_start_and_not_inside_a_note()
    {
        int length = 4 * Rate;
        IReadOnlyList<DelayLlama.Note> notes = [new(0, Rate, 57, 100), new(2 * Rate, Rate, 57, 100)];
        // the curve says a 1500 ms attack at the first note start and 0 ms at the second
        double[] attack = [.. Enumerable.Range(0, length).Select(i => i < Rate ? 1500.0 : 0.0)];
        (double[] slow, _) = DelayLlama.Render(notes, new DelayLlama.Settings(AttackMs: 0), Rate, length, 1, curves: new DelayLlama.Curves { AttackMs = attack });
        Assert.True(Energy(slow, 2000, 4000) < 0.2 * Energy(slow, (2 * Rate) + 2000, 4000), "the first note comes in slowly, the second at once");
    }
}
