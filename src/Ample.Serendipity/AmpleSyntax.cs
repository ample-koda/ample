using Ample.Language;

namespace Ample.Serendipity;

/// <summary>What a piece of a line of an AMPLE song is, for colouring and folding.</summary>
internal enum AmpleTokenKind
{
    Comment,
    String,
    Number,
    Keyword,
    BlockType,
    Parameter,
    Brace,
    Arrow,
    Word,
    /// <summary>A built-in function or method of the note catalogue (bars, transpose, Note).</summary>
    Function,
    /// <summary>A call of a name the catalogue does not know: a helper of the song.</summary>
    UserFunction,
    /// <summary>The name after a dot (block.port, x.notes).</summary>
    Property,
    /// <summary>A plain name inside an expression (a variable, a clip or let name).</summary>
    Variable,
    /// <summary>The pipe and range operators: |>, .., ..=.</summary>
    Operator,
}

/// <summary>One coloured piece of a line: start and length are UTF-16 indexes into the line text.</summary>
internal readonly record struct AmpleToken(int Start, int Length, AmpleTokenKind Kind);

/// <summary>
/// A small line lexer for the AMPLE song language (a colouring aid, not the parser): comments (#, //, /* */),
/// strings, numbers with units, keywords, the block type of a header, the parameter name of an indented line, braces and arrows.
/// </summary>
internal static class AmpleSyntax
{
    private static readonly HashSet<string> Keywords = new(StringComparer.Ordinal)
    {
        "composition", "project", "ample", "takes", "tempo", "meter", "master-seed", "from", "at", "for",
        "layout", "features", "settings", "lint",
    };

    private static readonly HashSet<string> UnitWords = new(StringComparer.Ordinal)
    {
        "st", "oct", "cents", "beat", "beats", "bar", "bars", "ms", "dB", "Hz", "kHz", "s",
    };

    /// <summary>Words of the language that look like a call but are statements (if, for, return ...).</summary>
    private static readonly HashSet<string> StatementWords = new(StringComparer.Ordinal);

    /// <summary>Control words that are also plain names of parameters or functions (max, in, stop, repeat): a keyword only in the code of a helper or process, never in a song block.</summary>
    private static readonly HashSet<string> AmbiguousWords = new(StringComparer.Ordinal) { "in", "max", "stop", "repeat" };

    /// <summary>The functions and methods of the language: the operators and built-in functions of spec/note-ops.json (one source with the web editor).</summary>
    private static readonly HashSet<string> FunctionNames = BuildFunctionNames();

    private static HashSet<string> BuildFunctionNames()
    {
        HashSet<string> names = new(NoteCatalog.Signatures.Keys, StringComparer.Ordinal);
        names.UnionWith(NoteCatalog.CurveFunctions);
        names.UnionWith(NoteCatalog.FadeFunctions);
        foreach (var b in NoteCatalog.Builtins.Values)
        {
            if (b.Kind is "function" or "method") names.Add(b.Id);
            else if (b.Kind == "keyword") StatementWords.Add(b.Id);
        }

        // the words of the code language: one list with the web editor (spec/tokens.json codeKeywords)
        StatementWords.UnionWith(CodeKeywords.Control.Where(w => !AmbiguousWords.Contains(w)));
        StatementWords.UnionWith(CodeKeywords.Statement);
        return names;
    }

    /// <summary>Whether the catalogue knows this name as a function or method (the test of the coverage of the classifier reads it).</summary>
    internal static bool IsBuiltinFunction(string name) => FunctionNames.Contains(name);

    // Longest first, so "beats" wins over "beat" and "ms" over "s".
    private static readonly string[] Units = { "cents", "beats", "bars", "beat", "bar", "oct", "kHz", "dB", "Hz", "ms", "st", "s" };

    /// <summary>Splits one line into tokens. Returns whether a block comment is still open at the end of the line.</summary>
    /// <param name="text">The line without its line break.</param>
    /// <param name="inComment">Whether the line starts inside a block comment.</param>
    /// <param name="tokens">Cleared and filled with the tokens, in order.</param>
    public static bool TokenizeLine(string text, bool inComment, List<AmpleToken> tokens) => TokenizeLine(text, inComment, tokens, 0, out _);

