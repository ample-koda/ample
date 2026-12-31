using System.Globalization;
using System.Text.RegularExpressions;

namespace Ample.Language;

/// <summary>
/// A song text in which every block on one line stands over several lines (<see cref="OneLineBlock"/>), with the way back. What edits a block works with its lines: it gets this text, and the
/// blocks it did not touch go back to their one line (<see cref="Back(string)"/>). A block that is changed stays over several lines, in the same edit.
/// </summary>
public sealed class SpreadText
{
    private readonly record struct Part(int Line, int First, string Written, IReadOnlyList<string> Lines, IReadOnlyList<(int Column, int Indent)> Places);

    private readonly List<Part> parts = [];
    private readonly string original;

    private SpreadText(string text)
    {
        original = text;
        Text = text;
    }

    /// <summary>Gets the text with the blocks over several lines.</summary>
    public string Text { get; private set; }

    /// <summary>Whether a text has a line that may be a block on one line: a cheap look, so that a song without any costs nothing.</summary>
    /// <param name="text">The text.</param>
    /// <param name="spec">The block types, for a text that need not be a song (a sequence has lines with braces of its own); null takes every type.</param>
    /// <returns>The spread text, or null when there is no such block.</returns>
    public static SpreadText? Of(string text, SpecData? spec = null)
    {
        ArgumentNullException.ThrowIfNull(text);
        SpreadText made = new(text);
        List<string>? lines = null;
        string[] source = [];
        int number = 0, done = 0;
        bool comment = false;
        Inside inside = default;
        for (int at = 0; at <= text.Length; number++)
        {
            int end = text.IndexOf('\n', at);
            if (end < 0) end = text.Length;
            ReadOnlySpan<char> line = text.AsSpan(at, end - at);
            at = end + 1;
            if (comment)
            {
                comment = line.IndexOf("*/", StringComparison.Ordinal) < 0;
                continue;
            }

            if (line.TrimStart().StartsWith("/*", StringComparison.Ordinal))
            {
                comment = line.IndexOf("*/", StringComparison.Ordinal) < 0;
                continue;
            }

            if (inside.Holds(line)) continue;
            ReadOnlySpan<char> bare = line.Trim();   // a header may stand behind spaces, as the parser reads it
            if (bare.Length == 0 || !char.IsAsciiLetter(bare[0]) || inside.Opens(line) || bare.IndexOf('}') < 0) continue;
            string written = line.EndsWith("\r") ? line[..^1].ToString() : line.ToString();
            if (OneLineBlock.Read(written) is not { Problem: null } form) continue;
            if (spec is not null && OneLineBlock.FirstWord(written) is var word && word != "use" && !spec.Templates.ContainsKey(spec.TypeOf(word)) && !OwnTypes(text)) continue;
            if (spec is not null && OneLineBlock.FirstWord(written) is var name && spec.TypeOf(name) is var type && spec.Templates.TryGetValue(type, out TemplateSpec? template)
                && OneLineBlock.Doubt(form, type, template) is not null) continue;   // it is not read, so it is not written another way
            if (lines is null)
            {
                lines = [];
                source = text.Split('\n');
            }

            IReadOnlyList<string> block = OneLineBlock.Lines(written, form);
            for (; done < number; done++) lines.Add(source[done]);
            int indent = written.Length - written.TrimStart().Length;
            List<(int, int)> places = [(0, 0)];
            if (form.Comment.Length > 0) places.Add((written.LastIndexOf(form.Comment, StringComparison.Ordinal), indent + 2));
            places.AddRange(form.Items.Select(i => (i.Column, indent + 2)));
            places.Add((form.Close, indent));
            made.parts.Add(new Part(number, lines.Count, written, block, places));
            string lineEnd = line.EndsWith("\r") ? "\r" : string.Empty;
            for (int k = 0; k < block.Count; k++) lines.Add(block[k] + (k < block.Count - 1 && lineEnd.Length == 0 && WindowsEnd(source) ? "\r" : lineEnd));
            done = number + 1;
        }

        if (lines is null) return null;
        for (; done < source.Length; done++) lines.Add(source[done]);
        made.Text = string.Join('\n', lines);
        return made;
    }

