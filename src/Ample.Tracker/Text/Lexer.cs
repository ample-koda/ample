using System.Text;

namespace Ample.Tracker.Text;

/// <summary>The kinds of words.</summary>
internal enum WordKind
{
    /// <summary>Letters, digits and signs without a space.</summary>
    Word,
    /// <summary>A text in quotes.</summary>
    Text,
    /// <summary>An open brace.</summary>
    Open,
    /// <summary>A closing brace.</summary>
    Close,
    /// <summary>A bar.</summary>
    Bar,
    /// <summary>An equals sign.</summary>
    Equals,
    /// <summary>A comment, to the end of the line.</summary>
    Comment,
    /// <summary>A line that starts with a bar: its text is taken as it is.</summary>
    Line,
    /// <summary>A quote that is not closed.</summary>
    Bad,
    /// <summary>Behind the last word.</summary>
    End,
}

/// <summary>One word with its place.</summary>
internal sealed class Word
{
    /// <summary>Makes it.</summary>
    internal Word(WordKind kind, int start, int end, string value, bool first)
    {
        Kind = kind;
        Start = start;
        End = end;
        Value = value;
        First = first;
    }

    /// <summary>What it is.</summary>
    internal WordKind Kind { get; }

    /// <summary>Its first character.</summary>
    internal int Start { get; }

    /// <summary>Behind its last character.</summary>
    internal int End { get; }

    /// <summary>The word; of a text what the quotes hold.</summary>
    internal string Value { get; }

    /// <summary>Whether it is the first of its line.</summary>
    internal bool First { get; }
}

/// <summary>A statement of a text, with everything up to its closing brace.</summary>
internal sealed class TextSection
{
    /// <summary>Makes it.</summary>
    internal TextSection(string keyword, int start, int end, int line, int lines, string text, bool closed)
    {
        Keyword = keyword;
        Start = start;
        End = end;
        Line = line;
        Lines = lines;
        Text = text;
        Closed = closed;
    }

    /// <summary>Its first word.</summary>
    internal string Keyword { get; }

    /// <summary>Its first character in the whole text.</summary>
    internal int Start { get; }

    /// <summary>Behind its last character.</summary>
    internal int End { get; }

    /// <summary>The line of its first character, from 1.</summary>
    internal int Line { get; }

    /// <summary>How many lines it has.</summary>
    internal int Lines { get; }

    /// <summary>Its characters.</summary>
    internal string Text { get; }

    /// <summary>Whether every brace is closed.</summary>
    internal bool Closed { get; }

    /// <summary>What it says; null until it is read.</summary>
    internal SectionResult? Result { get; set; }

    /// <summary>How far its first character is from the margin.</summary>
    internal int Indent { get; init; }

    /// <summary>The format it was read for.</summary>
    internal int ReadAs { get; set; } = -1;

    /// <summary>The same statement at another place.</summary>
    internal TextSection Moved(int by, int lines) => new TextSection(Keyword, Start + by, End + by, Line + lines, Lines, Text, Closed) { Result = Result, ReadAs = ReadAs, Indent = Indent };
}

/// <summary>Cuts a text into statements and words.</summary>
internal static class Lexer
{
    // Statements that also end a section in front of them that was never closed. Words that an instrument knows too are not among them.
    private static readonly string[] Enders = ["pattern", "instrument", "sequence", "sample", "channel", "message", "macros", "chunk", "history", "tracker"];

    /// <summary>Whether a character parts words.</summary>
    internal static bool IsSpace(char c) => c == ' ' || c == '\t' || c == '\r' || c == '\uFEFF';

    /// <summary>The first character from a place on that is no space, or the end.</summary>
    internal static int SkipSpace(string text, int from, int to)
    {
        while (from < to && IsSpace(text[from])) from++;
        return from;
    }

    /// <summary>The end of a line: the place of the line feed, or the end of the text.</summary>
    internal static int LineEnd(string text, int from)
    {
        int at = text.IndexOf('\n', from);
        return at < 0 ? text.Length : at;
    }

