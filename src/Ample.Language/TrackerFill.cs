using System.Globalization;
using System.Text.RegularExpressions;

namespace Ample.Language;

/// <summary>A problem of a fill line.</summary>
/// <param name="Code">AMP7015 (it cannot be read or evaluated), AMP7125 (a note was moved or left out) or AMP7126 (it needs a helper of a song).</param>
/// <param name="Severity">How bad it is.</param>
/// <param name="Line">The 0-based line in the text as written.</param>
/// <param name="Column">The 0-based column.</param>
/// <param name="EndColumn">The column behind the last character it is about.</param>
/// <param name="Message">What is wrong.</param>
public sealed record TrackerFillIssue(string Code, Severity Severity, int Line, int Column, int EndColumn, string Message);

/// <summary>Where a line of the expanded text comes from.</summary>
/// <param name="Line">The 0-based line in the text as written: the line itself, or the fill line that made it.</param>
/// <param name="Inserted">The pieces that the expansion put into the line: place in the expanded line and length, from left to right.</param>
public sealed record TrackerFillLine(int Line, IReadOnlyList<(int At, int Length)> Inserted)
{
    /// <summary>The column in the text as written of a column in the expanded line; a place inside a filled cell is the place where it was put.</summary>
    /// <param name="column">The 0-based column.</param>
    /// <returns>The 0-based column.</returns>
    public int Column(int column)
    {
        foreach ((int at, int length) in Inserted.Reverse())
        {
            if (column >= at + length) column -= length;
            else if (column >= at) column = at;
        }

        return column;
    }
}

/// <summary>A tracker text with its fill lines replaced by cells.</summary>
/// <param name="Text">The text.</param>
/// <param name="Lines">Where each line of it comes from.</param>
/// <param name="Issues">The problems.</param>
public sealed record TrackerFillResult(string Text, IReadOnlyList<TrackerFillLine> Lines, IReadOnlyList<TrackerFillIssue> Issues);

/// <summary>One fill line as it is written.</summary>
/// <param name="Line">The 0-based line.</param>
/// <param name="Pattern">The pattern it fills.</param>
/// <param name="Channel">The channel, 1-based.</param>
/// <param name="From">The first row.</param>
/// <param name="To">The last row.</param>
/// <param name="Instrument">The instrument, 1-based.</param>
/// <param name="Expression">The note expression.</param>
/// <param name="Column">The 0-based column where the expression begins.</param>
public sealed record TrackerFillStatement(int Line, int Pattern, int Channel, int From, int To, int Instrument, string Expression, int Column);

/// <summary>
/// The fill lines of a tracker text: <c>fill pattern 3 channel 2 rows 0..63 instrument 4 = "c4:1/4 e4:1/4"</c> puts the notes of an AMPLE note expression into the
/// cells of a pattern. The core of the tracker never sees such a line: this expands it. A note goes to the nearest tick, as a row and a note delay; a cell that is
/// written by hand wins. The browser twin is web/lib/tracker-host/fill.mjs; both are tested with spec-tests/tracker-block/fill.json.
/// </summary>
public static partial class TrackerFill
{
    private const string Shape = "fill pattern 3 channel 2 rows 0..63 instrument 4 = <notes>";

    private const int MostDelay = 15;   // SDx and EDx have one hexadecimal digit

    private static readonly string[] NoteNames = ["C-", "C#", "D-", "D#", "E-", "F-", "F#", "G-", "G#", "A-", "A#", "B-"];

    private static readonly HashSet<string> SongWords = new(StringComparer.Ordinal)
    {
        "speed", "tempo", "volume", "mix", "sample-gain", "synth-gain", "separation", "rows-per-beat", "rows-per-measure", "tempo-mode", "mix-levels", "resampling", "swing",
        "highlight", "pitch-wheel",
    };

    /// <summary>Whether a text has a fill line.</summary>
    /// <param name="text">The tracker text.</param>
    /// <returns>True when it has.</returns>
    public static bool Has(string text) => text is not null && text.Contains("fill", StringComparison.Ordinal) && FillWord().IsMatch(text);

