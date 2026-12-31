using System.Text;
using System.Text.RegularExpressions;

namespace Ample.Language;

/// <summary>Formats AMPLE source into the canonical form (spec page 09). Idempotent; never refuses; leaves lines it cannot parse unchanged.</summary>
public static partial class Formatter
{
    // the braces a section line opens (positive) or closes (negative); text in quotes and a comment do not count
    private static int Braces(string line)
    {
        int n = 0;
        bool quoted = false;
        for (int i = 0; i < line.Length; i++)
        {
            if (Quotes.EscapeFrom4(line, ref i, quoted)) continue;
            char c = line[i];
            if (c == '"') quoted = !quoted;
            else if (!quoted && c == '#' && (i == 0 || line[i - 1] is ' ' or '\t')) break;
            else if (!quoted && c == '{') n++;
            else if (!quoted && c == '}') n--;
        }

        return n;
    }

    // the statements of a line that is written over several lines, or null when it stays as it is. The splitter drops a comment behind the last statement. Mostly it was taken off
    // the line before; a song of before ample 4 can read it as text (behind "a\""), and there it stays, as it is written, with the last statement
    private static List<string>? Several(string line, int version, TemplateSpec? template)
    {
        bool Prose(string name) => Statements.IsProse(template, name);
        if (!Statements.Splits(line, version, Prose)) return null;
        IReadOnlyList<Statement> read = Statements.Split(line, version, Prose);
        List<string> parts = [.. read.Select(x => x.Text)];
        string rest = read.Count == 0 ? line : line[(read[^1].Column + read[^1].Text.Length)..];
        string dropped = rest.TrimStart(' ', '\t', ';');
        if (dropped.Length == 0) return parts;
        if (parts.Count == 1) return null;
        if (parts.Count == 0) return [dropped];
        parts[^1] += rest;
        return parts;
    }

