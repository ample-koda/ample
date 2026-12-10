using System.Globalization;

namespace Ample.Language;

/// <summary>
/// The curves inside one note (ID07): the marks <c>pitchcurve</c>, <c>xcurve</c>, <c>ycurve</c>, <c>pressurecurve</c> and <c>timbrecurve</c> hold
/// <c>auto(position:value,...)</c> with the positions in beats from the start of the note (decimals up to six digits) and the values in the unit of the
/// lane (cents for the pitch, percent for the others). The text has no spaces, at most <see cref="MaxPoints"/> points and <see cref="MaxText"/> characters.
/// A note holds the first value before its first point and the last value after its last one; between two points the value moves in a straight line.
/// JavaScript twin: web/lib/note-curves.mjs; the shared table is spec-tests/note-curves/cases.json.
/// </summary>
public static class NoteCurves
{
    /// <summary>The most points of one curve.</summary>
    public const int MaxPoints = 16;

    /// <summary>The longest text of one curve mark.</summary>
    public const int MaxText = 256;

    /// <summary>The latest position of a point, in beats.</summary>
    public const long MaxMicro = 1_000_000_000;

    /// <summary>Gets the lanes: the mark, the name of the lane and its range.</summary>
    public static IReadOnlyList<(string Key, string Lane, int Min, int Max)> Lanes { get; } =
    [
        ("pitchcurve", "pitch", -2400, 2400), ("xcurve", "x", 0, 100), ("ycurve", "y", 0, 100), ("pressurecurve", "pressure", 0, 100), ("timbrecurve", "timbre", 0, 100),
    ];

    /// <summary>Gets a value indicating whether a mark is a curve mark.</summary>
    /// <param name="key">The mark.</param>
    /// <returns>True for a curve mark.</returns>
    public static bool IsKey(string key) => Lanes.Any(l => l.Key == key);

    /// <summary>Reads the text of a curve mark.</summary>
    /// <param name="text">The text, like <c>auto(0:0,0.5:100)</c>.</param>
    /// <param name="min">The lowest value of the lane.</param>
    /// <param name="max">The highest value of the lane.</param>
    /// <param name="points">The points (position in micro-beats, value), in order.</param>
    /// <returns>False when the text is not a curve of this lane.</returns>
    public static bool TryParse(string text, int min, int max, out List<(long Micro, int Value)> points)
    {
        points = [];
        if (text.Length is 0 or > MaxText || !AutoPoints.TrySplit(text, false, out List<(string Position, string Value)> parts) || parts.Count is 0 or > MaxPoints) return false;
        foreach ((string position, string valueText) in parts)
        {
            if (!TryMicro(position, out long micro) || (points.Count > 0 && micro < points[^1].Micro)) return false;
            if (valueText.StartsWith('+') || !int.TryParse(valueText, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int value) || value < min || value > max) return false;
            points.Add((micro, value));
        }

        return true;
    }

    /// <summary>The value of a curve at a place in the note.</summary>
    /// <param name="points">The points of <see cref="TryParse"/>.</param>
    /// <param name="micro">The place, in micro-beats from the start of the note.</param>
    /// <returns>The value (a straight line between two points, held before the first and after the last).</returns>
    public static double At(IReadOnlyList<(long Micro, int Value)> points, long micro)
    {
        if (points.Count == 0) return 0;
        if (micro <= points[0].Micro) return points[0].Value;
        for (int i = 1; i < points.Count; i++)
        {
            if (micro > points[i].Micro) continue;
            (long a, int va) = points[i - 1];
            (long b, int vb) = points[i];
            return b == a ? vb : va + ((vb - (double)va) * (micro - a) / (b - a));
        }

        return points[^1].Value;
    }

    /// <summary>Writes points as the text of a curve mark.</summary>
    /// <param name="points">The points (position in micro-beats, value).</param>
    /// <returns>The text, like <c>auto(0:0,0.5:100)</c>.</returns>
    public static string Format(IEnumerable<(long Micro, int Value)> points) =>
        "auto(" + string.Join(',', points.Select(p => Position(p.Micro) + ":" + p.Value.ToString(CultureInfo.InvariantCulture))) + ")";

    /// <summary>Moves the points of a curve to other places (a stretch of the note carries its curves along).</summary>
    /// <param name="text">The text of a curve mark.</param>
    /// <param name="scale">The new place of a position in micro-beats.</param>
    /// <returns>The new text; the old one when it is not a curve or the new one would be too long.</returns>
    public static string Scale(string text, Func<long, long> scale)
    {
        if (!TryParse(text, int.MinValue, int.MaxValue, out List<(long Micro, int Value)> points)) return text;
        string scaled = Format(points.Select(p => (Math.Clamp(scale(p.Micro), 0, MaxMicro), p.Value)));
        return scaled.Length > MaxText ? text : scaled;
    }

    /// <summary>Scales the curve marks of an extension text like <c>;pan=5;xcurve=auto(0:0,1:100)</c>.</summary>
    /// <param name="ext">The extension text.</param>
    /// <param name="scale">The new place of a position in micro-beats.</param>
    /// <returns>The extension text with scaled curves.</returns>
    public static string ScaleExt(string ext, Func<long, long> scale)
    {
        if (!ext.Contains("curve=", StringComparison.Ordinal)) return ext;
        return string.Concat(ext.Split(';', StringSplitOptions.RemoveEmptyEntries).Select(pair =>
        {
            int eq = pair.IndexOf('=', StringComparison.Ordinal);
            return ";" + (eq > 0 && IsKey(pair[..eq]) ? pair[..(eq + 1)] + Scale(pair[(eq + 1)..], scale) : pair);
        }));
    }

    private static string Position(long micro) => micro % 1_000_000 == 0
        ? (micro / 1_000_000).ToString(CultureInfo.InvariantCulture)
        : (micro / 1_000_000).ToString(CultureInfo.InvariantCulture) + "." + (micro % 1_000_000).ToString("D6", CultureInfo.InvariantCulture).TrimEnd('0');

    private static bool TryMicro(string text, out long micro)
    {
        micro = 0;
        int dot = text.IndexOf('.', StringComparison.Ordinal);
        string whole = dot < 0 ? text : text[..dot], fraction = dot < 0 ? string.Empty : text[(dot + 1)..];
        if (whole.Length is 0 or > 4 || fraction.Length > 6 || (dot >= 0 && fraction.Length == 0)) return false;
        if (!whole.All(char.IsAsciiDigit) || !fraction.All(char.IsAsciiDigit)) return false;
        micro = (long.Parse(whole, CultureInfo.InvariantCulture) * 1_000_000) + (fraction.Length == 0 ? 0 : long.Parse(fraction.PadRight(6, '0'), CultureInfo.InvariantCulture));
        return micro <= MaxMicro;
    }
}
