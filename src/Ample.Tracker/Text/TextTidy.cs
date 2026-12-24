using System.Globalization;
using System.Text;
using Ample.Tracker.Foundations;

namespace Ample.Tracker.Text;

/// <summary>Tidies a text that a person wrote: margins, rows and the spaces at the ends of lines. Comments, order and unknown words
/// stay.</summary>
internal static class TextTidy
{
    /// <summary>The tidy text; tidying it again changes nothing.</summary>
    internal static string Tidy(string text)
    {
        int first = text.IndexOf('\n', StringComparison.Ordinal);
        string end = first > 0 && text[first - 1] == '\r' ? "\r\n" : "\n";
        List<TextSection> sections = [];
        Lexer.Sections(text, 0, 1, [], sections);
        TrackerFormat format = TextParser.FormatOf(sections);
        List<string> lines = [];
        int at = 0;
        foreach (TextSection s in sections)
        {
            Between(text, at, s.Start - s.Indent, lines);
            if (s.Keyword == "pattern") Pattern(s, format, lines);
            else Section(s, lines);
            at = Math.Min(text.Length, Lexer.LineEnd(text, s.End) + 1);
        }

        Between(text, at, text.Length, lines);
        while (lines.Count > 0 && lines[lines.Count - 1].Length == 0) lines.RemoveAt(lines.Count - 1);
        StringBuilder tidy = new();
        foreach (string line in lines)
        {
            tidy.Append(line);
            tidy.Append(end);
        }

        return tidy.ToString();
    }

    // Comments and empty lines between two statements; more than one empty line becomes one.
    private static void Between(string text, int from, int to, List<string> lines)
    {
        while (from < to)
        {
            int end = Math.Min(Lexer.LineEnd(text, from), to);
            string line = Trimmed(text, from, end);
            if (line.Length > 0 || (lines.Count > 0 && lines[lines.Count - 1].Length > 0)) lines.Add(line);
            from = end + 1;
        }
    }

    // A piece of one line without the spaces around it.
    private static string Trimmed(string text, int from, int to)
    {
        from = Lexer.SkipSpace(text, from, to);
        while (to > from && Lexer.IsSpace(text[to - 1])) to--;
        return text.Substring(from, to - from);
    }

    private static string Margin(int depth) => "".PadLeft(Math.Max(0, depth) * 2);

    private static void Section(TextSection s, List<string> lines)
    {
        int depth = 0;
        for (int at = 0; at <= s.Text.Length;)
        {
            int end = Lexer.LineEnd(s.Text, at), p = Lexer.SkipSpace(s.Text, at, end);
            if (depth > 0 && p < end && s.Text[p] == '|')
            {
                int last = s.Text[end - 1] == '\r' ? end - 1 : end;
                lines.Add(string.Concat(Margin(depth), s.Text.AsSpan(p, last - p)));
                at = end + 1;
                continue;
            }

            string line = Trimmed(s.Text, at, end);
            int left = depth;
            for (int i = p; i < end && s.Text[i] == '}'; i++) left--;
            lines.Add(line.Length == 0 ? "" : Margin(left) + line);
            depth = Math.Max(0, Lexer.Depth(s.Text, p, end, depth));
            at = end + 1;
        }
    }

    private static void Pattern(TextSection s, TrackerFormat format, List<string> lines)
    {
        int open = PatternParser.Brace(s.Text), body = open < 0 ? -1 : Lexer.LineEnd(s.Text, open);
        if (body < 0 || body >= s.Text.Length || Lexer.SkipSpace(s.Text, open + 1, body) < body && s.Text[Lexer.SkipSpace(s.Text, open + 1, body)] != '#')
        {
            // A pattern on one line, or rows behind the brace: only its margins are set right.
            Section(s, lines);
            return;
        }

        SectionResult r = SectionParser.Read(s, format);
        int rowWidth = RowText.RowWidth(r.Pattern!.Rows), channelWidth = 1;
        for (int at = body + 1; at < s.Text.Length; at = Lexer.LineEnd(s.Text, at) + 1)
        {
            RowWords row = RowText.Read(s.Text, at, Lexer.LineEnd(s.Text, at));
            if (row.Row < 0) continue;
            foreach (CellWords c in row.Cells) channelWidth = Math.Max(channelWidth, Num.Text(c.Channel).Length);
        }

        for (int at = 0; at <= body; at = Lexer.LineEnd(s.Text, at) + 1) lines.Add((at > 0 ? "  " : "") + Trimmed(s.Text, at, Lexer.LineEnd(s.Text, at)));
        for (int at = body + 1; at <= s.Text.Length; at = Lexer.LineEnd(s.Text, at) + 1)
        {
            int end = Lexer.LineEnd(s.Text, at);
            string line = Trimmed(s.Text, at, end);
            if (line.Length == 0) lines.Add("");
            else if (line[0] == '}') lines.Add(line);
            else lines.Add(Row(line, rowWidth, channelWidth, format));
        }
    }

    // A row in its columns; a line that is no row only gets its margin.
    private static string Row(string line, int rowWidth, int channelWidth, TrackerFormat format)
    {
        RowWords row = RowText.Read(line, 0, line.Length);
        bool good = row.Row >= 0 && (row.Star || row.Cells.Count > 0) && line.IndexOf('}', StringComparison.Ordinal) < 0;
        int count = row.Comment < 0 ? row.Words.Count : row.Comment, bars = 0;
        for (int i = 0; i < count; i++) bars += row.Words[i].Kind == WordKind.Bar ? 1 : 0;
        foreach (CellWords c in row.Cells) good = good && c.Channel > 0;
        if (!good || (!row.Star && bars != row.Cells.Count - 1)) return "  " + line;
        StringBuilder text = new();
        text.Append(CultureInfo.InvariantCulture, $"  {Num.Text(row.Row).PadLeft(rowWidth)}  ");
        if (row.Star) text.Append('*');
        for (int k = 0; k < row.Cells.Count; k++)
        {
            CellWords c = row.Cells[k];
            if (k > 0) text.Append(" | ");
            text.Append(Num.Text(c.Channel).PadLeft(channelWidth));
            CellRead read = CellText.Read(row.Words, c.From + 1, c.To, format);
            string cell = read.Code.Length > 0 ? "" : CellText.Write(read.Cell, format);
            for (int i = c.From + 1; i < c.To && cell.Length == 0; i++) text.Append(" " + row.Words[i].Value);
            if (cell.Length > 0) text.Append(" " + cell);
        }

        if (row.Comment >= 0) text.Append("  " + row.Words[row.Comment].Value.TrimEnd());
        return text.ToString();
    }
}
