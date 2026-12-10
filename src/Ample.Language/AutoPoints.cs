namespace Ample.Language;

/// <summary>
/// The one place that cuts the text of an <c>auto(position:value, ...)</c> curve into its points. The automation of a block (<c>Automation</c>, positions in bars or
/// seconds) and the curves inside a note (<see cref="NoteCurves"/>, positions in beats from the note start) both call it, so a change of the point syntax (a segment
/// shape after the value, for example) reaches both. JavaScript twin: web/lib/auto-points.mjs.
/// </summary>
public static class AutoPoints
{
    /// <summary>Cuts an <c>auto(...)</c> text into point texts.</summary>
    /// <param name="text">The text.</param>
    /// <param name="lenient">True: spaces around the text and the points are allowed and empty points are skipped; false: the text is taken exactly as written.</param>
    /// <param name="points">The position text and the value text of each point, in the order written.</param>
    /// <returns>False when the text is not <c>auto(</c> ... <c>)</c> or a point has no position before its colon.</returns>
    public static bool TrySplit(string text, bool lenient, out List<(string Position, string Value)> points)
    {
        points = [];
        string t = lenient ? text.Trim() : text;
        if (!t.StartsWith("auto(", StringComparison.Ordinal) || !t.EndsWith(')')) return false;
        string[] parts = t[5..^1].Split(',', lenient ? StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries : StringSplitOptions.None);
        foreach (string part in parts)
        {
            int colon = part.IndexOf(':', StringComparison.Ordinal);
            if (colon <= 0) return false;
            points.Add((part[..colon], part[(colon + 1)..]));
        }

        return true;
    }
}
