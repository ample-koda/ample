using System.Globalization;
using System.Text;

namespace Ample.Language;

/// <summary>
/// The expanded drum pattern of a <c>drums</c> block (ample 2): <c>pattern { ... }</c> with one voice per line, the steps in groups and the options as words.
/// It reads into the compact pattern text (<c>kick:x...x...@l-2</c>), so both forms build the same. JavaScript twin: <c>web/lib/drum-pattern-block.mjs</c>;
/// the shared table <c>spec-tests/drum-pattern-block/cases.json</c> runs both.
/// <code>
/// pattern {
///   #      1    2    3    4
///   kick   x... .... x... ....  level -2 dB
///   snare  ....|x...|....|x...
///   clap   .... x... ; rim ..x. ....  pan 20
/// }
/// </code>
/// A line is a voice, its step groups (spaces or one <c>|</c> between them, no meaning) and its options; <c>;</c> starts another voice on the line.
/// </summary>
public static class DrumPatternBlock
{
    /// <summary>The code of two or more <c>|</c> in a row.</summary>
    public const string DoubleBar = "AMP1145";

    /// <summary>The code of a line of an expanded pattern that cannot be read.</summary>
    public const string Unreadable = "AMP1146";

    /// <summary>The code of an expanded pattern in a song before ample 2.</summary>
    public const string NeedsAmple2 = "AMP1148";

    /// <summary>The first version that reads the expanded pattern.</summary>
    public const int Since = 2;

    /// <summary>The options of a voice: the word of the expanded form, the letter of the compact form, the unit (null: none) and an example.</summary>
    public static readonly IReadOnlyList<(string Word, char Letter, string? Unit, string Example)> Options =
    [
        ("level", 'l', "dB", "level -6 dB"),
        ("pan", 'p', null, "pan -10"),
        ("swing", 's', "%", "swing 30%"),
        ("tune", 't', "st", "tune -2 st"),
        ("muted", 'm', null, "muted"),
    ];

    private const string StepChars = "xXo0123456789.fr<>?_%+-";

    private static string OptionList => string.Join(", ", Options.Select(o => o.Word));

    /// <summary>A problem of a line of the expanded pattern.</summary>
    /// <param name="Line">The index of the line in the lines given to <see cref="Read"/>.</param>
    /// <param name="Start">The first character (index into the line).</param>
    /// <param name="End">The character after the last one.</param>
    /// <param name="Code">The diagnostic code.</param>
    /// <param name="Message">The message.</param>
    /// <param name="Fix">The text that replaces Start..End as the quick fix, or null.</param>
    public sealed record Problem(int Line, int Start, int End, string Code, string Message, string? Fix = null);

    /// <summary>Whether a line opens an expanded pattern (<c>pattern {</c>, a comment after it allowed).</summary>
    /// <param name="line">The line.</param>
    /// <returns>True when it does.</returns>
    public static bool IsOpener(string? line) => Comments.WithoutTrailing((line ?? string.Empty).Trim()) == "pattern {";

    /// <summary>The most steps a bar can have (the <c>steps</c> of drums and drum-voice are 1 to 64; the renderer cuts a larger value).</summary>
    public const int MaxStepsPerBar = 64;

    /// <summary>The steps of a bar of a drums block: its <c>steps</c> (at most <see cref="MaxStepsPerBar"/>), else four per beat.</summary>
    /// <param name="block">The block.</param>
    /// <param name="beatsPerBar">The beats of a bar.</param>
    /// <returns>The steps.</returns>
    public static int StepsPerBar(BlockNode block, double beatsPerBar)
    {
        ArgumentNullException.ThrowIfNull(block);
        string own = block.Parameters.FirstOrDefault(p => p.Name == "steps")?.Value.Trim().Trim('"') ?? string.Empty;
        return int.TryParse(own, NumberStyles.None, CultureInfo.InvariantCulture, out int n) && n >= 1 ? Math.Min(n, MaxStepsPerBar) : Math.Max(1, (int)Math.Round(4 * beatsPerBar));
    }

