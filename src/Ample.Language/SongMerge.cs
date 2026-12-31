using System.Text.RegularExpressions;

namespace Ample.Language;

/// <summary>What a merge does with one part of a song.</summary>
public enum SongMergeState
{
    /// <summary>Both sides hold the same, or only this side changed it: it stays as it is here.</summary>
    Stays,

    /// <summary>Only the other side changed it: it comes along.</summary>
    Comes,

    /// <summary>Both sides changed it, each in another way: the person chooses.</summary>
    Choice,
}

/// <summary>One part of a song in a merge: a block with the comment above it, or another line at the top.</summary>
/// <param name="Key">What names the part in all three texts.</param>
/// <param name="What">What the person reads: the name of the block, or the words of the line.</param>
/// <param name="Base">Its text where the branches parted, or null when it was not there.</param>
/// <param name="Mine">Its text on this side, or null when it is not there.</param>
/// <param name="Theirs">Its text on the other side, or null when it is not there.</param>
/// <param name="State">What the merge does with it.</param>
public sealed record SongMergePart(string Key, string What, string? Base, string? Mine, string? Theirs, SongMergeState State)
{
    /// <summary>Gets whether it is the place of a block on the board and not music.</summary>
    public bool IsPlace => Key.StartsWith(SongParts.Layout, StringComparison.Ordinal);
}

/// <summary>
/// Merges two versions of a song part by part: a block, the composition line, a helper. A part that one side changed is taken from that side; a part that both changed is a
/// choice, never a mixture of the two. A block with another name is another block: the old one is removed and the new one added.
/// </summary>
public sealed class SongMerge
{
    private readonly SongParts mine;
    private readonly SongParts theirs;
    private const string OrderKey = "order";

    private SongMerge(SongParts? start, SongParts mine, SongParts theirs)
    {
        this.mine = mine;
        this.theirs = theirs;
        Order = OrderOf(start);
        Parts = [.. mine.Keys.Concat(theirs.Keys.Where(k => !mine.Has(k))).Select(k => PartOf(k, start))];
    }

    /// <summary>Gets the parts that are on one of the two sides, in the order of this side.</summary>
    public IReadOnlyList<SongMergePart> Parts { get; }

    /// <summary>
    /// Gets the order of the parts as a part of its own: moving a block changes no text of it. The texts name the blocks and other lines in their order. When both sides moved
    /// parts, each in another way, it is a choice.
    /// </summary>
    public SongMergePart Order { get; }

    /// <summary>Gets whether the other side only gave the places on the board another order: that comes along and is not worth a word.</summary>
    public bool OrderOfPlacesOnly { get; private set; }

    /// <summary>Compares two versions of a song with the one they came from.</summary>
    /// <param name="start">The song where the branches parted, or null when it was not there: whatever differs is a choice then.</param>
    /// <param name="mine">The song on this side.</param>
    /// <param name="theirs">The song on the other side.</param>
    /// <returns>The merge, or null when one of the texts has no clear parts (a brace that is not closed).</returns>
    public static SongMerge? Of(AmpleDocument? start, AmpleDocument mine, AmpleDocument theirs)
    {
        ArgumentNullException.ThrowIfNull(mine);
        ArgumentNullException.ThrowIfNull(theirs);
        SongParts? s = start is null ? null : SongParts.Of(start);
        if ((start is not null && s is null) || SongParts.Of(mine) is not { } m || SongParts.Of(theirs) is not { } t) return null;
        return new SongMerge(s, m, t);
    }

    /// <summary>Makes the merged song.</summary>
    /// <param name="takesTheirs">For the key of a part that is a choice, or of <see cref="Order"/>: whether the other side is taken.</param>
    /// <returns>The text, with the line ends of this side.</returns>
    public string Text(Func<string, bool> takesTheirs)
    {
        ArgumentNullException.ThrowIfNull(takesTheirs);
        Dictionary<string, string?> chosen = Parts.ToDictionary(
            p => p.Key,
            p => p.State == SongMergeState.Comes || (p.State == SongMergeState.Choice && takesTheirs(p.Key)) ? p.Theirs : p.Mine,
            StringComparer.Ordinal);
        bool orderOfTheirs = Order.State == SongMergeState.Comes || (Order.State == SongMergeState.Choice && takesTheirs(OrderKey));
        (SongParts first, SongParts second) = orderOfTheirs ? (theirs, mine) : (mine, theirs);
        List<string> order = [.. first.Keys];
        string? before = null;
        foreach (string key in second.Keys)
        {
            // a part that only the second song has goes behind the part it follows there
            if (!first.Has(key)) order.Insert(before is null ? 0 : order.IndexOf(before) + 1, key);
            before = key;
        }

        List<string> lines = [];
        foreach (string key in order)
        {
            if (chosen[key] is not { } text) continue;
            lines.AddRange((first.Has(key) ? first : second).Lead(key));
            lines.AddRange(text.Split('\n'));
        }

        lines.AddRange(first.Tail);
        return string.Join(mine.LineEnd, lines);
    }

