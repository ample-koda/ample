using System.Globalization;
using System.Text;

namespace Ample.Language;

/// <summary>One note of a notes line as written, with where it is in the line (for the hints of an editor).</summary>
/// <param name="Text">The entry (<c>1:0:1:45:100</c>).</param>
/// <param name="Start">The column of its first character in the line.</param>
/// <param name="Entry">Its fields.</param>
public sealed record NoteWord(string Text, int Start, NoteEntry Entry);

/// <summary>A one-line notes value of a midi-clip as written: the indent, the entries and whether they were quoted.</summary>
/// <param name="Indent">The white space before <c>notes</c>.</param>
/// <param name="Words">The entries, in order.</param>
/// <param name="Quoted">Whether the entries stood in double quotes.</param>
public sealed record NotesLine(string Indent, IReadOnlyList<NoteWord> Words, bool Quoted);

/// <summary>What a folded notes line shows: <c>4 notes · A2–G2 · bars 1–2</c>.</summary>
/// <param name="Count">The number of notes.</param>
/// <param name="Low">The lowest pitch.</param>
/// <param name="High">The highest pitch.</param>
/// <param name="FirstBar">The first bar.</param>
/// <param name="LastBar">The last bar a note starts in.</param>
public sealed record NotesSummary(int Count, int Low, int High, int FirstBar, int LastBar)
{
    /// <summary>The text of the fold.</summary>
    /// <returns>The text.</returns>
    public override string ToString()
    {
        string notes = Count == 1 ? "1 note" : Count.ToString(CultureInfo.InvariantCulture) + " notes";
        string range = Low == High ? NoteLines.Name(Low) : NoteLines.Name(Low) + "–" + NoteLines.Name(High);
        string bars = FirstBar == LastBar ? "bar " + FirstBar.ToString(CultureInfo.InvariantCulture)
            : "bars " + FirstBar.ToString(CultureInfo.InvariantCulture) + "–" + LastBar.ToString(CultureInfo.InvariantCulture);
        return $"{notes} · {range} · {bars}";
    }
}

/// <summary>
/// The notes of a midi-clip one note to a line (ample 2): <c>notes 1:0:1:45:100 1:2:1:45:90</c> is also written as
/// <code>
/// notes {
///   note A2  at 1:0  len 1  vel 100
///   note A2  at 1:2  len 1  vel 90
/// }
/// </code>
/// Every field of a compact entry has a name, so the two forms hold the same text: the routing fields <c>ch</c>, <c>bank</c>, <c>prog</c> and
/// <c>tie</c> (in that order, as in <c>:ch:bank:prog:tie</c>) and the marks as <c>name=value</c> (<c>pan=20</c>). A pitch that is written as a plain
/// number (0 to 127, no leading zero) becomes its name; any other pitch text stays a number. The one rule of both sides: this class and
/// web/lib/note-lines.mjs, which both read spec-tests/note-lines/cases.json.
/// </summary>
public static class NoteLines
{
    /// <summary>The first AMPLE version that reads a one-line note.</summary>
    public const int From = 2;

    /// <summary>How many notes an editor expands without asking first (a setting of the editors may change it).</summary>
    public const int AskAbove = 32;

    private static readonly string[] PitchNames = ["C", "C#", "D", "D#", "E", "F", "F#", "G", "G#", "A", "A#", "B"];
    private static readonly string[] Routing = ["ch", "bank", "prog", "tie"];

    /// <summary>The name of a MIDI pitch (45 is A2, 60 is C4).</summary>
    /// <param name="pitch">The pitch, 0 to 127.</param>
    /// <returns>The name.</returns>
    public static string Name(int pitch) => PitchNames[pitch % 12] + ((pitch / 12) - 1).ToString(CultureInfo.InvariantCulture);

