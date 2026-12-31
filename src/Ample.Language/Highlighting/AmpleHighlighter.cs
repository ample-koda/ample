#nullable enable
using System.Text;

namespace Ample.Language.Highlighting;

/// <summary>One coloured piece of a line; start and length count UTF-16 characters of the line.</summary>
public readonly struct HighlightPiece
{
    /// <summary>Initializes a new instance of the <see cref="HighlightPiece"/> struct.</summary>
    /// <param name="start">Where the piece starts in the line.</param>
    /// <param name="length">How long it is.</param>
    /// <param name="kind">What it is.</param>
    public HighlightPiece(int start, int length, HighlightKind kind)
    {
        Start = start;
        Length = length;
        Kind = kind;
    }

    /// <summary>Gets where the piece starts in the line.</summary>
    public int Start { get; }

    /// <summary>Gets how long the piece is.</summary>
    public int Length { get; }

    /// <summary>Gets what the piece is.</summary>
    public HighlightKind Kind { get; }
}

/// <summary>
/// What goes from one line to the next: inside a block comment, the open brackets of code, the open braces of blocks, how many of those are components (a line
/// right inside a component is read like a line outside every block), and the special block the text is in with the brace depth it lives at.
/// </summary>
public record struct HighlightState
{
    /// <summary>Gets or sets a value indicating whether a block comment is open.</summary>
    public bool Comment { get; set; }

    /// <summary>Gets or sets the open brackets of code.</summary>
    public int Depth { get; set; }

    /// <summary>Gets or sets the open braces of blocks.</summary>
    public int Block { get; set; }

    /// <summary>Gets or sets how many of the open blocks are components.</summary>
    public int Base { get; set; }

    /// <summary>Gets or sets the special block the text is in.</summary>
    public HighlightMode Mode { get; set; }

    /// <summary>Gets or sets the brace depth of the special block.</summary>
    public int ModeAt { get; set; }

    /// <summary>Gets or sets the module text the line stands in (<c>source { }</c> of a tracker block, or a whole file).</summary>
    public TrackerState Tracker { get; set; }
}

/// <summary>The blocks whose lines are read in a way of their own.</summary>
public enum HighlightMode
{
    /// <summary>An ordinary block.</summary>
    None,

    /// <summary>The settings of the song: a key and its value.</summary>
    Settings,

    /// <summary>The view of the song.</summary>
    View,

    /// <summary>A section with drum grids.</summary>
    Grid,

    /// <summary>The state of a plugin, as text.</summary>
    Blob,
}

/// <summary>
/// The lexer of the highlighters: splits one line of an .amplet or .amplec text into coloured pieces. It is a colouring aid, not the parser: it never fails and it
/// reads one line at a time. The twin of web/codemirror/ample-lexer.mjs: change both, function by function; spec-tests/highlighting holds the pieces both must give.
/// Visual Studio compiles this file for .NET Framework, so it uses only what that has.
/// </summary>
public sealed class AmpleHighlighter
{
    private static readonly char[] Blanks = { '"', '#', '/' };   // what starts a string or a comment
    private static readonly char[] NoBlobData = { ' ', '\t', '\r', '{', '}', '"', '#', '/' };   // a line of a blob without these is data only
    private static readonly string[] TwoCharacterOperators = { "|>", "->", "..", "==", "!=", "<=", ">=", "&&", "||" };

    private readonly string text;
    private readonly bool inComment;
    private readonly List<HighlightPiece> pieces;
    private HighlightState state;
    private string? blanked;

    private int at;
    private bool isCode;            // the line, or this part of it, is code
    private bool componentLine;     // a declaration of a component: its words are keywords and its braces are blocks
    private bool first = true;      // nothing but space and comments yet on this line
    private bool statement = true;  // the next word starts a statement
    private int inline;             // braces opened on this line in a block
    private int body;               // what inline is right in a block that opened on this line; 0: there is none
    private int header;             // 1: a block header before the name, 2: after it
    private string top = "";        // the top word of the line (composition, features ...)
    private string parameter = "";  // the parameter the values belong to
    private int values;             // how many values came after the last parameter
    private bool grid;              // the next word can be a drum grid
    private bool gridOption;        // the options after the grid of a voice have begun
    private bool noteLine;          // note A2 at 1:0 len 1: every word is a field
    private int from;               // 1: before the block of a from line, 2: before its output, 3: before the arrow, 4: before the input
    private bool operand;           // the piece before this one is a value (so a sign is an operator)
    private bool afterDot;
    private bool afterPipe;
    private bool afterType;
    private bool afterAt;
    private Declares declares;
    private int setting;            // 0: the key of a setting, 1: its value

    private AmpleHighlighter(string text, HighlightState state, List<HighlightPiece> pieces)
    {
        this.text = text;
        inComment = state.Comment;
        this.state = state;
        this.pieces = pieces;
    }

    /// <summary>The line without its strings and comments, made when something looks ahead: the data of a blob never does.</summary>
    private string Code => blanked ??= Blanked(text, inComment);

    /// <summary>Right in a block on one line, not in a section of it: there two spaces end a setting.</summary>
    private bool InBody => body > 0 && inline == body;

    /// <summary>What the next name of a declaration is.</summary>
    private enum Declares
    {
        Nothing,
        Name,
        Type,
        Component,
    }