    private SongMergePart PartOf(string key, SongParts? start)
    {
        string? b = start?.Text(key), m = mine.Text(key), t = theirs.Text(key);
        SongMergeState state = Same(m, t) ? SongMergeState.Stays
            : start is not null && Same(b, t) ? SongMergeState.Stays
            : start is not null && Same(b, m) ? SongMergeState.Comes
            : b is null && t is null ? SongMergeState.Stays
            : b is null && m is null ? SongMergeState.Comes
            : key.StartsWith(SongParts.Layout, StringComparison.Ordinal) ? (m is null ? SongMergeState.Comes : SongMergeState.Stays)   // a place on the board is not worth a question
            : SongMergeState.Choice;
        return new SongMergePart(key, (mine.Has(key) ? mine : theirs).What(key), b, m, t, state);
    }

    private SongMergePart OrderOf(SongParts? start)
    {
        SongMergeState all = StateOf(start, places: true), music = StateOf(start, places: false);
        OrderOfPlacesOnly = all == SongMergeState.Comes && music != SongMergeState.Comes;
        SongMergeState state = all == SongMergeState.Choice ? music : all;   // a place on the board is not worth a question
        return new SongMergePart(OrderKey, "order of the blocks", start is null ? null : Names(start), Names(mine), Names(theirs), state);
    }

    private SongMergeState StateOf(SongParts? start, bool places) =>
        SameOrder(mine, theirs, places) ? SongMergeState.Stays
        : start is null ? SongMergeState.Choice
        : SameOrder(start, theirs, places) ? SongMergeState.Stays
        : SameOrder(start, mine, places) ? SongMergeState.Comes
        : SongMergeState.Choice;

    private static string Names(SongParts song) => string.Join('\n', song.Keys.Where(k => !IsPlaceKey(k)).Select(song.What));

    private static bool IsPlaceKey(string key) => key.StartsWith(SongParts.Layout, StringComparison.Ordinal);

    private static bool Same(string? a, string? b) => a is null || b is null ? a is null && b is null : Plain(a) == Plain(b);

    // spaces at the end of a line are no change
    private static string Plain(string text) => string.Join('\n', text.Split('\n').Select(l => l.TrimEnd()));

    private static bool SameOrder(SongParts a, SongParts b, bool places) =>
        a.Keys.Where(k => b.Has(k) && (places || !IsPlaceKey(k))).SequenceEqual(b.Keys.Where(k => a.Has(k) && (places || !IsPlaceKey(k))));
}

/// <summary>A song cut in its parts, without a gap: the parts with the empty lines before them give the text back.</summary>
internal sealed partial class SongParts
{
    /// <summary>How the key of a layout line starts.</summary>
    public const string Layout = "layout ";

    private readonly Dictionary<string, (string What, string[] Lead, string Text)> parts = new(StringComparer.Ordinal);
    private readonly List<string> keys = [];

    private SongParts(string lineEnd) => LineEnd = lineEnd;

    /// <summary>Gets the keys in the order of the song.</summary>
    public IReadOnlyList<string> Keys => keys;

    /// <summary>Gets the lines after the last part.</summary>
    public IReadOnlyList<string> Tail { get; private set; } = [];

    /// <summary>Gets what ends a line in this text.</summary>
    public string LineEnd { get; }

    /// <summary>Says whether the song has a part.</summary>
    public bool Has(string key) => parts.ContainsKey(key);

    /// <summary>The text of a part, or null when it is not there.</summary>
    public string? Text(string key) => parts.TryGetValue(key, out (string What, string[] Lead, string Text) p) ? p.Text : null;

    /// <summary>What a person calls a part.</summary>
    public string What(string key) => parts[key].What;

    /// <summary>The empty lines before a part.</summary>
    public IReadOnlyList<string> Lead(string key) => parts[key].Lead;

    /// <summary>The text of all parts again.</summary>
    public string Joined() => string.Join(LineEnd, keys.SelectMany(k => parts[k].Lead.Concat(parts[k].Text.Split('\n'))).Concat(Tail));

