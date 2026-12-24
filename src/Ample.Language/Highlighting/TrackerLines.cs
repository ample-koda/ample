#nullable enable
using System.Text.RegularExpressions;

#pragma warning disable CA1845, CA1846, CA1865, CA1866, IDE0057, SYSLIB1045 // .NET Framework has no ranges, spans, char overloads or generated regexes

namespace Ample.Language.Highlighting;

/// <summary>
/// The colours of a module text, line by line: a <c>source { }</c> of a tracker block, or a whole .ampletracker file. The twin of
/// web/codemirror/tracker-lines.mjs. Visual Studio compiles this file for .NET Framework and cannot use the tracker itself, so the words stand here;
/// TrackerLinesTests in tests/Ample.Language.Tests compares every word with what the tracker says.
/// </summary>
internal static class TrackerLines
{
    private const string StatementWords = "artist channel chunk flags format highlight history instrument macros made-with message midi-map mix mix-levels origin pattern "
        + "pitch-law pitch-wheel plugin profile ramp raw-periods resampling rows-per-beat rows-per-measure sample sample-gain separation "
        + "sequence speed swing synth-gain tempo tempo-mode title tracker tuning volume";

    private const string OptionWords = "absent adpcm alternative amiga amiga-limits artist at auto-suspend bank bend big-endian bits bypass bytes carry center channel "
        + "channel-volume chunk classic color compatible compatible-ft2 compatible-gxx container continue cubic cues custom cut cutoff data "
        + "dca dct default delta depth dialect dry dry-wet edited empty end expand extended-filter external fade fadeout fast-volume-slides "
        + "file file-name filter filter-envelope fine finetune first first-whole flags format ft2 ft2-amiga ft2-linear gain general geometric "
        + "global group group-geometric header hertz high-pass highlight history id ignore instrument instruments it it-amiga it-linear it214 "
        + "it215 library linear linear-slides lock-tempo loop low-pass macros made-with map master message midi midi-map missing mix "
        + "mix-levels mod modern mptm muted name nearest nna no-amiga-limits no-compatible-gxx no-extended-filter no-fast-volume-slides "
        + "no-instruments no-linear-slides no-old-effects no-silent-notes no-stereo no-vblank none note note-off note-on note-volume off "
        + "old-effects on opl order orders origin original pan pan-envelope pattern ping-pong pitch-envelope pitch-law pitch-pan pitch-wheel "
        + "plugin plugin-volume profile program ramp ramp-down ramp-up random rate ratio raw raw-periods rc1 rc2 rc3 release resampling "
        + "reserved resonance restart routing rows rows-per-beat rows-per-measure s3m s3m-type sample sample-gain saved-with separation "
        + "sequence sfx sha256 silent-notes sinc8 sinc8-low-pass sine song speed square st3 standard start stereo stop stored surround "
        + "sustain sweep swing synth-gain tempo tempo-mode tick title to tracker transpose tuning type unsigned values vblank velocity "
        + "vibrato volume volume-envelope vorbis wave wet xm xm-type zxx";

    private static readonly HashSet<string> Statements = new(StatementWords.Split(' '), StringComparer.Ordinal);
    private static readonly HashSet<string> Options = new(OptionWords.Split(' '), StringComparer.Ordinal);

    // statements that end one in front of them that was never closed, when they stand at the margin
    private static readonly HashSet<string> Enders = new(
        "pattern instrument sequence sample channel message macros chunk history tracker".Split(' '), StringComparer.Ordinal);

    // a note stands out as a type does, an effect as an operator; the kinds are those of a song, so a module has no colours of its own
    private const HighlightKind NoteKind = HighlightKind.Type, InstrumentKind = HighlightKind.Name, VolumeKind = HighlightKind.Port, EffectKind = HighlightKind.Operator;
    private static readonly HighlightKind[] Columns = { HighlightKind.Number, NoteKind, InstrumentKind, VolumeKind, EffectKind };
    private static readonly Regex Color = new(@"\G#[0-9A-Fa-f]{6}(?=\s|\z)", RegexOptions.Compiled);
    private static readonly Regex HexPair = new(@"\G[0-9A-Fa-f]{2}(?=[\s|]|\z)", RegexOptions.Compiled);
    private static readonly Regex Hex = new(@"\A[0-9A-Fa-f]+\z", RegexOptions.Compiled);
    private static readonly Regex Note = new(@"\A(?:[A-Ga-g][-#][0-9]|===|\^\^\^|~~~|\.\.\.|PCs?)\z", RegexOptions.Compiled);
    private static readonly Regex Number = new(@"\A[+-]?[0-9]", RegexOptions.Compiled);
    private static readonly Regex Name = new(@"\G[A-Za-z0-9-]*", RegexOptions.Compiled);
    private static readonly Regex FirstLine = new(@"\A\uFEFF?\s*tracker\s+[0-9]+\s*(?:#[^\n]*)?\z", RegexOptions.Compiled);