    /// <summary>Reads the lines between <c>pattern {</c> and <c>}</c> into the compact pattern text. A voice with a problem is left out of the text.</summary>
    /// <param name="lines">The lines of the body, as written.</param>
    /// <param name="problems">What cannot be read.</param>
    /// <returns>The compact text: the voices in their order, one space between them.</returns>
    public static string Read(IReadOnlyList<string> lines, out List<Problem> problems)
    {
        ArgumentNullException.ThrowIfNull(lines);
        problems = [];
        List<string> lanes = [];
        for (int n = 0; n < lines.Count; n++)
        {
            string text = Comments.WithoutTrailing(lines[n] ?? string.Empty);
            int start = 0;
            for (int k = 0; k <= text.Length; k++)
            {
                if (k < text.Length && text[k] != ';') continue;
                if (Voice(text, start, k, n, problems) is { } lane) lanes.Add(lane);
                start = k + 1;
            }
        }

        return string.Join(' ', lanes);
    }

    /// <summary>The compact text of the lines when they read without a problem (collapse), else null.</summary>
    /// <param name="lines">The lines of the body.</param>
    /// <returns>The compact text or null.</returns>
    public static string? Collapse(IReadOnlyList<string> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        if (lines.Any(HasComment)) return null;   // one line has no place for a comment: refuse instead of dropping it
        string compact = Read(lines, out List<Problem> problems);
        return problems.Count == 0 && compact.Length > 0 ? compact : null;
    }

    /// <summary>Whether a line carries a comment that must be kept: any comment except the beat ruler (<c># 1 2 3 4</c>) that Expand writes again.</summary>
    /// <param name="line">The line.</param>
    /// <returns>True when it has a comment.</returns>
    public static bool HasComment(string line)
    {
        string text = line ?? string.Empty;
        if (Comments.WithoutTrailing(text) == text) return false;
        string t = text.Trim();
        return !(t.StartsWith('#') && t[1..].All(c => char.IsAsciiDigit(c) || c == ' '));
    }

    /// <summary>The compact text of a whole expanded pattern, opener and closing brace included; null when it cannot be read or any of its lines has a comment.</summary>
    /// <param name="block">The lines from the opener to the closing brace.</param>
    /// <returns>The compact text or null.</returns>
    public static string? CollapseBlock(IReadOnlyList<string> block)
    {
        ArgumentNullException.ThrowIfNull(block);
        return block.Count < 2 || block.Any(HasComment) ? null : Collapse([.. block.Skip(1).SkipLast(1)]);
    }

    // one voice: the text from..to of a line; null when it is empty or cannot be read
    private static string? Voice(string text, int from, int to, int line, List<Problem> problems)
    {
        List<(string Text, int Start, int End)> t = Tokens(text, from, to);
        if (t.Count == 0) return null;
        (string voice, int vs, int ve) = t[0];
        if (!VoiceName(voice))
        {
            problems.Add(new(line, vs, ve, Unreadable, $"\"{voice}\" is not a voice: a line of a pattern starts with the voice, like kick x... ...."));
            return null;
        }

        StringBuilder steps = new();
        bool ok = true;
        int groups = 0, k = 1;
        while (k < t.Count && !IsOption(t[k].Text))
        {
            if (t[k].Text == "|")
            {
                int run = k;
                while (run + 1 < t.Count && t[run + 1].Text == "|") run++;
                bool between = groups > 0 && run + 1 < t.Count && !IsOption(t[run + 1].Text);
                if (run > k)
                {
                    problems.Add(new(line, t[k].Start, t[run].End, DoubleBar, "Two | in a row: one | stands between two beats.", "|"));
                }
                else if (!between)
                {
                    problems.Add(new(line, t[k].Start, t[k].End, Unreadable, "A | stands between two step groups."));
                    ok = false;
                }

                k = run + 1;
                continue;
            }

            if (!StepGroup(t[k].Text))
            {
                problems.Add(new(line, t[k].Start, t[k].End, Unreadable, $"\"{t[k].Text}\" is not a step group or an option ({OptionList})."));
                ok = false;
            }
            else
            {
                steps.Append(t[k].Text);
                groups++;
            }

            k++;
        }

        if (groups == 0 && ok)
        {
            problems.Add(new(line, vs, ve, Unreadable, $"The voice {voice} has no steps."));
            ok = false;
        }

        List<string> options = [];
        HashSet<string> seen = new(StringComparer.Ordinal);
        while (k < t.Count)
        {
            (string word, int ws, int we) = t[k++];
            (string Word, char Letter, string? Unit, string Example) option = Options.FirstOrDefault(o => o.Word == word);
            if (option.Word is null)
            {
                problems.Add(new(line, ws, we, Unreadable, $"\"{word}\" is not an option of a voice ({OptionList}); the options come after the steps."));
                ok = false;
                continue;
            }

            if (!seen.Add(word))
            {
                problems.Add(new(line, ws, we, Unreadable, $"{word} is given twice."));
                ok = false;
            }

            if (option.Letter == 'm')
            {
                options.Add("m");
                continue;
            }

            if (k >= t.Count || IsOption(t[k].Text) || t[k].Text == "|")
            {
                problems.Add(new(line, ws, we, Unreadable, $"{word} needs a value, like {option.Example}."));
                ok = false;
                continue;
            }

            (string value, int xs, int xe) = t[k++];
            string number = value;
            if (option.Unit is { } unit && value.Length > unit.Length && value.EndsWith(unit, StringComparison.Ordinal)) number = value[..^unit.Length];
            else if (option.Unit is { } own && k < t.Count && t[k].Text == own) xe = t[k++].End;
            if (!IsNumber(number))
            {
                problems.Add(new(line, xs, xe, Unreadable, $"\"{value}\" is not a value of {word}, like {option.Example}."));
                ok = false;
                continue;
            }

            options.Add(option.Letter + number);
        }

        return ok ? voice + ":" + steps + (options.Count > 0 ? "@" + string.Join(',', options) : string.Empty) : null;
    }