    /// <summary>Cuts a song.</summary>
    /// <param name="doc">The song.</param>
    /// <returns>The parts, or null when a block or a brace is not closed.</returns>
    public static SongParts? Of(AmpleDocument doc)
    {
        string text = doc.Text.Replace("\r\n", "\n", StringComparison.Ordinal);
        string[] lines = text.Split('\n');
        string[] code = (text.Contains("/*", StringComparison.Ordinal) ? Comments.BlankBlocks(text, out _) : text).Split('\n');
        if (code.Length != lines.Length) return null;
        for (int i = 0; i < code.Length; i++) code[i] = Bare(code[i]);

        Dictionary<int, (int End, string Key, string What)> known = [];
        foreach (BlockNode b in doc.Blocks)
        {
            if (b.CloseLine < b.Line || b.CloseLine >= lines.Length) return null;
            known.TryAdd(b.Line, (b.CloseLine, "block " + b.Name, b.Name));
        }

        foreach (ComponentDefinition c in doc.Components) known.TryAdd(c.StartLine, (c.EndLine, "component " + c.Name + " " + c.Version, c.Name));
        SongParts found = new(doc.Text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n");
        int at = 0, lead = 0;
        while (at < lines.Length)
        {
            if (lines[at].Trim().Length == 0)
            {
                at++;
                continue;
            }

            int start = at;
            while (at < lines.Length && !known.ContainsKey(at) && code[at].Length == 0 && lines[at].Trim().Length > 0) at++;   // the comment above it belongs to it
            bool comment = at >= lines.Length || (lines[at].Trim().Length == 0 && !known.ContainsKey(at));
            (int end, string key, string what) = comment ? (at - 1, string.Empty, "comment")
                : known.TryGetValue(at, out (int End, string Key, string What) part) ? part
                : Statement(code, lines, at, known.ContainsKey);
            if (end < 0) return null;
            string words = string.Join('\n', lines[start..(end + 1)]);
            found.Add(key.Length > 0 ? key : "text " + words, what, lines[lead..start], words);
            at = lead = end + 1;
        }

        found.Tail = lines[lead..];
        return found;
    }

    private void Add(string key, string what, string[] lead, string text)
    {
        string own = key;
        for (int n = 2; parts.ContainsKey(own); n++) own = FormattableString.Invariant($"{key} #{n}");
        parts[own] = (what, lead, text);
        keys.Add(own);
    }

    // a line at the top that is no block: up to where its brackets close, with the indented lines and the pipes below it; the end is -1 when they do not close.
    // A block or a component that the parser found is never one of those lines, however it is indented: it is a part of its own
    private static (int End, string Key, string What) Statement(string[] code, string[] lines, int at, Func<int, bool> starts)
    {
        int depth = 0, end = at;
        for (int i = at; ; i++)
        {
            if (i >= code.Length) return (-1, string.Empty, string.Empty);
            depth += code[i].Count(c => c is '{' or '(' or '[') - code[i].Count(c => c is '}' or ')' or ']');
            end = i;
            if (depth > 0) continue;
            if (i + 1 >= code.Length || code[i + 1].Length == 0 || starts(i + 1) || !(char.IsWhiteSpace(lines[i + 1][0]) || code[i + 1][0] == '|')) break;
        }

        string line = lines[at].Trim();
        Match named = Named().Match(line);
        string word = Word().Match(line).Value;
        string what = line.Length > 60 ? line[..59] + "…" : line;
        return word switch
        {
            "layout" when LayoutOf().Match(line) is { Success: true } l => (end, Layout + l.Groups[1].Value, line),
            "ample" or "composition" or "features" or "lint" or "project" or "settings" or "timeline" or "view" => (end, "line " + word, word + " line"),
            _ => (end, named.Success ? "named " + named.Value : string.Empty, named.Success ? named.Value : what),
        };
    }

    // the line without its comment and its texts, so a brace in them does not count
    private static string Bare(string line) => Strings().Replace(NotePipeline.StripComments(line), "\"\"").Trim();

    [GeneratedRegex("\"[^\"]*\"")]
    private static partial Regex Strings();

    [GeneratedRegex("^[A-Za-z][A-Za-z-]*")]
    private static partial Regex Word();

    [GeneratedRegex("^layout\\s+(\"[^\"]*\"|\\S+)")]
    private static partial Regex LayoutOf();

    [GeneratedRegex("^(?:dynamic\\s+|private\\s+|export\\s+)*(?:helper|const|type|ui|use|blob|let|def|embedded\\s+module)\\s+(?:\"[^\"]*\"|[\\w.-]+)")]
    private static partial Regex Named();
}