    // where the lines of a block over several lines end, so that a section in it is never taken for a block: by its braces, as the parser reads them. The text of a sequence or a
    // source has braces of its own: it ends at the } under the word. The twin is insideBlock in web/lib/one-line-block.mjs
    private struct Inside
    {
        private int depth;
        private string? opener;   // the line that opened a sequence or a source

        public bool Opens(ReadOnlySpan<char> line)
        {
            depth = Math.Max(0, Balance(line));
            return depth > 0;
        }

        public bool Holds(ReadOnlySpan<char> line)
        {
            if (depth == 0) return false;
            if (opener is not null)
            {
                int indent = opener.Length - opener.TrimStart().Length;
                bool source = opener.AsSpan(indent).StartsWith("source", StringComparison.Ordinal);
                if (line.IndexOf('}') >= 0 && RawBodies.Closes(line.ToString(), opener))
                {
                    opener = null;
                    return true;
                }

                if (!source || line.Length - line.TrimStart().Length >= indent || !RawBodies.IsOutside(line.ToString(), indent)) return true;
                opener = null;
            }

            ReadOnlySpan<char> text = line.Trim();
            if (depth == 1 && (text.StartsWith("sequence {", StringComparison.Ordinal) || text.StartsWith("source {", StringComparison.Ordinal)) && Balance(line) > 0)
            {
                opener = line.ToString();
                return true;
            }

            depth = Math.Max(0, depth + Balance(line));
            return true;
        }

        // the braces a line opens or closes; text in quotes and a comment do not count
        public static int Balance(ReadOnlySpan<char> line)
        {
            if (line.IndexOfAny('{', '}') < 0) return 0;
            int open = 0;
            bool quoted = false;
            for (int i = 0; i < line.Length; i++)
            {
                if (Quotes.Escape(line, ref i, quoted)) continue;
                char c = line[i];
                if (c == '"') quoted = !quoted;
                else if (quoted) continue;
                else if (c == '#' && (i == 0 || line[i - 1] is ' ' or '\t')) break;
                else if (c == '{') open++;
                else if (c == '}') open--;
            }

            return open;
        }
    }

    /// <summary>The braces a line opens (positive) or closes (negative); those in a text or a comment do not count. The twin is braceBalance in web/lib/sections.mjs.</summary>
    /// <param name="line">The line.</param>
    /// <returns>The braces that stay open.</returns>
    internal static int Balance(ReadOnlySpan<char> line) => Inside.Balance(line);

    /// <summary>Whether a line stands outside every block, so that what looks like a block on it is one and not a section.</summary>
    /// <param name="lines">The lines of the song.</param>
    /// <param name="line">The line, 0-based.</param>
    /// <returns>True outside a block.</returns>
    internal static bool Outside(IReadOnlyList<string> lines, int line)
    {
        Inside inside = default;
        for (int i = 0; i < line; i++)
        {
            if (!inside.Holds(lines[i])) inside.Opens(lines[i]);
        }

        return !inside.Holds(lines[line]);
    }

    // a song with components has block types that the language data does not know
    private static bool OwnTypes(string text) => text.Contains("component", StringComparison.Ordinal) || text.Contains("import", StringComparison.Ordinal);

    // the last line of a text has no end of its own: the first line says which one the song has
    private static bool WindowsEnd(string[] source) => source.Length > 1 && source[0].EndsWith('\r');

    /// <summary>Edits a text whose blocks all stand over several lines. The blocks that the edit leaves as they are go back to their one line.</summary>
    /// <param name="text">The text.</param>
    /// <param name="edit">The edit: a text in, the new text (or null when it was refused) out.</param>
    /// <returns>The new text, or null.</returns>
    public static string? Around(string text, Func<string, string?> edit)
    {
        ArgumentNullException.ThrowIfNull(edit);
        if (Of(text) is not { } spread) return edit(text);
        return edit(spread.Text) is { } next ? spread.Back(next) : null;
    }