    private static List<(string Text, int Start, int End)> Tokens(string text, int from, int to)
    {
        List<(string, int, int)> list = [];
        int k = from;
        while (k < to)
        {
            char c = text[k];
            if (char.IsWhiteSpace(c))
            {
                k++;
                continue;
            }

            int s = k;
            if (c == '|') k++;
            else while (k < to && !char.IsWhiteSpace(text[k]) && text[k] != '|') k++;
            list.Add((text[s..k], s, k));
        }

        return list;
    }

    private static bool IsOption(string word) => Options.Any(o => o.Word == word);

    private static bool StepGroup(string word) => word.Length > 0 && word.All(c => StepChars.Contains(c, StringComparison.Ordinal));

    private static bool VoiceName(string word) =>
        word.Length > 0 && char.IsAsciiLetter(word[0]) && word.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-') && !IsOption(word);

    private static bool IsNumber(string s)
    {
        int i = s.Length > 0 && s[0] is '+' or '-' ? 1 : 0, digits = 0;
        while (i < s.Length && char.IsAsciiDigit(s[i])) { i++; digits++; }
        if (digits == 0) return false;
        if (i == s.Length) return true;
        if (s[i] != '.' || i + 1 == s.Length) return false;
        for (i++; i < s.Length; i++) if (!char.IsAsciiDigit(s[i])) return false;
        return true;
    }

    // a lane of the compact text: voice, the step texts and the options as words; null when the expanded form cannot carry it as written
    private static (string Voice, List<string> Steps, List<string> Options, List<bool> Hits)? Lane(string lane)
    {
        int colon = lane.IndexOf(':', StringComparison.Ordinal);
        if (colon <= 0 || !VoiceName(lane[..colon])) return null;
        string rest = lane[(colon + 1)..];
        int at = rest.IndexOf('@', StringComparison.Ordinal);
        string grid = at < 0 ? rest : rest[..at];
        if (!StepGroup(grid)) return null;
        IReadOnlyList<DrumStep> parsed = DrumGrid.ParseLenient(grid);
        List<string> steps = [.. parsed.Select(s => s.Text)];
        if (string.Concat(steps) != grid) return null;
        List<string> words = [];
        HashSet<char> seen = [];
        foreach (string option in at < 0 ? [] : rest[(at + 1)..].Split(','))
        {
            (string Word, char Letter, string? Unit, string Example) o = Options.FirstOrDefault(x => option.Length > 0 && x.Letter == option[0]);
            if (o.Word is null || !seen.Add(o.Letter)) return null;
            if (o.Letter == 'm')
            {
                if (option.Length != 1) return null;
                words.Add(o.Word);
                continue;
            }

            string number = option[1..];
            if (!IsNumber(number)) return null;
            words.Add(o.Word + " " + number + (o.Unit is null ? string.Empty : o.Unit == "%" ? "%" : " " + o.Unit));
        }

        return (lane[..colon], steps, words, [.. parsed.Select(s => !s.IsRest)]);
    }

