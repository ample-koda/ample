using System.Globalization;
using System.Text.RegularExpressions;

namespace Ample.Serendipity.Playback;

/// <summary>A mark in the source while Live Preview plays: the lines of the block listened to (Target), or the token that sounds now (Now).</summary>
/// <param name="From">The first offset.</param>
/// <param name="To">The offset after the mark.</param>
/// <param name="Now">True for what sounds now, false for the block listened to.</param>
public sealed record ListenMark(int From, int To, bool Now);

/// <summary>
/// Which text lights up while Live Preview plays (J1.1): a twin of the core of the web's <c>web/lib/listen-highlight.mjs</c> (blockSpan, notesLines,
/// soundingTokens, chordMarks, melodyMarks; spec-tests/twins/listen.json holds both to the same answers). Only what can be tied to the audio is marked: the literal note tokens of a clip,
/// the chord of the bar and the melody note. Drums, curves, speech words and notes made by a chain are not marked here (they are on the web).
/// </summary>
public static partial class ListenHighlight
{
    private static readonly Regex Dynamics = DynamicsPattern();

    /// <summary>The block named <paramref name="name"/>: offsets of its first line, after its closing brace and of its opening brace, and its type; null when not found.</summary>
    public static (int From, int To, int Open, string Type)? BlockSpan(string text, string name)
    {
        ArgumentNullException.ThrowIfNull(text);
        foreach (Match m in SafeRegex.Matches(Declaration(), text))
        {
            string found = m.Groups[1].Value;
            if (found.StartsWith('"'))
            {
                try
                {
                    found = System.Text.Json.JsonSerializer.Deserialize<string>(found) ?? found;
                }
                catch (System.Text.Json.JsonException)
                {
                    continue;
                }
            }

            if (found != name) continue;
            int open = m.Index + m.Value.LastIndexOf('{');
            int depth = 0;
            bool inString = false, inComment = false;
            for (int i = open; i < text.Length; i++)
            {
                char c = text[i];
                if (inComment)
                {
                    if (c == '\n') inComment = false;
                    continue;
                }

                if (Ample.Language.Quotes.Escape(text, ref i, inString)) continue;
                if (inString)
                {
                    if (c == '"') inString = false;
                    continue;
                }

                // quotes-ok: the rule is asked a few lines above, where the text is walked
                if (c == '"') inString = true;
                else if (c == '#') inComment = true;
                else if (c == '{') depth++;
                else if (c == '}' && --depth == 0)
                {
                    string type = m.Value.Trim().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)[0];
                    return (m.Index + (m.Value.Length - m.Value.TrimStart().Length), i + 1, open, type);
                }
            }

            return null;
        }

