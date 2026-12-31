using System.Text.RegularExpressions;

namespace Ample.Language;

/// <summary>A block whose settings stand on the line of its header, as it was read.</summary>
/// <param name="Open">The column of the opening brace.</param>
/// <param name="Items">The settings, sections and <c>from</c> lines, in order.</param>
/// <param name="Close">The column of the closing brace.</param>
/// <param name="Comment">The comment after the closing brace, or empty.</param>
/// <param name="Problem">Why the line cannot be read, or null.</param>
public sealed record OneLineForm(int Open, IReadOnlyList<Statement> Items, int Close, string Comment, OneLineProblem? Problem);

/// <summary>Why a block on one line cannot be read.</summary>
/// <param name="Column">Where.</param>
/// <param name="Text">What stands there.</param>
/// <param name="Message">What is wrong.</param>
/// <param name="Hint">What to do.</param>
public sealed record OneLineProblem(int Column, string Text, string Message, string Hint);

/// <summary>
/// A block written on one line (<c>midi-clip a at 1 for 4 { notes "1:0:1:60:100" }</c>, docs/language/03-syntax.md). It reads as the same block over several lines. Its settings are
/// separated by a <c>;</c> or by two spaces, as the options of a section are; a section also ends at its own brace. What holds a text of its own over several lines (the
/// <c>source</c> of a tracker, the expanded notes of a clip) and a comment between the braces need lines of their own.
/// The JavaScript twin is web/lib/one-line-block.mjs; both read spec-tests/one-line-block/cases.json.
/// </summary>
public static partial class OneLineBlock
{
    // words that begin a line with braces that is no block
    private static readonly HashSet<string> NoBlock = new(StringComparer.Ordinal)
    {
        "ample", "blob", "component", "composition", "dynamic", "embedded", "error", "features", "group", "helper", "import", "layout", "let", "lint", "module", "project", "settings",
        "strict", "timeline", "type", "ui", "view",
    };

    // the bodies with a text of their own, by the type of the block
    private static readonly Dictionary<string, string> OwnText = new(StringComparer.Ordinal)
    {
        ["sequencer"] = "sequence",
        ["tracker"] = "source",
        ["drums"] = "pattern",
        ["midi-clip"] = "notes",
        ["rewind"] = "scratch",
    };