    private static List<string>? Lanes(string compact)
    {
        string text = (compact ?? string.Empty).Trim().Trim('"');
        List<string> lanes = [.. text.Split([' ', '|', ';'], StringSplitOptions.RemoveEmptyEntries)];
        return lanes.Count == 0 ? null : lanes;
    }

    /// <summary>
    /// The expanded form of a compact pattern text: <c>pattern {</c>, a header with the beats, one voice per line with a group of steps per beat, the options as words, and
    /// <c>}</c>. Null when the text is not voices (a named pattern such as beat-A) or holds something the expanded form cannot write as it is.
    /// </summary>
    /// <param name="compact">The compact pattern text.</param>
    /// <param name="stepsPerBar">The steps of a bar.</param>
    /// <param name="beatsPerBar">The beats of a bar.</param>
    /// <param name="indent">The indent of the <c>pattern</c> line.</param>
    /// <returns>The lines, or null.</returns>
    public static IReadOnlyList<string>? Expand(string compact, int stepsPerBar, double beatsPerBar, string indent = "  ")
    {
        List<string>? texts = Lanes(compact);
        if (texts is null) return null;
        List<(string Voice, List<string> Steps, List<string> Options, List<bool> Hits)> lanes = [];
        foreach (string text in texts)
        {
            if (Lane(text) is not { } lane || lane.Steps.Count == 0) return null;
            lanes.Add(lane);
        }

        double perBeat = stepsPerBar / beatsPerBar;
        bool beats = perBeat >= 1 && perBeat == Math.Floor(perBeat);
        int size = beats ? (int)perBeat : Math.Max(1, stepsPerBar);
        List<List<string>> grouped = [.. lanes.Select(l => l.Steps.Chunk(size).Select(c => string.Concat(c)).ToList())];
        int columns = grouped.Max(g => g.Count);
        int[] width = [.. Enumerable.Range(0, columns).Select(j => grouped.Where(g => g.Count > j).Max(g => g[j].Length))];
        int nameWidth = lanes.Max(l => l.Voice.Length) + 2;
        string inner = indent + "  ";
        List<string> lines = [indent + "pattern {"];
        if (beats && Header(width, nameWidth, Math.Max(1, stepsPerBar / size)) is { } header) lines.Add(inner + header);
        for (int v = 0; v < lanes.Count; v++)
        {
            StringBuilder sb = new(inner + lanes[v].Voice.PadRight(nameWidth));
            List<string> g = grouped[v];
            for (int j = 0; j < g.Count; j++) sb.Append(j < g.Count - 1 ? g[j].PadRight(width[j]) + " " : g[j]);
            foreach (string option in lanes[v].Options) sb.Append("  ").Append(option);
            lines.Add(sb.ToString());
        }

        lines.Add(indent + "}");
        return lines;
    }

    // the comment over the groups: the number of each beat over its first step; null when the numbers do not fit
    private static string? Header(int[] width, int nameWidth, int beatsInBar)
    {
        StringBuilder sb = new("#");
        int column = nameWidth;
        for (int j = 0; j < width.Length; j++)
        {
            if (sb.Length >= column) return null;
            sb.Append(' ', column - sb.Length).Append(((j % beatsInBar) + 1).ToString(CultureInfo.InvariantCulture));
            column += width[j] + 1;
        }

        return sb.ToString();
    }

    /// <summary>Whether a step group of the lines is followed by a <c>|</c> (the beats are split by bars).</summary>
    /// <param name="lines">The lines of the body.</param>
    /// <returns>True when a <c>|</c> stands between two groups.</returns>
    public static bool UsesBars(IReadOnlyList<string> lines) => Gaps(lines).Any(g => lines[g.Line].AsSpan(g.Start, g.End - g.Start).Contains('|'));