    /// <summary>The coloured pieces of one line, in order.</summary>
    /// <param name="text">The line without its line break.</param>
    /// <param name="state">The state at the start of the line (default for the first line).</param>
    /// <param name="pieces">Cleared and filled with the pieces.</param>
    /// <returns>The state at the start of the next line.</returns>
    public static HighlightState TokenizeLine(string text, HighlightState state, List<HighlightPiece> pieces)
    {
        pieces.Clear();
        if (state is { Mode: HighlightMode.Blob, Depth: 0, Comment: false })
        {
            // a line of nothing but blob data is one piece, whatever its length
            int start = SkipSpace(text, 0);
            if (start < text.Length && text.IndexOfAny(NoBlobData, start) < 0)
            {
                pieces.Add(new HighlightPiece(start, text.Length - start, HighlightKind.Text));
                return state;
            }
        }

        if (!state.Comment)
        {
            TrackerState tracker = state.Tracker;
            bool module = TrackerLines.Take(text, ref tracker, pieces);
            state.Tracker = tracker;
            if (module) return state;
        }

        AmpleHighlighter lexer = new(text, state, pieces);
        lexer.Run();
        return lexer.state;
    }

    private static bool IsDigit(char c) => c is >= '0' and <= '9';

    private static bool IsLetter(char c) => c is (>= 'a' and <= 'z') or (>= 'A' and <= 'Z');

    private static bool IsUpper(char c) => c is >= 'A' and <= 'Z';

    private static bool IsAlnum(char c) => IsDigit(c) || IsLetter(c);

    private static bool IsWord(char c) => IsAlnum(c) || c == '_';

    private static bool IsSpace(char c) => c is ' ' or '\t' or '\r';

    private static bool IsNameStart(char c) => IsLetter(c) || c == '_';

    /// <summary>The character at an index, '\0' past the end.</summary>
    private static char CharAt(string text, int at) => at >= 0 && at < text.Length ? text[at] : '\0';

    private static bool Has(string characters, char c)
    {
        foreach (char one in characters)
        {
            if (one == c) return true;
        }

        return false;
    }

    private static bool StartsWith(string text, int at, string word) => string.CompareOrdinal(text, at, word, 0, word.Length) == 0;

    private static int SkipSpace(string text, int at)
    {
        while (at < text.Length && IsSpace(text[at])) at++;
        return at;
    }

    private static int WordEnd(string text, int at)
    {
        while (at < text.Length && IsWord(text[at])) at++;
        return at;
    }

    /// <summary>The end of the text in quotes that starts here (the end of the line when it is not closed).</summary>
    private static int StringEnd(string text, int at)
    {
        at++;
        while (at < text.Length && text[at] != '"') at += text[at] == '\\' && at + 1 < text.Length ? 2 : 1;
        return Math.Min(text.Length, at + 1);
    }

    /// <summary>The end of an identifier with inner hyphens (master-seed); a dash before something else is a minus.</summary>
    private static int IdentifierEnd(string text, int at)
    {
        at = WordEnd(text, at);
        while (CharAt(text, at) == '-' && IsLetter(CharAt(text, at + 1))) at = WordEnd(text, at + 1);
        return at;
    }

    /// <summary>The end of a dotted or slashed name (koda.fx.echo, packs/groove).</summary>
    private static int DottedEnd(string text, int at)
    {
        at = NameEnd(text, at);
        while (CharAt(text, at) is '.' or '/' && IsWord(CharAt(text, at + 1))) at = NameEnd(text, at + 1);
        return at;
    }

    /// <summary>The end of a plain name: letters, digits, dashes and underscores; the dash of an arrow is not part of it (s.audio->audio).</summary>
    private static int NameEnd(string text, int at)
    {
        while (at < text.Length && (IsWord(text[at]) || (text[at] == '-' && CharAt(text, at + 1) != '>'))) at++;
        return at;
    }

    /// <summary>The end of a note name (C4, D#3, Bb-1, A#), or -1: a letter alone is a name.</summary>
    private static int NoteEnd(string text, int at)
    {
        if (CharAt(text, at) is not (>= 'A' and <= 'G')) return -1;
        int end = at + 1;
        bool sharp = CharAt(text, end) is '#' or 'b';
        if (sharp) end++;
        int letter = end;
        if (CharAt(text, end) == '-') end++;
        if (IsDigit(CharAt(text, end))) end++;
        else if (sharp) end = letter;
        else return -1;
        return IsWord(CharAt(text, end)) ? -1 : end;
    }

    /// <summary>The end of a number without its sign (12, 3.5; the dots of a range stay outside).</summary>
    private static int NumberEnd(string text, int at)
    {
        while (at < text.Length && IsDigit(text[at])) at++;
        if (CharAt(text, at) != '.' || !IsDigit(CharAt(text, at + 1))) return at;
        at++;
        while (at < text.Length && IsDigit(text[at])) at++;
        return at;
    }

    /// <summary>The end of a unit that starts here, or -1.</summary>
    private static int UnitEnd(string text, int at)
    {
        if (CharAt(text, at) == '%') return at + 1;
        int end = at;
        if (CharAt(text, end) == '/') end++;
        while (IsLetter(CharAt(text, end))) end++;
        if (end == at || !HighlightTable.Units.Contains(text.Substring(at, end - at))) return -1;
        char next = CharAt(text, end);
        return IsWord(next) || next is '-' or '(' or '=' or ':' ? -1 : end;
    }