    /// <summary>Splits one line into tokens, knowing how many parentheses of a call on the lines above are still open. Returns whether a block comment is still open at the end of the line.</summary>
    /// <param name="text">The line without its line break.</param>
    /// <param name="inComment">Whether the line starts inside a block comment.</param>
    /// <param name="tokens">Cleared and filled with the tokens, in order.</param>
    /// <param name="startDepth">The parentheses open at the start of the line.</param>
    /// <param name="endDepth">The parentheses open at the end of the line (0 again at a line that starts at column 0).</param>
    public static bool TokenizeLine(string text, bool inComment, List<AmpleToken> tokens, int startDepth, out int endDepth)
    {
        endDepth = 0;
        tokens.Clear();
        int n = text.Length;
        int i = 0;
        if (inComment)
        {
            int close = text.IndexOf("*/", StringComparison.Ordinal);
            if (close < 0)
            {
                if (n > 0) tokens.Add(new AmpleToken(0, n, AmpleTokenKind.Comment));
                endDepth = startDepth; return true;
            }

            tokens.Add(new AmpleToken(0, close + 2, AmpleTokenKind.Comment));
            i = close + 2;
        }

        int indent = 0;
        while (indent < n && (text[indent] == ' ' || text[indent] == '\t')) indent++;

        // a pipeline or a call in the code of this line (not in a string or comment): names are split at the dot and classified by what follows them
        if (indent == 0) startDepth = 0;   // a line at column 0 is no continuation: a stray ( cannot colour the rest of the song
        bool expr = startDepth > 0 || HasExpression(text, i);
        int depth = startDepth;
        string lead = LeadingWord(text, indent, out int leadEnd);
        // the code of a helper or process: its braces count like parentheses, so the lines of the body are code lines
        bool braceCode = startDepth > 0 || OpensCodeBlock(text, indent, lead, leadEnd);
        bool declaration = indent == 0 && IsDeclarationStart(text, lead, leadEnd);
        bool codeLine = startDepth > 0 || declaration || OpensCodeBlock(text, indent, lead, leadEnd);
        bool componentHeader = indent == 0 && lead is "component" or "embedded" or "module" && ComponentKeywordsFollow(text, leadEnd);
        bool propertyLine = IsPropertyLine(text, indent);
        bool afterDot = false;
        bool first = true;
        bool afterNumber = false;
        while (i < n)
        {
            char c = text[i];
            if (c == ' ' || c == '\t' || c == '\r' || c == '\n')
            {
                i++;
                continue;
            }

            char prev = i > 0 ? text[i - 1] : ' ';
            char next = i + 1 < n ? text[i + 1] : '\0';

            if (c == '#' && (i == 0 || char.IsWhiteSpace(prev)))
            {
                tokens.Add(new AmpleToken(i, n - i, AmpleTokenKind.Comment));
                endDepth = depth; return false;
            }

            if (c == '/' && next == '/')
            {
                tokens.Add(new AmpleToken(i, n - i, AmpleTokenKind.Comment));
                endDepth = depth; return false;
            }

            if (c == '/' && next == '*' && !char.IsLetterOrDigit(prev))
            {
                int close = text.IndexOf("*/", i + 2, StringComparison.Ordinal);
                if (close < 0)
                {
                    tokens.Add(new AmpleToken(i, n - i, AmpleTokenKind.Comment));
                    endDepth = depth; return true;
                }

                tokens.Add(new AmpleToken(i, close + 2 - i, AmpleTokenKind.Comment));
                i = close + 2;
                continue;
            }

            if (c == '"')
            {
                int j = i + 1;
                while (j < n && text[j] != '"')
                {
                    if (text[j] == '\\' && j + 1 < n) j++;
                    j++;
                }

                j = Math.Min(n, j + 1);
                tokens.Add(new AmpleToken(i, j - i, AmpleTokenKind.String));
                i = j;
                first = false;
                afterNumber = false;
                continue;
            }

            if (c == '|' && next == '>')
            {
                expr = true;
                tokens.Add(new AmpleToken(i, 2, AmpleTokenKind.Operator));
                i += 2;
                first = false;
                afterNumber = false;
                continue;
            }

            if (expr && c == '.' && next == '.')
            {
                int len = i + 2 < n && text[i + 2] == '=' ? 3 : 2;
                tokens.Add(new AmpleToken(i, len, AmpleTokenKind.Operator));
                i += len;
                first = false;
                afterNumber = false;
                continue;
            }

            if (expr && c == '.' && IsWordChar(next) && (IsWordChar(prev) || prev == ')'))
            {
                afterDot = true;
                i++;
                continue;
            }

            if (c == '(') depth++;
            else if (c == ')' && depth > 0) depth--;

            if (c == '-' && next == '>')
            {
                tokens.Add(new AmpleToken(i, 2, AmpleTokenKind.Arrow));
                i += 2;
                first = false;
                afterNumber = false;
                continue;
            }

            if (c == '{' || c == '}')
            {
                if (braceCode)
                {
                    if (c == '{') depth++;
                    else if (depth > 0) depth--;
                }

                tokens.Add(new AmpleToken(i, 1, AmpleTokenKind.Brace));
                i++;
                first = false;
                afterNumber = false;
                continue;
            }

            if (char.IsDigit(c) || ((c == '-' || c == '+' || c == '.') && char.IsDigit(next) && !IsWordChar(prev)))
            {
                int j = i + 1;
                while (j < n && (char.IsDigit(text[j]) || (text[j] == '.' && !(expr && j + 1 < n && text[j + 1] == '.')) || text[j] == ':')) j++;
                j += UnitLength(text, j);
                tokens.Add(new AmpleToken(i, j - i, AmpleTokenKind.Number));
                i = j;
                first = false;
                afterNumber = true;
                continue;
            }

            if (char.IsLetter(c) || c == '_')
            {
                int j = i + 1;
                while (j < n)
                {
                    char d = text[j];
                    if (IsWordChar(d))
                    {
                        j++;
                    }
                    else if ((d == '-' || (d == '.' && !expr)) && j + 1 < n && IsWordChar(text[j + 1]))
                    {
                        j += 2;
                    }
                    else
                    {
                        break;
                    }
                }

                string word = text.Substring(i, j - i);
                AmpleTokenKind kind;
                int after = j;
                while (after < n && (text[after] == ' ' || text[after] == '	')) after++;
                bool call = after < n && text[after] == '(';
                if (call) expr = true;
                bool named = expr && depth > 0 && after < n && text[after] == '=' && (after + 1 >= n || text[after + 1] != '=');
                bool member = afterDot;
                afterDot = false;
                if (member)
                {
                    kind = call ? (FunctionNames.Contains(word) ? AmpleTokenKind.Function : AmpleTokenKind.UserFunction) : AmpleTokenKind.Property;
                }
                else if (named)
                {
                    kind = AmpleTokenKind.Parameter;
                }
                else if (first && i == indent && !(call && AmbiguousWords.Contains(word)) && CodeLineStart(text, indent, word, j, declaration, startDepth > 0))
                {
                    kind = AmpleTokenKind.Keyword;
                }
                else if (!first && ((componentHeader && CodeKeywords.Component.Contains(word)) || (propertyLine && word is "private" or "dynamic" or "property")))
                {
                    kind = AmpleTokenKind.Keyword;
                }
                else if (CodeKeywords.Operator.Contains(word) && !call && (expr || codeLine))
                {
                    kind = AmpleTokenKind.Keyword;
                }
                else if (AmbiguousWords.Contains(word) && !call && codeLine && (CodeKeywords.Control.Contains(word)))
                {
                    kind = AmpleTokenKind.Keyword;
                }
                else if (expr && StatementWords.Contains(word))
                {
                    kind = AmpleTokenKind.Keyword;
                }
                else if (call && (FunctionNames.Contains(word) || !Keywords.Contains(word)))
                {
                    kind = FunctionNames.Contains(word) ? AmpleTokenKind.Function
                        : char.IsUpper(word[0]) ? AmpleTokenKind.BlockType : AmpleTokenKind.UserFunction;
                }
                else if (Keywords.Contains(word))
                {
                    kind = AmpleTokenKind.Keyword;
                }
                else if (afterNumber && UnitWords.Contains(word))
                {
                    kind = AmpleTokenKind.Number;
                }
                else if (first && indent == 0 && text.IndexOf('{', j) >= 0)
                {
                    kind = AmpleTokenKind.BlockType;
                }
                else if (first && indent > 0 && startDepth == 0)
                {
                    kind = AmpleTokenKind.Parameter;
                }
                else
                {
                    kind = expr ? AmpleTokenKind.Variable : AmpleTokenKind.Word;
                }

                tokens.Add(new AmpleToken(i, j - i, kind));
                i = j;
                first = false;
                afterNumber = false;
                continue;
            }

            // Any other character (=, :, comma, brackets): not coloured.
            i++;
            first = false;
            afterNumber = false;
        }

        endDepth = depth; return false;
    }