    /// <summary>The same for an edit that gives a reason with its refusal.</summary>
    /// <param name="text">The text.</param>
    /// <param name="edit">The edit.</param>
    /// <returns>The new text, or null and the reason.</returns>
    public static (string? Text, string? Error) Around(string text, Func<string, (string? Text, string? Error)> edit)
    {
        ArgumentNullException.ThrowIfNull(edit);
        if (Of(text) is not { } spread) return edit(text);
        (string? next, string? error) = edit(spread.Text);
        return (next is null ? null : spread.Back(next), error);
    }

    /// <summary>The same for an edit of the song edits, which gives what is chosen too.</summary>
    /// <param name="text">The text.</param>
    /// <param name="spec">The block types, or null for every type.</param>
    /// <param name="edit">The edit.</param>
    /// <returns>What the edit made.</returns>
    public static SongEditResult Around(string text, SpecData? spec, Func<string, SongEditResult> edit)
    {
        ArgumentNullException.ThrowIfNull(edit);
        if (Of(text, spec) is not { } spread) return edit(text);
        SongEditResult made = edit(spread.Text);
        return made.Text is { } next ? made with { Text = spread.Back(next) } : made;
    }

    /// <summary>The line of the text that was spread, for a line of <see cref="Text"/> (both 0-based).</summary>
    /// <param name="line">The line in the text with the blocks over several lines.</param>
    /// <returns>The line where it was written; for a line of a spread block, its one line.</returns>
    internal int WrittenLine(int line) => line - parts.Where(p => p.First < line).Sum(p => Math.Min(line - p.First, p.Lines.Count - 1));

    /// <summary>The text after an edit, with every block that is still as it was spread back on its one line.</summary>
    /// <param name="next">The edited text.</param>
    /// <returns>The text.</returns>
    public string Back(string next)
    {
        ArgumentNullException.ThrowIfNull(next);
        if (ReferenceEquals(next, Text) || next == Text) return original;
        string[] lines = next.Split('\n');
        Dictionary<string, Part> byHeader = new(StringComparer.Ordinal);
        foreach (Part p in parts) byHeader.TryAdd(p.Lines[0], p);
        List<string> output = new(lines.Length);
        for (int i = 0; i < lines.Length; i++)
        {
            if (byHeader.TryGetValue(lines[i].TrimEnd('\r'), out Part part) && i + part.Lines.Count <= lines.Length && Same(lines, i, part.Lines))
            {
                string last = lines[i + part.Lines.Count - 1];
                output.Add(part.Written + (last.EndsWith('\r') ? "\r" : string.Empty));
                i += part.Lines.Count - 1;
                continue;
            }

            output.Add(lines[i]);
        }

        return string.Join('\n', output);
    }

    /// <summary>
    /// The same for an edit of another text than the one that was spread (a paste: the blocks come from here, the song is another): only the lines that the edit
    /// wrote are looked at, so a block of that song that stands over several lines stays as its writer left it.
    /// </summary>
    /// <param name="next">The edited text.</param>
    /// <param name="before">The text as it was before the edit.</param>
    /// <returns>The text.</returns>
    public string Back(string next, string before)
    {
        ArgumentNullException.ThrowIfNull(next);
        ArgumentNullException.ThrowIfNull(before);
        string[] was = before.Split('\n'), now = next.Split('\n');
        static bool Alike(string a, string b) => a.AsSpan().TrimEnd('\r').SequenceEqual(b.AsSpan().TrimEnd('\r'));
        int first = 0, last = 0, shortest = Math.Min(was.Length, now.Length);
        while (first < shortest && Alike(was[first], now[first])) first++;
        while (last < shortest - first && Alike(was[^(last + 1)], now[^(last + 1)])) last++;
        if (first + last >= now.Length) return next;
        string written = Back(string.Join('\n', now[first..(now.Length - last)]));
        return string.Join('\n', [.. now[..first], written, .. now[(now.Length - last)..]]);
    }

    private static bool Same(string[] lines, int at, IReadOnlyList<string> block)
    {
        for (int k = 0; k < block.Count; k++) if (!lines[at + k].AsSpan().TrimEnd('\r').SequenceEqual(block[k])) return false;
        return true;
    }

