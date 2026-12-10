using Ample.Audio.Mutable.Plaits;
using PlaitsVoice = Ample.Audio.Mutable.Plaits.Voice;
using Ample.Audio.Mutable.Stmlib;

namespace Ample.Audio.Tests.Mutable;

/// <summary>
/// Drives one Plaits voice the way the reference harness drives the C++ voice: TRIG patched (unpatched when <c>gate</c> is negative), high for the first <c>gate</c> blocks; LEVEL
/// patched when <c>level</c> is 0 or more, at that level from block 5 (the trigger delay) for <c>gate</c> blocks, or all the time without a trigger.
/// </summary>
internal static class PlaitsReference
{
    public sealed record Case(
        int Engine, float Note, float Harmonics, float Timbre, float Morph, float Decay, float Colour, float FmAmount, float TimbreAmount,
        float MorphAmount, float Level, int Blocks, int Gate);

    public static (short[] Out, short[] Aux) Render(Case c)
    {
        PlaitsVoice voice = new(new StmRandom());
        Patch patch = new()
        {
            Engine = c.Engine,
            Note = c.Note,
            Harmonics = c.Harmonics,
            Timbre = c.Timbre,
            Morph = c.Morph,
            Decay = c.Decay,
            LpgColour = c.Colour,
            FrequencyModulationAmount = c.FmAmount,
            TimbreModulationAmount = c.TimbreAmount,
            MorphModulationAmount = c.MorphAmount,
        };
        Modulations m = new() { TriggerPatched = c.Gate >= 0, LevelPatched = c.Level >= 0 };
        int n = PlaitsDsp.BlockSize;
        short[] output = new short[c.Blocks * n], aux = new short[c.Blocks * n];
        for (int b = 0; b < c.Blocks; b++)
        {
            m.Trigger = b < c.Gate ? 1.0f : 0.0f;
            m.Level = c.Level >= 0 && (c.Gate < 0 || (b >= 5 && b < c.Gate + 5)) ? c.Level : 0.0f;
            voice.Render(patch, m, output.AsSpan(b * n, n), aux.AsSpan(b * n, n));
        }

        return (output, aux);
    }

    /// <summary>The FNV-1a hash of the samples of both outputs, interleaved as the C++ frames.</summary>
    public static uint Hash(short[] output, short[] aux)
    {
        uint h = 2166136261;
        for (int i = 0; i < output.Length; i++)
        {
            foreach (short s in new[] { output[i], aux[i] })
            {
                h = unchecked((h ^ (ushort)s) * 16777619);
            }
        }

        return h;
    }
}
