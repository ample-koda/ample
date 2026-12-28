namespace Ample.Language;

/// <summary>What a line of a sequence is.</summary>
internal enum SeqLineKind
{
    /// <summary>The line <c>sequencer 1</c>.</summary>
    Header,

    /// <summary>A channel.</summary>
    Channel,

    /// <summary>The first line of a pattern.</summary>
    Pattern,

    /// <summary>A row of a pattern.</summary>
    Row,

    /// <summary>The line <c>playlist</c>.</summary>
    Playlist,

    /// <summary>A clip of the playlist.</summary>
    Clip,

    /// <summary>A section of the playlist.</summary>
    Section,

    /// <summary>A marker of the playlist.</summary>
    Marker,

    /// <summary>The loop of the playlist.</summary>
    Loop,
}

/// <summary>
/// Writes an edited sequence into the text it was read from. Only the lines of what changed are written: every other line stays as the person wrote it, in its place, with its blank lines, its
/// comments and its own spelling. What is new comes after the last one of its kind, what is gone takes the comment lines that stand right on it along.
/// </summary>
internal static class SequenceText
{
    /// <summary>Writes the edited sequence.</summary>
    /// <param name="text">The text (LF line ends).</param>
    /// <param name="was">The sequence as it was read.</param>
    /// <param name="read">What each line of the text is, as the reader tells it: the 0-based line, its kind and, for a row, its channel.</param>
    /// <param name="next">The sequence after the edit; what did not change is the same object.</param>
    /// <returns>The new text.</returns>
    public static string Write(string text, SequenceFile was, IReadOnlyList<(int Line, SeqLineKind Kind, string Channel)> read, SequenceFile next)
    {
        LinkedList<string> lines = new(text.Split('\n'));
        List<LinkedListNode<string>> at = [];
        for (LinkedListNode<string>? node = lines.First; node is not null; node = node.Next) at.Add(node);
        List<LinkedListNode<string>> Of(SeqLineKind kind) => [.. read.Where(r => r.Kind == kind).Select(r => at[r.Line])];

        // a list of channels, clips, sections or markers: its lines afterwards, the ones that stay in their place
        List<LinkedListNode<string>> Items<T>(
            SeqLineKind kind, IReadOnlyList<T> old, IReadOnlyList<T> now, Func<T, string> name, Func<T, string> line, Func<T, IReadOnlyList<string>?> notes, LinkedListNode<string>? before)
            where T : class
        {
            List<LinkedListNode<string>> had = Of(kind), have = [];
            int[] from = Match(old, now, name);
            foreach (int gone in Enumerable.Range(0, old.Count).Except(from)) Drop(lines, had[gone]);
            for (int i = 0; i < now.Count; i++)
            {
                if (from[i] >= 0)
                {
                    LinkedListNode<string> own = had[from[i]];
                    if (notes(old[from[i]]) is not null && notes(now[i]) is null) DropNotes(lines, own);
                    if (line(old[from[i]]) != line(now[i])) own.Value = IndentOf(own.Value) + line(now[i]);
                    have.Add(own);
                    continue;
                }

                LinkedListNode<string> after = have.Count > 0 ? have[^1] : before!;
                string indent = kind == SeqLineKind.Channel ? string.Empty : have.Count > 0 ? IndentOf(after.Value) : "  ";
                have.Add(Insert(lines, after, [.. (notes(now[i]) ?? []).Append(line(now[i])).Select(l => indent + l)]));
            }

            return have;
        }

        LinkedListNode<string> header = Of(SeqLineKind.Header)[0];
        List<LinkedListNode<string>> channels = Items(SeqLineKind.Channel, was.Channels, next.Channels, c => c.Name, x => SequenceFile.LineOf(x), c => c.Notes, header);
        Order(lines, [.. channels.Select(c => (c, c))], Match(was.Channels, next.Channels, c => c.Name));
        List<LinkedListNode<string>> patterns = Patterns(lines, was, read, at, next, channels.Count > 0 ? channels[^1] : header);
        LinkedListNode<string>? playlist = Of(SeqLineKind.Playlist).LastOrDefault();
        if (playlist is null)
        {
            if (next.Clips.Count + next.Sections.Count + next.Markers.Count == 0 && next.Loop is null) return string.Join('\n', lines);
            LinkedListNode<string>[] written = [header, .. channels, .. patterns];
            LinkedListNode<string> last = header;
            for (LinkedListNode<string>? node = header; node is not null; node = node.Next) if (written.Contains(node)) last = node;
            playlist = Insert(lines, last, ["playlist"]);
        }

        LinkedListNode<string> end = playlist;
        List<LinkedListNode<string>> clips = Items(SeqLineKind.Clip, was.Clips, next.Clips, _ => string.Empty, x => SequenceFile.LineOf(x), c => c.Notes, end);
        end = clips.LastOrDefault() ?? end;
        List<LinkedListNode<string>> sections = Items(SeqLineKind.Section, was.Sections, next.Sections, _ => string.Empty, x => SequenceFile.LineOf(x), s => s.Notes, end);
        end = sections.LastOrDefault() ?? end;
        end = Items(SeqLineKind.Marker, was.Markers, next.Markers, _ => string.Empty, x => SequenceFile.LineOf(x), m => m.Notes, end).LastOrDefault() ?? end;
        Items<SeqLoop>(SeqLineKind.Loop, was.Loop is { } o ? [o] : [], next.Loop is { } n ? [n] : [], _ => string.Empty, x => SequenceFile.LineOf(x), l => l.Notes, end);
        return string.Join('\n', lines);
    }