    /// <summary>Takes a line when it belongs to a module: a whole file that starts with <c>tracker 1</c>, or the lines behind <c>source {</c> in a tracker block.</summary>
    /// <param name="line">The line without its line break.</param>
    /// <param name="state">What the line starts in; changed to what the next one starts in.</param>
    /// <param name="pieces">Gets the coloured pieces.</param>
    /// <returns>False for a line of the song.</returns>
    internal static bool Take(string line, ref TrackerState state, List<HighlightPiece> pieces)
    {
        string text = line.Trim();
        if (text.Length == 0) return state.File || state.Source > 0;
        int own = line.Length - line.TrimStart().Length;
        if (state.Source > 0)
        {
            int indent = state.Source - 1;
            if (own > indent || (own == indent && text != "}"))
            {
                Read(line, indent + 2, ref state, pieces);
                return true;
            }

            (state.Source, state.Depth, state.Section, state.Data) = (0, 0, null, false);
        }

        if (!state.Started && text[0] != '#')
        {
            state.Started = true;
            state.File = FirstLine.IsMatch(line);
        }

        if (state.File)
        {
            Read(line, 0, ref state, pieces);
            return true;
        }

        if (state.Block == 0)
        {
            if (text.StartsWith("tracker ", StringComparison.Ordinal) && text.EndsWith("{", StringComparison.Ordinal)) state.Block = own + 1;
        }
        else if (text == "}" && own < state.Block)
        {
            state.Block = 0;
        }
        else if (text == "source {")
        {
            state.Source = own + 1;
        }

        return false;
    }

    // reads a line of a module; margin is how far the text of the module stands from the left: 0 in a file
    private static void Read(string line, int margin, ref TrackerState state, List<HighlightPiece> pieces)
    {
        void Add(int from, int to, HighlightKind? kind)
        {
            if (to > from && kind is { } known) pieces.Add(new HighlightPiece(from, to - from, known));
        }

        int depth = state.Depth;
        string section = state.Section ?? string.Empty;
        bool data = state.Data;
        Words();
        (state.Depth, state.Section, state.Data) = (depth, section, data);

        void Words()
        {
            int p = SkipSpace(line, 0);
            if (p == line.Length) return;
            string name = Name.Match(line, p).Value;
            if (depth > 0 && p <= margin && Enders.Contains(name)) (depth, data) = (0, false);
            if (depth > 0 && line[p] == '|')
            {
                Add(p, line.Length, HighlightKind.Text);
                return;
            }

            bool first = depth == 0 && line[p] != '#';
            if (first) (section, data) = (name, false);
            string before = string.Empty;
            while (p < line.Length)
            {
                if (depth > 0 && section == "pattern")
                {
                    ReadRow(line, p, ref depth, Add);
                    return;
                }

                int start = p;
                char c = line[p];
                if (c == '#' && !Color.IsMatch(line, p))
                {
                    Add(p, line.Length, HighlightKind.Comment);
                    return;
                }

                if (c == '"')
                {
                    p = QuoteEnd(line, p);
                    Add(start, p, HighlightKind.Text);
                    before = string.Empty;
                }
                else if (c is '{' or '}' or '|' or '=')
                {
                    p++;
                    Add(start, p, HighlightKind.Punctuation);
                    if (c == '{')
                    {
                        depth++;
                        data = section is "chunk" or "midi-map" || (section == "plugin" && before == "data");
                    }

                    if (c == '}') (depth, data) = (Math.Max(0, depth - 1), false);
                    before = c.ToString();
                }
                else
                {
                    while (p < line.Length && !IsSpace(line[p]) && "{}|=\"".IndexOf(line[p]) < 0) p++;
                    string word = line.Substring(start, p - start);
                    HighlightKind? kind = data ? HighlightKind.Text : before == "=" && word.Length == 64 ? HighlightKind.Number : KindOf(section, word);
                    Add(start, p, !first ? kind : Statements.Contains(word) ? HighlightKind.Keyword : null);
                    before = word;
                }

                first = false;
                p = SkipSpace(line, p);
            }
        }
    }

