using Ample.Audio.Engine;

namespace Ample.Core.Tests;

/// <summary>A knob that follows a curve changes in the module block where the curve changes (feedback 4: a chord progression on one block).</summary>
public sealed class MacroCurveTests
{
    [Fact]
    public void The_chord_changes_where_the_harmonics_curve_changes()
    {
        const int rate = 48000, length = rate, change = rate / 2;
        float[] curve = new float[length];
        for (int i = 0; i < length; i++) curve[i] = i < change ? 0.2f : 0.8f;
        MacroRenderer.Knobs fixedKnobs = MacroRenderer.Knobs.Default with { Engine = 14, Mode = MacroRenderer.Mode.Drone, Harmonics = 0.2f };
        MacroRenderer.Note[] notes = [new(0, length, 48.0f, 100)];
        (float[] still, _) = MacroRenderer.RenderModule(fixedKnobs, notes, rate, 0, length);
        (float[] moving, _) = MacroRenderer.RenderModule(fixedKnobs with { HarmonicsCurve = curve }, notes, rate, 0, length);

        // the same chord up to the change, another one after it
        Assert.Equal(still.AsSpan(0, change).ToArray(), moving.AsSpan(0, change).ToArray());
        double difference = 0, level = 0;
        for (int i = change + 2400; i < length; i++)
        {
            difference += (moving[i] - still[i]) * (double)(moving[i] - still[i]);
            level += still[i] * (double)still[i];
        }

        Assert.True(difference > 0.1 * level, $"the chord after the change is the same chord ({difference / level:P1})");
    }
}
