namespace Ample.Language;

/// <summary>
/// A part of a curve inside a note (M26, EX1: the first half of what becomes <c>NoteCurves.Cut</c>): what a note plays from a place on, with the positions counted from that
/// place. A note that is split keeps its movement, and a later piece of a note over a bar line has the value of its own place, which a block with <c>ties restrike</c>
/// hears. A file of its own while the MIDI work changes <see cref="NoteCurves"/>. JavaScript twin: web/lib/note-curve-parts.mjs; both read
/// spec-tests/nectar/note-curve-parts.json.
/// </summary>
public static class NoteCurveParts
{
    /// <summary>Cuts a stretch out of a curve. The value at both ends is that of the line there; before the first point and after the last it is held, so no point is made.</summary>
    /// <param name="points">The points (position in micro-beats, value), in order.</param>
    /// <param name="from">Where the stretch starts, in micro-beats from the start of the note.</param>
    /// <param name="length">How long it is.</param>
    /// <returns>The points of the stretch, never more than there were.</returns>
    public static List<(long Micro, int Value)> Cut(IReadOnlyList<(long Micro, int Value)> points, long from, long length)
    {
        ArgumentNullException.ThrowIfNull(points);
        if (points.Count == 0) return [];
        long end = from + length;
        List<(long Micro, int Value)> part = [];
        if (points[0].Micro < from) part.Add((0, Rounded(NoteCurves.At(points, from))));
        part.AddRange(points.Where(p => p.Micro >= from && p.Micro < end).Select(p => (p.Micro - from, p.Value)));
        if (points[^1].Micro >= end) part.Add((length, Rounded(NoteCurves.At(points, end))));
        return part;
    }

    /// <summary>The marks of a note for a stretch of it: its curves are cut, every other mark stays.</summary>
    /// <param name="ext">The marks as written (<c>;pan=5;xcurve=auto(0:0,1:100)</c>).</param>
    /// <param name="from">Where the stretch starts, in micro-beats from the start of the note.</param>
    /// <param name="length">How long it is.</param>
    /// <returns>The marks; the same text when there is no curve in it.</returns>
    public static string CutExt(string ext, long from, long length)
    {
        ArgumentNullException.ThrowIfNull(ext);
        if (!ext.Contains("curve=", StringComparison.Ordinal)) return ext;
        return string.Concat(NoteMarks.Pairs(ext).Select(mark =>
            ";" + mark.Key + (mark.Value.Length == 0 ? string.Empty : "=" + (NoteCurves.IsKey(mark.Key) ? CutText(mark.Value, from, length) : mark.Value))));
    }

    private static string CutText(string text, long from, long length)
    {
        if (!NoteCurves.TryParse(text, int.MinValue, int.MaxValue, out List<(long Micro, int Value)> points)) return text;
        List<(long Micro, int Value)> part = Cut(points, from, length);
        string written = NoteCurves.Format(part);
        // six decimals can make the text longer than the language takes: thousandths of a beat then
        return written.Length <= NoteCurves.MaxText ? written : NoteCurves.Format(part.Select(p => ((p.Micro + 500) / 1000 * 1000, p.Value)));
    }

    private static int Rounded(double value) => (int)Math.Floor(value + 0.5);
}
