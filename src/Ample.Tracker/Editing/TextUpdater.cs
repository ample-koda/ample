using Ample.Tracker.Text;

namespace Ample.Tracker.Editing;

/// <summary>Makes the changes of a text that turn it into the text of a changed module: only statements and rows that say something
/// else get a change, and their comments stay.</summary>
internal sealed class TextUpdater
{
    private readonly EditState state;
    private readonly HashSet<string> forced;
    private readonly TrackerTextMap map;
    private readonly TrackerModule before;
    private readonly TrackerModule after;
    private readonly string text;
    private readonly string newline;
    private readonly PatchList patches = new PatchList();
    private readonly HashSet<string> opened = [];

    /// <summary>Makes it; the statements in forced are written again whatever they said.</summary>
    internal TextUpdater(EditState state, HashSet<string> forced)
    {
        this.state = state;
        this.forced = forced;
        map = state.Reading.Map;
        before = state.Before;
        after = state.Now;
        text = map.Text;
        int first = text.IndexOf('\n', StringComparison.Ordinal);
        newline = first > 0 && text[first - 1] == '\r' ? "\r\n" : "\n";
    }

    /// <summary>The changes; null when two of them are about the same characters, or the command is refused.</summary>
    internal List<TextPatch>? Make()
    {
        foreach (string kind in Statements.Single)
        {
            if (forced.Contains(kind) || !Statements.SameOnce(before, after, kind)) Once(kind);
        }

        Song();
        foreach (string kind in Statements.Numbered) Numbered(kind);
        for (int i = 0; i < Math.Max(before.Extras.Length, after.Extras.Length); i++)
        {
            if (forced.Contains($"chunk {i}") || !Statements.SameChunk(before, after, i)) Chunk(i);
        }

        return state.Refused ? null : patches.Sorted();
    }

    // Refuses when a statement that has to change has an error: what it says is not known.
    private bool IsGood(TextSection s)
    {
        foreach (TrackerIssue i in s.Result!.Issues)
        {
            if (i.Severity != TrackerSeverity.Error || i.Code == "AMP7015") continue;
            int line = s.Line + i.Place.Line;
            state.Refuse("AMP7092", $"Line {line} has an error that has to be repaired first: {i.Message}", i.Place with { Line = line });
            return false;
        }

        return true;
    }

    private void Once(string kind)
    {
        List<string> lines = Statements.Once(after, kind);
        bool written = false;
        foreach (TextSection s in map.Sections)
        {
            if (s.Keyword != kind || !IsGood(s)) continue;
            if (written || lines.Count == 0) Remove(s);
            else Rewrite(s, lines);
            written = true;
        }

        if (!written && lines.Count > 0) Insert(kind, 0, lines);
    }

    private void Chunk(int index)
    {
        int i = 0;
        foreach (TextSection s in map.Sections)
        {
            if (s.Keyword != "chunk") continue;
            if (i == index)
            {
                bool kept = index < before.Extras.Length && index < after.Extras.Length && before.Extras[index].Data.Span.SequenceEqual(after.Extras[index].Data.Span);
                List<string> now = Statements.ChunkLines(after, index, kept ? s.Result!.DataPath : "");
                if (!IsGood(s)) return;
                if (now.Count == 0) Remove(s);
                else Rewrite(s, now);
                return;
            }

            i++;
        }

        List<string> lines = Statements.ChunkLines(after, index, "");
        if (lines.Count > 0) Insert("chunk", index, lines);
    }

    // The values of the song stand anywhere, some on one line: each value is changed where it is.
    private void Song()
    {
        List<string> keys = Statements.SongChanges(before, after);
        List<SongPair> now = Statements.Song(after);
        foreach (string f in forced)
        {
            if (f.StartsWith("song ", StringComparison.Ordinal) && !keys.Contains(f.Substring(5))) keys.Add(f.Substring(5));
        }

        if (keys.Count == 0) return;
        HashSet<string> found = [];
        foreach (TextSection s in map.Sections)
        {
            if (s.Result!.Kind == "song") Values(s, keys, now, found);
        }

        string line = "";
        foreach (string key in keys)
        {
            string value = Statements.ValueOf(now, key);
            if (value.Length > 0 && !found.Contains(key)) line += (line.Length > 0 ? "  " : "") + key + " " + value;
        }

        if (line.Length > 0) Insert("song", 0, [line]);
    }