    /// <summary>Whether a line has a block with its closing brace on it, and what is in it. The type of the block is not checked.</summary>
    /// <param name="line">The line.</param>
    /// <returns>The block, or null when the line is something else (a header that ends with its brace, a composition line).</returns>
    public static OneLineForm? Read(string line)
    {
        ArgumentNullException.ThrowIfNull(line);
        if (!line.Contains('}', StringComparison.Ordinal) || HeaderStart().Match(line) is not { Success: true } head || NoBlock.Contains(head.Groups[1].Value)) return null;
        int open = Opening(line);
        if (open < head.Length) return null;
        string own = OwnText.GetValueOrDefault(head.Groups[1].Value, string.Empty);
        List<Statement> items = [];
        int start = -1, last = 0, spaces = 0, depth = 0;   // the item that is read: where it starts and where its text ends so far
        bool quoted = false, section = false;
        for (int i = open + 1; i < line.Length; i++)
        {
            char c = line[i];
            if (quoted)
            {
                if (Quotes.Escape(line, ref i, quoted: true)) { }
                else if (c == '"') quoted = false;
                last = Math.Min(i + 1, line.Length);
                continue;
            }

            if (c is ' ' or '\t')
            {
                spaces++;
                continue;
            }

            if (c == '#' && !char.IsLetterOrDigit(line[i - 1]) && !IsColour(line, i, start))
            {
                const string hint = "Put the comment above the block or after its closing brace, or write the block over several lines.";
                return Refused(i, "#", "A block on one line takes no comment between its braces.", hint);
            }

            if (depth == 0 && c == '}')
            {
                Take();
                string after = line[(i + 1)..].Trim();
                return after.Length == 0 || after[0] == '#'
                    ? new OneLineForm(open, items, i, after, null)
                    : Refused(i + 1 + (line.Length - i - 1 - line[(i + 1)..].TrimStart().Length), after,
                        "Text after the closing brace of a block on one line.", "Write what comes after it on the next line.");
            }

            if (depth == 0 && c == ';' && (i + 1 >= line.Length || line[i + 1] is ' ' or '\t' or '}' or ';'))
            {
                Take();
                spaces = 0;
                continue;
            }

            // two spaces end an item where the next one can start: with a letter (not before a |> or a number, which go on with it), and not inside a cable that still
            // waits for its block or its input (from  a.audio  ->  audio1 is one cable, as it is over several lines)
            ReadOnlySpan<char> soFar = start >= 0 ? line.AsSpan(start, last - start) : default;   // the length is asked before a place in it is read
            bool cable = soFar.Length >= 4 && soFar.StartsWith("from", StringComparison.Ordinal) && (soFar.Length == 4 || soFar[4] is ' ' or '\t');
            bool waits = cable && (soFar.Length == 4 || soFar.EndsWith("->", StringComparison.Ordinal));
            if (depth == 0 && spaces >= 2 && char.IsAsciiLetter(c) && !waits) Take();
            if (start < 0)
            {
                start = i;
                section = Sections.StartOf(line[i..]) is not null;
                if (own.Length > 0 && section && Sections.StartOf(line[i..]) == own)
                {
                    return Refused(i, own, $"The {own} between braces does not go on one line.", $"Write the block over several lines, with \"{own} {{\" on a line of its own.");
                }
            }

            spaces = 0;
            last = i + 1;
            // quotes-ok: the rule is asked at the top of this loop, where the text is walked
            if (c == '"') quoted = true;
            else if (c is '{' or '(' or '[') depth++;
            else if (c is '}' or ')' or ']')
            {
                depth = Math.Max(0, depth - 1);
                if (depth == 0 && c == '}' && section) Take();
            }
        }

        return null;   // the brace is not closed on this line

        void Take()
        {
            if (start >= 0) items.Add(new Statement(line[start..last], start));
            start = -1;
            section = false;
        }

        OneLineForm Refused(int at, string text, string message, string hint) => new(open, items, -1, string.Empty, new OneLineProblem(at, text, message, hint));
    }

    // gain 3 dB attack 5 ms: one space before the name of another setting. It may be a word of the value, so nothing is guessed
    /// <summary>The first setting that has the name of another one after a single space, or null.</summary>
    /// <param name="form">The block.</param>
    /// <param name="type">Its type.</param>
    /// <param name="template">Its template.</param>
    /// <returns>What is wrong, or null.</returns>
    public static OneLineProblem? Doubt(OneLineForm form, string type, TemplateSpec template)
    {
        ArgumentNullException.ThrowIfNull(form);
        ArgumentNullException.ThrowIfNull(template);
        foreach (Statement item in form.Items)
        {
            if (item.Text.StartsWith("from ", StringComparison.Ordinal) || Sections.StartOf(item.Text) is not null) continue;
            int depth = 0, words = 0;
            bool quoted = false;
            if (type == "midi-clip" && item.Text.StartsWith("notes ", StringComparison.Ordinal) && NotePipeline.IsExpression(item.Text[6..].TrimStart())) continue;
            for (int i = 0; i < item.Text.Length; i++)
            {
                char c = item.Text[i];
                if (quoted)
                {
                    if (Quotes.Escape(item.Text, ref i, quoted: true)) continue;
                    if (c == '"') quoted = false;
                    continue;
                }

                if (depth == 0 && c is not (' ' or '\t') && (i == 0 || item.Text[i - 1] is ' ' or '\t') && ++words > 2)
                {
                    int end = i;
                    while (end < item.Text.Length && (char.IsAsciiLetterOrDigit(item.Text[end]) || item.Text[end] is '-' or '_')) end++;
                    string word = item.Text[i..end];
                    if (end < item.Text.Length && item.Text[end] is ' ' or '\t' && (word == "from" || template.Parameters.ContainsKey(word) || template.Sections.Any(s => s.Kind == word)))
                    {
                        return new OneLineProblem(item.Column + i, word, $"Is \"{word}\" a setting of its own here, or a part of the value before it?",
                            "Put a ; or two spaces between two settings on one line.");
                    }
                }

                // quotes-ok: the rule is asked at the top of this loop, where the text is walked
                if (c == '"') quoted = true;
                else if (c is '{' or '(' or '[') depth++;
                else if (c is '}' or ')' or ']') depth = Math.Max(0, depth - 1);
            }
        }

        return null;
    }