    /// <summary>The first word of the line (letters, digits, underscore), empty when the line starts with something else.</summary>
    private static string LeadingWord(string text, int indent, out int end)
    {
        end = indent;
        while (end < text.Length && IsWordChar(text[end])) end++;
        return text.Substring(indent, end - indent);
    }

    /// <summary>The index of the first character after spaces and tabs from <paramref name="at"/>.</summary>
    private static int SkipSpace(string text, int at)
    {
        while (at < text.Length && (text[at] == ' ' || text[at] == '\t')) at++;
        return at;
    }

    /// <summary>Whether a name (an identifier) starts at the index.</summary>
    private static bool NameAt(string text, int at) => at < text.Length && (char.IsLetter(text[at]) || text[at] == '_');

    /// <summary>The end of the name that starts at the index (letters, digits, underscore and dots).</summary>
    private static int NameEnd(string text, int at)
    {
        while (at < text.Length && (IsWordChar(text[at]) || text[at] == '.')) at++;
        return at;
    }

    /// <summary>Whether the line is a top-level declaration of the code language: let, var, type, helper, dynamic, import, reexport, error or component, with the shape the parser expects.</summary>
    private static bool IsDeclarationStart(string text, string word, int end)
    {
        if (!CodeKeywords.Definition.Contains(word) && word != "component") return false;
        int next = SkipSpace(text, end);
        if (next == end) return false;   // a keyword is followed by a space
        switch (word)
        {
            case "let":
            case "var":
                return NameAt(text, next);
            case "type":
                return NameAt(text, next) && char.IsUpper(text[next]) && text.IndexOf('=', next) > 0;
            case "helper":
                return NameAt(text, next);
            case "dynamic":
                return string.CompareOrdinal(text, next, "helper", 0, 6) == 0;
            case "import":
            case "reexport":
                return next < text.Length && text[next] == '"';
            case "error":
                return NameAt(text, next) && char.IsUpper(text[next]);
            case "component":
                return NameAt(text, next);
            default:
                return false;
        }
    }

