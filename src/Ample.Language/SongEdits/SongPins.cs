namespace Ample.Language;

/// <summary>
/// The pinned blocks of a song: lines <c>pin &lt;block&gt;</c> in the <c>view { }</c> block at the end of the song (and the older comment lines <c># view pin &lt;block&gt;</c>). A
/// pinned block cannot be dragged and Auto format places the others around it. The edit is <see cref="ViewEdits.Pin"/>.
/// </summary>
public static class SongPins
{
    /// <summary>Reads the pinned blocks of a song text.</summary>
    /// <param name="text">The song.</param>
    /// <returns>The names.</returns>
    public static HashSet<string> Read(string text) => new(ViewLines.Parse(text).Pins, StringComparer.Ordinal);

    // adds the pin lines of the blocks that have none, or takes them away; an older comment line of a block whose pin goes, goes too
    internal static string? Set(List<string> lines, IReadOnlyCollection<string> blocks, bool on)
    {
        if (on)
        {
            HashSet<string> now = Read(string.Join('\n', lines));
            List<string> add = [.. blocks.Distinct(StringComparer.Ordinal).Where(b => !now.Contains(b)).Order(StringComparer.Ordinal)];
            if (add.Count > 0) ViewBlockLines.Add(lines, add.Select(b => "  pin " + ViewLines.Word(b)));
            return null;
        }

        HashSet<string> gone = new(blocks, StringComparer.Ordinal);
        foreach ((int at, List<string> w) in ViewBlockLines.Rows(lines, "pin").AsEnumerable().Reverse())
        {
            if (w.Count > 1 && gone.Contains(w[1])) lines.RemoveAt(at);
        }

        lines.RemoveAll(l => ViewLines.JsTrim(l) is var row && row.StartsWith(ViewLines.LegacyPin, StringComparison.Ordinal) && gone.Contains(ViewLines.JsTrim(row[ViewLines.LegacyPin.Length..])));
        return null;
    }
}