    // the patterns with their rows; gives the last line of each, in their new order
    private static List<LinkedListNode<string>> Patterns(
        LinkedList<string> lines, SequenceFile was, IReadOnlyList<(int Line, SeqLineKind Kind, string Channel)> read, List<LinkedListNode<string>> at, SequenceFile next, LinkedListNode<string> before)
    {
        List<(LinkedListNode<string> Head, List<(string Channel, LinkedListNode<string> Line)> Rows)> had = [];
        foreach ((int line, SeqLineKind kind, string channel) in read)
        {
            if (kind == SeqLineKind.Pattern) had.Add((at[line], []));
            else if (kind == SeqLineKind.Row) had[^1].Rows.Add((channel, at[line]));
        }

        int[] from = Match(was.Patterns, next.Patterns, p => p.Name);
        foreach (int gone in Enumerable.Range(0, had.Count).Except(from))
        {
            foreach ((_, LinkedListNode<string> row) in had[gone].Rows) Drop(lines, row);
            Drop(lines, had[gone].Head);
        }

        List<(LinkedListNode<string> Head, LinkedListNode<string> Last)> have = [];
        for (int i = 0; i < next.Patterns.Count; i++)
        {
            SeqPattern p = next.Patterns[i];
            if (from[i] < 0)
            {
                IEnumerable<string> newRows = p.Rows.SelectMany(r => (p.RowNotes?.GetValueOrDefault(r.Key) ?? []).Append(SequenceFile.LineOf(r)));
                string[] made = [.. p.Notes ?? [], SequenceFile.LineOf(p), .. newRows.Select(l => "  " + l)];
                LinkedListNode<string> last = Insert(lines, have.Count > 0 ? have[^1].Last : before, made), head = last;
                for (int back = made.Length - 1 - (p.Notes?.Count ?? 0); back > 0; back--) head = head.Previous!;
                have.Add((head, last));
                continue;
            }

            SeqPattern old = was.Patterns[from[i]];
            (LinkedListNode<string> own, List<(string Channel, LinkedListNode<string> Line)> rows) = had[from[i]];
            if (old.Notes is not null && p.Notes is null) DropNotes(lines, own);
            if (SequenceFile.LineOf(old) != SequenceFile.LineOf(p)) own.Value = SequenceFile.LineOf(p);
            have.Add((own, ReferenceEquals(old, p) ? rows.Select(r => r.Line).LastOrDefault() ?? own : Rows(lines, old, p, own, rows)));
        }

        Order(lines, have, from);
        return [.. have.Select(p => p.Last)];
    }

