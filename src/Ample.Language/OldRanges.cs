using System.Globalization;
using System.Text.RegularExpressions;

namespace Ample.Language;

/// <summary>
/// The ranges of the 1.x compressor, chorus, gate and limiter (a block without sections). AMPLE 0.1.32 cut a value outside them to the nearest limit; since the 2.0
/// templates such a value is the build error AMP5351 in an ample 2 song, while an ample 1 song keeps the cut (warning AMP2021) and its migration writes the cut value.
/// One table for the renderer (Effects.OldRange), the upgrade step, the check and the web twins (web/lib/old-ranges.mjs).
/// </summary>
public static partial class OldRanges
{
    /// <summary>The words of the build error that names a range of this table.</summary>
    public const string Suffix = "without sections (version 2.0)";

    /// <summary>The block types the table covers.</summary>
    public static readonly IReadOnlySet<string> Types = new HashSet<string>(StringComparer.Ordinal) { "compressor", "chorus", "gate", "limiter" };

    /// <summary>The limited parameters of a block type, with their range.</summary>
    /// <param name="type">The block type.</param>
    /// <returns>The parameters, or none.</returns>
    public static IReadOnlyList<(string Name, double Min, double Max)> Of(string type) => type switch
    {
        "gate" => [("attack", 1, 200), ("hold", 0, 1000), ("release", 5, 2000)],
        "limiter" => [("release", 10, 1000), ("lookahead", 1, 20)],
        "compressor" => [("ratio", 1, 20), ("attack", 1, 500), ("release", 5, 2000), ("makeup", 0, 12)],
        "chorus" => [("depth", 1, 15)],
        _ => [],
    };

    /// <summary>Whether the 1.x ranges apply to a block: one of the four types, without sections, not switched off.</summary>
    /// <param name="block">The block.</param>
    /// <returns>True when they apply.</returns>
    public static bool Apply(BlockNode block) =>
        Types.Contains(block.Type) && block.Sections.Count == 0
        && !string.Equals(block.Parameters.LastOrDefault(p => p.Name == "enabled")?.Value.Trim().Trim('"'), "off", StringComparison.Ordinal);

    /// <summary>Whether a value is outside its range, read as the renderer reads it (hundredths, <see cref="Decibels.Hundredths"/>).</summary>
    /// <param name="value">The written value.</param>
    /// <param name="min">The lower limit.</param>
    /// <param name="max">The upper limit.</param>
    /// <returns>True when the renderer of an ample 2 song refuses it.</returns>
    public static bool Outside(string value, double min, double max)
    {
        double v = Decibels.Hundredths(value, (int)(min * 100)) / 100.0;
        return v < min || v > max;
    }

    /// <summary>
    /// The value an ample 1 song played for a plain value outside its range: the nearest limit, with the unit that was written (<c>attack 600 ms</c> becomes
    /// <c>attack 500 ms</c>). Null when the value is inside, or is not a plain number with an optional unit (a curve or an expression is not cut here).
    /// </summary>
    /// <param name="value">The written value.</param>
    /// <param name="min">The lower limit.</param>
    /// <param name="max">The upper limit.</param>
    /// <returns>The value to write, or null.</returns>
    public static string? Cut(string value, double min, double max)
    {
        Match m = Plain().Match(value);
        if (!m.Success || !Outside(value, min, max)) return null;
        double v = Decibels.Hundredths(value, (int)(min * 100)) / 100.0;
        string limit = (v < min ? min : max).ToString(CultureInfo.InvariantCulture);
        return m.Groups["lead"].Value + limit + m.Groups["unit"].Value;
    }

    [GeneratedRegex(@"^(?<lead>\s*""?)[+-]?\d+(\.\d+)?(?<unit>\s*[A-Za-z%]*""?\s*)$", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Plain();
}