    /// <summary>Whether the line opens the code of a helper (helper, dynamic helper) or of the process of a component.</summary>
    private static bool OpensCodeBlock(string text, int indent, string word, int end)
    {
        if (word == "process") return SkipSpace(text, end) < text.Length && text[SkipSpace(text, end)] == '{';
        if (word == "helper") return indent == 0 && IsDeclarationStart(text, word, end);
        return word == "dynamic" && indent == 0 && IsDeclarationStart(text, word, end);
    }

    /// <summary>Whether the rest of a component line (after the word component) holds words of the component list (version 2 current ...).</summary>
    private static bool ComponentKeywordsFollow(string text, int end) => NameAt(text, SkipSpace(text, end)) && SkipSpace(text, end) > end;

    /// <summary>Whether the line declares a property of a component: [private] [dynamic] property name: Type.</summary>
    private static bool IsPropertyLine(string text, int indent)
    {
        int at = indent;
        while (true)
        {
            string word = LeadingWord(text, at, out int end);
            if (word is "private" or "dynamic")
            {
                at = SkipSpace(text, end);
                if (at == end) return false;
                continue;
            }

            if (word != "property") return false;
            int next = SkipSpace(text, end);
            return next > end && NameAt(text, next) && text.IndexOf(':', next) > 0;
        }
    }