    // the rows of one pattern; gives its last line
    private static LinkedListNode<string> Rows(
        LinkedList<string> lines, SeqPattern old, SeqPattern now, LinkedListNode<string> head, List<(string Channel, LinkedListNode<string> Line)> rows)
    {
        List<string> had = [.. old.Rows.Keys], have = [.. now.Rows.Keys];
        int[] from = Match(had, have, c => c);
        foreach (int gone in Enumerable.Range(0, had.Count).Except(from))
        {
            foreach ((_, LinkedListNode<string> line) in rows.Where(r => r.Channel == had[gone])) Drop(lines, line);
            rows.RemoveAll(r => r.Channel == had[gone]);
        }

        for (int i = 0; i < have.Count; i++)
        {
            string row = now.Rows[have[i]];
            IReadOnlyList<string> notes = now.RowNotes?.GetValueOrDefault(have[i]) ?? [];
            if (from[i] < 0)
            {
                LinkedListNode<string> after = rows.Count > 0 ? rows[^1].Line : head;
                string indent = rows.Count > 0 ? IndentOf(after.Value) : "  ";
                rows.Add((have[i], Insert(lines, after, [.. notes.Append(SequenceFile.LineOf(new KeyValuePair<string, string>(have[i], row))).Select(l => indent + l)])));
                continue;
            }

            string name = had[from[i]];
            LinkedListNode<string> own = rows.Last(r => r.Channel == name).Line;   // a channel that has two rows plays the last one
            if (notes.Count > 0 && old.RowNotes?.ContainsKey(name) != true) foreach (string note in notes) lines.AddBefore(own, IndentOf(own.Value) + note);
            if (name != have[i]) foreach ((_, LinkedListNode<string> line) in rows.Where(r => r.Channel == name)) line.Value = IndentOf(line.Value) + have[i] + line.Value.TrimStart()[name.Length..];
            if (old.Rows[name] == row) continue;
            string body = own.Value.TrimStart()[have[i].Length..], gap = body[..^body.TrimStart().Length];   // rows that stand in line with each other stay so
            own.Value = (IndentOf(own.Value) + have[i] + (gap.Length > 0 ? gap : " ") + row).TrimEnd();
        }

        return rows.Count > 0 ? rows[^1].Line : head;
    }

    // puts patterns or channels that changed places in each other's places, each with its rows and the comments on it; the lines between them stay
    private static void Order(LinkedList<string> lines, List<(LinkedListNode<string> Head, LinkedListNode<string> Last)> have, int[] from)
    {
        int[] stay = [.. Enumerable.Range(0, have.Count).Where(i => from[i] >= 0)], sorted = [.. stay.OrderBy(i => from[i])];
        if (stay.SequenceEqual(sorted)) return;
        List<(LinkedListNode<string> Slot, List<LinkedListNode<string>> Lines)> units = [];
        foreach (int i in sorted)
        {
            LinkedListNode<string> first = have[i].Head;
            while (first.Previous is { } above && IsNote(above.Value)) first = above;
            List<LinkedListNode<string>> own = [];
            for (LinkedListNode<string>? node = first; node is not null; node = ReferenceEquals(node, have[i].Last) ? null : node.Next) own.Add(node);
            units.Add((lines.AddBefore(first, string.Empty), own));
        }

        Dictionary<int, List<LinkedListNode<string>>> unit = sorted.Select((i, k) => (i, units[k].Lines)).ToDictionary(p => p.i, p => p.Lines);
        foreach ((_, List<LinkedListNode<string>> own) in units) foreach (LinkedListNode<string> node in own) lines.Remove(node);
        for (int k = 0; k < stay.Length; k++)
        {
            foreach (LinkedListNode<string> node in unit[stay[k]]) lines.AddBefore(units[k].Slot, node);
            lines.Remove(units[k].Slot);
        }
    }

    // for each new one the place of the old one it is: the same object, else the same name, else (when none came or went) the one at its place; -1 for a new one
    private static int[] Match<T>(IReadOnlyList<T> old, IReadOnlyList<T> now, Func<T, string> name)
        where T : class
    {
        int[] from = [.. Enumerable.Repeat(-1, now.Count)];
        HashSet<int> free = [.. Enumerable.Range(0, old.Count)];
        void Take(Func<int, int, bool> same)
        {
            for (int i = 0; i < now.Count; i++)
            {
                if (from[i] >= 0) continue;
                int found = free.Where(k => same(k, i)).DefaultIfEmpty(-1).Min();
                if (found < 0) continue;
                from[i] = found;
                free.Remove(found);
            }
        }

        Take((k, i) => ReferenceEquals(old[k], now[i]));
        Take((k, i) => name(old[k]) is { Length: > 0 } had && had == name(now[i]));
        if (old.Count == now.Count) Take((k, i) => k == i);
        return from;
    }

    private static LinkedListNode<string> Insert(LinkedList<string> lines, LinkedListNode<string> after, IReadOnlyList<string> added)
    {
        foreach (string line in added) after = lines.AddAfter(after, line);
        return after;
    }

    private static void Drop(LinkedList<string> lines, LinkedListNode<string> line)
    {
        DropNotes(lines, line);
        lines.Remove(line);
    }

    // the comment lines right above a line; a blank line ends them
    private static void DropNotes(LinkedList<string> lines, LinkedListNode<string> line)
    {
        while (line.Previous is { } above && IsNote(above.Value)) lines.Remove(above);
    }

    private static bool IsNote(string line) => line.TrimStart().StartsWith('#');

    private static string IndentOf(string line) => line[..^line.TrimStart().Length];
}
