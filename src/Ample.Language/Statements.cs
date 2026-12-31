namespace Ample.Language;

/// <summary>One statement of a line: its text (trimmed) and the column (0-based) where it starts.</summary>
/// <param name="Text">The text.</param>
/// <param name="Column">The column of its first character in the line.</param>
public readonly record struct Statement(string Text, int Column);

/// <summary>
/// Splits a line of a song into statements (docs/language: statements). A <c>;</c> ends a statement when it is outside quotes, outside a ( ), [ ] or { } group that
/// opens on the same line, not in a comment, and followed by a space, a tab, <c>}</c>, <c>;</c> or the end of the line: <c>60:100;tie=1</c> and <c>36=kick;38=snare</c> keep their
/// <c>;</c>. From <c>ample 2</c> on a <c>}</c> that closes a group or a block also ends the statement, so the rest of the line is read as the next one.
/// A parameter that holds free text (see <see cref="IsProse"/>) takes the rest of the line in an older song, <c>;</c> included.
/// The JavaScript twin is web/lib/statements.mjs; both read spec-tests/statements/cases.json.
/// </summary>
public static class Statements
{
    /// <summary>The first version in which <c>}</c> ends a statement and free text is split at <c>;</c>.</summary>
    public const int BraceEndsFrom = 2;

    /// <summary>Splits a line into its statements (a line without any gives an empty list; a comment is not a statement).</summary>
    /// <param name="line">The line as written.</param>
    /// <param name="version">The AMPLE version of the song.</param>
    /// <param name="prose">Whether a parameter name holds free text (null: none does).</param>
    /// <returns>The statements in order.</returns>
    public static IReadOnlyList<Statement> Split(string line, int version, Func<string, bool>? prose = null)
    {
        ArgumentNullException.ThrowIfNull(line);
        bool braceEnds = version >= BraceEndsFrom;
        List<Statement> result = [];
        int i = 0;
        while (i < line.Length)
        {
            while (i < line.Length && line[i] is ' ' or '\t') i++;
            if (i >= line.Length || line[i] == '#') break;   // a comment is not a statement
            int start = i;
            if (line[i] == ';')
            {
                i++;   // an empty statement
                continue;
            }

            if (!braceEnds && prose is not null && prose(FirstWord(line, start)))
            {
                result.Add(new Statement(line[start..].TrimEnd(), start));
                break;
            }

            if (braceEnds && line[i] == '}')
            {
                result.Add(new Statement("}", start));
                i++;
                continue;
            }

            int end = Scan(line, start, braceEnds, out int next);
            string text = line[start..end].TrimEnd();
            if (text.Length > 0) result.Add(new Statement(text, start));
            i = next;
        }

        return result;
    }

    /// <summary>The length of the quoted text at the start of <paramref name="value"/> (its quotes included), or -1 when it does not start with a closed one.</summary>
    /// <param name="value">The text.</param>
    /// <returns>The length, or -1.</returns>
    public static int QuotedLength(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (value.Length < 2 || value[0] != '"') return -1;
        for (int k = 1; k < value.Length; k++)
        {
            if (Quotes.Escape(value, ref k, quoted: true)) continue;
            if (value[k] == '"') return k + 1;
        }

        return -1;
    }

    /// <summary>
    /// The parameter with its quotes taken off when its whole value is one quoted text (ample 2: quotes are delimiters, never part of a value; the escapes of
    /// docs/language/02-lexical.md). <see cref="Parameter.Written"/> keeps the text as written. The same parameter when the value is not one quoted text.
    /// </summary>
    /// <param name="p">The parameter as read.</param>
    /// <returns>The parameter.</returns>
    public static Parameter Unquoted(Parameter p)
    {
        ArgumentNullException.ThrowIfNull(p);
        return QuotedLength(p.Value) == p.Value.Length ? p with { Value = Parser.Unquote(p.Value), Written = p.Value } : p;
    }

    /// <summary>Takes the quotes off every option value of a section and the sections inside it (<see cref="Unquoted"/>).</summary>
    /// <param name="section">The section.</param>
    public static void Unquote(SectionNode section)
    {
        ArgumentNullException.ThrowIfNull(section);
        for (int k = 0; k < section.Parameters.Count; k++) section.Parameters[k] = Unquoted(section.Parameters[k]);
        foreach (SectionNode child in section.Sections) Unquote(child);
    }

