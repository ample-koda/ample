using System.Text.Json.Nodes;

namespace Ample.Language;

/// <summary>
/// The lines of the groups in the <c>view { }</c> block. A group that changes gets only the lines of what changed: its other lines, their order and the comments between them stay,
/// and so does every other group. A group that is still an older comment line (<c># view group {json}</c>) becomes a group of the block when it changes.
/// </summary>
internal static class ViewGroupLines
{
    // the lines of a group: from its first to its last line (the same one for an older comment line)
    private readonly record struct Place(string Id, int First, int Last)
    {
        public bool Older => First == Last;
    }

    private enum RowKind
    {
        Other,
        Member,
        Field,
        Label,
    }

    /// <summary>Gives the song these groups in place of the ones it has.</summary>
    /// <param name="lines">The lines.</param>
    /// <param name="was">The groups as the song has them.</param>
    /// <param name="now">The groups it gets.</param>
    internal static void Write(List<string> lines, IReadOnlyList<ViewGroup> was, IReadOnlyList<ViewGroup> now)
    {
        Dictionary<string, ViewGroup> had = was.ToDictionary(g => g.Id, StringComparer.Ordinal);
        HashSet<string> stays = new(now.Select(g => g.Id), StringComparer.Ordinal);
        foreach (string gone in had.Keys.Where(id => !stays.Contains(id))) Remove(lines, gone);
        foreach (ViewGroup g in now)
        {
            if (!had.TryGetValue(g.Id, out ViewGroup? old))
            {
                ViewBlockLines.Add(lines, ViewLines.GroupLines(g));
            }
            else if (ViewLines.JsJson(old.ToJson()) != ViewLines.JsJson(g.ToJson()))
            {
                Place at = Places(lines).Last(p => p.Id == g.Id);   // the last one counts
                if (!at.Older)
                {
                    Change(lines, at, old, g);
                    continue;
                }

                Remove(lines, g.Id);
                ViewBlockLines.Add(lines, ViewLines.GroupLines(g));
            }
        }
    }

    /// <summary>
    /// The lines that change when a block is deleted from the song: it leaves its group, and a group of fewer than two blocks goes (with the view block, when nothing else is in it).
    /// </summary>
    /// <param name="lines">The lines of the song.</param>
    /// <param name="block">The block.</param>
    /// <returns>The first and the last line (0-based) of each part, with its new text, or null when it goes.</returns>
    internal static IReadOnlyList<(int First, int Last, string? Text)> Without(IReadOnlyList<string> lines, string block)
    {
        List<(int First, int Last, string? Text)> parts = [];
        foreach (Place at in Places(lines))
        {
            if (at.Older)
            {
                if (OlderGroup(lines[at.First]) is not { } older || older.Members.RemoveAll(m => m == block) == 0) continue;
                parts.Add((at.First, at.First, older.Members.Count < 2 ? null : ViewLines.LegacyGroup + ViewLines.JsJson(older.ToJson())));
                continue;
            }

            List<(int Index, string Name)> members = [.. Rows(lines, at).Where(r => r.Kind == RowKind.Member).Select(r => (r.Index, r.Key))];
            if (members.TrueForAll(m => m.Name != block)) continue;
            if (members.Count(m => m.Name != block) < 2) parts.Add((at.First, at.Last, null));
            else parts.AddRange(members.Where(m => m.Name == block).Select(m => (m.Index, m.Index, (string?)null)));
        }

        if (parts.Count == 0 || ViewBlockLines.Find(lines) is not { } view) return parts;
        HashSet<int> gone = [.. parts.SelectMany(p => Enumerable.Range(p.First, p.Last - p.First + 1))];
        if (view.Inner.Any(v => !gone.Contains(v.Index) && lines[v.Index].Trim().Length > 0)) return parts;
        int first = view.Open > 0 && lines[view.Open - 1].Trim().Length == 0 ? view.Open - 1 : view.Open;
        return [.. parts.Where(p => p.First < view.Open || p.First > view.Close), (first, view.Close, null)];
    }

    private static void Remove(List<string> lines, string id)
    {
        foreach (Place p in Places(lines).AsEnumerable().Reverse().Where(p => p.Id == id)) lines.RemoveRange(p.First, p.Last - p.First + 1);
    }

    // the groups of the text, read as ViewLines.Parse reads them
    private static List<Place> Places(IReadOnlyList<string> lines)
    {
        List<Place> places = [];
        bool inView = false;
        string? id = null;
        int first = 0;
        for (int i = 0; i < lines.Count; i++)
        {
            string row = ViewLines.JsTrim(lines[i]);
            if (!inView)
            {
                if (row == "view {") inView = true;
                else if (OlderGroup(row) is { } older) places.Add(new Place(older.Id, i, i));
                continue;
            }

            if (row == "}")
            {
                if (id is null) inView = false;
                else places.Add(new Place(id, first, i));
                id = null;
            }
            else if (id is null && !row.StartsWith('#') && ViewLines.LineWords(row) is ["group", var name, "{", ..])
            {
                id = name;
                first = i;
            }
        }

        return places;
    }

