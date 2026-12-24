using System.Text;
using Ample.Tracker.Text;

namespace Ample.Tracker.Editing;

/// <summary>A comment of a statement and the line that it belongs to.</summary>
internal sealed class KeptComment
{
    /// <summary>Makes it.</summary>
    internal KeptComment(string key, string text, bool alone)
    {
        Key = key;
        Text = text;
        Alone = alone;
    }

    /// <summary>The first word of its line, or of the line under it, and how often that word came before.</summary>
    internal string Key { get; }

    /// <summary>The comment with its hash sign.</summary>
    internal string Text { get; }

    /// <summary>Whether it has a line of its own.</summary>
    internal bool Alone { get; }

    /// <summary>Whether it found its place.</summary>
    internal bool Placed { get; set; }
}

/// <summary>Writes a statement again and keeps its comments.</summary>
internal static class SectionLines
{
    // The first word of a line, and how often it came before in the same statement; the head and a closing brace have names of their own.
    private static string KeyOf(string first, int line, Dictionary<string, int> seen)
    {
        if (line == 0) return "";
        if (first.Length > 0 && first[0] == '}') return "}";
        int n = seen.GetValueOrDefault(first);
        seen[first] = n + 1;
        return $"{first} {n}";
    }

    private static string FirstWord(string line)
    {
        int from = Lexer.SkipSpace(line, 0, line.Length), to = from;
        while (to < line.Length && !Lexer.IsSpace(line[to])) to++;
        return line.Substring(from, to - from);
    }

    // The comment of a line, or an empty text.
    private static string CommentOf(string line, bool row)
    {
        if (row)
        {
            RowWords words = RowText.Read(line, 0, line.Length);
            return words.Comment < 0 ? "" : words.Words[words.Comment].Value;
        }

        foreach (Word w in Lexer.Words(line, 0, line.Length))
        {
            if (w.Kind == WordKind.Comment) return w.Value;
        }

        return "";
    }

    private static List<KeptComment> Comments(string text, bool pattern)
    {
        List<KeptComment> found = [];
        List<string> waiting = [];
        Dictionary<string, int> seen = [];
        string[] lines = text.Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            string line = lines[i], first = FirstWord(line);
            if (first.Length == 0) continue;
            string comment = CommentOf(line, pattern && i > 0).TrimEnd();
            if (first[0] == '#')
            {
                waiting.Add(comment);
                continue;
            }

            string key = KeyOf(first, i, seen);
            foreach (string w in waiting) found.Add(new KeptComment(key, w, true));
            waiting = [];
            if (comment.Length > 0) found.Add(new KeptComment(key, comment, false));
        }

        foreach (string w in waiting) found.Add(new KeptComment("}", w, true));
        return found;
    }

    /// <summary>The lines of a statement with the comments of the text that they replace.</summary>
    internal static List<string> WithComments(List<string> lines, string old, bool pattern)
    {
        List<KeptComment> comments = Comments(old, pattern);
        if (comments.Count == 0) return lines;
        List<string> made = [];
        Dictionary<string, int> seen = [];
        for (int i = 0; i < lines.Count; i++)
        {
            string key = KeyOf(FirstWord(lines[i]), i, seen), behind = "";
            foreach (KeptComment c in comments)
            {
                if (c.Placed || c.Key != key) continue;
                c.Placed = true;
                if (c.Alone) made.Add("  " + c.Text);
                else behind += "  " + c.Text;
            }

            made.Add(lines[i] + behind);
        }

        // A comment of a line that is gone stands in front of the last line, or in front of the whole statement when that is one line.
        int at = lines.Count > 1 ? made.Count - 1 : 0;
        foreach (KeptComment c in comments)
        {
            if (c.Placed) continue;
            made.Insert(at, (lines.Count > 1 ? "  " : "") + c.Text);
            at++;
        }

        return made;
    }
}

/// <summary>Changes of a text, in any order.</summary>
internal sealed class PatchList
{
    private readonly List<TextPatch> patches = [];

    /// <summary>A stretch of the text becomes another text; changes at one place come behind each other.</summary>
    internal void Put(int start, int length, string text) => patches.Add(new TextPatch(start, length, text));

    /// <summary>The changes in order, apart from each other; null when two of them are about the same characters.</summary>
    internal List<TextPatch>? Sorted()
    {
        // Few and nearly in order: each goes to its place from the end.
        List<TextPatch> sorted = [];
        foreach (TextPatch p in patches)
        {
            int at = sorted.Count;
            while (at > 0 && (sorted[at - 1].Start > p.Start || (sorted[at - 1].Start == p.Start && p.Length == 0 && sorted[at - 1].Length > 0))) at--;
            sorted.Insert(at, p);
        }

        List<TextPatch> made = [];
        foreach (TextPatch p in sorted)
        {
            if (made.Count == 0)
            {
                made.Add(p);
                continue;
            }

            TextPatch last = made[made.Count - 1];
            int end = last.Start + last.Length;
            if (p.Start < end) return null;
            if (p.Start == end) made[made.Count - 1] = new TextPatch(last.Start, last.Length + p.Length, last.Replacement + p.Replacement);
            else made.Add(p);
        }

        return made;
    }

    /// <summary>A text with changes in it.</summary>
    internal static string Patched(string text, IReadOnlyList<TextPatch> patches)
    {
        StringBuilder made = new();
        int at = 0;
        foreach (TextPatch p in patches)
        {
            made.Append(text.AsSpan(at, p.Start - at));
            made.Append(p.Replacement);
            at = p.Start + p.Length;
        }

        made.Append(text.AsSpan(at));
        return made.ToString();
    }
}