    /// <summary>Whether a comment starts here: a # that is not part of a note name such as C#4.</summary>
    /// <summary>Whether a ; ends the statement here; right before a word (1:1:1:60:96;pan=3) it belongs to the value, as in Statements.Split.</summary>
    private static bool IsStop(string text, int at) => CharAt(text, at) == ';' && (at + 1 == text.Length || Has(" \t\r;}", text[at + 1]));

    private static bool StartsComment(string text, int at) => CharAt(text, at) == '#' && !IsAlnum(CharAt(text, at - 1));

    private static bool StartsBlockComment(string text, int at) => CharAt(text, at) == '/' && CharAt(text, at + 1) == '*' && !IsAlnum(CharAt(text, at - 1));

    /// <summary>The text with its strings and comments blanked, so a look ahead sees only code; inComment: a block comment is still open at its start.</summary>
    private static string Blanked(string text, bool inComment)
    {
        if (!inComment && text.IndexOfAny(Blanks) < 0) return text;
        StringBuilder result = new(text.Length);
        bool started = false;
        int close = inComment ? text.IndexOf("*/", StringComparison.Ordinal) : -2;
        int from = close == -2 ? 0 : close < 0 ? text.Length : close + 2;
        result.Append(' ', from);
        for (int at = from; at < text.Length;)
        {
            int plain = at;
            at = text.IndexOfAny(Blanks, plain);
            if (at < 0) at = text.Length;
            result.Append(text, plain, at - plain);
            started |= SkipSpace(text, plain) < at;
            if (at == text.Length) break;
            char c = text[at];
            if (c == '"')
            {
                int end = StringEnd(text, at);
                result.Append('"', end - at);
                at = end;
                started = true;
                continue;
            }

            if (StartsComment(text, at) && !(CharAt(text, at + 1) == '[' && !started)) break;
            if (StartsBlockComment(text, at))
            {
                int end = text.IndexOf("*/", at + 2, StringComparison.Ordinal);
                end = end < 0 ? text.Length : end + 2;
                result.Append(' ', end - at);
                at = end;
                continue;
            }

            started = true;
            result.Append(c);
            at++;
        }

        return result.ToString();
    }

    /// <summary>
    /// The first word of the code from here on, where it ends and where the text after it starts. The code ends before the text when a value holds a #
    /// that Blanked took for a comment (a#[#b): there is no word from there on.
    /// </summary>
    private static string Leading(string code, int at, out int end, out int next)
    {
        int start = SkipSpace(code, Math.Min(at, code.Length));
        end = WordEnd(code, start);
        next = SkipSpace(code, end);
        return code.Substring(start, end - start);
    }

    private static string Leading(string code, int at) => Leading(code, at, out _, out _);

    /// <summary>Whether the line declares something of the code language: a helper, a type, a constant, an import, an error.</summary>
    private static bool StartsDeclaration(string code, int at)
    {
        string word = Leading(code, at, out int end, out int next);
        char c = CharAt(code, next);
        return word switch
        {
            "let" or "var" or "helper" => next > end && IsNameStart(c),
            "dynamic" => Leading(code, end) == "helper",
            "type" or "error" => next > end && IsUpper(c),
            "import" or "reexport" => c == '"',
            _ => false,
        };
    }

    /// <summary>Whether the line is a declaration of a component file: its header, its ports, its properties, its process, a migration or its seal.</summary>
    private static bool StartsComponentLine(string code, int at)
    {
        string word = Leading(code, at, out int end, out int next);
        string rest = Leading(code, end, out _, out int restNext);
        char c = CharAt(code, next), after = CharAt(code, restNext);
        bool named = next > end && IsNameStart(c);
        return word switch
        {
            "component" or "requires" => named,
            "embedded" => rest == "module",
            "module" => named && code.IndexOf(" version", StringComparison.Ordinal) > 0,
            "id" => c == '"',
            "version" => IsDigit(c) || c == '"',
            "current" => c == '\0',
            "input" or "output" or "property" => named && after == ':',
            "optional" => c is '\0' or '}' || rest is "true" or "false",
            "fallback" => named && after is '\0' or '}',
            "private" => rest is "property" or "dynamic",
            "dynamic" => rest == "property",
            "process" or "ui" or "deprecated" or "seal" => c == '{',
            "migrate" => IsDigit(c) || rest == "to",
            _ => false,
        };
    }

    /// <summary>Whether the line is the header of a block: a type, a name and a brace.</summary>
    private static bool StartsHeader(string code, int at)
    {
        int start = SkipSpace(code, at), end = DottedEnd(code, start);
        if (end == start || !IsAlnum(code[start])) return false;
        if (CharAt(code, end) == '@')
        {
            end++;
            while (end < code.Length && !IsSpace(code[end]) && code[end] != '{') end++;
        }

        int name = SkipSpace(code, end);
        if (name == end || name >= code.Length) return false;
        int after = code[name] == '"' ? name + Statements.QuotedLength(code[name..]) : NameEnd(code, name);
        return after > name && code.IndexOf('{', after) >= 0;
    }

    /// <summary>Whether a line at the left edge starts something new at the top of the file, so a bracket that was never closed stops colouring the rest.</summary>
    private static bool StartsTop(string code)
    {
        if (!IsLetter(CharAt(code, 0))) return false;
        string word = Leading(code, 0);
        if (word is not ("let" or "var") && StartsDeclaration(code, 0)) return true;
        if (word is "component" or "embedded") return StartsComponentLine(code, 0);
        if (HighlightTable.TopWords.Contains(word) && word != "ample") return code.IndexOf('{') > 0 || word == "layout";
        string type = code.Substring(0, DottedEnd(code, 0));
        return StartsHeader(code, 0) && (HighlightTable.BlockTypes.Contains(type) || type.IndexOf('.') > 0) && !IsDigit(CharAt(code, SkipSpace(code, type.Length)));
    }