    private static ViewGroup? OlderGroup(string line)
    {
        string row = ViewLines.JsTrim(line);
        if (!row.StartsWith(ViewLines.LegacyGroup, StringComparison.Ordinal)) return null;
        ViewData read = ViewLines.Parse(row);
        return read.Groups.Count == 1 ? read.GroupList[0] : null;
    }

    // what each line inside a group is about: a member (its name), a field (its key) or a label (the key of the line it names)
    private static List<(int Index, RowKind Kind, string Key)> Rows(IReadOnlyList<string> lines, Place at)
    {
        List<(int, RowKind, string)> rows = [];
        for (int i = at.First + 1; i < at.Last; i++)
        {
            string row = ViewLines.JsTrim(lines[i]);
            List<string> w = row.StartsWith('#') ? [] : ViewLines.LineWords(row) ?? [];
            if (w.Count == 0) rows.Add((i, RowKind.Other, string.Empty));
            else if (w[0] == "member" && w.Count > 1) rows.Add((i, RowKind.Member, w[1]));
            else if (w[0] == "label" && w.Count > 1) rows.Add((i, RowKind.Label, w[1]));
            else rows.Add((i, RowKind.Field, w[0]));
        }

        return rows;
    }

    private static void Change(List<string> lines, Place at, ViewGroup old, ViewGroup next)
    {
        List<(int Index, RowKind Kind, string Key)> rows = Rows(lines, at);
        string indent = rows.Find(r => r.Kind != RowKind.Other) is { Index: > 0 } entry ? Indent(lines[entry.Index]) : "    ";
        SortedDictionary<int, List<string>> added = [];   // new lines, before the line of that number
        HashSet<int> gone = [];
        void After(Func<RowKind, string, bool> isIt, string line)
        {
            int before = rows.FindLastIndex(r => isIt(r.Kind, r.Key)) is >= 0 and var last ? rows[last].Index + 1 : at.First + 1;
            if (!added.TryGetValue(before, out List<string>? here)) added[before] = here = [];
            here.Add(indent + line);
        }

        // the members: the lines of the ones that go, and the new ones after the last member (or the title)
        gone.UnionWith(rows.Where(r => r.Kind == RowKind.Member && !next.Members.Contains(r.Key)).Select(r => r.Index));
        foreach (string m in next.Members.Where(m => !old.Members.Contains(m)))
        {
            After((kind, key) => kind == RowKind.Member || (kind == RowKind.Field && key == "title"), "member " + ViewLines.Word(m));
        }


        void Entries(RowKind kind, IReadOnlyDictionary<string, JsonNode?> was, IReadOnlyDictionary<string, JsonNode?> now, Func<string, JsonNode?, string> line, Func<RowKind, string, bool> isBefore)
        {
            gone.UnionWith(rows.Where(r => r.Kind == kind && was.ContainsKey(r.Key) && !now.ContainsKey(r.Key)).Select(r => r.Index));
            foreach ((string key, JsonNode? value) in now)
            {
                if (was.TryGetValue(key, out JsonNode? before) && ViewLines.JsJson(before) == ViewLines.JsJson(value)) continue;
                int has = rows.FindLastIndex(r => r.Kind == kind && r.Key == key);   // the last one counts
                if (has < 0) After(isBefore, line(key, value));
                else lines[rows[has].Index] = Indent(lines[rows[has].Index]) + line(key, value);
            }
        }

        Entries(RowKind.Field, old.Fields, next.Fields, (key, value) => key + " " + ViewLines.JsJson(value), (kind, _) => kind is RowKind.Member or RowKind.Field);
        Entries(RowKind.Label, Labels(old), Labels(next), (key, value) => "label " + ViewLines.JsString(key) + " " + ViewLines.JsJson(value), (kind, _) => kind != RowKind.Other);
        for (int i = at.Last; i > at.First; i--)
        {
            if (gone.Contains(i)) lines.RemoveAt(i);
            if (added.TryGetValue(i, out List<string>? here)) lines.InsertRange(i, here);
        }
    }

    private static string Indent(string line) => line[..(line.Length - line.TrimStart().Length)];

    private static OrderedDictionary<string, JsonNode?> Labels(ViewGroup g) => g.Labels ?? new(StringComparer.Ordinal);
}