    /// <summary>The same block over several lines: the header with its brace, each setting on a line of its own, and the closing brace. A comment after it goes first in the block.</summary>
    /// <param name="line">The line.</param>
    /// <param name="form">What <see cref="Read"/> made of it.</param>
    /// <returns>The lines.</returns>
    public static IReadOnlyList<string> Lines(string line, OneLineForm form)
    {
        ArgumentNullException.ThrowIfNull(line);
        ArgumentNullException.ThrowIfNull(form);
        string indent = line[..(line.Length - line.TrimStart().Length)];
        return [line[..(form.Open + 1)], .. form.Comment.Length > 0 ? new[] { indent + "  " + form.Comment } : [], .. form.Items.Select(s => indent + "  " + s.Text), indent + "}"];
    }

    /// <summary>The setting that is written at a place in a block on one line, also when its closing brace is not there yet.</summary>
    /// <param name="line">The line.</param>
    /// <param name="column">The column of the cursor, 0-based.</param>
    /// <returns>The first word of the block and the name of the setting (empty where a new one can start), or null outside a block on one line.</returns>
    public static (string Word, string Setting)? SettingAt(string line, int column)
    {
        ArgumentNullException.ThrowIfNull(line);
        string before = line[..Math.Clamp(column, 0, line.Length)];
        // only what stands before the cursor counts: it is closed here, also inside a text or a section
        foreach (string close in new[] { "}", "\"}", "}}", "\"}}", "}}}", "\"}}}" })
        {
            if (Read(before + close) is not { } form) continue;
            if (form.Problem is not null) return null;
            string typed = before.TrimEnd();
            bool free = form.Items.Count == 0 || before.EndsWith("  ", StringComparison.Ordinal) || typed.EndsWith(';') || (close == "}" && typed.EndsWith('}'));
            return (FirstWord(line), free ? string.Empty : FirstWord(form.Items[^1].Text));
        }

        return null;
    }

    internal static string FirstWord(string line)
    {
        string text = line.TrimStart();
        int end = 0;
        while (end < text.Length && text[end] is not (' ' or '\t' or '{')) end++;
        return text[..end];
    }

    // the brace that opens the block, or -1; what a header does not have before it (a ( or an =) means another kind of line
    private static int Opening(string line)
    {
        bool quoted = false;
        for (int i = 0; i < line.Length; i++)
        {
            if (quoted)
            {
                if (Quotes.Escape(line, ref i, quoted: true)) continue;
                if (line[i] == '"') quoted = false;
            }
            else if (line[i] == '"') quoted = true;
            else if (line[i] is '#' or '(' or '=' or '}') return -1;
            else if (line[i] == '{') return i;
        }

        return -1;
    }

    // colour #ff0000: a # right at the start of a value is a part of it when a letter or a digit follows
    private static bool IsColour(string line, int at, int start) =>
        start >= 0 && at + 1 < line.Length && char.IsAsciiLetterOrDigit(line[at + 1]) && !line[start..at].TrimEnd().AsSpan().ContainsAny(' ', '\t');

    [GeneratedRegex("^\\s*([A-Za-z][\\w./-]*(?:@[~^]?[\\w.-]+)?)[ \\t]+(?:\"(?:[^\"\\\\]|\\\\.)*\"|[^\\s{\"]+)", RegexOptions.None, matchTimeoutMilliseconds: 2000)]
    private static partial Regex HeaderStart();
}