    /// <summary>
    /// Whether the first word of a line is a keyword of the code language by the shape of the line: a declaration (let x = 5, type T = A | B, helper f() {, component a.b@1 {, import "x"),
    /// a statement word in the code of a helper, or a declaration word of a component (input x: Notes, property p: Int, process {, version 2).
    /// </summary>
    private static bool CodeLineStart(string text, int indent, string word, int end, bool declaration, bool inCode)
    {
        if (declaration) return true;
        int next = SkipSpace(text, end);
        if (indent > 0 && !inCode && (word is "let" or "var") && next > end && NameAt(text, next) && text.IndexOf('=', next) > 0) return true;
        if (inCode && (CodeKeywords.Control.Contains(word) || CodeKeywords.Statement.Contains(word) || CodeKeywords.Definition.Contains(word))) return true;
        if (word == "dynamic") return IsPropertyLine(text, indent);
        if (!CodeKeywords.Component.Contains(word)) return false;
        bool rest = next < text.Length;
        char first = rest ? text[next] : '\0';
        switch (word)
        {
            case "input":
            case "output":
                return next > end && NameAt(text, next) && text.IndexOf(':', next) > 0;
            case "property":
            case "private":
                return IsPropertyLine(text, indent);
            case "process":
            case "seal":
            case "ui":
            case "deprecated":
                return first == '{';
            case "migrate":
                return char.IsDigit(first) || (next > end && string.CompareOrdinal(text, next, "to", 0, 2) == 0);
            case "requires":
                return next > end && NameAt(text, next);
            case "id":
                return first == '"';
            case "version":
                return char.IsDigit(first) || first == '"';
            case "current":
                return !rest || first == '#' || first == '/';
            case "embedded":
                return string.CompareOrdinal(text, next, "module", 0, 6) == 0;
            case "module":
                return next > end && NameAt(text, next) && text.Contains(" version", StringComparison.Ordinal);
            case "optional":
                return !rest || first == '#' || string.CompareOrdinal(text, next, "true", 0, 4) == 0 || string.CompareOrdinal(text, next, "false", 0, 5) == 0;
            case "fallback":
                return next > end && NameAt(text, next);
            default:
                return false;
        }
    }

    /// <summary>Whether the code of the line (from <paramref name="from"/>; strings and comments skipped) has a ( or a |>.</summary>
    private static bool HasExpression(string text, int from)
    {
        int n = text.Length;
        for (int i = from; i < n; i++)
        {
            char c = text[i];
            char next = i + 1 < n ? text[i + 1] : ' ';
            if (c == '(' || (c == '|' && next == '>')) return true;
            if (c == '#' && (i == 0 || char.IsWhiteSpace(text[i - 1]))) return false;
            if (c == '/' && (next == '/' || (next == '*' && (i == 0 || !char.IsLetterOrDigit(text[i - 1]))))) return false;
            if (c != '"') continue;
            i++;
            while (i < n && text[i] != '"')
            {
                if (text[i] == '\\' && i + 1 < n) i++;
                i++;
            }
        }

        return false;
    }

    private static bool IsWordChar(char c) => char.IsLetterOrDigit(c) || c == '_';

    /// <summary>The length of a unit written right after a number (12dB, 50%, 200ms), 0 when there is none.</summary>
    private static int UnitLength(string text, int at)
    {
        if (at >= text.Length) return 0;
        if (text[at] == '%') return 1;
        foreach (string unit in Units)
        {
            if (string.CompareOrdinal(text, at, unit, 0, unit.Length) != 0) continue;
            int end = at + unit.Length;
            if (end > text.Length) continue;
            if (end < text.Length && IsWordChar(text[end])) continue;
            return unit.Length;
        }

        return 0;
    }
}