    /// <summary>Whether a setting of a block on one line starts here: two spaces, and a letter (<see cref="OneLineBlock"/>).</summary>
    private static bool IsSetting(string text, int at) => at > 1 && IsLetter(CharAt(text, at)) && IsSpace(text[at - 1]) && IsSpace(text[at - 2]);

    /// <summary>Whether the value of a parameter is an expression: a pipe, a call, a bracket, or a field of another block (lfo.level). In a section on one line it ends at the next option.</summary>
    private static bool IsExpression(string code, int at, bool inline, bool body)
    {
        at = SkipSpace(code, at);
        if (CharAt(code, at) is '(' or '[' || (StartsWith(code, at, "bake") && IsSpace(CharAt(code, at + 4)))) return true;
        for (int line = at; line < code.Length; line++)
        {
            char c = code[line];
            if (c is '{' or '}' || IsStop(code, line) || (body && line > at && IsSetting(code, line))) return false;
            if (c == '|' && CharAt(code, line + 1) == '>') return true;
            if (!IsNameStart(c) || (line > 0 && (IsWord(code[line - 1]) || Has("-./:", code[line - 1])))) continue;
            int end = IdentifierEnd(code, line);
            if (inline && line > at && IsSpace(code[line - 1]) && IsSpace(CharAt(code, end)) && HighlightTable.OptionNames.Contains(code.Substring(line, end - line))) return false;
            if (CharAt(code, SkipSpace(code, end)) == '(') return true;
            if (CharAt(code, end) == '.' && IsNameStart(CharAt(code, end + 1)))
            {
                int field = IdentifierEnd(code, end + 1);
                if (!HighlightTable.FileExtensions.Contains(code.Substring(end + 1, field - end - 1)) && CharAt(code, field) is not ('/' or '.')) return true;
            }

            line = end - 1;
        }

        return false;
    }

    /// <summary>The end of a run of drum grid steps (X..x|x7..r3x?50), or -1 when this is another word.</summary>
    private static int GridEnd(string text, int at)
    {
        int end = at;
        bool steps = false;
        while (end < text.Length && (IsDigit(text[end]) || Has("xXoObfFrR<>?_%+-.|", text[end])))
        {
            steps |= Has("xXoObfFrR.|", text[end]);
            end++;
        }

        char next = CharAt(text, end);
        return end > at && steps && (next == '\0' || IsSpace(next) || Has(";},\"#@", next)) ? end : -1;
    }

    private void Put(int end, HighlightKind? kind)
    {
        if (kind is { } known) pieces.Add(new HighlightPiece(at, end - at, known));
        at = end;
    }

    private void Run()
    {
        if (state.Comment) BlockComment();
        if (at == 0 && (state.Depth > 0 || (state.Block > 0 && state.Base == 0)) && StartsTop(Code))
        {
            state.Depth = 0;
            state.Block = state.Base;
            state.Mode = HighlightMode.None;
        }

        isCode = state.Depth > 0;
        while (at < text.Length)
        {
            char c = text[at];
            if (IsSpace(c)) { at++; continue; }
            if (InBody && !statement && state.Depth == 0 && IsSetting(text, at)) NewStatement();
            if (StartsBlockComment(text, at)) { BlockComment(); continue; }
            if (first && c == '#' && CharAt(text, at + 1) == '[') { Attributes(); continue; }
            if (isCode) CodePiece(c); else PlainPiece(c);
            first = false;
        }
    }

    private void BlockComment()
    {
        int from = state.Comment ? at : at + 2;
        int close = from <= text.Length ? text.IndexOf("*/", from, StringComparison.Ordinal) : -1;
        state.Comment = close < 0;
        if (text.Length > at) Put(close < 0 ? text.Length : close + 2, HighlightKind.Comment);
    }

    /// <summary>#[DisplayName("Quick trim"), Tags("voice")].</summary>
    private void Attributes()
    {
        first = false;
        Put(at + 2, HighlightKind.AttributeMark);
        int depth = 0;
        while (at < text.Length)
        {
            char c = text[at];
            if (IsSpace(c)) { at++; continue; }
            if (StartsComment(text, at)) { Put(text.Length, HighlightKind.Comment); return; }
            if (c == '"') { Put(StringEnd(text, at), HighlightKind.Text); continue; }
            if (c == ']' && depth == 0) { Put(at + 1, HighlightKind.AttributeMark); return; }
            if (IsDigit(c) || (c == '-' && IsDigit(CharAt(text, at + 1)))) { Number(at + (c == '-' ? 1 : 0)); continue; }
            if (IsNameStart(c)) { Put(IdentifierEnd(text, at), depth == 0 ? HighlightKind.Attribute : HighlightKind.Constant); continue; }
            if (c is '(' or '[') depth++;
            if (c is ')' or ']') depth = Math.Max(0, depth - 1);
            Put(at + 1, Has("()[],:.", c) ? HighlightKind.Punctuation : null);
        }
    }

