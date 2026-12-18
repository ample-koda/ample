using System.Globalization;

namespace Ample.Language;

/// <summary>
/// What an editor proposes on a one-line note of a midi-clip (<c>note C2  at 34:2  len 0.35  vel 120</c>): on an empty line the next note (the pitch, length
/// and velocity of the note above, one step further), for the pitch the pitches of the clip (the nearest first), and the fields not written yet with the value
/// of the note above.
/// </summary>
public static class NoteLineCompletion
{
    private static readonly string[] Fields = ["at", "len", "vel"];

    /// <summary>The proposals for the text before the caret on a line inside a midi-clip, or null when the line is not a note line of a notes section.</summary>
    /// <param name="lines">The lines of the song.</param>
    /// <param name="block">The clip.</param>
    /// <param name="index">The line (0 first).</param>
    /// <param name="before">The text before the caret.</param>
    /// <param name="beatsPerBar">The beats of a bar.</param>
    /// <returns>The proposals, or null.</returns>
    public static IReadOnlyList<CompletionItem>? At(IReadOnlyList<string> lines, BlockNode block, int index, string before, double beatsPerBar)
    {
        ArgumentNullException.ThrowIfNull(lines);
        ArgumentNullException.ThrowIfNull(block);
        ArgumentNullException.ThrowIfNull(before);
        if (!InNotes(lines, block.Line, index, out List<NoteEntry> above)) return null;
        string trimmed = before.TrimStart();
        string[] words = trimmed.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
        bool atEnd = trimmed.Length > 0 && before[^1] is ' ' or '\t';
        int position = atEnd ? words.Length : Math.Max(0, words.Length - 1);
        NoteEntry? last = above.Count > 0 ? above[0] : null;
        string next = Next(above, beatsPerBar);
        if (position == 0)
        {
            if (words.Length > 0 && !"note".StartsWith(words[0], StringComparison.Ordinal)) return null;
            string pitch = last is null ? "C4" : PitchName(last.Pitch);
            string len = last?.Length ?? "1";
            string vel = last?.Velocity ?? "100";
            string line = $"note {pitch}  at {next}  len {len}  vel {vel}";
            return [new CompletionItem("note", "keyword", line, line)];
        }

        if (words[0] != "note") return null;
        if (position == 1)
        {
            List<CompletionItem> pitches = [.. Pitches(lines, block, index).Select(p => new CompletionItem(p, "value", "in this clip"))];
            return pitches.Count > 0 ? pitches : [new CompletionItem("C4", "value", "middle C")];
        }

        string? previous = atEnd ? words[^1] : words.Length >= 2 ? words[^2] : null;
        if (previous is not null && Array.IndexOf(Fields, previous) >= 0)
        {
            // the value of a field: only offered before anything of it is typed (a position holds a colon, which ends a word in the editors)
            if (!atEnd) return [];
            string value = previous switch { "at" => next, "len" => last?.Length ?? "1", _ => last?.Velocity ?? "100" };
            return [new CompletionItem(value, "value", previous == "at" ? "after the note above" : "as the note above")];
        }

        HashSet<string> written = [.. words.Skip(2)];
        List<CompletionItem> fields = [];
        foreach (string field in Fields.Where(f => !written.Contains(f)))
        {
            string value = field switch { "at" => next, "len" => last?.Length ?? "1", _ => last?.Velocity ?? "100" };
            fields.Add(new CompletionItem(field, "keyword", field + " " + value, field + " " + value));
        }

        return fields;
    }

    // the lines above in the same notes section, nearest first; false when the line is not inside one
    private static bool InNotes(IReadOnlyList<string> lines, int head, int index, out List<NoteEntry> above)
    {
        above = [];
        for (int i = Math.Min(index, lines.Count) - 1; i > head; i--)
        {
            string t = lines[i].Trim();
            if (t.Length == 0) continue;
            if (NoteLines.IsNoteLine(t))
            {
                if (NoteLines.ToEntry(t) is { } entry && NotePipeline.ReadEntry(entry) is { } note) above.Add(note);
                continue;
            }

            return t.StartsWith("notes", StringComparison.Ordinal) && t.EndsWith('{');
        }

        return false;
    }

    // the next place: the step between the two notes above (or the length of the last one) after the last one
    private static string Next(List<NoteEntry> above, double beatsPerBar)
    {
        if (above.Count == 0 || Place(above[0], beatsPerBar) is not { } last) return "1:0";
        double step = above.Count > 1 && Place(above[1], beatsPerBar) is { } before && last > before ? last - before
            : double.TryParse(above[0].Length, NumberStyles.Float, CultureInfo.InvariantCulture, out double len) && len > 0 ? len : 1;
        double at = last + step;
        int bar = (int)Math.Floor((at / beatsPerBar) + 1e-9);
        double beat = Math.Round(at - (bar * beatsPerBar), 6);
        if (beat < 0) beat = 0;
        return (bar + 1).ToString(CultureInfo.InvariantCulture) + ":" + beat.ToString("0.######", CultureInfo.InvariantCulture);
    }

    private static double? Place(NoteEntry note, double beatsPerBar) =>
        int.TryParse(note.Bar, NumberStyles.Integer, CultureInfo.InvariantCulture, out int bar)
            && double.TryParse(note.Beat, NumberStyles.Float, CultureInfo.InvariantCulture, out double beat) ? ((bar - 1) * beatsPerBar) + beat : null;

    // the pitches of the clip's note lines, the nearest to the line first
    private static List<string> Pitches(IReadOnlyList<string> lines, BlockNode block, int index)
    {
        int end = block.CloseLine >= 0 ? Math.Min(block.CloseLine, lines.Count - 1) : lines.Count - 1;
        List<(int Distance, string Name)> found = [];
        for (int i = block.Line + 1; i <= end; i++)
        {
            if (i == index) continue;
            string t = lines[i].Trim();
            if (!NoteLines.IsNoteLine(t) || NoteLines.ToEntry(t) is not { } entry || NotePipeline.ReadEntry(entry) is not { } note) continue;
            found.Add((Math.Abs(i - index), PitchName(note.Pitch)));
        }

        return [.. found.OrderBy(f => f.Distance).Select(f => f.Name).Distinct(StringComparer.Ordinal)];
    }

    private static string PitchName(string pitch) =>
        int.TryParse(pitch, NumberStyles.None, CultureInfo.InvariantCulture, out int p) && p is >= 0 and <= 127 ? NoteLines.Name(p) : pitch;
}
