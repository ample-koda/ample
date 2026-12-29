namespace Ample.Language;

/// <summary>Which parameters <c>ample check</c> compares with the range of their template (AMP2021), and the range of a curve where that is another one than of a plain value.</summary>
public static class CheckedRanges
{
    /// <summary>The parameters with a range whose template does not call them a number (a letter or another kind of value fits too), and that the renderer cuts to that range.</summary>
    private static readonly HashSet<string> CutToo = new(StringComparer.Ordinal) { "delay-llama vowel", "delay-llama voice", "delay-llama mouth" };

    /// <summary>The parameters with a range that are not looked at here, each with the reason.</summary>
    public static readonly IReadOnlyDictionary<string, string> NotHere = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["bus gains"] = "a list, one number for each input",
        ["mixer gains"] = "a list, one number for each input",
        ["send levels"] = "a list, one number for each output",
        ["stretch speed"] = "read by the block itself: a ratio, a percentage or a ramp",
    };

    /// <summary>Whether a value of a parameter outside its range gets AMP2021.</summary>
    /// <param name="type">The block type.</param>
    /// <param name="parameter">The parameter of its template.</param>
    /// <returns>True when it does.</returns>
    public static bool Applies(string type, TemplateParameterSpec parameter)
    {
        ArgumentNullException.ThrowIfNull(parameter);
        return (parameter.Min is not null || parameter.Max is not null) && (parameter.Kind == "number" || CutToo.Contains(type + " " + parameter.Name));
    }

    /// <summary>The range of the points of a curve, or null when it is that of a plain value. The semitones of a pitch block: with <c>range</c> a point is a percentage of that many
    /// semitones, without it semitones up to 48 (four octaves), both as the renderer reads them.</summary>
    /// <param name="block">The block.</param>
    /// <param name="name">The parameter.</param>
    /// <returns>The limits and what to do about a value outside them.</returns>
    public static (double? Low, double? High, string Hint)? OfCurve(BlockNode block, string name)
    {
        ArgumentNullException.ThrowIfNull(block);
        if (block.Type != "pitch" || name != "semitones") return null;
        string written = block.Parameters.LastOrDefault(p => p.Name == "range")?.Value.Trim().Trim('"').Trim() ?? string.Empty;
        return Decibels.Hundredths(written, 0) > 0
            ? (-100, 100, $"With range {written} a point of the curve is a percentage: 100 is {written} semitones.")
            : (-48, 48, "A point of the curve is in semitones.");
    }
}