    /// <summary>A number and its unit; digits is where the number starts after its sign.</summary>
    private void Number(int digits)
    {
        Put(NumberEnd(text, digits), HighlightKind.Number);
        int unit = SkipSpace(text, at), end = unit < text.Length ? UnitEnd(text, unit) : -1;
        char next = end > 0 ? CharAt(text, SkipSpace(text, end)) : '\0';
        bool remainder = isCode && end > 0 && unit > at && text[unit] == '%' && (IsWord(next) || next == '(');   // in code 5 % 2; mix 75 % is a percentage
        if (end > 0 && !remainder)
        {
            at = unit;
            Put(end, HighlightKind.Unit);
        }

        operand = true;
    }

    /// <summary>What follows an @: a version (1.2, ^1.2.0) or the hash of a bake.</summary>
    private void Version()
    {
        int end = at;
        while (end < text.Length && (IsWord(text[end]) || text[end] is '.' or '^')) end++;
        afterAt = false;
        operand = true;
        Put(Math.Max(end, at + 1), end > at ? HighlightKind.Version : null);
    }

    private void CodePiece(char c)
    {
        if (StartsComment(text, at)) { Put(text.Length, HighlightKind.Comment); return; }
        if (afterAt) { Version(); return; }
        if (c == '"')
        {
            Put(StringEnd(text, at), HighlightKind.Text);
            operand = true;
            afterType = false;
            return;
        }

        int note = IsWord(CharAt(text, at - 1)) || afterDot ? -1 : NoteEnd(text, at);
        if (note > 0) { Put(note, HighlightKind.Constant); operand = true; return; }
        if (IsDigit(c))
        {
            if (state.Depth == 0 && top is "component" or "module" or "version" or "migrate") Version(); else Number(at);
            return;
        }

        if (c is '-' or '+' && !operand && IsDigit(CharAt(text, at + 1))) { Number(at + 1); return; }
        if (IsNameStart(c)) { CodeWord(); return; }
        if (c == '.' && CharAt(text, at + 1) != '.') { afterDot = true; Put(at + 1, HighlightKind.Punctuation); return; }
        if (state.Depth == 0 && IsStop(text, at)) { EndStatement(); return; }
        if (c is '(' or '[' or '{') { OpenCode(c); return; }
        if (c is ')' or ']' or '}') { CloseCode(c); return; }
        operand = false;
        afterType = afterDot = false;
        if (Has(",:;@", c)) { afterAt = c == '@'; Put(at + 1, HighlightKind.Punctuation); return; }
        Operator();
    }

    private void OpenCode(char c)
    {
        if (c == '{' && componentLine && state.Depth == 0 && top != "process")
        {
            isCode = false;
            OpenBlock();
            return;
        }

        state.Depth++;
        operand = false;
        afterType = false;
        Put(at + 1, HighlightKind.Punctuation);
    }

    private void CloseCode(char c)
    {
        if (state.Depth == 0 && c == '}') { isCode = false; CloseBlock(); return; }
        state.Depth = Math.Max(0, state.Depth - 1);
        operand = true;
        Put(at + 1, HighlightKind.Punctuation);
    }

    /// <summary>The longest operator that starts here, or a character without a colour.</summary>
    private void Operator()
    {
        int length = StartsWith(text, at, "..=") ? 3 : Has("+-*/%<>=|!?", text[at]) ? 1 : 0;
        if (length < 3)
        {
            foreach (string two in TwoCharacterOperators)
            {
                if (StartsWith(text, at, two)) length = 2;
            }
        }

        if (StartsWith(text, at, "|>")) afterPipe = true;
        operand = false;
        Put(at + Math.Max(1, length), length > 0 ? HighlightKind.Operator : null);
    }

    /// <summary>A ; in a line of a block: what follows is a new statement.</summary>
    private void EndStatement()
    {
        NewStatement();
        Put(at + 1, HighlightKind.Punctuation);
    }

    private void NewStatement()
    {
        isCode = false;
        componentLine = false;
        statement = true;
        grid = gridOption = noteLine = false;
        parameter = "";
        values = from = 0;
        operand = afterPipe = afterDot = afterType = false;
    }

