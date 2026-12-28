using Ample.Language;

namespace Ample.Audio.Voice;

/// <summary>The files of the project that a block names in or beside its sections and that decide its sound: the WAVs of a synth 2.0 (sample and wavetable of an
/// oscillator or operator), the instrument file of an opl block, the data files of a macro block, and the Scala file of <c>voice { tuning }</c>. They are part of its plan.</summary>
public static class SynthFiles
{
    /// <summary>The names as written, each once.</summary>
    /// <param name="block">The block.</param>
    /// <returns>The names; none for another block.</returns>
    public static IReadOnlyList<string> Of(BlockNode block)
    {
        ArgumentNullException.ThrowIfNull(block);
        if (block.Type == "macro") return [.. Ample.Audio.Engine.MacroUserData.Files(block).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];
        if (block.Type is not ("synth" or "sampler" or "opl")) return [];
        string tuning = Plain(block.Sections.LastOrDefault(s => s.Kind == "voice")?.Parameters.LastOrDefault(p => p.Name == "tuning"));
        IEnumerable<string> more = tuning.Length > 0 ? [tuning] : [];
        if (block.Type == "opl")
        {
            string file = Plain(block.Parameters.LastOrDefault(p => p.Name == "file"));
            if (file.Length > 0 && Ample.Audio.Engine.OplPresets.FromHex(file) is null) more = more.Append(file);
        }

        if (block.Type != "synth") return [.. more.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];
        return
        [
            .. block.Sections.Where(s => s.Kind is "osc" or "op").SelectMany(s => s.Parameters)
                .Where(p => p.Name is "sample" or "table")
                .Select(p => p.Value.Trim().Trim('"'))
                .Where(v => v.Length > 0 && v is not ("basic" or "pwm")).Concat(more)
                .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal),
        ];
    }

    internal static string Plain(Parameter? p) => p is null ? string.Empty : Comments.WithoutTrailing(p.Value).Trim().Trim('"').Trim();
}
