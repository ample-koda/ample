using System.Globalization;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>What the lower lane of the roll edits: the velocity of a note or one of its expression marks (ID07).</summary>
public enum LaneField
{
    /// <summary>The velocity, 1 to 127.</summary>
    Velocity,

    /// <summary>The X of the note, 0 to 100 percent.</summary>
    X,

    /// <summary>The Y of the note, 0 to 100 percent.</summary>
    Y,

    /// <summary>The pressure of the note, 0 to 100 percent.</summary>
    Pressure,

    /// <summary>The timbre of the note, 0 to 100 percent, 50 in the middle.</summary>
    Timbre,

    /// <summary>The level of the note in tenths of a dB, -240 to 120.</summary>
    Gain,

    /// <summary>The pitch of the note while it sounds, -2400 to 2400 cents: a curve only, there is no single value.</summary>
    Pitch,
}

/// <summary>The fields of the lane with their marks and ranges, and reading and writing a mark in the marks text of a note (<c>;x=40;gain=-30</c>).</summary>
public static class NoteExpressionLane
{
    private static readonly (LaneField Field, string Key, string Unit, string Short, int Min, int Max, int Default)[] Table =
    [
        (LaneField.Velocity, "velocity", "1 to 127", "Vel", 1, 127, 96),
        (LaneField.X, "x", "0 to 100" + "\n" + "percent", "X", 0, 100, 0),
        (LaneField.Y, "y", "0 to 100" + "\n" + "percent", "Y", 0, 100, 0),
        (LaneField.Pressure, "pressure", "0 to 100" + "\n" + "percent", "Press", 0, 100, 0),
        (LaneField.Timbre, "timbre", "0 to 100" + "\n" + "50 is mid", "Timbre", 0, 100, 50),
        (LaneField.Gain, "gain", "-24 to +12" + "\n" + "dB", "Gain", -240, 120, 0),
        (LaneField.Pitch, "pitch", "cents, 0" + "\n" + "is mid", "Pitch", -2400, 2400, 0),
    ];

    /// <summary>Gets the fields in the order of the tabs.</summary>
    public static IReadOnlyList<LaneField> Fields { get; } = [.. Table.Select(t => t.Field)];

    /// <summary>Describes a field.</summary>
    /// <param name="field">The field.</param>
    /// <returns>The mark, the unit, the short label of its tab, its range and the value of a note that has none.</returns>
    public static (string Key, string Unit, string Short, int Min, int Max, int Default) Info(LaneField field)
    {
        var t = Table[(int)field];
        return (t.Key, t.Unit, t.Short, t.Min, t.Max, t.Default);
    }

    /// <summary>Gets the mark of the curve of a field, or null for a field that has none (velocity, gain).</summary>
    /// <param name="field">The field.</param>
    /// <returns>The mark, like <c>xcurve</c>.</returns>
    public static string? CurveKey(LaneField field) => field is LaneField.Velocity or LaneField.Gain ? null : field == LaneField.Pitch ? "pitchcurve" : Table[(int)field].Key + "curve";

    /// <summary>Reads the curve of a field from the marks text of a note.</summary>
    /// <param name="marks">The marks text.</param>
    /// <param name="field">The field.</param>
    /// <returns>The points (position in micro-beats from the note start, value), empty when the note has no curve of the field.</returns>
    public static List<(long Micro, int Value)> ReadCurve(string marks, LaneField field)
    {
        string? key = CurveKey(field);
        if (key is null) return [];
        foreach (string pair in marks.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            if (!pair.StartsWith(key + "=", StringComparison.Ordinal)) continue;
            if (NoteCurves.TryParse(pair[(key.Length + 1)..], int.MinValue, int.MaxValue, out List<(long Micro, int Value)> points)) return points;
        }

        return [];
    }

    /// <summary>Writes the curve of a field into the marks text of a note (no points: the curve is taken away).</summary>
    /// <param name="marks">The marks text.</param>
    /// <param name="field">The field.</param>
    /// <param name="points">The points, in order.</param>
    /// <returns>The new marks text, or null when the curve is not one the language accepts (too many points, too long a text, a value out of range).</returns>
    public static string? WriteCurve(string marks, LaneField field, IReadOnlyList<(long Micro, int Value)> points)
    {
        string? key = CurveKey(field);
        if (key is null) return null;
        string text = NoteCurves.Format(points);
        var (_, _, _, min, max, _) = Info(field);
        if (points.Count > 0 && (!NoteCurves.TryParse(text, min, max, out _))) return null;
        List<(string Key, string Value)> pairs = [];
        foreach (string pair in marks.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            int eq = pair.IndexOf('=', StringComparison.Ordinal);
            pairs.Add(eq > 0 ? (pair[..eq], pair[(eq + 1)..]) : (pair, string.Empty));
        }

        pairs.RemoveAll(p => p.Key == key);
        if (points.Count > 0) pairs.Add((key, text));
        return string.Concat(pairs.Select((p, i) => (p, i)).OrderBy(x => NoteMarks.Order(x.p.Key)).ThenBy(x => x.i)
            .Select(x => x.p.Value.Length == 0 ? ";" + x.p.Key : ";" + x.p.Key + "=" + x.p.Value));
    }

    /// <summary>Reads a mark from the marks text of a note.</summary>
    /// <param name="marks">The marks text, like <c>;x=40;tie=3</c>.</param>
    /// <param name="key">The mark.</param>
    /// <param name="fallback">The value of a note without the mark.</param>
    /// <returns>The value.</returns>
    public static int Get(string marks, string key, int fallback)
    {
        foreach (string pair in marks.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            int eq = pair.IndexOf('=', StringComparison.Ordinal);
            if (eq > 0 && pair[..eq] == key && int.TryParse(pair[(eq + 1)..], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int value)) return value;
        }

        return fallback;
    }

    /// <summary>Writes a mark into the marks text of a note: a value that is the default takes the mark away, the other marks stay and keep the order of the language.</summary>
    /// <param name="marks">The marks text.</param>
    /// <param name="key">The mark.</param>
    /// <param name="value">The new value.</param>
    /// <param name="fallback">The value that is not written.</param>
    /// <returns>The new marks text.</returns>
    public static string Set(string marks, string key, int value, int fallback)
    {
        List<(string Key, string Value)> pairs = [];
        foreach (string pair in marks.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            int eq = pair.IndexOf('=', StringComparison.Ordinal);
            pairs.Add(eq > 0 ? (pair[..eq], pair[(eq + 1)..]) : (pair, string.Empty));
        }

        pairs.RemoveAll(p => p.Key == key);
        if (value != fallback) pairs.Add((key, value.ToString(CultureInfo.InvariantCulture)));
        return string.Concat(pairs.Select((p, i) => (p, i)).OrderBy(x => NoteMarks.Order(x.p.Key)).ThenBy(x => x.i)
            .Select(x => x.p.Value.Length == 0 ? ";" + x.p.Key : ";" + x.p.Key + "=" + x.p.Value));
    }
}
