using System;
using System.Collections.Generic;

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

    // Longest first, so "beats" wins over "beat" and "ms" over "s".
    private static readonly string[] Units = { "cents", "beats", "bars", "beat", "bar", "oct", "kHz", "dB", "Hz", "ms", "st", "s" };

    /// <summary>Splits one line into tokens. Returns whether a block comment is still open at the end of the line.</summary>
    /// <param name="text">The line without its line break.</param>
    /// <param name="inComment">Whether the line starts inside a block comment.</param>
    /// <param name="tokens">Cleared and filled with the tokens, in order.</param>
    public static bool TokenizeLine(string text, bool inComment, List<AmpleToken> tokens)
    {
        tokens.Clear();
        int n = text.Length;
        int i = 0;
        if (inComment)
        {
            int close = text.IndexOf("*/", StringComparison.Ordinal);
            if (close < 0)
            {
                if (n > 0) tokens.Add(new AmpleToken(0, n, AmpleTokenKind.Comment));
                return true;
            }

            tokens.Add(new AmpleToken(0, close + 2, AmpleTokenKind.Comment));
            i = close + 2;
        }

        int indent = 0;
        while (indent < n && (text[indent] == ' ' || text[indent] == '\t')) indent++;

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
                return false;
            }

            if (c == '/' && next == '/')
            {
                tokens.Add(new AmpleToken(i, n - i, AmpleTokenKind.Comment));
                return false;
            }

            if (c == '/' && next == '*' && !char.IsLetterOrDigit(prev))
            {
                int close = text.IndexOf("*/", i + 2, StringComparison.Ordinal);
                if (close < 0)
                {
                    tokens.Add(new AmpleToken(i, n - i, AmpleTokenKind.Comment));
                    return true;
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
                tokens.Add(new AmpleToken(i, 1, AmpleTokenKind.Brace));
                i++;
                first = false;
                afterNumber = false;
                continue;
            }

            if (char.IsDigit(c) || ((c == '-' || c == '+' || c == '.') && char.IsDigit(next) && !IsWordChar(prev)))
            {
                int j = i + 1;
                while (j < n && (char.IsDigit(text[j]) || text[j] == '.' || text[j] == ':')) j++;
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
                    else if ((d == '-' || d == '.') && j + 1 < n && IsWordChar(text[j + 1]))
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
                if (Keywords.Contains(word))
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
                else if (first && indent > 0)
                {
                    kind = AmpleTokenKind.Parameter;
                }
                else
                {
                    kind = AmpleTokenKind.Word;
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