    private void CodeWord()
    {
        int start = at, end = IdentifierEnd(text, start);
        bool lineStart = first, piped = afterPipe, dotted = afterDot, typed = afterType, wasOperand = operand;
        Declares declared = declares;
        afterPipe = afterDot = afterType = false;
        operand = true;
        if (declared == Declares.Component) { declares = Declares.Nothing; Put(DottedEnd(text, start), HighlightKind.BlockType); return; }
        if (piped && CharAt(text, end) == '.') { Put(DottedEnd(text, start), HighlightKind.Helper); return; }
        string word = text.Substring(start, end - start);
        int after = SkipSpace(Code, end);
        char next = CharAt(Code, after);
        if (inline > 0 && !InBody && state.Depth == 0 && wasOperand && !dotted && HighlightTable.OptionNames.Contains(word))
        {
            // filter 1 { cutoff auto(1:400, 5:6000)  q 2 }: the next option of the section
            isCode = false;
            StartParameter(start);
            return;
        }

        bool call = next == '(', assigned = next == '=' && CharAt(Code, after + 1) != '=';
        if (dotted) { Put(end, !call ? HighlightKind.Property : HighlightTable.Functions.Contains(word) ? HighlightKind.Function : HighlightKind.Helper); return; }
        if (declared != Declares.Nothing)
        {
            // let Int bars = 4: the type stands before the name
            if (declared == Declares.Name && (IsNameStart(next) || next == '<') && !HighlightTable.OperatorWords.Contains(word)) { Put(end, HighlightKind.Type); afterType = true; return; }
            declares = Declares.Nothing;
            Put(end, declared == Declares.Type ? HighlightKind.Type : call ? HighlightKind.HelperDeclaration : HighlightKind.Declaration);
            return;
        }

        if (!piped && componentLine && state.Depth == 0 && HighlightTable.ComponentWords.Contains(word) && (lineStart || !wasOperand || word is "version" or "current" or "id"))
        {
            operand = false;
            if (word is "component" or "module") declares = Declares.Component;
            if (word is "property" or "input" or "output") declares = Declares.Name;
            if (lineStart) top = word;
            Put(end, HighlightKind.Keyword);
            return;
        }

        if (componentLine && state.Depth == 0 && word == "dynamic") { operand = false; Put(end, HighlightKind.Keyword); return; }
        if (HighlightTable.OperatorWords.Contains(word) && !call) { operand = false; Put(end, HighlightKind.OperatorWord); return; }

        // voices=3 is a named argument, count = count + 1 on a line of its own changes a variable
        bool named = state.Depth > 0 && assigned && !typed && !(lineStart && next != CharAt(Code, end));
        if (!piped && !named && !(call && word == "max"))
        {
            if (HighlightTable.ControlWords.Contains(word)) { operand = false; Put(end, HighlightKind.Control); return; }
            if (HighlightTable.StatementWords.Contains(word)) { operand = false; Put(end, HighlightKind.Keyword); return; }
        }

        if (piped || (call && HighlightTable.Functions.Contains(word)))
        {
            Put(end, HighlightTable.Functions.Contains(word) || HighlightTable.BlockTypes.Contains(word) ? HighlightKind.Function : HighlightKind.Helper);
            return;
        }

        if (HighlightTable.DefinitionWords.Contains(word) && StartsDeclaration(Code, start))
        {
            operand = false;
            declares = word switch { "type" or "error" => Declares.Type, "dynamic" or "import" or "reexport" => Declares.Nothing, _ => Declares.Name };
            Put(end, HighlightKind.Definition);
            return;
        }

        Put(end, CodeName(word, call, named));
    }

    /// <summary>What a word of the code is that is no word of the language itself.</summary>
    private HighlightKind CodeName(string word, bool call, bool named)
    {
        if (HighlightTable.LiteralWords.Contains(word)) return HighlightKind.Literal;
        if (call) return IsUpper(word[0]) ? HighlightKind.Type : HighlightKind.Helper;
        if (named) return HighlightKind.Parameter;
        if (HighlightTable.Scales.Contains(word) || (word.Length == 1 && word[0] is >= 'A' and <= 'G')) return HighlightKind.Constant;
        if (!HighlightTable.Types.Contains(word) && !IsUpper(word[0])) return HighlightKind.Name;
        afterType = true;
        return HighlightKind.Type;
    }

    private void PlainPiece(char c)
    {
        if (StartsComment(text, at)) { Put(text.Length, HighlightKind.Comment); return; }
        if (c == '{') { OpenBlock(); return; }
        if (c == '}') { CloseBlock(); return; }
        if (state.Mode == HighlightMode.Blob)
        {
            int close = text.IndexOf('}', at);
            Put(close < 0 ? text.Length : close, HighlightKind.Text);
            return;
        }

        if (afterAt) { Version(); return; }
        if (statement && StartStatement()) return;
        if (from > 0) { FromPiece(c); return; }
        if (c == '"') { Quoted(); return; }
        if (IsStop(text, at)) { EndStatement(); return; }
        if (c == ';')
        {
            setting = 0;
            operand = false;
            Put(at + 1, HighlightKind.Punctuation);
            return;
        }

        if (grid)
        {
            int end = GridEnd(text, at);
            if (end > 0) { Put(end, end - at == 1 && c == '|' ? HighlightKind.Operator : HighlightKind.Text); values++; return; }
            if (c == '@') { GridLevel(); return; }
        }

        if (state.Mode == HighlightMode.Settings && setting == 1) { SettingValue(); return; }
        if (header != 1 && PlainNumber(c)) return;
        if (IsWord(c)) { PlainWord(); return; }
        operand = c == ')';
        if (c == '@') { afterAt = true; Put(at + 1, HighlightKind.Punctuation); return; }
        if (Has("()[],:.", c)) { Put(at + 1, HighlightKind.Punctuation); return; }
        Operator();
    }

    private void Quoted()
    {
        Put(StringEnd(text, at), HighlightKind.Text);
        if (header == 1) header = 2;
        setting = 0;
        values++;
        operand = true;
        statement = false;
    }

    /// <summary>What a voice of a grid adds to its steps: hat:x.x.@l-3,p6 (level and pan).</summary>
    private void GridLevel()
    {
        int end = at + 1;
        while (end < text.Length && (IsWord(text[end]) || Has(",+-.", text[end]))) end++;
        Put(end, HighlightKind.Text);
    }

    /// <summary>The value of a setting: everything up to a space or a brace.</summary>
    private void SettingValue()
    {
        int end = at;
        while (end < text.Length && !IsSpace(text[end]) && !Has("{};", text[end])) end++;
        int digits = text[at] == '-' ? at + 1 : at;
        setting = 0;
        Put(end, IsDigit(CharAt(text, digits)) && NumberEnd(text, digits) == end ? HighlightKind.Number : HighlightKind.Text);
    }

