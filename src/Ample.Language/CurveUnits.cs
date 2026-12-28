using System.Text.RegularExpressions;

namespace Ample.Language;

/// <summary>
/// The unit a value inside <c>lfo(...)</c> and <c>env(...)</c> can carry: dB or none. One rule for the build (<c>Automation.Point</c> reads the number through
/// <see cref="Number(string)"/>) and for <c>ample check</c> (AMP2292, <see cref="Foreign(string)"/>), so the two cannot drift.
/// </summary>
public static partial class CurveUnits
{
    /// <summary>The value without its dB (the build reads the rest as a number; a unit that is left makes it no number).</summary>
    /// <param name="text">A low or high value as written.</param>
    /// <returns>The text to read as a number.</returns>
    public static string Number(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return text.Replace("dB", string.Empty, StringComparison.Ordinal).Trim();
    }

    /// <summary>The unit word after the number of a value (<c>50%</c> gives <c>%</c>, <c>3 ms</c> gives <c>ms</c>), null for a plain number, a dB value or a text that has no number.</summary>
    /// <param name="text">A low or high value as written.</param>
    /// <returns>The unit the build refuses, or null.</returns>
    public static string? Foreign(string text)
    {
        Match m = Unit().Match(Number(text));
        return m.Success ? m.Groups["unit"].Value : null;
    }

    /// <summary>The values of an <c>lfo(period, low, high)</c> or <c>env(start, rise, hold, fall, low, high)</c> that carry a unit other than dB; none for another text.</summary>
    /// <param name="curve">The curve as written, without quotes.</param>
    /// <returns>Each value with its unit.</returns>
    public static IReadOnlyList<(string Value, string Unit)> ForeignIn(string curve)
    {
        ArgumentNullException.ThrowIfNull(curve);
        string t = curve.Trim();
        int first = t.StartsWith("lfo(", StringComparison.Ordinal) ? 1 : t.StartsWith("env(", StringComparison.Ordinal) ? 4 : -1;
        if (first < 0 || !t.EndsWith(')')) return [];
        List<(string, string)> found = [];
        foreach (string part in t[4..^1].Split(',').Skip(first).Select(x => x.Trim()))
        {
            if (Foreign(part) is { } unit) found.Add((part, unit));
        }

        return found;
    }

    [GeneratedRegex(@"^[+-]?(\d+\.?\d*|\.\d+)\s*(?<unit>[^\s\d.,+-]\S*)$", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex Unit();
}