    /// <summary>Reads a pitch name (<c>A2</c>, <c>C#4</c>, <c>Bb3</c>, <c>C-1</c>) as its MIDI number.</summary>
    /// <param name="text">The name.</param>
    /// <param name="pitch">The number.</param>
    /// <returns>True when the text is a name of a pitch 0 to 127.</returns>
    public static bool TryPitch(string text, out int pitch)
    {
        pitch = -1;
        if (text.Length < 2) return false;
        int step = char.ToUpperInvariant(text[0]) switch { 'C' => 0, 'D' => 2, 'E' => 4, 'F' => 5, 'G' => 7, 'A' => 9, 'B' => 11, _ => -1 };
        if (step < 0 || text[0] is < 'A' or > 'G') return false;
        int k = 1;
        if (text[k] is '#' or 'b')
        {
            step += text[k] == '#' ? 1 : -1;
            k++;
        }

        string octave = text[k..];
        // one digit, or -1: the octave is written as the names are (A2, C-1)
        bool digit = octave.Length == 1 && char.IsAsciiDigit(octave[0]);
        if (!digit && octave != "-1") return false;
        int o = digit ? octave[0] - '0' : -1;
        int value = ((o + 1) * 12) + step;
        if (value is < 0 or > 127) return false;
        pitch = value;
        return true;
    }

    // a pitch as written in an entry becomes its name only when the number reads back to the same text
    private static string PitchWord(string written) =>
        int.TryParse(written, NumberStyles.None, CultureInfo.InvariantCulture, out int p) && p is >= 0 and <= 127
            && p.ToString(CultureInfo.InvariantCulture) == written ? Name(p) : written;

    /// <summary>The hint of a note (<c>A2 · 1 beat · v100</c>).</summary>
    /// <param name="entry">The fields.</param>
    /// <returns>The text.</returns>
    public static string Hint(NoteEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        string beats = entry.Length == "1" ? "1 beat" : entry.Length + " beats";
        return $"{PitchWord(entry.Pitch)} · {beats} · v{entry.Velocity}";
    }

    /// <summary>Writes one compact entry as a one-line note (without indent), or null when the text is not a note entry.</summary>
    /// <param name="entry">The entry (<c>1:0:1:45:100:0:0:5;pan=20</c>).</param>
    /// <returns>The line (<c>note A2  at 1:0  len 1  vel 100  ch 0  bank 0  prog 5  pan=20</c>).</returns>
    public static string? ToLine(string entry) => NotePipeline.ReadEntry(entry) is { } e ? string.Join("  ", Groups(e)) : null;

    private static List<string> Groups(NoteEntry e)
    {
        List<string> groups = ["note " + PitchWord(e.Pitch), $"at {e.Bar}:{e.Beat}", "len " + e.Length, "vel " + e.Velocity];
        string[] tail = e.Tail.Split(':', StringSplitOptions.RemoveEmptyEntries);
        for (int k = 0; k < tail.Length; k++) groups.Add(Routing[k] + " " + tail[k]);
        groups.AddRange(e.Ext.Split(';', StringSplitOptions.RemoveEmptyEntries));
        return groups;
    }

    /// <summary>Whether a trimmed line is a one-line note (it starts with <c>note</c> and is not the head of a <c>note {</c> block).</summary>
    /// <param name="trimmed">The line without its indent.</param>
    /// <returns>True for a one-line note.</returns>
    public static bool IsNoteLine(string trimmed)
    {
        ArgumentNullException.ThrowIfNull(trimmed);
        return trimmed.Length > 5 && trimmed.StartsWith("note", StringComparison.Ordinal) && trimmed[4] is ' ' or '\t' && trimmed[5..].Trim() != "{";
    }

    /// <summary>Reads a one-line note back as its compact entry, or null when it is not one (a field is missing, unknown, twice, or out of order).</summary>
    /// <param name="line">The line (indent allowed).</param>
    /// <returns>The entry.</returns>
    public static string? ToEntry(string line)
    {
        ArgumentNullException.ThrowIfNull(line);
        string t = line.Trim();
        if (!IsNoteLine(t)) return null;
        string[] words = t.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
        string? pitch = null, at = null, len = null, vel = null;
        string?[] tail = new string?[Routing.Length];
        StringBuilder marks = new();
        int k = 1;
        if (k >= words.Length) return null;
        pitch = TryPitch(words[k], out int named) ? named.ToString(CultureInfo.InvariantCulture) : words[k];
        k++;
        while (k < words.Length)
        {
            string w = words[k];
            int eq = w.IndexOf('=', StringComparison.Ordinal);
            if (eq > 0)
            {
                marks.Append(';').Append(w);
                k++;
                continue;
            }

            if (marks.Length > 0 || k + 1 >= words.Length) return null;   // the marks come last, and every name has a value
            string value = words[k + 1];
            int r = Array.IndexOf(Routing, w);
            if (r >= 0)
            {
                if (tail[r] is not null || (r > 0 && tail[r - 1] is null) || (r + 1 < tail.Length && tail[r + 1] is not null)) return null;
                tail[r] = value;
            }
            else
            {
                switch (w)
                {
                    case "at" when at is null: at = value; break;
                    case "len" when len is null: len = value; break;
                    case "vel" when vel is null: vel = value; break;
                    default: return null;
                }
            }

            k += 2;
        }

        // "at" holds bar:beat, so exactly one colon
        if (at is null || len is null || vel is null || at.Count(c => c == ':') != 1) return null;
        StringBuilder entry = new();
        entry.Append(at).Append(':').Append(len).Append(':').Append(pitch).Append(':').Append(vel);
        foreach (string? f in tail)
        {
            if (f is null) break;
            entry.Append(':').Append(f);
        }

        entry.Append(marks);
        string text = entry.ToString();
        return NotePipeline.ReadEntry(text) is not null ? text : null;
    }