    /// <summary>The place in the spread text of a place in the text as written.</summary>
    /// <param name="line">The line, 0-based.</param>
    /// <param name="column">The column, 0-based.</param>
    /// <returns>The place.</returns>
    public (int Line, int Column) There(int line, int column = 0)
    {
        int added = 0;
        foreach (Part p in parts)
        {
            if (p.Line > line) break;
            if (p.Line == line)
            {
                int k = 0;
                for (int i = 1; i < p.Places.Count; i++) if (p.Places[i].Column <= column && p.Places[i].Column >= p.Places[k].Column) k = i;
                return (p.First + k, Math.Min(column - p.Places[k].Column + p.Places[k].Indent, p.Lines[k].Length));
            }

            added += p.Lines.Count - 1;
        }

        return (line + added, column);
    }

    /// <summary>The same for someone who writes: a place where a new setting can start (after a brace, a <c>;</c> or two spaces) is a new empty line in the text.</summary>
    /// <param name="line">The line, 0-based.</param>
    /// <param name="column">The column, 0-based.</param>
    /// <returns>The text and the place in it.</returns>
    public (string Text, int Line, int Column) ToWrite(int line, int column)
    {
        (int there, int at) = There(line, column);
        int index = parts.FindIndex(p => p.Line == line);
        if (index < 0) return (Text, there, at);
        string before = parts[index].Written[..Math.Min(column, parts[index].Written.Length)];
        bool free = (before.EndsWith("  ", StringComparison.Ordinal) || before.TrimEnd().EndsWith(';') || before.TrimEnd().EndsWith('{'))
            && !parts[index].Places.Skip(1).SkipLast(1).Any(x => x.Column == column);   // right before a setting: that setting
        if (!free) return (Text, there, at);
        List<string> lines = [.. Text.Split('\n')];
        int indent = parts[index].Places[^1].Indent + 2;
        lines.Insert(there + 1, new string(' ', indent));
        return (string.Join('\n', lines), there + 1, indent);
    }

    /// <summary>The place in the text as written of a place in the spread text.</summary>
    /// <param name="line">The line, 0-based.</param>
    /// <param name="column">The column, 0-based.</param>
    /// <returns>The place.</returns>
    public (int Line, int Column) Here(int line, int column = 0) => Here(line, column, points: true);

    /// <summary>
    /// The same place counted in the characters of the string (UTF-16), as a change of the text needs it: <see cref="Here(int, int)"/> counts code points, as
    /// messages and editors do, and the two differ behind a character outside the BMP (an emoji, U+1D11E).
    /// </summary>
    /// <param name="line">The line, 0-based.</param>
    /// <param name="column">The column in the characters of the string, 0-based.</param>
    /// <returns>The place, its column in the characters of the string.</returns>
    public (int Line, int Column) HereInText(int line, int column = 0) => Here(line, column, points: false);

    private (int Line, int Column) Here(int line, int column, bool points)
    {
        int added = 0;
        foreach (Part p in parts)
        {
            if (p.First > line) break;
            if (line < p.First + p.Lines.Count)
            {
                (int at, int indent) = p.Places[line - p.First];
                return (p.Line, (points ? Points(p.Written, at) : at) + Math.Max(0, column - indent));
            }

            added += p.Lines.Count - 1;
        }

        return (line - added, column);
    }

    // the columns of messages and edits count code points
    private static int Points(string text, int at) => text[..Math.Clamp(at, 0, text.Length)].EnumerateRunes().Count();

    /// <summary>The messages of the spread text at their places in the text as written. A fix inside one line changes that line only; a fix that writes or removes lines writes the block over
    /// several lines.</summary>
    /// <param name="spread">What was read from <see cref="Text"/>.</param>
    /// <param name="extra">Messages of the host about the text as written.</param>
    /// <returns>The messages.</returns>
    internal IReadOnlyList<Diagnostic> Messages(AmpleDocument spread, IReadOnlyList<Diagnostic> extra)
    {
        List<Diagnostic> all = [.. extra];
        foreach (Diagnostic d in spread.Diagnostics)
        {
            (int line, int column) = Here(d.Line - 1, d.Col - 1);
            int end = Here(d.Line - 1, d.EndCol - 1).Column;
            all.Add(d with
            {
                Line = line + 1,
                Col = column + 1,
                EndCol = Math.Max(column + 1, end) + 1,
                Message = LineOf.Replace(d.Message, m => int.TryParse(m.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int at)
                    ? $"(line {Here(at - 1).Line + 1})"
                    : m.Value),
                Fix = d.Fix is null ? null : Back(d.Fix),
                Related = d.Related is null ? null : d.Related with { Line = Here(d.Related.Line - 1).Line + 1 },
                Alternatives = d.Alternatives is null ? null : [.. d.Alternatives.Select(Back)],
            });
        }

        return [.. all.OrderBy(d => d.Line).ThenBy(d => d.Col)];
    }