    /// <summary>Replaces every fill line by the cells it makes. The fill lines stay as empty lines, so a line that was not touched keeps its text.</summary>
    /// <param name="text">The tracker text.</param>
    /// <param name="song">Gives what the notes are evaluated with (the helpers, tempo and seed of the song); null for a file on its own.</param>
    /// <returns>The expanded text.</returns>
    public static TrackerFillResult Expand(string text, Func<NotePipeline.Context>? song) => Run(text, song, null, keepLine: true);

    /// <summary>Makes fill lines into plain rows ("Bake"): the lines go, their cells stay. A line with an error stays as it is.</summary>
    /// <param name="text">The tracker text.</param>
    /// <param name="song">Gives what the notes are evaluated with; null for a file on its own.</param>
    /// <param name="lines">The 0-based fill lines to bake; null for all of them.</param>
    /// <returns>The new text.</returns>
    public static TrackerFillResult Bake(string text, Func<NotePipeline.Context>? song, IReadOnlySet<int>? lines = null) => Run(text, song, lines, keepLine: false);

    /// <summary>What the fill lines in a song are evaluated with: its helpers, tempo, meter, seed and limits, and never the notes of another block.</summary>
    /// <param name="doc">The song.</param>
    /// <returns>A new context for every line.</returns>
    public static Func<NotePipeline.Context> SongOf(AmpleDocument doc)
    {
        ArgumentNullException.ThrowIfNull(doc);
        return SongOf(doc.Project, doc.HelperTable, LangLimits.From(doc.Settings), doc.CapabilityPolicy);
    }

    internal static Func<NotePipeline.Context> SongOf(ProjectInfo? project, NotePipeline.HelperTable helpers, LangLimits limits, CapabilityPolicy? policy) => () => new NotePipeline.Context
    {
        Tempo = (project?.Tempo ?? 120).ToString(CultureInfo.InvariantCulture),
        BeatsPerBar = (decimal)(project?.BeatsPerBar ?? 4.0),
        MasterSeed = project?.MasterSeed ?? 0,
        Helpers = helpers,
        Limits = limits,
        Capabilities = policy,
    };

    /// <summary>The fill lines of a text that can be read.</summary>
    /// <param name="text">The tracker text.</param>
    /// <returns>The lines, from top to bottom.</returns>
    public static IReadOnlyList<TrackerFillStatement> Statements(string text) => Has(text) ? [.. Layout.Read(Split(text, out _)).Fills] : [];

    /// <summary>The fill lines that make cells in a part of a pattern: an edit that moves cells there bakes them first.</summary>
    /// <param name="text">The tracker text.</param>
    /// <param name="pattern">The pattern.</param>
    /// <param name="rows">The first and the last row.</param>
    /// <param name="channels">The first and the last channel, 1-based.</param>
    /// <returns>The 0-based lines.</returns>
    public static IReadOnlySet<int> Touching(string text, int pattern, (int First, int Last) rows, (int First, int Last) channels) => Statements(text)
        .Where(f => f.Pattern == pattern && f.From <= rows.Last && f.To >= rows.First && f.Channel >= channels.First && f.Channel <= channels.Last)
        .Select(f => f.Line).ToHashSet();

    /// <summary>Changes the numbers in the fill lines after a pattern or a channel got another one.</summary>
    /// <param name="text">The tracker text.</param>
    /// <param name="pattern">The new number of a pattern, or null when it is gone.</param>
    /// <param name="channel">The new number of a channel, or null when it is gone.</param>
    /// <returns>The text; the fill line of a pattern or channel that is gone is gone too.</returns>
    public static string Renumber(string text, Func<int, int?> pattern, Func<int, int?> channel)
    {
        ArgumentNullException.ThrowIfNull(pattern);
        ArgumentNullException.ThrowIfNull(channel);
        IReadOnlyList<TrackerFillStatement> fills = Statements(text);
        if (fills.Count == 0) return text;
        string?[] lines = Split(text, out string newLine);
        foreach (TrackerFillStatement fill in fills)
        {
            string line = lines[fill.Line]!;
            lines[fill.Line] = pattern(fill.Pattern) is int p && channel(fill.Channel) is int c
                ? Numbers().Replace(line, m => string.Create(CultureInfo.InvariantCulture, $"{m.Groups[1].Value}{p}{m.Groups[2].Value}{c}"), 1)
                : null;
        }

        return string.Join(newLine, lines.Where(l => l is not null));
    }