    // The values of one line of the song.
    private void Values(TextSection s, List<string> keys, List<SongPair> now, HashSet<string> found)
    {
        List<Word> words = Lexer.Words(s.Text, 0, s.Text.Length);
        List<Word> gone = [], away = [];
        int kept = 0;
        for (int i = 0; i + 1 < words.Count; i += 2)
        {
            string key = words[i].Value == "sample-gain" ? "mix" : words[i].Value;
            bool both = key == "highlight";
            if (both ? !keys.Contains("rows-per-beat") && !keys.Contains("rows-per-measure") : !keys.Contains(key))
            {
                kept++;
                continue;
            }

            if (!IsGood(s)) return;
            string value = both ? $"{after.Profile.RowsPerBeat}/{after.Profile.RowsPerMeasure}" : Statements.ValueOf(now, key);
            found.Add(both ? "rows-per-beat" : key);
            if (both) found.Add("rows-per-measure");
            if (value.Length > 0)
            {
                kept++;
                patches.Put(s.Start + words[i + 1].Start, words[i + 1].End - words[i + 1].Start, value);
                continue;
            }

            gone.Add(words[i]);
            away.Add(words[i + 1]);
        }

        if (kept == 0 && gone.Count > 0)
        {
            Remove(s);
            return;
        }

        int behind = -1;
        for (int i = 0; i < gone.Count; i++)
        {
            int from = gone[i].Start, to = Lexer.SkipSpace(s.Text, away[i].End, s.Text.Length);
            if (to == s.Text.Length && behind != from) while (from > 0 && Lexer.IsSpace(s.Text[from - 1])) from--;
            behind = to;
            patches.Put(s.Start + from, to - from, "");
        }
    }

    private void Numbered(string kind)
    {
        int first = Statements.First(kind), last = Statements.Last(after, kind);
        HashSet<int> had = [];
        for (int n = first; n <= Statements.Last(before, kind) && !state.Refused; n++)
        {
            int to = state.Moved(kind == "raw-periods" ? "pattern" : kind, n);
            if (to >= first && to <= last)
            {
                had.Add(to);
                Update(kind, n, to);
                continue;
            }

            TextSection? s = map.Find(kind, n);
            if (s is not null) Remove(s);
        }

        for (int n = first; n <= last && !state.Refused; n++)
        {
            if (!had.Contains(n)) Update(kind, first - 1, n);
        }
    }

    // A statement had one number, or none, and has another one now.
    private void Update(string kind, int from, int to)
    {
        TextSection? s = from < Statements.First(kind) ? null : map.Find(kind, from);
        bool force = forced.Contains($"{kind} {to}");
        if (!force && Statements.SameNumbered(before, from, after, to, kind))
        {
            if (s is not null && from != to && IsGood(s)) Renumber(s, to);
            return;
        }

        if (kind == "pattern" && s is not null && !force && after.Patterns[to].Exists)
        {
            if (!IsGood(s)) return;
            PatternUpdater rows = new PatternUpdater(s, before.Patterns[from], after.Patterns[to], before.Profile.Format, after.Profile.Format, patches, newline);
            if (rows.CanRows)
            {
                rows.Head(from, to);
                rows.Rows();
                return;
            }
        }

        string path = "";
        bool hash = false;
        if (s is not null && kind == "plugin" && from == to && s.Result!.DataPath.Length > 0)
        {
            TrackerPlugin? old = Statements.PluginAt(before, from), now = Statements.PluginAt(after, to);
            if (old is not null && now is not null && old.Data.Span.SequenceEqual(now.Data.Span)) path = s.Result.DataPath;
        }

        if (kind == "sample")
        {
            TrackerSample now = after.Samples[to - 1];
            if (Statements.IsAway(now) && !state.Sounds.Contains(to))
            {
                state.Refuse("AMP7092", $"The sound of sample {to} was not read, so its line cannot be written again.", TrackerPlace.None);
                return;
            }

            hash = s is not null && s.Result!.Sample is not null && s.Result.Sample.Hash.Length > 0 && s.Result.Sample.Path == now.TextPath;
        }

        List<string> lines = Statements.Lines(after, kind, to, to, path, hash);
        if (s is null)
        {
            if (lines.Count > 0) Insert(kind, to, lines);
        }
        else if (!IsGood(s))
        {
            return;
        }
        else if (lines.Count == 0)
        {
            Remove(s);
        }
        else
        {
            Rewrite(s, lines);
        }
    }