    private static readonly Regex LineOf = new(@"\(line (\d{1,7})\)", RegexOptions.None, TimeSpan.FromSeconds(2));

    private Fix Back(Fix fix)
    {
        if (fix.Kind != "replace") return fix;
        int last = fix.EndLine == 0 ? fix.Line : fix.EndLine;
        if (last == fix.Line && !fix.Text.Contains('\n', StringComparison.Ordinal))
        {
            (int line, int column) = Here(fix.Line - 1, fix.Col - 1);
            return fix with { Line = line + 1, Col = column + 1, EndCol = Here(fix.Line - 1, fix.EndCol - 1).Column + 1 };
        }

        IReadOnlyList<TextEdit> made = Back([new TextEdit(fix.Line, fix.Col, last, fix.EndCol, fix.Text)]);
        if (made.Count != 1) return fix with { Line = Here(fix.Line - 1).Line + 1, EndLine = Here(last - 1).Line + 1 };
        TextEdit e = made[0];
        return fix with { Text = e.NewText, Line = e.StartLine, Col = e.StartCol, EndCol = e.EndCol, EndLine = e.EndLine == e.StartLine ? 0 : e.EndLine };
    }

    /// <summary>Edits of the spread text as edits of the text as written: a block that is touched is replaced by its lines, once.</summary>
    /// <param name="edits">The edits of <see cref="Text"/>.</param>
    /// <returns>The edits of the text as written.</returns>
    public IReadOnlyList<TextEdit> Back(IReadOnlyList<TextEdit> edits)
    {
        ArgumentNullException.ThrowIfNull(edits);
        List<TextEdit> result = [];
        List<TextEdit>[] own = [.. parts.Select(_ => new List<TextEdit>())];
        foreach (TextEdit e in edits)
        {
            int from = parts.FindIndex(p => Inside(p, e.StartLine - 1)), to = parts.FindIndex(p => Inside(p, e.EndLine - 1));
            if (from >= 0 && from == to)
            {
                own[from].Add(e);
                continue;
            }

            // an edit from or to a place between two lines of a block, over its border: the whole text says it
            if ((from >= 0 && !AtHeader(parts[from], e.StartLine, e.StartCol)) || (to >= 0 && !AtHeader(parts[to], e.EndLine, e.EndCol)))
            {
                string[] was = original.Split('\n');
                return [new TextEdit(1, 1, was.Length, was[^1].Length + 1, Back(Edits.Apply(Text, edits)))];
            }

            result.Add(e with { StartLine = Here(e.StartLine - 1).Line + 1, EndLine = Here(e.EndLine - 1).Line + 1 });
        }

        for (int i = 0; i < parts.Count; i++)
        {
            if (own[i].Count == 0) continue;
            string next = Edits.Apply(string.Join('\n', parts[i].Lines), own[i].Select(e => e with { StartLine = e.StartLine - parts[i].First, EndLine = e.EndLine - parts[i].First }));
            next = string.Join('\n', next.Split('\n').Where(l => l.Trim().Length > 0));   // a removed setting leaves no empty line in a block that had none
            if (next != string.Join('\n', parts[i].Lines)) result.Add(new TextEdit(parts[i].Line + 1, 1, parts[i].Line + 1, parts[i].Written.Length + 1, next));
        }

        return result;

        static bool Inside(Part p, int line) => line >= p.First && line < p.First + p.Lines.Count;
        static bool AtHeader(Part p, int line, int column) => line - 1 == p.First && column == 1;
    }
}