    /// <summary>A number in a parameter or a header; false when the digits are the start of a word (303-bass, 7th).</summary>
    private bool PlainNumber(char c)
    {
        int digits = at;
        char before = at > 0 ? text[at - 1] : ' ';
        if (c is '-' or '+' && (!operand || IsSpace(before))) digits++;
        if (!IsDigit(CharAt(text, digits)) || IsWord(before)) return false;
        int end = NumberEnd(text, digits);
        char next = CharAt(text, end), after = CharAt(text, end + 1);
        if (before == '/' && next is 'd' or 't' && !IsWord(after))
        {
            Put(end + 1, HighlightKind.Number);   // 1/8d, 1/4t
            values++;
            return true;
        }

        if ((IsWord(next) && UnitEnd(text, end) < 0) || (next == '-' && IsLetter(after))) return false;
        Number(digits);
        values++;
        statement = false;
        return true;
    }

    private void OpenBlock()
    {
        state.Block++;
        inline++;
        if (inline == 1 && (header > 0 ? top.Length == 0 : top == "use")) body = 1;
        if (top is "component" or "embedded" or "module" && state.Block == state.Base + 1) state.Base = state.Block;
        if (state.Mode == HighlightMode.None)
        {
            state.Mode = top switch
            {
                "settings" => HighlightMode.Settings,
                "view" => HighlightMode.View,
                "blob" => HighlightMode.Blob,
                _ => HighlightTable.GridSections.Contains(parameter) ? HighlightMode.Grid : HighlightMode.None,
            };
            if (state.Mode != HighlightMode.None) state.ModeAt = state.Block;
        }

        header = 0;
        componentLine = false;
        if (top is not ("composition" or "project" or "features" or "lint")) top = "";
        statement = true;
        parameter = "";
        values = 0;
        operand = false;
        Put(at + 1, HighlightKind.Punctuation);
    }

    private void CloseBlock()
    {
        state.Block = Math.Max(0, state.Block - 1);
        inline = Math.Max(0, inline - 1);
        if (state.Block < state.Base) state.Base = state.Block;
        if (state.Mode != HighlightMode.None && state.Block < state.ModeAt) state.Mode = HighlightMode.None;
        top = "";
        grid = gridOption = noteLine = false;
        statement = true;
        operand = false;
        Put(at + 1, HighlightKind.Punctuation);
    }

    /// <summary>What a statement is, from its first word; true when a piece was read or the line turned out to be code.</summary>
    private bool StartStatement()
    {
        if (top.Length > 0 || state.Mode == HighlightMode.Settings) return false;
        string word = Leading(Code, at, out int end, out int next);
        if (StartsWith(text, at, "|>")) { isCode = true; return true; }
        bool outside = state.Block == state.Base, field = word is "optional" or "fallback";
        if ((outside ? !field : state.Base > 0 && field) && StartsComponentLine(Code, at))
        {
            isCode = componentLine = true;
            top = word;
            return true;
        }

        if ((outside || word is "let" or "var") && StartsDeclaration(Code, at)) { isCode = true; return true; }
        statement = false;
        if (word.Length == 0) return false;
        if (outside) { TopStatement(word, end, next); return true; }
        if (state.Mode == HighlightMode.View) { Put(end, HighlightTable.ViewWords.Contains(word) ? HighlightKind.Keyword : HighlightKind.Name); return true; }
        if (word == "from" && IsConnection(end)) { from = 1; Put(end, HighlightKind.Keyword); return true; }
        StartParameter(at);
        return true;
    }

    private void TopStatement(string word, int end, int next)
    {
        bool known = HighlightTable.TopWords.Contains(word) && CharAt(Code, end) != '.';   // ample 4, but ample.voice.trim is a component
        if (!known && StartsHeader(Code, at))
        {
            top = word == "blob" ? "blob" : "";
            header = 1;
            Put(DottedEnd(Code, at), HighlightKind.BlockType);
            return;
        }

        if (known && (CharAt(Code, next) == '{' || next > end || next >= Code.Length))
        {
            top = word;
            header = word == "layout" ? 1 : 0;
            Put(end, HighlightKind.Keyword);
            return;
        }

        int type = DottedEnd(Code, at);
        header = HighlightTable.BlockTypes.Contains(Code.Substring(at, type - at)) ? 1 : 0;
        Put(type, header > 0 ? HighlightKind.BlockType : null);
    }

    /// <summary>Whether the rest of the statement has an arrow: from beats.audio -> audio, not the from of a modulation.</summary>
    private bool IsConnection(int start)
    {
        for (; start < Code.Length && !IsStop(Code, start) && !(InBody && IsSetting(Code, start)); start++)
        {
            if (Code[start] == '-' && CharAt(Code, start + 1) == '>') return true;
        }

        return false;
    }

    private void FromPiece(char c)
    {
        if (IsStop(text, at)) { from = 0; EndStatement(); return; }
        if (c == '-' && CharAt(text, at + 1) == '>') { from = 4; Put(at + 2, HighlightKind.Operator); return; }
        if (c == '.') { from = 2; Put(at + 1, HighlightKind.Punctuation); return; }
        int end = c == '"' ? StringEnd(text, at) : NameEnd(text, at);
        if (end == at) { Put(at + 1, c == ';' ? HighlightKind.Punctuation : null); return; }
        HighlightKind? kind = from switch
        {
            _ when c == '"' => HighlightKind.Text,
            1 => HighlightKind.Name,
            2 => HighlightKind.Property,
            4 => HighlightKind.Port,
            5 when HighlightTable.HeaderWords.Contains(text.Substring(at, end - at)) => HighlightKind.Keyword,
            _ => null,
        };
        from = from >= 4 ? 5 : 3;
        Put(end, kind);
    }