    /// <summary>Reads a line that holds the compact notes of a clip and nothing else (<c>notes 1:0:1:45:100 ...</c>, quoted or not), or null.</summary>
    /// <param name="line">The line.</param>
    /// <returns>The notes, or null (no notes line, a formula, a comment after it, a word that is not a note, or no notes at all).</returns>
    public static NotesLine? ReadCompact(string line)
    {
        ArgumentNullException.ThrowIfNull(line);
        string t = line.TrimStart();
        string indent = line[..(line.Length - t.Length)];
        if (!t.StartsWith("notes", StringComparison.Ordinal) || t.Length < 7 || t[5] is not (' ' or '\t')) return null;
        int at = 5;
        while (at < t.Length && t[at] is ' ' or '\t') at++;
        string rest = t[at..].TrimEnd();
        bool quoted = rest.Length >= 2 && rest[0] == '"' && rest[^1] == '"';
        int from = indent.Length + at + (quoted ? 1 : 0);
        string body = quoted ? rest[1..^1] : rest;
        if (body.Length == 0 || body.Contains('"', StringComparison.Ordinal) || body.Contains('#', StringComparison.Ordinal)) return null;
        List<NoteWord> words = [];
        int i = 0;
        while (i < body.Length)
        {
            while (i < body.Length && body[i] is ' ' or '\t') i++;
            if (i >= body.Length) break;
            int start = i;
            while (i < body.Length && body[i] is not (' ' or '\t')) i++;
            string word = body[start..i];
            if (NotePipeline.ReadEntry(word) is not { } e) return null;
            words.Add(new NoteWord(word, from + start, e));
        }

        return words.Count == 0 ? null : new NotesLine(indent, words, quoted);
    }

    /// <summary>The fold text of a notes line, or null when it is not one.</summary>
    /// <param name="line">The line.</param>
    /// <returns>The summary.</returns>
    public static NotesSummary? Summary(string line) => ReadCompact(line) is { } n ? SummaryOf(n.Words.Select(w => w.Entry).ToList()) : null;

    /// <summary>The summary of some notes, or null when there are none.</summary>
    /// <param name="entries">The notes.</param>
    /// <returns>The summary.</returns>
    public static NotesSummary? SummaryOf(IReadOnlyList<NoteEntry> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);
        int low = int.MaxValue, high = int.MinValue, first = int.MaxValue, last = int.MinValue, count = 0;
        foreach (NoteEntry e in entries)
        {
            if (!int.TryParse(e.Pitch, NumberStyles.None, CultureInfo.InvariantCulture, out int p) || p > 127
                || !int.TryParse(e.Bar, NumberStyles.None, CultureInfo.InvariantCulture, out int bar)) continue;
            count++;
            low = Math.Min(low, p);
            high = Math.Max(high, p);
            first = Math.Min(first, bar);
            last = Math.Max(last, bar);
        }