    /// <summary>Formats a whole document.</summary>
    public static string Format(string text, SpecData spec)
    {
        ArgumentNullException.ThrowIfNull(spec);
        ArgumentNullException.ThrowIfNull(text);
        using Quotes.Scope reading = Quotes.ForText(text);   // a whole song: its own version
        bool takesSections = false;   // the block takes sections (plan instrument-depth D1): their lines keep the layout the author chose
        int sectionDepth = 0;
        string normalized = text.TrimStart('﻿').Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
        string[] lines = normalized.Split('\n');
        List<string> output = [];
        bool inBlock = false;
        bool midiClip = false;
        int notesDepth = 0, scratchDepth = 0;
        bool rewind = false;
        bool drums = false;
        int patternIndent = -1;   // inside pattern { } of a drums block: the indent of its opener (its lines keep their own spacing)
        int viewDepth = 0;
        bool inTimeline = false;
        int codeDepth = 0, parenDepth = 0;   // inside the braces of a helper or a component
        bool pipeCarry = false;
        int version = AmpleVersions.Unstated;
        TemplateSpec? template = null;
        string blockType = string.Empty;
        List<string> work = [.. lines];   // a line of several statements is put back as one line per statement
        for (int at = 0; at < work.Count; at++)
        {
            string raw = work[at];
            string line = raw.Replace('\t', ' ').Trim();

            // a comment after code stays after it: the code is laid out, then two spaces and the comment as written
            string comment = string.Empty;
            if (codeDepth == 0 && viewDepth == 0 && patternIndent < 0 && notesDepth == 0 && scratchDepth == 0 && !(takesSections && sectionDepth > 0))
            {
                string code = Comments.WithoutTrailing(line);
                if (code.Length > 0 && code.Length < line.Length && (code.Contains(' ', StringComparison.Ordinal) || code.EndsWith('{') || code.EndsWith('}')))
                {
                    comment = line[code.Length..].Trim();
                    line = code;
                }
            }

            int before = output.Count;
            try
            {
                if (line.Length == 0)
                {
                    if (output.Count > 0 && output[^1].Length > 0)
                    {
                        output.Add(string.Empty);
                    }

                    continue;
                }

                if (viewDepth > 0)
                {
                    if (line == "}")
                    {
                        viewDepth--;
                    }

                    output.Add(Pad(viewDepth) + line);
                    if (line.EndsWith('{'))
                    {
                        viewDepth++;
                    }

                    continue;
                }

                if (codeDepth > 0)
                {
                    FormatCodeLine(line, output, ref codeDepth, ref parenDepth, ref pipeCarry);
                    continue;
                }

                if (!inBlock && inTimeline)
                {
                    inTimeline = line != "}";
                    output.Add(!inTimeline ? line : "  " + (CompositionLine.ReadEntry(line)?.ToString() ?? line));
                    continue;
                }

                if (!inBlock && line.EndsWith('{') && line[..^1].TrimEnd() == "timeline")
                {
                    inTimeline = true;
                    output.Add("timeline {");
                    continue;
                }

                if (!inBlock && line == "view {")
                {
                    viewDepth = 1;
                    output.Add(line);
                    continue;
                }

                if (patternIndent >= 0)
                {
                    bool closes = Comments.WithoutTrailing(line) == "}";
                    if (!closes || raw.Length - raw.TrimStart().Length >= patternIndent)
                    {
                        output.Add((closes ? "  " : "    ") + line);
                        if (closes) patternIndent = -1;
                        continue;
                    }

                    patternIndent = -1;   // not closed: the } belongs to the block
                }

                if (line[0] == '#')
                {
                    output.Add((inBlock ? Pad(1 + notesDepth + scratchDepth) : string.Empty) + line);
                    continue;
                }

                if (inBlock && sectionDepth == 0 && blockType == "tracker" && RawBodies.NameOf(blockType, line) is { } bodyName)
                {
                    at = SourceBody(work, at, bodyName, comment, output);
                    comment = string.Empty;
                    continue;
                }

                if (inBlock)
                {
                    if (scratchDepth > 0)
                    {
                        if (line.StartsWith('}')) scratchDepth--;
                        output.Add(Pad(1 + scratchDepth) + line);
                        if (line.EndsWith('{')) scratchDepth++;
                        continue;
                    }
                    if (rewind && line.Replace(" ", string.Empty) == "scratch{")
                    {
                        scratchDepth = 1;
                        output.Add("  scratch {");
                        continue;
                    }
                    if (notesDepth > 0)
                    {
                        if (line == "}") notesDepth--;
                        output.Add(Pad(1 + notesDepth) + line);
                        if (line == "note {") notesDepth++;
                        continue;
                    }
                    if (midiClip && line == "notes {")
                    {
                        notesDepth = 1;
                        output.Add("  notes {");
                        continue;
                    }

                    if (drums && sectionDepth == 0 && DrumPatternBlock.IsOpener(line))
                    {
                        patternIndent = raw.Length - raw.TrimStart().Length;
                        output.Add("  " + line);
                        continue;
                    }

                    if (sectionDepth == 0 && Several(line, version, template) is { } parts)
                    {
                        if (comment.Length > 0 && parts.Count == 0) parts.Add(comment);   // only empty statements: the comment is what is left
                        else if (comment.Length > 0) parts[^1] += "  " + comment;   // the comment goes with the last statement
                        comment = string.Empty;
                        work.RemoveAt(at);
                        work.InsertRange(at, parts);
                        at--;
                        continue;
                    }

                    if (takesSections && (sectionDepth > 0 || Sections.StartOf(line) is not null))
                    {
                        int depth = sectionDepth - (line.StartsWith('}') ? 1 : 0);
                        output.Add(Pad(1 + Math.Max(0, depth)) + line);
                        sectionDepth = Math.Max(0, sectionDepth + Braces(line));
                        continue;
                    }
                    if (line == "}")
                    {
                        inBlock = false;
                        midiClip = false;
                        output.Add("}");
                    }
                    else
                    {
                        output.Add("  " + FormatBodyLine(line));
                    }

                    continue;
                }

                // a block on one line stays on it with one setting; more settings get a line each, as a line with several statements does
                if (OneLineBlock.Read(line) is { Problem: null } single && Knows(OneLineBlock.FirstWord(line)))
                {
                    string type = spec.TypeOf(OneLineBlock.FirstWord(line));
                    if (spec.Templates.TryGetValue(type, out TemplateSpec? known) && OneLineBlock.Doubt(single, type, known) is not null
                        || single.Items.Any(x => !x.Text.Contains(' ', StringComparison.Ordinal)))   // a word without a value is an error: the line stays as it is written
                    {
                        output.Add(line);
                    }
                    else if (single.Items.Count > 1)
                    {
                        work.RemoveAt(at);
                        work.InsertRange(at, [line[..(single.Open + 1)] + (comment.Length > 0 ? "  " + comment : string.Empty), .. single.Items.Select(x => x.Text), "}"]);
                        comment = string.Empty;
                        at--;
                    }
                    else
                    {
                        string setting = single.Items.Count == 0 ? string.Empty : single.Items[0].Text;
                        if (setting.Length > 0 && Sections.StartOf(setting) is null) setting = FormatBodyLine(setting);
                        output.Add(FormatHeader(line[..(single.Open + 1)]) + (setting.Length > 0 ? " " + setting : string.Empty) + " }");
                    }

                    continue;
                }

                if (line.EndsWith('{') && CodeStart().IsMatch(line))
                {
                    output.Add(FormatHeader(line));
                    codeDepth = 1;
                    parenDepth = 0;
                    pipeCarry = false;
                    continue;
                }

                if (line.EndsWith('{') && !ProjectWord().IsMatch(line) && !BraceLine().IsMatch(line) && !LayoutLoose().IsMatch(line))
                {
                    inBlock = true;
                    string header = FormatHeader(line);   // the kind of block is read from the header as it is written, so a second pass reads the same kind
                    midiClip = header.StartsWith("midi-clip ", StringComparison.Ordinal);
                    rewind = header.StartsWith("rewind ", StringComparison.Ordinal);
                    drums = header.StartsWith("drums ", StringComparison.Ordinal);
                    blockType = header.Split(' ')[0];
                    takesSections = spec.Templates.TryGetValue(blockType, out TemplateSpec? owner) && owner.Sections.Count > 0;
                    template = owner;
                    sectionDepth = 0;
                    output.Add(header);
                    continue;
                }

                if (CompositionLine.Read(line, requireSpace: false) is { Ample: { } stated } && int.TryParse(stated, out int n)) version = n;
                output.Add(FormatTopLine(line));
            }
            finally
            {
                if (comment.Length > 0 && output.Count > before) output[^1] += "  " + comment;
            }
        }

        // the types of the song's own components are not in the language data
        bool Knows(string word) => word == "use" || spec.Templates.ContainsKey(spec.TypeOf(word)) || normalized.Contains("component", StringComparison.Ordinal)
            || normalized.Contains("import", StringComparison.Ordinal);

        while (output.Count > 0 && output[^1].Length == 0)
        {
            output.RemoveAt(output.Count - 1);
        }

        while (output.Count > 0 && output[0].Length == 0)
        {
            output.RemoveAt(0);
        }

        return output.Count == 0 ? string.Empty : string.Join('\n', output) + "\n";
    }