    /// <summary>
    /// Rewrites what stands between two step groups: a <c>|</c> (<paramref name="bars"/>) or spaces. The line keeps its length, so the header stays over its beats:
    /// spaces become spaces and one <c>|</c> at the end, a <c>|</c> becomes a space.
    /// </summary>
    /// <param name="lines">The lines of the body.</param>
    /// <param name="bars">True for <c>|</c>, false for spaces.</param>
    /// <returns>The lines.</returns>
    public static IReadOnlyList<string> WithSeparator(IReadOnlyList<string> lines, bool bars)
    {
        ArgumentNullException.ThrowIfNull(lines);
        string[] result = [.. lines];
        foreach ((int line, int start, int end) in Gaps(lines).Reverse())
        {
            string gap = result[line][start..end];
            string made = bars ? (gap.Contains('|', StringComparison.Ordinal) ? gap : gap[..^1] + "|") : gap.Replace('|', ' ');
            result[line] = result[line][..start] + made + result[line][end..];
        }

        return result;
    }

    // the text between two step groups of a voice, in every line (in order)
    private static IEnumerable<(int Line, int Start, int End)> Gaps(IReadOnlyList<string> lines)
    {
        for (int n = 0; n < lines.Count; n++)
        {
            string text = Comments.WithoutTrailing(lines[n] ?? string.Empty);
            int from = 0;
            for (int k = 0; k <= text.Length; k++)
            {
                if (k < text.Length && text[k] != ';') continue;
                List<(string Text, int Start, int End)> t = Tokens(text, from, k);
                from = k + 1;
                int last = -1;
                for (int q = 1; q < t.Count && !IsOption(t[q].Text); q++)
                {
                    if (t[q].Text == "|") continue;
                    if (last >= 0) yield return (n, t[last].End, t[q].Start);
                    last = q;
                }
            }
        }
    }

    /// <summary>The text of the hint after a voice of the compact form: <c>beats 1, 3 · level -2</c> or <c>8 hits · pan 20</c>. Null when it is not a voice.</summary>
    /// <param name="lane">The voice as written (<c>kick:x.......x.......@l-2</c>).</param>
    /// <param name="stepsPerBar">The steps of a bar.</param>
    /// <param name="beatsPerBar">The beats of a bar.</param>
    /// <returns>The text or null.</returns>
    public static string? Hint(string lane, int stepsPerBar, double beatsPerBar)
    {
        if (Lane(lane ?? string.Empty) is not { } l) return null;
        List<int> hits = [.. Enumerable.Range(0, l.Steps.Count).Where(i => l.Hits[i])];
        double perBeat = stepsPerBar / beatsPerBar;
        bool onBeats = hits.Count > 0 && l.Steps.Count == stepsPerBar && perBeat >= 1 && perBeat == Math.Floor(perBeat) && hits.All(i => i % (int)perBeat == 0);
        string what = hits.Count == 0
            ? "no hits"
            : onBeats
                ? (hits.Count == 1 ? "beat " : "beats ") + string.Join(", ", hits.Select(i => ((i / (int)perBeat) + 1).ToString(CultureInfo.InvariantCulture)))
                : hits.Count == 1 ? "1 hit" : hits.Count.ToString(CultureInfo.InvariantCulture) + " hits";
        IEnumerable<string> options = l.Options.Select(o => o.Replace(" dB", string.Empty, StringComparison.Ordinal).Replace(" st", string.Empty, StringComparison.Ordinal));
        return string.Join(" · ", options.Prepend(what));
    }

    /// <summary>The text of a folded pattern: <c>pattern 4 voices · 13 hits · 1 bar</c>. Null when the text is not voices.</summary>
    /// <param name="compact">The compact pattern text.</param>
    /// <param name="stepsPerBar">The steps of a bar.</param>
    /// <returns>The text or null.</returns>
    public static string? Summary(string compact, int stepsPerBar)
    {
        List<string>? texts = Lanes(compact);
        if (texts is null) return null;
        int voices = 0, hits = 0, longest = 0;
        foreach (string text in texts)
        {
            if (Lane(text) is not { } l) return null;
            voices++;
            hits += l.Hits.Count(h => h);
            longest = Math.Max(longest, l.Steps.Count);
        }

        int bars = Math.Max(1, (longest + Math.Max(1, stepsPerBar) - 1) / Math.Max(1, stepsPerBar));
        string Count(int n, string one) => n.ToString(CultureInfo.InvariantCulture) + " " + one + (n == 1 ? string.Empty : "s");
        return $"pattern {Count(voices, "voice")} · {Count(hits, "hit")} · {Count(bars, "bar")}";
    }
}