        return count == 0 ? null : new NotesSummary(count, low, high, first, last);
    }

    /// <summary>
    /// Writes a notes line one note to a line: <c>notes {</c>, a line per note two spaces deeper (the first four fields in columns), <c>}</c>. Null when
    /// the line is not a plain notes line (<see cref="ReadCompact"/>). <see cref="Collapse"/> gives the line back with one space between the notes and no quotes.
    /// </summary>
    /// <param name="line">The line.</param>
    /// <returns>The lines.</returns>
    public static IReadOnlyList<string>? Expand(string line)
    {
        if (ReadCompact(line) is not { } n) return null;
        List<List<string>> rows = [.. n.Words.Select(w => Groups(w.Entry))];
        int[] width = new int[4];
        foreach (List<string> row in rows)
        {
            for (int k = 0; k < 4; k++) width[k] = Math.Max(width[k], row[k].Length);
        }

        List<string> output = [n.Indent + "notes {"];
        foreach (List<string> row in rows)
        {
            StringBuilder b = new(n.Indent + "  ");
            for (int k = 0; k < row.Count; k++)
            {
                if (k > 0) b.Append("  ");
                b.Append(k < 3 && k + 1 < row.Count ? row[k].PadRight(width[k]) : row[k]);
            }

            output.Add(b.ToString().TrimEnd());
        }

        output.Add(n.Indent + "}");
        return output;
    }

    /// <summary>The lines of a block of one-line notes that holds the given line: from its <c>notes {</c> to its <c>}</c>, or null.</summary>
    /// <param name="lines">The lines of the text.</param>
    /// <param name="line">A line of the block (0-based): the head, a note or the closing brace.</param>
    /// <returns>The first and last line (0-based).</returns>
    public static (int First, int Last)? BlockAt(IReadOnlyList<string> lines, int line)
    {
        ArgumentNullException.ThrowIfNull(lines);
        if (line < 0 || line >= lines.Count) return null;
        int head = line;
        while (head >= 0 && lines[head].Trim() != "notes {")
        {
            string t = lines[head].Trim();
            if (head != line && !IsNoteLine(t)) return null;
            if (head == line && !IsNoteLine(t) && t != "}") return null;
            head--;
        }

        if (head < 0) return null;
        int end = head + 1;
        while (end < lines.Count && IsNoteLine(lines[end].Trim())) end++;
        if (end >= lines.Count || lines[end].Trim() != "}" || end == head + 1 || line > end) return null;
        return (head, end);
    }

    /// <summary>
    /// The lines of a block of one-line notes after its notes became <paramref name="value"/> (a compact notes value, as a note editor writes it): a note
    /// that is still there keeps its line as it was written, a new or changed note gets a new line in the order of the value. Null when the block holds
    /// another line (a comment, a <c>note {</c> block) or the value is not plain compact notes.
    /// </summary>
    /// <param name="block">The lines from <c>notes {</c> to <c>}</c>.</param>
    /// <param name="value">The new value, quoted or not.</param>
    /// <returns>The lines from <c>notes {</c> to <c>}</c>.</returns>
    public static IReadOnlyList<string>? Rewrite(IReadOnlyList<string> block, string value)
    {
        ArgumentNullException.ThrowIfNull(block);
        ArgumentNullException.ThrowIfNull(value);
        if (Collapse(block) is null || ReadCompact("notes " + value.Trim()) is not { } next) return null;
        string indent = block[0][..(block[0].Length - block[0].TrimStart().Length)];
        string inner = block[1][..(block[1].Length - block[1].TrimStart().Length)];
        Dictionary<string, Queue<string>> kept = new(StringComparer.Ordinal);
        for (int k = 1; k < block.Count - 1; k++)
        {
            string entry = ToEntry(block[k])!;
            if (!kept.TryGetValue(entry, out Queue<string>? same)) kept[entry] = same = new Queue<string>();
            same.Enqueue(block[k]);
        }

        List<string> output = [indent + "notes {"];
        foreach (NoteWord word in next.Words)
        {
            if (kept.TryGetValue(word.Text, out Queue<string>? same) && same.Count > 0) output.Add(same.Dequeue());
            else output.Add(inner + ToLine(word.Text));
        }

        output.Add(indent + "}");
        return output;
    }

    /// <summary>Writes a block of one-line notes back as one notes line, or null when a line of it is not a note (a comment, a <c>note {</c> block).</summary>
    /// <param name="block">The lines from <c>notes {</c> to <c>}</c>.</param>
    /// <returns>The line.</returns>
    public static string? Collapse(IReadOnlyList<string> block)
    {
        ArgumentNullException.ThrowIfNull(block);
        if (block.Count < 3 || block[0].Trim() != "notes {" || block[^1].Trim() != "}") return null;
        string indent = block[0][..(block[0].Length - block[0].TrimStart().Length)];
        List<string> entries = [];
        for (int k = 1; k < block.Count - 1; k++)
        {
            if (ToEntry(block[k]) is not { } e) return null;
            entries.Add(e);
        }

        return indent + "notes " + string.Join(' ', entries);
    }
}