    /// <summary>Free-text parameters that the template does not mark multiline or as a file, sample set, pattern or voice map (block.parameter).</summary>
    public static readonly IReadOnlySet<string> ProseParameters = new HashSet<string>(StringComparer.Ordinal)
    {
        "speech.text", "speech.phonemes", "speech.lexicon", "speech.spell", "rewind.events", "autotune.fixes",
        "midi.source-file", "midi.variant-file", "midi.variant-module", "sequencer.lanes",
    };

    /// <summary>
    /// Whether a parameter holds free text: multiline in its template, a file, sample set, pattern or voice map, or one of <see cref="ProseParameters"/>.
    /// In an <c>ample 1</c> song such a value takes the rest of its line, <c>;</c> included.
    /// </summary>
    /// <param name="template">The block's template (null: none is free text).</param>
    /// <param name="name">The parameter name.</param>
    /// <returns>True for free text.</returns>
    public static bool IsProse(TemplateSpec? template, string name)
    {
        if (template is null || !template.ParameterSpecs.TryGetValue(name, out TemplateParameterSpec? p)) return false;
        return p.Multiline || p.Prose || p.Kind is "file" or "sampleset" or "pattern" or "voicemap" || ProseParameters.Contains(template.Id + "." + name);
    }

    /// <summary>Whether a line holds more than the one statement it is read as today: a <c>;</c> that ends a statement, or (from ample 2) text after a <c>}</c>.</summary>
    /// <param name="line">The line as written.</param>
    /// <param name="version">The AMPLE version of the song.</param>
    /// <param name="prose">Whether a parameter name holds free text.</param>
    /// <returns>True when <see cref="Split"/> gives something other than the trimmed line.</returns>
    public static bool Splits(string line, int version, Func<string, bool>? prose = null)
    {
        ArgumentNullException.ThrowIfNull(line);
        if (!line.Contains(';', StringComparison.Ordinal) && !(version >= BraceEndsFrom && line.Contains('}', StringComparison.Ordinal))) return false;
        IReadOnlyList<Statement> parts = Split(line, version, prose);
        return parts.Count != 1 || parts[0].Text != line.Trim();
    }

    /// <summary>The column after a group's closing <c>}</c> where more text follows on the same line (ignoring spaces and a comment), or -1.</summary>
    /// <param name="line">The line.</param>
    /// <param name="after">The column right after the <c>}</c>.</param>
    /// <returns>The column of the text, or -1.</returns>
    public static int TextAfter(string line, int after)
    {
        ArgumentNullException.ThrowIfNull(line);
        int k = Math.Clamp(after, 0, line.Length);
        while (k < line.Length && line[k] is ' ' or '\t' or ';') k++;
        return k < line.Length && line[k] != '#' ? k : -1;
    }

    private static string FirstWord(string line, int start)
    {
        int k = start;
        while (k < line.Length && (char.IsAsciiLetterOrDigit(line[k]) || line[k] is '-' or '_')) k++;
        return line[start..k];
    }

    // reads one statement from start; returns where its text ends and where the next one starts
    private static int Scan(string line, int start, bool braceEnds, out int next)
    {
        bool quoted = false;
        int depth = 0;
        for (int k = start; k < line.Length; k++)
        {
            char c = line[k];
            if (quoted)
            {
                if (Quotes.Escape(line, ref k, quoted: true)) continue;
                if (c == '"') quoted = false;
                continue;
            }

            switch (c)
            {
                case '"':
                    quoted = true;
                    break;
                case '#' when k > start && line[k - 1] is ' ' or '\t' && (k + 1 >= line.Length || line[k + 1] is ' ' or '\t' or '#'):   // #ff0000 is a colour
                    next = line.Length;   // a comment after the text stays with it, as before
                    return line.Length;
                case '(' or '[' or '{':
                    depth++;
                    break;
                case ')' or ']':
                    depth = Math.Max(0, depth - 1);
                    break;
                case '}':
                    if (depth == 0)
                    {
                        if (braceEnds)
                        {
                            next = k;   // a } of an enclosing block: a statement of its own
                            return k;
                        }

                        break;
                    }

                    depth--;
                    if (depth == 0 && braceEnds)
                    {
                        next = k + 1;
                        return k + 1;
                    }

                    break;
                case ';' when depth == 0 && (k + 1 >= line.Length || line[k + 1] is ' ' or '\t' or '}' or ';'):
                    next = k + 1;
                    return k;
            }
        }

        next = line.Length;
        return line.Length;
    }
}