    /// <summary>The first word of a line in a block: a parameter, a section or a voice of a grid; its value can be code.</summary>
    private void StartParameter(int start)
    {
        int end = NameEnd(text, start);
        string word = text.Substring(start, end - start);
        parameter = word;
        values = 0;
        operand = false;
        char next = CharAt(Code, SkipSpace(Code, end));
        grid = !gridOption && (state.Mode == HighlightMode.Grid || HighlightTable.GridSections.Contains(word));
        Put(end, HighlightKind.Parameter);
        if (next != '{' && IsExpression(Code, end, inline > 0 && !InBody, InBody)) isCode = true;
    }

    private void PlainWord()
    {
        int start = at, end = top == "use" ? DottedEnd(text, start) : NameEnd(text, start);
        string word = text.Substring(start, end - start);
        char next = CharAt(text, end);
        bool wasStatement = statement;
        statement = false;
        operand = true;
        if (header == 1) { header = 2; Put(end, HighlightKind.Name); return; }
        if (next == '@' && word is "stable" or "pinned" or "live")
        {
            int version = end + 1;
            while (version < text.Length && (IsDigit(text[version]) || text[version] == '.')) version++;
            Put(version, HighlightKind.Version);
            return;
        }

        if (header == 2) { Put(end, HighlightTable.HeaderWords.Contains(word) ? HighlightKind.Keyword : HighlightKind.Name); return; }
        if (state.Mode == HighlightMode.Settings)
        {
            if (next != '.') setting = 1;
            Put(end, HighlightKind.Parameter);
            return;
        }

        if (top.Length > 0) { Put(end, TopWord(word, start)); return; }
        if (state.Mode == HighlightMode.View) { Put(end, ViewWord(word)); return; }
        if (StartsOption(word, wasStatement, start, end)) { StartParameter(start); return; }
        if (grid && next == ':') { Put(end, HighlightKind.Parameter); return; }
        values++;
        if (CharAt(text, SkipSpace(text, end)) == '=') { Put(end, HighlightKind.Parameter); Assigned(); return; }
        int note = start > 0 && Has("-./", text[start - 1]) ? -1 : NoteEnd(text, start);
        if (note >= end) Put(note, HighlightKind.Constant); else Put(end, ValueKind(word));
    }

    /// <summary>The value right after name=: a bare word is text.</summary>
    private void Assigned()
    {
        at = SkipSpace(text, at);
        Put(at + 1, HighlightKind.Operator);
        int start = SkipSpace(text, at);
        if (!(IsNameStart(CharAt(text, start)) || CharAt(text, start) is '.' or '/')) { operand = false; return; }
        at = start;
        int end = at;
        while (end < text.Length && (IsWord(text[end]) || text[end] is '.' or '/' or '-')) end++;
        Put(end, HighlightKind.Text);
    }

    /// <summary>Whether a word after a value starts the next option of a line: osc 1 { wave saw  level -6 dB }, note A2 at 1:0 len 1, kick X..x level -2 dB.</summary>
    private bool StartsOption(string word, bool wasStatement, int start, int end)
    {
        if (wasStatement) return true;
        if (values == 0 || (values == 1 && parameter == "rename")) return false;   // rename level gain: two names
        if (grid || gridOption)
        {
            if (!HighlightTable.GridOptions.Contains(word)) return false;
            gridOption = true;
            return true;
        }

        if ((start > 0 && !IsSpace(text[start - 1])) || (end < text.Length && !IsSpace(text[end]))) return false;
        if (parameter == "note") noteLine = true;
        return noteLine || (inline > 0 && !InBody && HighlightTable.OptionNames.Contains(word));
    }

    private HighlightKind? TopWord(string word, int start)
    {
        bool keyword = HighlightTable.Keywords.Contains(word), value = HighlightTable.ValueWords.Contains(word);
        switch (top)
        {
            case "composition" or "project":
                return word == "ample" ? HighlightKind.AmpleWord : keyword ? HighlightKind.Keyword : null;
            case "features":
                return value || (keyword && !HighlightTable.ModuleWords.Contains(word)) ? HighlightKind.Keyword : HighlightKind.Parameter;
            case "lint":
                return keyword ? HighlightKind.Keyword : HighlightKind.Parameter;
            case "use":
                return text.Substring(0, start).Trim() == "use" ? HighlightKind.BlockType : HighlightTable.HeaderWords.Contains(word) ? HighlightKind.Keyword : HighlightKind.Name;
            default:
                return value ? HighlightKind.Keyword : null;
        }
    }

    private static HighlightKind ViewWord(string word) =>
        HighlightTable.ViewWords.Contains(word) || word is "at" or "for" ? HighlightKind.Keyword : HighlightKind.Name;

    private static HighlightKind? ValueKind(string word) =>
        HighlightTable.LiteralWords.Contains(word) ? HighlightKind.Literal
        : HighlightTable.ValueWords.Contains(word) ? HighlightKind.Keyword
        : HighlightTable.Scales.Contains(word) ? HighlightKind.Constant : null;
}