        return null;
    }

    /// <summary>The <c>notes</c> lines of a block: offsets and whether the line is literal notes (not a pipeline, a call or a component expression).</summary>
    public static IReadOnlyList<(int From, int To, bool Literal)> NotesLines(string text, (int From, int To, int Open, string Type) span)
    {
        ArgumentNullException.ThrowIfNull(text);
        List<(int, int, bool)> found = [];
        int offset = span.Open + 1;
        foreach (string line in text[(span.Open + 1)..(span.To - 1)].Split('\n'))
        {
            Match m = SafeRegex.Match(NotesLine(), line);
            if (m.Success)
            {
                string value = m.Groups[2].Value.Trim();
                bool literal = SafeRegex.IsMatch(LiteralValue(), value) && SafeRegex.IsMatch(HasNote(), value) && !value.Contains("|>", StringComparison.Ordinal) && !value.Contains('(');
                found.Add((offset + m.Groups[1].Length, offset + line.Length, literal));
            }

            offset += line.Length + 1;
        }

        return found;
    }

    /// <summary>The note tokens of a literal notes line that sound at a song bar (fractional, 1-based).</summary>
    public static IReadOnlyList<ListenMark> SoundingTokens(string text, (int From, int To) line, double songBar, int clipFirstBar = 1, double quartersPerBar = 4)
    {
        ArgumentNullException.ThrowIfNull(text);
        List<ListenMark> found = [];
        string segment = text[line.From..line.To];
        double clipBar = songBar - (clipFirstBar - 1);
        foreach (Match m in SafeRegex.Matches(Note(), segment))
        {
            double bar = Number(m.Groups[2].Value), beat = Number(m.Groups[3].Value), length = Number(m.Groups[4].Value);
            double start = bar + (beat / quartersPerBar), end = start + (length / quartersPerBar);
            if (clipBar >= start && clipBar < end)
            {
                int from = line.From + m.Index + m.Groups[1].Length;
                found.Add(new ListenMark(from, from + m.Length - m.Groups[1].Length, true));
            }
        }

        return found;
    }

    /// <summary>The chord of the bar (one per bar of the request, repeating; a dot shares the bar evenly).</summary>
    public static IReadOnlyList<ListenMark> ChordMarks(string text, (int From, int To, int Open, string Type) span, double bar, double quartersPerBar = 4)
    {
        List<(string Word, int From, int To)>? line = BodyLines(text, span).Select(l => Words(l, "chords")).FirstOrDefault(w => w is not null);
        if (line is null || line.Count == 0 || bar < 1) return [];
        (string word, int wFrom, _) = line[((int)Math.Floor(bar) - 1) % line.Count];
        string[] parts = word.Split('.');
        int index = Math.Min(parts.Length - 1, (int)Math.Floor((bar % 1) * quartersPerBar / (quartersPerBar / parts.Length)));
        int from = wFrom;
        for (int i = 0; i < index; i++) from += parts[i].Length + 1;
        return [new ListenMark(from, from + parts[index].Length, true)];
    }

    /// <summary>The melody note that sounds (words of name:beats from the first bar of the request on, no repeat; a note stops at the end of its bar).</summary>
    public static IReadOnlyList<ListenMark> MelodyMarks(string text, (int From, int To, int Open, string Type) span, double bar, int first = 1, double quartersPerBar = 4,
        bool legacyFractions = false)
    {
        List<(string Word, int From, int To)>? line = BodyLines(text, span).Select(l => Words(l, "melody")).FirstOrDefault(w => w is not null);
        if (line is null || line.Count == 0) return [];
        double now = (bar - first) * quartersPerBar, at = 0;
        foreach ((string word, int from, int to) in line)
        {
            string[] parts = word.ToLowerInvariant().Split(':');
            if (parts.Length == 1 && SafeRegex.IsMatch(Dynamics, parts[0])) continue;
            double beats = parts.Length > 1 && Beats(parts[1], legacyFractions) is { } b && b > 0 ? b : 1;
            int barIndex = (int)Math.Floor(at / quartersPerBar);
            bool isNote = parts[0] != "r" && SafeRegex.IsMatch(NoteName(), parts[0]);
            double end = at + Math.Min(beats, (quartersPerBar * (barIndex + 1)) - at);
            if (isNote && now >= at && now < end) return [new ListenMark(from, to, true)];
            if (now < at) return [];
            at += beats;
        }

        return [];
    }

    /// <summary>
    /// Every mark at a song bar for the block listened to: its lines (Target) and what sounds in it now (its literal notes, its chord, its melody note).
    /// </summary>
    public static IReadOnlyList<ListenMark> Marks(string text, string block, double songBar, int clipFirstBar = 1, double quartersPerBar = 4)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (BlockSpan(text, block) is not { } span) return [];
        List<ListenMark> marks = [new ListenMark(span.From, span.To, false)];
        IReadOnlyList<(int From, int To, bool Literal)> notes = NotesLines(text, span);
        foreach ((int from, int to, bool literal) in notes.Where(n => n.Literal)) marks.AddRange(SoundingTokens(text, (from, to), songBar, clipFirstBar, quartersPerBar));
        if (notes.Count > 0 || span.Type != "midi-clip") return marks;   // what a clip plays: its notes, else its melody, else its chords
        if (BodyLines(text, span).Any(l => Words(l, "melody") is { Count: > 0 }))
        {
            bool legacy = TextVersion(text) < 2 || BodyLines(text, span).Any(l => Words(l, "melody-lengths") is [{ Word: "ample-legacy-v0.1.32" }, ..]);
            marks.AddRange(MelodyMarks(text, span, songBar, clipFirstBar, quartersPerBar, legacy));
        }
        else
        {
            marks.AddRange(ChordMarks(text, span, songBar - (clipFirstBar - 1), quartersPerBar));
        }

        return marks;
    }

    // the AMPLE version on the composition line of a text, 1 when it states none (AmpleVersions.Of)
    private static int TextVersion(string text)
    {
        string line = text.Split('\n').FirstOrDefault(l => l.StartsWith("composition ", StringComparison.Ordinal) || l.StartsWith("project ", StringComparison.Ordinal)) ?? string.Empty;
        Match m = SafeRegex.Match(VersionWord(), line);
        return m.Success && int.TryParse(m.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int version) ? version : 1;
    }

    // a fraction is a note value (1/4 is one beat, 1/8 half a beat), a plain number is beats; legacy: a fraction is one beat
    private static double? Beats(string word, bool legacy)
    {
        if (word.Split('/') is [var over, var under] && over.Length > 0 && under.Length > 0 && over.All(char.IsAsciiDigit) && under.All(char.IsAsciiDigit))
        {
            double top = Number(over), bottom = Number(under);
            return legacy || top == 0 || bottom == 0 ? 1 : 4 * top / bottom;
        }

        return double.TryParse(word, NumberStyles.Float, CultureInfo.InvariantCulture, out double beats) ? beats : null;
    }

    private static List<(int From, int To, string Text)> BodyLines(string text, (int From, int To, int Open, string Type) span)
    {
        List<(int, int, string)> lines = [];
        int offset = span.Open + 1;
        foreach (string line in text[(span.Open + 1)..(span.To - 1)].Split('\n'))
        {
            lines.Add((offset, offset + line.Length, line));
            offset += line.Length + 1;
        }

        return lines;
    }

    private static List<(string Word, int From, int To)>? Words((int From, int To, string Text) line, string keyword)
    {
        Match m;
        try { m = Regex.Match(line.Text, "^(\\s*)" + Regex.Escape(keyword) + "\\s+(.*)$", RegexOptions.None, TimeSpan.FromMilliseconds(100)); }
        catch (RegexMatchTimeoutException) { return null; }   // too slow to read: the line gets no marks
        if (!m.Success) return null;
        List<(string, int, int)> words = [];
        int start = line.From + line.Text.Length - m.Groups[2].Length;
        foreach (Match w in SafeRegex.Matches(WordPattern(), m.Groups[2].Value))
        {
            if (w.Value.StartsWith('#')) break;
            words.Add((w.Value, start + w.Index, start + w.Index + w.Length));
        }

        return words;
    }

    private static double Number(string s) => double.Parse(s, NumberStyles.Float, CultureInfo.InvariantCulture);

    [GeneratedRegex("^[\\t ]*[A-Za-z0-9_.-]+\\s+(\"(?:\\\\.|[^\"\\\\])*\"|[A-Za-z0-9_-]+)[^\\n]*\\{", RegexOptions.Multiline, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Declaration();

    [GeneratedRegex("(^|[\\s\"])(\\d+):(\\d+(?:\\.\\d+)?):(\\d+(?:\\.\\d+)?):(\\d+):(\\d+)((?::\\d+){0,4}(?:;[^\\s\"]*)?)", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Note();

    [GeneratedRegex("\\{[^}]*\\bample\\s+(\\d+)", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex VersionWord();

    [GeneratedRegex("^(\\s*)notes\\b\\s*(.*)$", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex NotesLine();

    [GeneratedRegex("^\"?[\\d:.;=\\sA-Za-z_-]*\"?$", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex LiteralValue();

    [GeneratedRegex("\\d+:\\d", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex HasNote();

    [GeneratedRegex("[^\\s\"]+", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex WordPattern();

    [GeneratedRegex("^[a-g](#|b(?=-?\\d))?-?\\d+$", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex NoteName();

    [GeneratedRegex("^(pp|p|mp|mf|f|ff|<|>)$", RegexOptions.IgnoreCase, matchTimeoutMilliseconds: 1000)]
    private static partial Regex DynamicsPattern();
}