    // the rest of a line inside a pattern: a row number, then cells of a channel, a note, an instrument, a volume and an effect between bars
    private static void ReadRow(string line, int p, ref int depth, Action<int, int, HighlightKind?> add)
    {
        int column = -1;
        while (p < line.Length)
        {
            int start = p;
            char c = line[p];
            if (c == '}')
            {
                p++;
                add(start, p, HighlightKind.Punctuation);
                column = -1;
                if (--depth <= 0)
                {
                    depth = 0;
                    break;
                }
            }
            else if (c == '|')
            {
                p++;
                add(start, p, HighlightKind.Punctuation);
                column = 0;
            }
            else if (c == '#' && !(column == 4 && HexPair.IsMatch(line, p + 1)))
            {
                add(p, line.Length, HighlightKind.Comment);
                return;
            }
            else
            {
                while (p < line.Length && !IsSpace(line[p]) && line[p] != '|' && line[p] != '}') p++;
                bool star = p - start == 1 && line[start] == '*';
                add(start, p, column < 0 ? HighlightKind.Number : star ? HighlightKind.Punctuation : column < Columns.Length ? Columns[column] : null);
                column++;
            }

            p = SkipSpace(line, p);
        }

        int rest = depth == 0 ? line.IndexOf('#', p) : -1;
        if (rest >= 0) add(rest, line.Length, HighlightKind.Comment);
    }

    private static HighlightKind? KindOf(string place, string word)
    {
        if (place == "profile") return IsLetter(word[word[0] is '+' or '-' && word.Length > 1 ? 1 : 0]) ? HighlightKind.Parameter : HighlightKind.Number;
        if (Options.Contains(word)) return HighlightKind.Parameter;
        if (word[0] == '#') return HighlightKind.Number;
        int dots = word.IndexOf("..", StringComparison.Ordinal);
        if (Note.IsMatch(dots > 0 ? word.Substring(0, dots) : word)) return NoteKind;
        if (Number.IsMatch(word) || word == "+" || word == "-") return HighlightKind.Number;
        return place is "sample" or "plugin" or "macros" or "origin" && Hex.IsMatch(word) ? HighlightKind.Number : null;
    }

    private static bool IsLetter(char c) => c is (>= 'a' and <= 'z') or (>= 'A' and <= 'Z');

    private static bool IsSpace(char c) => c is ' ' or '\t' or '\r' or '\uFEFF';

    private static int SkipSpace(string line, int p)
    {
        while (p < line.Length && IsSpace(line[p])) p++;
        return p;
    }

    private static int QuoteEnd(string line, int start)
    {
        for (int i = start + 1; i < line.Length; i++)
        {
            if (line[i] == '\\') i++;
            else if (line[i] == '"') return i + 1;
        }

        return line.Length;
    }
}

/// <summary>What a line starts in when a song holds the text of a module, or a file is one. Part of <see cref="HighlightState"/>.</summary>
public record struct TrackerState
{
    /// <summary>Gets or sets a value indicating whether a line that says something was read: only the first one can make the whole file a module.</summary>
    public bool Started { get; set; }

    /// <summary>Gets or sets a value indicating whether the whole file is a module.</summary>
    public bool File { get; set; }

    /// <summary>Gets or sets the indent of the open tracker block and one more; 0 outside one.</summary>
    public int Block { get; set; }

    /// <summary>Gets or sets the indent of the open <c>source {</c> and one more; 0 outside one.</summary>
    public int Source { get; set; }

    /// <summary>Gets or sets the open braces of the module.</summary>
    public int Depth { get; set; }

    /// <summary>Gets or sets the statement of the module the line stands in.</summary>
    public string? Section { get; set; }

    /// <summary>Gets or sets a value indicating whether the lines are data of a chunk or a plugin.</summary>
    public bool Data { get; set; }
}