    [GeneratedRegex(@"^[ \t]*fill[ \t]", RegexOptions.Multiline, matchTimeoutMilliseconds: 1000)]
    private static partial Regex FillWord();

    [GeneratedRegex(@"^(\s*fill\s+pattern\s+)\d+(\s+channel\s+)\d+", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Numbers();

    [GeneratedRegex(@"^(\s*fill\s+pattern\s+(\d{1,9})\s+channel\s+(\d{1,9})\s+rows\s+(\d{1,9})\.\.(\d{1,9})\s+instrument\s+(\d{1,9})\s*=\s*)(\S.*)$",
        RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex FillLine();

    [GeneratedRegex(@"^\s*pattern\s+(\d{1,9})(?=[\s{])", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex PatternLine();

    [GeneratedRegex(@"^\s*(\d{1,9})\s+(\S.*)$", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex RowLine();

    [GeneratedRegex(@"\bcolor\s+#", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Colour();

    [GeneratedRegex("\"(?:[^\"\\\\]|\\\\.)*\"", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Quoted();

    private static string[] Split(string text, out string newLine)
    {
        int at = text.IndexOf('\n', StringComparison.Ordinal);
        newLine = at > 0 && text[at - 1] == '\r' ? "\r\n" : "\n";
        return [.. text.Split('\n').Select(l => l.EndsWith('\r') ? l[..^1] : l)];
    }

    // "rows 64" in a header or a line of song values, outside quotes
    private static int? Value(string line, string word)
    {
        string[] words = Quoted().Replace(line, " ").Split([' ', '\t', '{', '}'], StringSplitOptions.RemoveEmptyEntries);
        for (int i = 0; i + 1 < words.Length; i++)
        {
            if (words[i] == word && int.TryParse(words[i + 1], NumberStyles.None, CultureInfo.InvariantCulture, out int value)) return value;
        }

        return null;
    }

    private static TrackerFillResult Run(string text, Func<NotePipeline.Context>? song, IReadOnlySet<int>? only, bool keepLine)
    {
        ArgumentNullException.ThrowIfNull(text);
        string[] lines = Split(text, out string newLine);
        List<TrackerFillIssue> issues = [];
        if (!Has(text)) return new TrackerFillResult(text, [.. lines.Select((_, i) => new TrackerFillLine(i, []))], issues);
        Layout layout = Layout.Read(lines);
        HashSet<int> done = [];
        foreach ((int line, string raw) in layout.Unread.Where(u => only is null || only.Contains(u.Line)))
        {
            int start = raw.Length - raw.TrimStart().Length;
            issues.Add(new TrackerFillIssue("AMP7015", Severity.Error, line, start, raw.TrimEnd().Length, $"This fill line cannot be read. Write {Shape}."));
            if (keepLine) done.Add(line);
        }

        foreach (TrackerFillStatement fill in layout.Fills.Where(f => only is null || only.Contains(f.Line)))
        {
            if (new Filler(layout, fill, issues, song).Fill(lines[fill.Line]) || keepLine) done.Add(fill.Line);
        }

        return Write(lines, layout, done, issues, newLine, keepLine);
    }

    // puts the cells into the rows
    private static TrackerFillResult Write(string[] lines, Layout layout, HashSet<int> done, List<TrackerFillIssue> issues, string newLine, bool keepLine)
    {
        List<string> text = [];
        List<TrackerFillLine> from = [];
        void Add(string line, int source, IReadOnlyList<(int, int)> inserted)
        {
            text.Add(line);
            from.Add(new TrackerFillLine(source, inserted));
        }

        void NewRow(int row, SortedDictionary<int, (string Text, int Line)> cells)
        {
            string made = string.Create(CultureInfo.InvariantCulture, $"{row,4}  ") + string.Join(" | ", cells.Select(c => $"{c.Key.ToString(CultureInfo.InvariantCulture)} {c.Value.Text}"));
            Add(made, cells.First().Value.Line, [(0, made.Length)]);
        }

        Dictionary<int, Pattern> starts = layout.Patterns.Values.Where(p => p.Cells.Count > 0).ToDictionary(p => p.Line);
        Pattern? open = null;
        List<int> waiting = [];
        for (int i = 0; i < lines.Length; i++)
        {
            string line = lines[i];
            if (starts.TryGetValue(i, out Pattern? pattern))
            {
                open = pattern;
                waiting = [.. pattern.Cells.Keys.Where(r => !pattern.RowLines.ContainsKey(r)).Order()];
                if (pattern.CloseLine != i) { Add(line, i, []); continue; }

                // "pattern 7 rows 64 { }" gets its rows between the braces
                int brace = line.LastIndexOf('{');
                Add(line[..(brace + 1)], i, []);
                foreach (int row in waiting) NewRow(row, pattern.Cells[row]);
                Add("}" + line[(line.IndexOf('}', brace) + 1)..], i, []);
                open = null;
                continue;
            }

            if (open is not null)
            {
                bool isRow = open.RowOf.TryGetValue(i, out int number);
                int until = i == open.CloseLine ? int.MaxValue : isRow ? number : 0;
                while (waiting.Count > 0 && waiting[0] < until)
                {
                    NewRow(waiting[0], open.Cells[waiting[0]]);
                    waiting.RemoveAt(0);
                }

                if (isRow && open.RowLines[number] == i && open.Cells.TryGetValue(number, out SortedDictionary<int, (string Text, int Line)>? cells))
                {
                    (string merged, List<(int, int)> inserted) = Merge(line, cells);
                    Add(merged, i, inserted);
                    continue;
                }

                if (i == open.CloseLine) open = null;
            }

            if (!done.Contains(i)) Add(line, i, []);
            else if (keepLine) Add(string.Empty, i, []);
        }

        return new TrackerFillResult(string.Join(newLine, text), from, issues);
    }

    // the cells of a fill between the cells a row has, in the order of the channels
    private static (string Line, List<(int At, int Length)> Inserted) Merge(string line, SortedDictionary<int, (string Text, int Line)> cells)
    {
        string code = Comments.WithoutTrailing(line).TrimEnd();
        List<(int At, int Channel)> hand = HandCells(code);
        List<(int At, int Length)> inserted = [];
        System.Text.StringBuilder made = new();
        int copied = 0;
        bool nothing = hand.Count == 0;   // "16 *"
        int star = code.LastIndexOf('*');
        if (nothing) made.Append(star < 0 ? code + " " : code[..star]);
        bool first = true;
        foreach ((int channel, (string cell, _)) in cells)
        {
            string text = $"{channel.ToString(CultureInfo.InvariantCulture)} {cell}";
            int before = hand.FindIndex(h => h.Channel > channel);
            if (nothing) text = first ? text : " | " + text;
            else if (before >= 0)
            {
                made.Append(code[copied..hand[before].At]);
                copied = hand[before].At;
                text += " | ";
            }
            else
            {
                made.Append(code[copied..]);
                copied = code.Length;
                text = " | " + text;
            }

            inserted.Add((made.Length, text.Length));
            made.Append(text);
            first = false;
        }

        if (!nothing) made.Append(code[copied..]);
        made.Append(line[code.Length..]);
        return (made.ToString(), inserted);
    }

    // where the cells of a row begin, with their channels
    private static List<(int At, int Channel)> HandCells(string code)
    {
        List<(int, int)> cells = [];
        Match row = RowLine().Match(code);
        if (!row.Success) return cells;
        int at = row.Groups[2].Index;
        foreach (string piece in row.Groups[2].Value.Split('|'))
        {
            int start = at + piece.Length - piece.TrimStart().Length;
            string number = new([.. piece.TrimStart().TakeWhile(char.IsAsciiDigit)]);
            if (int.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out int channel)) cells.Add((start, channel));
            at += piece.Length + 1;
        }

        return cells;
    }

    private sealed class Pattern(int line, int rows, int? rowsPerBeat)
    {
        public int Line => line;

        public int Rows => rows;

        public int? RowsPerBeat => rowsPerBeat;

        public int CloseLine { get; set; } = -1;

        // the first line of a row number, and the row number of a line
        public Dictionary<int, int> RowLines { get; } = [];

        public Dictionary<int, int> RowOf { get; } = [];

        public HashSet<(int Row, int Channel)> Hand { get; } = [];

        public Dictionary<int, SortedDictionary<int, (string Text, int Line)>> Cells { get; } = [];

        public bool Taken(int row, int channel) => Hand.Contains((row, channel)) || (Cells.TryGetValue(row, out SortedDictionary<int, (string, int)>? cells) && cells.ContainsKey(channel));

        public void Put(int row, int channel, string text, int from)
        {
            if (!Cells.TryGetValue(row, out SortedDictionary<int, (string, int)>? cells)) Cells[row] = cells = [];
            cells[channel] = (text, from);
        }
    }

    // what a fill needs to know of the text: the patterns and their rows, the speed, the rows of a beat, the format
    private sealed class Layout
    {
        public Dictionary<int, Pattern> Patterns { get; } = [];

        public List<TrackerFillStatement> Fills { get; } = [];

        public List<(int Line, string Raw)> Unread { get; } = [];

        public int Speed { get; private set; } = 6;

        public int RowsPerBeat { get; private set; } = 4;

        public string Format { get; private set; } = "it";

        public static Layout Read(string[] lines)
        {
            Layout layout = new();
            Pattern? open = null;
            bool inside = false;
            for (int i = 0; i < lines.Length; i++)
            {
                string code = Comments.WithoutTrailing(Colour().Replace(lines[i], m => m.Value.Replace('#', '0'))).TrimEnd(), trimmed = code.Trim();   // color #ff0000 is no comment
                if (inside)
                {
                    if (trimmed.StartsWith('}'))
                    {
                        if (open is not null) open.CloseLine = i;
                        open = null;
                        inside = false;
                    }
                    else if (open is not null) Row(open, i, code);

                    continue;
                }

                string word = trimmed.Split([' ', '\t'], 2)[0];
                if (word == "fill") layout.Fill(i, lines[i], code);
                else if (word == "pattern" && PatternLine().Match(code) is { Success: true } header && !layout.Patterns.ContainsKey(Number(header.Groups[1].Value)))
                {
                    Pattern pattern = new(i, Value(code, "rows") ?? 64, Value(code, "rows-per-beat"));
                    layout.Patterns[Number(header.Groups[1].Value)] = pattern;
                    if (trimmed.EndsWith('}')) pattern.CloseLine = i;
                    else if (trimmed.EndsWith('{')) open = pattern;
                }
                else if (SongWords.Contains(word))
                {
                    layout.Speed = Math.Clamp(Value(code, "speed") ?? layout.Speed, 1, 255);
                    layout.RowsPerBeat = Math.Clamp(Value(code, "rows-per-beat") ?? layout.RowsPerBeat, 1, 255);
                }
                else if (word == "format") layout.Format = trimmed[6..].Trim();

                inside = trimmed.EndsWith('{');
            }

            return layout;
        }

        private static int Number(string digits) => int.Parse(digits, NumberStyles.None, CultureInfo.InvariantCulture);   // at most nine digits: the pattern says so

        private static void Row(Pattern pattern, int line, string code)
        {
            Match row = RowLine().Match(code);
            if (!row.Success) return;
            int number = Number(row.Groups[1].Value);
            pattern.RowOf[line] = number;
            pattern.RowLines.TryAdd(number, line);
            foreach ((_, int channel) in HandCells(code)) pattern.Hand.Add((number, channel));
        }

        private void Fill(int line, string raw, string code)
        {
            Match m = FillLine().Match(code);
            if (!m.Success)
            {
                Unread.Add((line, raw));
                return;
            }

            int[] n = [.. Enumerable.Range(2, 5).Select(g => Number(m.Groups[g].Value))];
            Fills.Add(new TrackerFillStatement(line, n[0], n[1], n[2], n[3], n[4], m.Groups[7].Value, m.Groups[7].Index));
        }
    }

    private sealed class Filler(Layout layout, TrackerFillStatement fill, List<TrackerFillIssue> issues, Func<NotePipeline.Context>? song)
    {
        private int moved;
        private int leftOut;

        // false: nothing was put in, and an issue says why
        public bool Fill(string raw)
        {
            if (Wrong() is { } wrong)
            {
                issues.Add(new TrackerFillIssue("AMP7015", Severity.Error, fill.Line, raw.Length - raw.TrimStart().Length, fill.Column + fill.Expression.Length, wrong));
                return false;
            }

            if (Notes() is not { } notes) return false;
            Pattern pattern = layout.Patterns[fill.Pattern];
            Cells(pattern, notes, pattern.RowsPerBeat is int own and > 0 ? Math.Min(own, 255) : layout.RowsPerBeat);
            Say(moved, "stands on another tick than the notes say: a row has no finer place for it");
            Say(leftOut, "is left out: a cell holds one note, from C-0 to B-9");
            return true;
        }

        private void Say(int count, string what)
        {
            if (count == 0) return;
            string text = count == 1 ? $"One note {what}." : $"{count.ToString(CultureInfo.InvariantCulture)} notes: each {what}.";
            issues.Add(new TrackerFillIssue("AMP7125", Severity.Info, fill.Line, fill.Column, fill.Column + fill.Expression.Length, text));
        }

        private string? Wrong()
        {
            if (!layout.Patterns.TryGetValue(fill.Pattern, out Pattern? pattern) || pattern.CloseLine < 0) return $"There is no pattern {fill.Pattern} to fill.";
            if (fill.Channel < 1 || fill.Channel > TrackerRouting.MostChannels) return $"There is no channel {fill.Channel}: a channel is 1 to {TrackerRouting.MostChannels}.";
            if (fill.From > fill.To || fill.To >= pattern.Rows) return $"rows {fill.From}..{fill.To} is not in pattern {fill.Pattern}, which has rows 0 to {pattern.Rows - 1}.";
            return fill.Instrument is < 1 or > 255 ? $"There is no instrument {fill.Instrument}: an instrument is 1 to 255." : null;
        }

        private List<PipeNote>? Notes()
        {
            NotePipeline.Context context = song?.Invoke() ?? new NotePipeline.Context();
            string text = fill.Expression.Trim();
            // quotes-ok: a list of a tracker block has no escape: a name with a quote in it is never written
            bool quoted = text.Length > 1 && text[0] == '"' && text.IndexOf('"', 1) == text.Length - 1;
            if (quoted)
            {
                string body = text[1..^1].Trim();
                List<PipeIssue> bad = [];
                using IDisposable meter = NotePipeline.UseMeter(context.BeatsPerBar);
                string entries = body.Length > 0 && char.IsAsciiDigit(body[0]) ? body : ClipShorthand.ClipNotes(body, null, null, (double)context.BeatsPerBar) ?? string.Empty;
                List<PipeNote> read = NotePipeline.ReadNotes(entries, bad);
                if (bad.Count == 0 && (read.Count > 0 || body.Length == 0)) return read;
                Report("AMP7015", 0, text.Length, bad.Count > 0 ? bad[0].Message + "." : $"There is no note in {text}.");
                return null;
            }

            PipeResult result = NotePipeline.Evaluate(fill.Expression, context);
            if (result.Errors.Count > 0)
            {
                PipeIssue first = result.Errors[0];
                bool helper = song is null && first.Id is "unknown-operator" or "unknown-helper";
                string message = helper ? $"{first.Message}: a file on its own has no helpers. The song that plays it can have them." : $"The notes cannot be worked out: {first.Message}.";
                Report(helper ? "AMP7126" : "AMP7015", first.Start, first.End, message);
                return null;
            }

            if (result.Dynamic)
            {
                Report("AMP7015", 0, fill.Expression.Length, "A fill line cannot use a value that changes from one time to the next: " + string.Join(", ", result.DynamicInputs) + ".");
                return null;
            }

            return result.Value?.Events ?? [];
        }

        private void Report(string code, int start, int end, string message)
        {
            int from = fill.Column + Math.Clamp(start, 0, fill.Expression.Length), to = fill.Column + Math.Clamp(end, 0, fill.Expression.Length);
            issues.Add(new TrackerFillIssue(code, Severity.Error, fill.Line, from, Math.Max(to, from + 1), message));
        }

        private void Cells(Pattern pattern, IReadOnlyList<PipeNote> notes, int rowsPerBeat)
        {
            int rows = fill.To - fill.From + 1;
            List<(long Start, long End, PipeNote Note)> played = [];
            foreach (PipeNote note in notes.Where(n => n.At >= 0 && n.At < (long)rows * NotePipeline.Beat / rowsPerBeat + 1).OrderBy(n => n.At).ThenByDescending(n => n.Pitch))
            {
                long start = Tick(note.At, rowsPerBeat), end = Tick(Math.Min(note.At + note.Len, (rows + 1L) * NotePipeline.Beat), rowsPerBeat);
                int before = note.Ext.Contains(";tie=", StringComparison.Ordinal) ? played.FindLastIndex(p => p.Note.Pitch == note.Pitch && p.End == start) : -1;
                if (before >= 0) played[before] = played[before] with { End = end };   // the piece after a bar line is the same note
                else played.Add((start, end, note));
            }

            List<(int Row, long Start, long End)> stand = [];
            foreach ((long start, long end, PipeNote note) in played)
            {
                (int row, int delay) = Place(start);
                if (row >= rows) continue;
                if (delay != (int)(start % layout.Speed) || row != (int)(start / layout.Speed)) moved++;
                int at = fill.From + row;
                if (pattern.Hand.Contains((at, fill.Channel))) continue;   // a cell written by hand wins
                if (pattern.Taken(at, fill.Channel) || note.Pitch is < 0 or > 119)
                {
                    leftOut++;
                    continue;
                }

                pattern.Put(at, fill.Channel, NoteCell(note, delay), fill.Line);
                stand.Add((row, start, end));
            }

            Ends(pattern, stand, rows);
        }

        // a note that ends before the next one begins gets the end of a note in its format
        private void Ends(Pattern pattern, List<(int Row, long Start, long End)> stand, int rows)
        {
            for (int i = 0; i < stand.Count; i++)
            {
                if (i + 1 < stand.Count && stand[i + 1].Start <= stand[i].End) continue;
                (int row, int delay) = Place(stand[i].End);
                if (row <= stand[i].Row) (row, delay) = (stand[i].Row + 1, 0);
                bool handBefore = Enumerable.Range(stand[i].Row + 1, row - stand[i].Row).Any(r => pattern.Hand.Contains((fill.From + r, fill.Channel)));   // it took over
                if (row < rows && !handBefore && !pattern.Taken(fill.From + row, fill.Channel)) pattern.Put(fill.From + row, fill.Channel, EndCell(delay), fill.Line);
            }
        }

        private long Tick(long at, int rowsPerBeat) => ((2 * at * rowsPerBeat * layout.Speed) + NotePipeline.Beat) / (2 * NotePipeline.Beat);

        // the row and the delay of a tick; a delay is at most 15 ticks, so in a very slow row the nearest place that can be written
        private (int Row, int Delay) Place(long tick)
        {
            int row = (int)(tick / layout.Speed), delay = (int)(tick % layout.Speed);
            if (delay <= MostDelay) return (row, delay);
            return delay - MostDelay <= layout.Speed - delay ? (row, MostDelay) : (row + 1, 0);
        }

        private string NoteCell(PipeNote note, int delay)
        {
            string name = NoteNames[note.Pitch % 12] + (note.Pitch / 12).ToString(CultureInfo.InvariantCulture);
            string cell = $"{name} {fill.Instrument.ToString("00", CultureInfo.InvariantCulture)}";
            int level = Math.Clamp(((note.Vel * 64 * 2) + 127) / 254, 0, 64);
            bool mod = layout.Format == "mod";
            string volume = level == 64 || mod ? "..." : "v" + level.ToString("00", CultureInfo.InvariantCulture);
            string effect = delay > 0 ? (mod || layout.Format == "xm" ? "ED" : "SD") + delay.ToString("X", CultureInfo.InvariantCulture)
                : mod && level < 64 ? "C" + level.ToString("X2", CultureInfo.InvariantCulture) : string.Empty;
            return effect.Length > 0 ? $"{cell} {volume} {effect}" : volume == "..." ? cell : $"{cell} {volume}";
        }

        private string EndCell(int delay)
        {
            string late = delay.ToString("X", CultureInfo.InvariantCulture);
            return layout.Format switch
            {
                "mod" => "... .. ... " + (delay > 0 ? "EC" + late : "C00"),
                "xm" => delay > 0 ? "... .. ... K0" + late : "===",
                "s3m" => delay > 0 ? "^^^ .. ... SD" + late : "^^^",
                _ => delay > 0 ? "=== .. ... SD" + late : "===",
            };
        }
    }
}