    // The letters, digits and hyphens from a place on.
    private static string Name(string text, int from, int to)
    {
        int end = from;
        while (end < to && ((text[end] >= 'a' && text[end] <= 'z') || (text[end] >= 'A' && text[end] <= 'Z') || (text[end] >= '0' && text[end] <= '9') || text[end] == '-')) end++;
        return text.Substring(from, end - from);
    }

    /// <summary>Adds the statements from a place on (the start of a line). It ends at the first of the stops that it comes to with no
    /// brace open, and gives it; else -1.</summary>
    internal static int Sections(string text, int from, int line, int[] stops, List<TextSection> found)
    {
        int at = from, depth = 0, start = -1, first = 0, next = 0;
        string keyword = "";
        while (at < text.Length)
        {
            if (depth == 0 && start < 0)
            {
                while (next < stops.Length && stops[next] < at) next++;
                if (next < stops.Length && stops[next] == at) return at;
            }

            int end = LineEnd(text, at), p = SkipSpace(text, at, end);
            if (depth > 0 && p == at && p < end && Ends(text, p, end))
            {
                found.Add(Make(text, keyword, start, at, first, line - first, false));
                depth = 0;
                start = -1;
            }

            if (depth == 0 && p < end && text[p] != '#')
            {
                start = p;
                first = line;
                keyword = Name(text, p, end);
            }

            if (start >= 0 && (depth == 0 || p == end || text[p] != '|')) depth = Depth(text, p, end, depth);
            if (start >= 0 && depth <= 0)
            {
                found.Add(Make(text, keyword, start, end, first, line - first + 1, depth == 0));
                start = -1;
                depth = 0;
            }

            line++;
            at = end + 1;
        }

        if (start >= 0) found.Add(Make(text, keyword, start, text.Length, first, line - first, false));
        return -1;
    }

    private static TextSection Make(string text, string keyword, int start, int end, int line, int lines, bool closed)
    {
        while (end > start && (IsSpace(text[end - 1]) || text[end - 1] == '\n')) end--;
        int indent = start == 0 ? 0 : start - text.LastIndexOf('\n', start - 1) - 1;
        return new TextSection(keyword, start, end, line, lines, text.Substring(start, end - start), closed) { Indent = indent };
    }

    // Whether a line that starts at the margin starts a statement, though a brace is still open.
    private static bool Ends(string text, int from, int end)
    {
        char c = text[from];
        if (c < 'a' || c > 'z') return false;
        return Array.IndexOf(Enders, Name(text, from, end)) >= 0;
    }

    /// <summary>The braces that are open behind a line.</summary>
    internal static int Depth(string text, int from, int end, int depth)
    {
        bool quoted = false, row = from < end && text[from] >= '0' && text[from] <= '9';
        for (int i = from; i < end; i++)
        {
            char c = text[i];
            if (quoted)
            {
                if (c == '\\') i++;
                // quotes-ok: the pattern text of a tracker has its own reader; a backslash takes the next character there too
                else if (c == '"') quoted = false;
            }
            else if (c == '"')
            {
                quoted = !row;
            }
            else if (c == '#' && (i == from || IsSpace(text[i - 1])) && !IsColor(text, i, end) && !(row && IsHexPair(text, i + 1, end)))
            {
                break;
            }
            else if (c == '{')
            {
                depth++;
            }
            else if (c == '}')
            {
                depth--;
            }
        }

        return depth;
    }

    /// <summary>Whether a hash sign starts a colour: six hex digits behind the word color.</summary>
    internal static bool IsColor(string text, int at, int end)
    {
        if (at + 7 > end || (at + 7 < end && !IsSpace(text[at + 7]))) return false;
        for (int i = 1; i <= 6; i++)
        {
            if (!IsHex(text[at + i])) return false;
        }

        int p = at;
        while (p > 0 && IsSpace(text[p - 1])) p--;
        return p >= 5 && text.Substring(p - 5, 5) == "color";
    }

    /// <summary>Whether a character is a hex digit.</summary>
    internal static bool IsHex(char c) => (c >= '0' && c <= '9') || (c >= 'A' && c <= 'F') || (c >= 'a' && c <= 'f');

