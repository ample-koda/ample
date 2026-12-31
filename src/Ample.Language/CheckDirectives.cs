using System.Text.RegularExpressions;

namespace Ample.Language;

/// <summary>
/// The check directives in comments (<c>#ample-check: disable-line AMP2021</c>, <c>disable-next-line</c>, <c>disable</c> ... <c>enable</c>) and <c>strict</c>.
/// A directive switches warnings and notes off by code for a line or a range of lines; an error is never switched off. Under strict (the song line
/// <c>strict on</c>, or <c>"strict": true</c> in the settings of project.json; the song goes before the project) every warning that is left counts as an error
/// and a directive needs a reason after <c>--</c>. Directives are comments, so a song without them reads as before, in every version.
/// </summary>
public static partial class CheckDirectives
{
    /// <summary>The verbs of a directive.</summary>
    public static readonly string[] Verbs = ["disable", "enable", "disable-line", "disable-next-line"];

    /// <summary>The note added to the hint of a warning that strict made an error.</summary>
    public const string StrictNote = "strict is on: this warning counts as an error.";

    [GeneratedRegex(@"^#\s*ample-check:(?<rest>.*)$", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex DirectivePattern();

    [GeneratedRegex(@"^\s*(?<verb>[^\s,]*)(?<codes>.*?)(?:\s--(?<reason>.*))?$", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex PartsPattern();

    [GeneratedRegex(@"[^,\s]+", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex CodeToken();

    [GeneratedRegex(@"^[A-Z]{1,6}\d{3,4}$", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex CodeShape();

    private sealed class Scope(int line, int col, int endCol, string code, int from)
    {
        public int Line { get; } = line;

        public int Col { get; } = col;

        public int EndCol { get; } = endCol;

        public string Code { get; } = code;

        public int From { get; } = from;

        public int To { get; set; } = int.MaxValue;

        public bool Used { get; set; }
    }

    /// <summary>
    /// Applies the directives of a song to its diagnostics: drops the warnings and notes they switch off, adds the problems of the directives themselves,
    /// and under strict turns every warning that is left into an error. Without a directive and without strict the list is returned as it is.
    /// </summary>
    /// <param name="diagnostics">The diagnostics, on the lines of <paramref name="text"/>.</param>
    /// <param name="text">The song text.</param>
    /// <param name="strict">Whether strict is on (the song's setting, else the project's).</param>
    /// <param name="spec">The catalogue (which codes are errors).</param>
    /// <param name="lint">The lint levels the song sets (<c>lint { L004 error }</c>), or null.</param>
    public static IReadOnlyList<Diagnostic> Apply(IReadOnlyList<Diagnostic> diagnostics, string text, bool strict, SpecData spec, IReadOnlyDictionary<string, string>? lint = null)
    {
        if (!strict && !text.Contains("ample-check", StringComparison.Ordinal)) return diagnostics;
        string normal = text.Replace("\r\n", "\n", StringComparison.Ordinal);
        // a directive inside a block comment is no directive: those lines are read as blanks, as the parser reads them
        string[] lines = (normal.Contains("/*", StringComparison.Ordinal) ? Comments.BlankBlocks(normal, out _) : normal).Split('\n');
        List<Diagnostic> own = [];
        List<Scope> scopes = Read(lines, strict, spec, lint, own);
        List<Diagnostic> kept = [];
        foreach (Diagnostic d in diagnostics)
        {
            bool off = false;
            if (d.Severity != Severity.Error)
            {
                foreach (Scope s in scopes)
                {
                    if (d.Line < s.From || d.Line > s.To || !string.Equals(s.Code, d.Code, StringComparison.OrdinalIgnoreCase)) continue;
                    s.Used = true;
                    off = true;
                }
            }

            if (!off) kept.Add(d);
        }

        foreach (Scope s in scopes.Where(s => !s.Used))
        {
            const string hint = "Remove the code from the directive, or remove the directive.";
            own.Add(new Diagnostic("AMP1013", Severity.Warning, s.Line, s.Col, s.EndCol, $"No {s.Code} is reported where this directive applies.", hint, null, null));
        }

        IEnumerable<Diagnostic> all = kept.Concat(own);
        // the ample 1 warning (AMP1133) stays a warning under strict: it never fails a check; nor does what an older module file reads differently (AMP2294, AMP2300)
        // nor does AMP2121: a strict song that built with such a constant still builds
        if (strict)
        {
            all = all.Select(d => d.Severity != Severity.Warning || d.Code is "AMP1133" or "AMP2294" or "AMP2300" or "AMP2121" ? d
                : d with { Severity = Severity.Error, Hint = d.Hint.Length == 0 ? StrictNote : d.Hint + " " + StrictNote });
        }

        return [.. all.Select((d, i) => (d, i)).OrderBy(x => x.d.Line).ThenBy(x => x.d.Col).ThenBy(x => x.i).Select(x => x.d)];
    }

    private static List<Scope> Read(string[] lines, bool strict, SpecData spec, IReadOnlyDictionary<string, string>? lint, List<Diagnostic> own)
    {
        List<Scope> scopes = [];
        Dictionary<string, List<Scope>> open = new(StringComparer.Ordinal);
        for (int i = 0; i < lines.Length; i++)
        {
            string line = lines[i];
            int hash = CommentStart(line);
            if (hash < 0) continue;
            Match m = DirectivePattern().Match(line[hash..]);
            if (!m.Success) continue;
            int restAt = hash + m.Groups["rest"].Index;
            Match parts = PartsPattern().Match(m.Groups["rest"].Value);
            if (!parts.Success) continue;
            Group verbGroup = parts.Groups["verb"];
            string verb = verbGroup.Value;
            int verbAt = restAt + verbGroup.Index;
            int lineNo = i + 1;
            if (!Verbs.Contains(verb, StringComparer.Ordinal))
            {
                string message = verb.Length == 0
                    ? "A check directive starts with disable, enable, disable-line or disable-next-line."
                    : $"\"{verb}\" is not a check directive: use disable, enable, disable-line or disable-next-line.";
                (int c, int e) = verb.Length == 0 ? Span(line, hash, line.Length) : Span(line, verbAt, verbAt + verb.Length);
                own.Add(new Diagnostic("AMP1010", Severity.Warning, lineNo, c, e, message, string.Empty, null, null));
                continue;
            }

            Group codesGroup = parts.Groups["codes"];
            int codesAt = restAt + codesGroup.Index;
            List<(string Code, int Col, int EndCol)> codes = [];
            int refused = 0;
            foreach (Match token in CodeToken().Matches(codesGroup.Value))
            {
                (int c, int e) = Span(line, codesAt + token.Index, codesAt + token.Index + token.Length);
                string code = token.Value.ToUpperInvariant();
                if (Refused(code, spec, lint) is { } why)
                {
                    own.Add(new Diagnostic("AMP1012", Severity.Warning, lineNo, c, e, why, string.Empty, null, null));
                    refused++;
                    continue;
                }

                codes.Add((code, c, e));
            }

            // a directive without a code it can use switches nothing off: every refused code has its AMP1012, and there is no code for the AMP1014 hint
            if (codes.Count == 0)
            {
                if (refused > 0) continue;
                (int c, int e) = Span(line, verbAt, verbAt + verb.Length);
                const string hint = "Name the codes, separated by commas: a directive never switches off every warning.";
                own.Add(new Diagnostic("AMP1011", Severity.Warning, lineNo, c, e, $"{verb} needs at least one code, such as AMP2021.", hint, null, null));
                continue;
            }

            if (verb == "enable")
            {
                foreach ((string code, _, _) in codes)
                {
                    if (!open.Remove(code, out List<Scope>? closing)) continue;
                    foreach (Scope s in closing) s.To = lineNo - 1;
                }

                continue;
            }

            if (strict && parts.Groups["reason"].Value.Trim().Length == 0)
            {
                (int c, int e) = Span(line, hash, line.TrimEnd().Length);
                string hint = $"Write the reason after the codes: #ample-check: {verb} {codes[0].Code} -- why.";
                own.Add(new Diagnostic("AMP1014", Severity.Error, lineNo, c, e, "Under strict a check directive needs a reason after --.", hint, null, null));
            }

            foreach ((string code, int c, int e) in codes)
            {
                Scope s = verb switch
                {
                    "disable-line" => new Scope(lineNo, c, e, code, lineNo) { To = lineNo },
                    "disable-next-line" => new Scope(lineNo, c, e, code, NextCodeLine(lines, i)) { To = NextCodeLine(lines, i) },
                    _ => new Scope(lineNo, c, e, code, lineNo),
                };
                scopes.Add(s);
                if (verb == "disable")
                {
                    if (!open.TryGetValue(code, out List<Scope>? list)) open[code] = list = [];
                    list.Add(s);
                }
            }
        }

        return scopes;
    }

    // the 1-based number of the first line after line index i that holds code: blank lines and comment lines are skipped (owner, 2026-12-08)
    private static int NextCodeLine(string[] lines, int i)
    {
        for (int k = i + 1; k < lines.Length; k++)
        {
            string t = lines[k].Trim();
            if (t.Length > 0 && t[0] != '#') return k + 1;
        }

        return lines.Length + 1;
    }

    [GeneratedRegex(@"^strict[ \t]+(\S+)$", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex FileStrictPattern();

    /// <summary>
    /// Reads a <c>strict on</c> or <c>strict off</c> line of a module or component file (the line trimmed; a song says it in its composition line):
    /// null when the line is no strict line, else the value (null for a word that is not on or off) and the word as written.
    /// </summary>
    /// <param name="line">The trimmed line.</param>
    public static (bool? On, string Word)? FileStrict(string line)
    {
        if (!line.StartsWith("strict", StringComparison.Ordinal)) return null;
        Match m = FileStrictPattern().Match(line);
        if (!m.Success) return null;
        string word = m.Groups[1].Value;
        return (word switch { "on" => true, "off" => false, _ => null }, word);
    }

    // why a code cannot be named in a directive, or null: an error is never switched off, and a code must exist
    private static string? Refused(string code, SpecData spec, IReadOnlyDictionary<string, string>? lint)
    {
        if (!CodeShape().IsMatch(code)) return $"\"{code}\" is not a diagnostic code.";
        if (code.StartsWith("AMP", StringComparison.Ordinal))
        {
            if (!spec.Diagnostics.TryGetValue(code, out DiagnosticSpec? known)) return $"{code} is not a diagnostic code.";
            return known.Severity == "error" ? $"{code} is an error: an error cannot be switched off." : null;
        }

        if (code.StartsWith('L') && char.IsAsciiDigit(code[1]))
        {
            if (!spec.LintRules.TryGetValue(code, out LintRuleSpec? rule)) return $"{code} is not a lint rule.";
            string level = lint is not null && lint.TryGetValue(code, out string? set) ? set : rule.DefaultLevel;
            return level == "error" ? $"{code} is set to error: an error cannot be switched off." : null;
        }

        return null;   // a code of a plugin: its catalogue is not known here
    }

    // the column of the # that starts the comment of a line (outside a string, not inside a word), or -1
    private static int CommentStart(string line)
    {
        bool inString = false;
        for (int k = 0; k < line.Length; k++)
        {
            if (Quotes.Escape(line, ref k, inString)) continue;
            char c = line[k];
            if (c == '"') inString = !inString;
            else if (!inString && c == '#' && !(k > 0 && char.IsLetterOrDigit(line[k - 1]))) return k;
        }

        return -1;
    }

    // a range of UTF-16 indexes as 1-based columns in code points
    private static (int Col, int EndCol) Span(string line, int from, int to)
    {
        int Points(int at)
        {
            int n = 0;
            for (int k = 0; k < at && k < line.Length; k++)
            {
                if (!char.IsLowSurrogate(line[k])) n++;
            }

            return n;
        }

        int c = Points(from) + 1;
        return (c, Math.Max(c + 1, Points(to) + 1));
    }
}