    private void Renumber(TextSection s, int number)
    {
        Word at = s.Result!.At!;
        patches.Put(s.Start + at.Start, at.End - at.Start, $"{number}");
    }

    // The lines of a statement take the place of the old ones; lines that are the same at both ends get no change.
    private void Rewrite(TextSection s, List<string> lines)
    {
        List<string> made = SectionLines.WithComments(lines, s.Text, s.Keyword == "pattern");
        string indent = text.Substring(s.Start - s.Indent, s.Indent);
        string[] old = s.Text.Split('\n');
        int head = 0, tail = 0, most = Math.Min(old.Length, made.Count);
        for (int i = 1; i < made.Count; i++) made[i] = indent + made[i];
        while (head < most && made[head] == Bare(old[head])) head++;
        if (head == made.Count && head == old.Length) return;
        while (tail < most - head && made[made.Count - tail - 1] == Bare(old[old.Length - tail - 1])) tail++;
        int from = 0;
        for (int i = 0; i < head; i++) from += old[i].Length + 1;
        int to = from;
        for (int i = head; i < old.Length - tail; i++) to += old[i].Length + 1;
        string between = "";
        for (int i = head; i < made.Count - tail; i++) between += made[i] + newline;
        if (tail == 0)
        {
            // The last line has no line end in the statement.
            if (between.Length > 0) between = between.Substring(0, between.Length - newline.Length);
            to = s.Text.Length;
            if (from > to)
            {
                from = to;
                between = newline + between;
            }
            else if (between.Length == 0 && from > 0)
            {
                from = s.Text[from - 1] == '\n' ? from - 1 : from;
                if (from > 0 && s.Text[from - 1] == '\r') from--;
            }
        }

        if (to > from || between.Length > 0) patches.Put(s.Start + from, to - from, between);
    }

    private static string Bare(string line) => line.Length > 0 && line[line.Length - 1] == '\r' ? line.Substring(0, line.Length - 1) : line;

    private bool IsEmptyLine(int at) => at >= text.Length || Lexer.SkipSpace(text, at, Lexer.LineEnd(text, at)) == Lexer.LineEnd(text, at);

    // Takes a statement out with its lines, and one of two empty lines around it.
    private void Remove(TextSection s)
    {
        int from = s.Start - s.Indent, to = Math.Min(text.Length, Lexer.LineEnd(text, s.End) + 1);
        bool above = from == 0 || (from > 1 && IsEmptyLine(text.LastIndexOf('\n', from - 2) + 1));
        if (above && to < text.Length && IsEmptyLine(to)) to = Math.Min(text.Length, Lexer.LineEnd(text, to) + 1);
        patches.Put(from, to - from, "");
    }

    // The statement that a new one comes behind: the one of the same kind with the nearest lower number, the last one of its kind, or
    // the last one of the kinds before it.
    private TextSection? Anchor(string kind, int number)
    {
        TextSection? near = null, same = null, other = null;
        int best = -1, place = Array.IndexOf(Statements.Kinds, kind);
        foreach (TextSection s in map.Sections)
        {
            string of = s.Result!.Kind;
            if (of == kind)
            {
                same = s;
                int n = s.Result.Number < 0 ? -1 : state.Moved(kind == "raw-periods" ? "pattern" : kind, s.Result.Number);
                if (n < number && n > best)
                {
                    best = n;
                    near = s;
                }
            }
            else if (Array.IndexOf(Statements.Kinds, of) < place)
            {
                other = s;
            }
        }

        return near ?? same ?? other;
    }

    private void Insert(string kind, int number, List<string> lines)
    {
        TextSection? anchor = Anchor(kind, number);
        int end = anchor is null ? 0 : Lexer.LineEnd(text, anchor.End), at = anchor is null ? 0 : Math.Min(text.Length, end + 1);
        bool open = anchor is not null && end == text.Length;
        bool line = kind is "title" or "artist" or "made-with" or "origin" or "format" or "profile" or "song" or "flags" || (anchor is not null && anchor.Result!.Kind == kind
            && kind is "channel" or "sample" or "sequence");
        string made = "";
        if (!line && anchor is not null && (kind is not ("channel" or "sample" or "sequence") || opened.Add($"{kind} {at}"))) made = newline;
        foreach (string l in lines) made += l + newline;
        if (open) made = string.Concat(newline, made.AsSpan(0, made.Length - newline.Length));
        patches.Put(at, 0, made);
    }
}
