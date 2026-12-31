using Ample.Tracker.Formats;

namespace Ample.Tracker.Text;

/// <summary>Reads a pattern: its first line by words, its rows straight from the text.</summary>
internal static class PatternParser
{
    private const int MostIssues = 100;

    /// <summary>Reads a pattern.</summary>
    internal static void Read(TextSection s, SectionResult r, TrackerFormat format)
    {
        string text = s.Text;
        int open = Brace(text), headEnd = open < 0 ? text.Length : open;
        string head = text.Substring(0, headEnd);
        WordCursor c = new WordCursor(head, "pattern", r.Issues);
        c.Take();
        string name = SectionParser.Heading(c, r, "pattern", 0, ModelLimits.Patterns - 1);
        int rows = 0, beat = 0, measure = 0;
        int? color = null;
        uint[] swing = [];
        bool exists = true;
        Word at = c.Peek;
        while (!c.Done)
        {
            if (c.TakeIf("rows")) rows = c.Int("The rows of a pattern", 1, ModelLimits.Rows, 64);
            else if (c.TakeIf("color")) color = c.Color();
            else if (c.TakeIf("rows-per-beat")) beat = c.Int("Rows per beat", 0, ModelLimits.Rows, 0);
            else if (c.TakeIf("rows-per-measure")) measure = c.Int("Rows per measure", 0, ModelLimits.Rows, 0);
            else if (c.TakeIf("swing")) swing = c.Swing("The swing");
            else if (c.TakeIf("absent")) exists = false;
            else c.Unknown("pattern");
        }

        if (rows == 0)
        {
            c.Error("AMP7003", "A pattern needs its number of rows: rows 64.", at, "write rows 64 in front of the {");
            rows = 64;
        }

        int[] starts = new int[rows], lines = new int[rows];
        for (int i = 0; i < rows; i++)
        {
            starts[i] = -1;
            lines[i] = -1;
        }

        List<TrackerCell[]> found = [];
        List<int> numbers = [];
        bool[] seen = new bool[256];
        int most = 1, last = -1, line = Lexer.CountLines(text, 0, headEnd);
        if (open < 0) c.Error("AMP7005", "A pattern needs a { behind its first line.", new Word(WordKind.End, headEnd, headEnd, "", false));
        for (int p = open < 0 ? text.Length : open + 1; p < text.Length; line++)
        {
            int end = Lexer.LineEnd(text, p), first = Lexer.SkipSpace(text, p, end);
            p = end + 1;
            if (first >= end || text[first] == '#') continue;
            if (text[first] == '}')
            {
                After(r, text, first + 1);
                break;
            }

            int stop = text.IndexOf('}', first), here = line;
            if (stop >= 0 && stop < end && !InComment(text, first, stop))
            {
                // Everything on one line, as in rows 64 { 0 1 C-5 }.
                p = stop;
                end = stop;
                line--;
            }

            RowWords row = RowText.Read(text, first, end);
            if (row.Row < 0 || row.Row >= rows)
            {
                Unread(r, text, row, first, end, rows);
                continue;
            }

            if (row.Row <= last)
            {
                string what = row.Row == last || starts[row.Row] >= 0 ? $"Row {row.Row} is there twice." : $"Row {row.Row} stands behind row {last}: rows must rise.";
                Put(r, text, "AMP7010", TrackerSeverity.Error, what, row.Words[0]);
                continue;
            }

            last = row.Row;
            starts[row.Row] = first;
            lines[row.Row] = here;
            TrackerCell[] cells = Cells(r, text, row, format, seen);
            most = Math.Max(most, cells.Length);
            found.Add(cells);
            numbers.Add(row.Row);
        }

        TrackerCell[] grid = new TrackerCell[rows * most];
        for (int i = 0; i < found.Count; i++)
        {
            for (int k = 0; k < found[i].Length; k++) grid[numbers[i] * most + k] = found[i][k];
        }

        r.Pattern = new TrackerPattern(rows, most, [.. grid]) { Name = name, Color = color, RowsPerBeat = beat, RowsPerMeasure = measure, Swing = [.. swing], Exists = exists };
        r.RowStarts = starts;
        r.RowLines = lines;
    }

    /// <summary>The first brace that is not in quotes, or -1.</summary>
    internal static int Brace(string text)
    {
        bool quoted = false;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (quoted && c == '\\') i++;
            // quotes-ok: the pattern text has its own escape, read on the line above
            else if (c == '"') quoted = !quoted;
            else if (c == '{' && !quoted) return i;
        }

