using System.Globalization;

namespace Ample.Language;

/// <summary>
/// The offset of a pulse wave in a synth (<c>osc 1 { wave pulse  pulse-width 22 % }</c>, and an <c>op</c> with that wave). A pulse that is high for 22 % of a cycle lies at -0.56 on average, so up
/// to ample 3 every note began and ended with a step of that size: a low thump. From ample 4 on the average is taken off what is heard, sample by sample, also while the width moves
/// (<c>pulse-offset none</c>, the default); <c>pulse-offset ample-legacy-v0.3.2</c> keeps it for one block. Sync, ring, am and FM read the wave as it was. The browser twin is
/// <c>pulseIsCentred</c> in <c>web/lib/sound-words.mjs</c>.
/// </summary>
public static class PulseOffset
{
    /// <summary>The parameter.</summary>
    public const string Parameter = "pulse-offset";

    /// <summary>The word for a pulse without an offset (the default from ample 4 on).</summary>
    public const string None = "none";

    /// <summary>The word that keeps the offset of ample 3.</summary>
    public const string Legacy = "ample-legacy-v0.3.2";

    /// <summary>The version from which a block that says nothing has pulses without an offset.</summary>
    public const int NoneFrom = 4;

    /// <summary>The rule.</summary>
    public static readonly SoundWord Word = new(Parameter, None, Legacy, NoneFrom, new HashSet<string>(StringComparer.Ordinal) { "synth" }, HasOffset);

    /// <summary>Whether a pulse of a block has an offset: its width is not 50 %, or something in the block moves a width.</summary>
    /// <param name="block">The block.</param>
    /// <returns>True when it has one.</returns>
    public static bool HasOffset(BlockNode block)
    {
        ArgumentNullException.ThrowIfNull(block);
        List<SectionNode> sections = [.. block.Sections.SelectMany(s => s.All().Prepend(s))];
        List<SectionNode> pulses = [.. sections.Where(s => s.Kind is "osc" or "op" && Said(s, "wave") == "pulse")];
        return pulses.Count > 0
            && (pulses.Any(s => Said(s, "pulse-width") is { } width && !IsHalf(width))
                || sections.Except(pulses).Any(s => s.Parameters.Any(p => p.Value.Contains("width", StringComparison.Ordinal))));
    }

    private static string? Said(SectionNode section, string name) =>
        section.Parameters.LastOrDefault(p => p.Name == name) is { } said ? Comments.WithoutTrailing(said.Value).Trim().Trim('"').Trim() : null;

    private static bool IsHalf(string width) =>
        double.TryParse(width.TrimEnd('%').Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double percent) && percent == 50;
}