    // ---- code regions: the body of a helper and of a component is code, laid out by its braces (the generic body lines of a block do not nest)

    [GeneratedRegex("^(?:helper|component)\\b", RegexOptions.None, matchTimeoutMilliseconds: 2000)]
    private static partial Regex CodeStart();

    // deeper than the note parser lets blocks go (64 levels): the lines stay in order there, only their indent stops growing. Without an end the text grew with
    // the square of the depth, and a song of 48 KB took gigabytes
    private const int MaxIndentLevel = 64;

    private static string Pad(int level) => new(' ', Math.Clamp(level, 0, MaxIndentLevel) * 2);

    /// <summary>Splits a line of code from its comment: a # that does not stand in a string and does not follow a letter, a digit or an underscore (a
    /// hash of a bake is not a comment).</summary>
    private static void SplitComment(string line, out string code, out string comment)
    {
        bool inString = false;
        for (int i = 0; i < line.Length; i++)
        {
            char c = line[i];
            if (Quotes.Escape(line, ref i, inString)) continue;
            if (inString) { if (c == '"') inString = false; continue; }
            if (c == '"') { inString = true; continue; }
            if (c == '#' && !(i > 0 && (char.IsLetterOrDigit(line[i - 1]) || line[i - 1] == '_')))
            {
                code = line[..i].TrimEnd();
                comment = line[i..].TrimEnd();
                return;
            }
        }

        code = line.TrimEnd();
        comment = string.Empty;
    }