        return -1;
    }

    private static bool InComment(string text, int from, int at)
    {
        for (int i = from + 1; i < at; i++)
        {
            if (text[i] == '#' && Lexer.IsSpace(text[i - 1]) && !Lexer.IsHexPair(text, i + 1, at)) return true;
        }

        return false;
    }

    private static void After(SectionResult r, string text, int from)
    {
        WordCursor rest = new WordCursor(text.Substring(from), "pattern", []);
        if (rest.Done) return;
        int start = Lexer.SkipSpace(text, from, text.Length);
        Put(r, text, "AMP7000", TrackerSeverity.Error, "Behind the closing brace of a pattern comes a new line.", new Word(WordKind.Word, start, text.Length, "", false));
    }

    private static void Put(SectionResult r, string text, string code, TrackerSeverity severity, string message, Word w, string? fix = null)
    {
        if (r.Issues.Count < MostIssues) r.Issues.Add(new TrackerIssue(code, severity, message, WordCursor.PlaceOf(text, w.Start, w.End), fix));
    }

    private static void Unread(SectionResult r, string text, RowWords row, int first, int end, int rows)
    {
        string word = row.Words.Count > 0 ? row.Words[0].Value : "";
        Word at = row.Words.Count > 0 ? row.Words[0] : new Word(WordKind.Word, first, end, "", true);
        if (word == "fill") Put(r, text, "AMP7015", TrackerSeverity.Error, "This fill line is expanded by AMPLE before the tracker reads the text; here it was not.", at);
        else if (row.Row >= rows) Put(r, text, "AMP7003", TrackerSeverity.Error, $"Row {row.Row} is not in a pattern of {rows} rows: they are 0 to {rows - 1}.", at);
        else Put(r, text, "AMP7011", TrackerSeverity.Error, $"A row starts with its number from 0 to {rows - 1}, not with {word}.", at);
    }

    private static TrackerCell[] Cells(SectionResult r, string text, RowWords row, TrackerFormat format, bool[] seen)
    {
        FormatRules rules = FormatRules.Of(format);
        int last = 0, width = 0;
        foreach (CellWords cell in row.Cells)
        {
            if (cell.Channel <= ModelLimits.Channels) width = Math.Max(width, cell.Channel);
        }

        TrackerCell[] cells = new TrackerCell[width];
        foreach (CellWords cell in row.Cells)
        {
            Word number = row.Words[cell.From];
            if (cell.Channel == 0 || cell.Channel > ModelLimits.Channels)
            {
                Put(r, text, "AMP7011", TrackerSeverity.Error, $"A cell starts with the number of its channel from 1 to {ModelLimits.Channels}, not with {number.Value}.", number);
                continue;
            }

            if (cell.Channel <= last)
            {
                string what = cell.Channel == last ? $"Channel {cell.Channel} is there twice in this row." : $"Channel {cell.Channel} stands behind channel {last}: channels must rise.";
                Put(r, text, "AMP7010", TrackerSeverity.Error, what, number);
                continue;
            }

            last = cell.Channel;
            CellRead read = CellText.Read(row.Words, cell.From + 1, cell.To, format);
            if (read.Code.Length > 0) Put(r, text, read.Code, TrackerSeverity.Error, read.Message, row.Words[cell.From + 1 + read.Word]);
            cells[cell.Channel - 1] = read.Cell;
            int instrument = read.Cell.Instrument, note = read.Cell.Note;
            if (note >= 1 && note <= 120 && (note < rules.LowNote || note > rules.HighNote) && !seen[0])
            {
                seen[0] = true;
                string range = $"{CellText.NoteName(rules.LowNote)} to {CellText.NoteName(rules.HighNote)}";
                string what = $"{CellText.NoteName(note)} is outside the notes of a {rules.Name} file ({range}): it plays, an export loses it.";
                Put(r, text, "AMP7004", TrackerSeverity.Warning, what, row.Words[cell.From + 1]);
            }

            if (instrument == 0 || seen[instrument] || TrackerNote.IsParameter(read.Cell.Note)) continue;
            seen[instrument] = true;
            r.Uses.Add(new SongValue("instrument", instrument, "", row.Words[Math.Min(cell.From + 2, cell.To - 1)]));
        }

        return cells;
    }
}
