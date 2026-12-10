using Ample.Language;

namespace Ample.Audio.Voice;

/// <summary>The WAVs of the project a synth 2.0 names in its sections (sample and wavetable of an oscillator or operator), so they are part of its plan.</summary>
public static class SynthFiles
{
    /// <summary>The names as written, each once.</summary>
    /// <param name="block">The block.</param>
    /// <returns>The names; none for another block.</returns>
    public static IReadOnlyList<string> Of(BlockNode block)
    {
        ArgumentNullException.ThrowIfNull(block);
        if (block.Type != "synth") return [];
        return
        [
            .. block.Sections.Where(s => s.Kind is "osc" or "op").SelectMany(s => s.Parameters)
                .Where(p => p.Name is "sample" or "table")
                .Select(p => p.Value.Trim().Trim('"'))
                .Where(v => v.Length > 0 && v is not ("basic" or "pwm"))
                .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal),
        ];
    }
}