    /// <summary>What a line of code does to the nesting: the closing braces it starts with, the braces it opens minus the ones it closes, and the
    /// parentheses and brackets that stay open after it.</summary>
    private static void Scan(string text, int parensBefore, out int leading, out int delta, out int parensAfter)
    {
        leading = 0;
        delta = 0;
        parensAfter = parensBefore;
        bool inString = false, atStart = true;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (Quotes.Escape(text, ref i, inString)) continue;
            if (inString) { if (c == '"') inString = false; continue; }
            if (c == ' ') continue;
            if (c == '"') { inString = true; atStart = false; continue; }
            if (c == '}') { delta--; if (atStart) leading++; }
            else
            {
                atStart = false;
                if (c == '{') delta++;
                else if (c is '(' or '[') parensAfter++;
                else if (c is ')' or ']') parensAfter = Math.Max(0, parensAfter - 1);
            }
        }
    }

    /// <summary>
    /// One line inside a helper or a component: its if and else if heads are written with the parentheses around the condition (ConditionSyntax), and
    /// it is indented by its braces, two spaces a level. A line that
    /// goes on from the one before (inside parentheses, or after a |>) stands one level in. The comment of a line stays where it was. Idempotent,
    /// because the indentation follows from the structure and not from what was there.
    /// </summary>
    private static void FormatCodeLine(string line, List<string> output, ref int depth, ref int parens, ref bool pipeCarry)
    {
        SplitComment(line, out string code, out string comment);
        if (code.Length == 0)
        {
            output.Add(Pad(depth + (parens > 0 || pipeCarry ? 1 : 0)) + comment);
            return;
        }

        string text = ConditionSyntax.Parse(code) is { Problem: null } head ? ConditionSyntax.Format(head) : code;
        if (parens == 0 && !pipeCarry && NotePipeline.FormatObservation(text, Pad(depth).Length) is { } observed)
        {
            for (int i = 0; i < observed.Count; i++)
            {
                bool middle = i > 0 && i < observed.Count - 1;
                output.Add(Pad(depth + (middle ? 1 : 0)) + observed[i] + (i == observed.Count - 1 && comment.Length > 0 ? "  " + comment : string.Empty));
            }

            return;
        }

        Scan(text, parens, out int leading, out int delta, out int parensAfter);
        bool continuation = parens > 0 || pipeCarry || text.StartsWith("|>", StringComparison.Ordinal);
        bool closer = parens > 0 && text[0] is ')' or ']';
        int level = depth - leading + (leading == 0 && continuation && !closer ? 1 : 0);
        output.Add(Pad(level) + text + (comment.Length > 0 ? "  " + comment : string.Empty));
        depth += delta;
        parens = parensAfter;
        pipeCarry = text.EndsWith("|>", StringComparison.Ordinal);
        if (depth <= 0)
        {
            depth = 0;
            parens = 0;
            pipeCarry = false;
        }
    }

    private static string FormatTopLine(string line)
    {
        // the settings may come in any order; the formatter writes the usual one (CompositionLine)
        if (CompositionLine.Read(line, requireSpace: false) is { } composition)
        {
            return CompositionLine.Format(composition);
        }

        Match f = BraceLine().Match(line);
        if (f.Success)
        {
            IReadOnlyList<string> tk = Parser.TokenizePairs(f.Groups[2].Value);
            StringBuilder sb = new();
            for (int i = 0; i < tk.Count; i += 2)
            {
                sb.Append(i == 0 ? string.Empty : "  ").Append(tk[i]);
                if (i + 1 < tk.Count)
                {
                    sb.Append(' ').Append(tk[i + 1]);
                }
            }

            return sb.Length == 0 ? $"{f.Groups[1].Value} {{ }}" : $"{f.Groups[1].Value} {{ {sb} }}";
        }

        Match l = LayoutLoose().Match(line);
        if (l.Success)
        {
            return $"layout {l.Groups[1].Value} {l.Groups[2].Value} {l.Groups[3].Value}";
        }

        return line;
    }

    private static string FormatHeader(string line)
    {
        IReadOnlyList<string> tk = Parser.Tokenize(line[..^1].Trim());
        if (tk.Count == 0)
        {
            return line;
        }

        string joined = string.Join(' ', tk).Replace(" ,", ",", StringComparison.Ordinal);
        return joined + " {";
    }

    private static string FormatBodyLine(string line)
    {
        bool disabledConnection = line.StartsWith("from ", StringComparison.Ordinal) && line.EndsWith(" disabled", StringComparison.Ordinal);
        Match from = FromLoose().Match(disabledConnection ? line[..^9].TrimEnd() : line);
        if (from.Success)
        {
            return $"from {from.Groups[1].Value}.{from.Groups[2].Value} -> {from.Groups[3].Value}" + (disabledConnection ? " disabled" : string.Empty);
        }

        Match parameter = ParameterLoose().Match(line);
        return parameter.Success ? $"{parameter.Groups[1].Value} {parameter.Groups[2].Value.Trim()}" : line;
    }

    [GeneratedRegex("^(?:project|composition)\\b", RegexOptions.None, matchTimeoutMilliseconds: 2000)]
    private static partial Regex ProjectWord();

    [GeneratedRegex("^(features|lint|settings)\\s*\\{(.*)\\}$", RegexOptions.None, matchTimeoutMilliseconds: 2000)]
    private static partial Regex BraceLine();

    [GeneratedRegex("^layout\\s+(\"(?:[^\"\\\\]|\\\\.)*\"|\\S+)\\s+(-?\\d+)\\s+(-?\\d+)$", RegexOptions.None, matchTimeoutMilliseconds: 2000)]
    private static partial Regex LayoutLoose();

    [GeneratedRegex("^from\\s+(\"(?:[^\"\\\\]|\\\\.)*\"|[^\\s.\"]+)\\.(\"(?:[^\"\\\\]|\\\\.)*\"|[^\\s\"-]+)\\s*->\\s*(\"(?:[^\"\\\\]|\\\\.)*\"|\\S+)$", RegexOptions.None, matchTimeoutMilliseconds: 2000)]
    private static partial Regex FromLoose();

    [GeneratedRegex("^([\\w-]+)\\s+(.+)$", RegexOptions.None, matchTimeoutMilliseconds: 2000)]
    private static partial Regex ParameterLoose();
}