    /// <summary>Whether two hex digits stand alone at a place.</summary>
    internal static bool IsHexPair(string text, int at, int end) =>
        at + 2 <= end && IsHex(text[at]) && IsHex(text[at + 1]) && (at + 2 == end || IsSpace(text[at + 2]) || text[at + 2] == '|' || text[at + 2] == '\n');

    /// <summary>The words of a piece of a text, line by line.</summary>
    internal static List<Word> Words(string text, int from, int to)
    {
        List<Word> words = [];
        int at = from;
        while (at < to)
        {
            int end = Math.Min(LineEnd(text, at), to), p = SkipSpace(text, at, end);
            if (p < end && text[p] == '|')
            {
                int last = end > p && text[end - 1] == '\r' ? end - 1 : end;
                words.Add(new Word(WordKind.Line, p, last, text.Substring(p + 1, last - p - 1), true));
            }
            else
            {
                Line(text, p, end, words);
            }

            at = end + 1;
        }

        return words;
    }

    private static void Line(string text, int p, int end, List<Word> words)
    {
        bool first = true;
        while (p < end)
        {
            char c = text[p];
            int start = p;
            WordKind kind = WordKind.Word;
            string value = "";
            if (c == '#' && !IsColor(text, p, end))
            {
                p = end > start && text[end - 1] == '\r' ? end - 1 : end;
                kind = WordKind.Comment;
                value = text.Substring(start, p - start);
            }
            else if (c == '"')
            {
                p = Quote(text, start, end);
                kind = p < 0 ? WordKind.Bad : WordKind.Text;
                if (p < 0) p = end;
                value = kind == WordKind.Bad ? text.Substring(start, p - start) : Unquote(text, start + 1, p - 1);
            }
            else if (c == '{' || c == '}' || c == '|' || c == '=')
            {
                p++;
                kind = c == '{' ? WordKind.Open : c == '}' ? WordKind.Close : c == '|' ? WordKind.Bar : WordKind.Equals;
                value = text.Substring(start, 1);
            }
            else
            {
                while (p < end && !IsSpace(text[p]) && text[p] != '{' && text[p] != '}' && text[p] != '|' && text[p] != '=' && text[p] != '"') p++;
                value = text.Substring(start, p - start);
            }

            words.Add(new Word(kind, start, p, value, first));
            first = false;
            p = SkipSpace(text, p, end);
        }
    }

    // Behind the closing quote, or -1.
    private static int Quote(string text, int start, int end)
    {
        for (int i = start + 1; i < end; i++)
        {
            if (text[i] == '\\') i++;
            else if (text[i] == '"') return i + 1;
        }

        return -1;
    }

    private static string Unquote(string text, int from, int to)
    {
        StringBuilder value = new();
        for (int i = from; i < to; i++)
        {
            char c = text[i];
            if (c != '\\' || i + 1 >= to)
            {
                value.Append(c);
                continue;
            }

            char e = text[++i];
            if (e == 'n') value.Append('\n');
            else if (e == 't') value.Append('\t');
            else if (e == 'x' && i + 2 < to && IsHex(text[i + 1]) && IsHex(text[i + 2]))
            {
                value.Append((char)(int)Foundations.Num.Hex(text.Substring(i + 1, 2)));
                i += 2;
            }
            else value.Append(e);
        }

        return value.ToString();
    }

    /// <summary>A text in quotes.</summary>
    internal static string Quoted(string value)
    {
        StringBuilder text = new();
        text.Append('"');
        for (int i = 0; i < value.Length; i++)
        {
            char c = value[i];
            if (c == '"' || c == '\\') text.Append('\\');
            if (c == '\n') text.Append("\\n");
            else if (c == '\t') text.Append("\\t");
            else if (c < ' ' || c == '\u007F' || c == '\uFEFF') text.Append("\\x" + Foundations.Num.ToHex(c & 255, 2));
            else text.Append(c);
        }

        text.Append('"');
        return text.ToString();
    }

    /// <summary>How many line feeds a piece of a text has.</summary>
    internal static int CountLines(string text, int from, int to)
    {
        int count = 0;
        for (int at = text.IndexOf('\n', from); at >= 0 && at < to; at = text.IndexOf('\n', at + 1)) count++;
        return count;
    }
}
