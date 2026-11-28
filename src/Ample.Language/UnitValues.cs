using System.Text.RegularExpressions;

namespace Ample.Language;

/// <summary>
/// One rule for a number written with its unit: where a template declares a unit, <c>-3</c> and <c>-3 dB</c> mean the same. A value with another unit, or
/// anything that is not a number followed by a unit, is left as it is, so the reader of the value still sees it and refuses or reports it.
/// </summary>
public static partial class UnitValues
{
    /// <summary>Gives the bare number of a value written with the declared unit, or the value unchanged.</summary>
    /// <param name="value">The value as written.</param>
    /// <param name="unit">The unit the template declares, or null.</param>
    /// <returns>The number without its unit, or <paramref name="value"/>.</returns>
    public static string Bare(string value, string? unit)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (string.IsNullOrEmpty(unit)) return value;
        return NumberAndSuffix().Match(value.Trim().Trim('"').Trim()) is { Success: true } m && m.Groups[2].Value.Equals(unit, StringComparison.OrdinalIgnoreCase)
            ? m.Groups[1].Value
            : value;
    }

    /// <summary>A number written alone gets the unit it stands for; any other text stays as it is.</summary>
    /// <param name="value">The value as written.</param>
    /// <param name="unit">The declared unit.</param>
    public static string With(string value, string unit)
    {
        ArgumentNullException.ThrowIfNull(value);
        Match m = NumberAndSuffix().Match(value.Trim().Trim('"').Trim());
        return m.Success && m.Groups[2].Value.Length == 0 ? m.Groups[1].Value + " " + unit : value;
    }

    /// <summary>Gives the unit written after a number when it is not the declared one, or null.</summary>
    /// <param name="value">The value as written.</param>
    /// <param name="unit">The unit the template declares.</param>
    /// <returns>The other unit, or null (the declared one, none, or not a number with a unit).</returns>
    public static string? WrongUnit(string value, string? unit)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (string.IsNullOrEmpty(unit)) return null;
        Match m = NumberAndSuffix().Match(value.Trim().Trim('"').Trim());
        string written = m.Success ? m.Groups[2].Value : string.Empty;
        return written.Length > 0 && !written.Equals(unit, StringComparison.OrdinalIgnoreCase) ? written : null;
    }

    [GeneratedRegex(@"^([+-]?(?:\d+(?:\.\d+)?|\.\d+))\s*([A-Za-z%/]*)\z", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex NumberAndSuffix();
}
