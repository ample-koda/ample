using System.Globalization;

namespace Ample.Serendipity;

/// <summary>Where "Go here" on a revision leads (the twin of <c>goTargets</c> in <c>web/lib/history-go.mjs</c>).</summary>
public enum HistoryGoKind
{
    /// <summary>The project is on a line that ends at the revision already.</summary>
    Current,

    /// <summary>One other line ends there.</summary>
    One,

    /// <summary>Several other lines end there: the person says which.</summary>
    Many,

    /// <summary>No line ends there: going there needs a new branch.</summary>
    None,
}

/// <summary>The lines "Go here" can switch to.</summary>
/// <param name="Kind">What going there means.</param>
/// <param name="Names">The lines, in the order of the history (empty for <see cref="HistoryGoKind.None"/>).</param>
public sealed record HistoryGo(HistoryGoKind Kind, IReadOnlyList<string> Names);

/// <summary>One choice of a Compare picker.</summary>
/// <param name="Reference">What the history resolves (<c>line:garage</c>, <c>tag:v1</c> or a revision id).</param>
/// <param name="Label">What the picker shows.</param>
public sealed record CompareRef(string Reference, string Label);

/// <summary>
/// What the history views draw, worked out from the project history: which line a revision belongs to, the line a line was forked from, the revisions
/// to show, the choices of Compare. The C# twin of <c>web/app/history-model.js</c>, <c>web/lib/history-go.mjs</c> and <c>web/lib/peek-songs.mjs</c>;
/// the vectors in <c>spec-tests/history-model</c> are read by the tests of both. No WPF and no files, so it runs anywhere.
/// </summary>
public sealed class HistoryModel
{
    private const int RecentNodes = 14;       // the revisions the recent view always shows
    private const int RecentComparable = 20;  // the plain revisions Compare lists next to every checkpoint
    private readonly Dictionary<string, OutlineNode> byId = new(StringComparer.Ordinal);
    private readonly Dictionary<string, OutlineLine> lineByName = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> lineOf = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<string>> tagsAt = new(StringComparer.Ordinal);
    private readonly Dictionary<string, OutlineNode> firstOfLine = new(StringComparer.Ordinal);

    /// <summary>Initializes a new instance of the <see cref="HistoryModel"/> class.</summary>
    /// <param name="history">The history as it was read.</param>
    public HistoryModel(OutlineHistory history)
    {
        History = history ?? throw new ArgumentNullException(nameof(history));
        foreach (OutlineNode n in history.Nodes) byId.TryAdd(n.NodeId, n);
        // the names in the order of the web's byName (web/lib/fuzzy.mjs); equal ones keep their place
        Lines = [.. history.Lines.OrderBy(Rank).ThenBy(l => l.Name, StringComparer.OrdinalIgnoreCase)];
        foreach (OutlineLine line in Lines)
        {
            lineByName.TryAdd(line.Name, line);
            for (string? id = line.Head; !string.IsNullOrEmpty(id) && lineOf.TryAdd(id, line.Name); id = Node(id)?.ParentId)
            {
                // each line claims the revisions before its head that no line before it claimed
            }
        }

        foreach (OutlineTag tag in history.Tags)
        {
            if (!tagsAt.TryGetValue(tag.NodeId, out List<string>? names)) tagsAt[tag.NodeId] = names = [];
            names.Add(tag.Name);
        }

        foreach (OutlineNode n in history.Nodes)
        {
            if (LineOf(n.NodeId) is { } name) firstOfLine.TryAdd(name, n);
        }
    }

    /// <summary>Gets the history the model was made from.</summary>
    public OutlineHistory History { get; }

    /// <summary>Gets the lines: studio, garage, then the others by name.</summary>
    public IReadOnlyList<OutlineLine> Lines { get; }

    /// <summary>Gets the revision the project is at (the head of the current line), or null.</summary>
    public string? HereId => HeadOf(History.Current);

    /// <summary>Gets the revision studio is at, or null.</summary>
    public string? StudioId => HeadOf("studio");

    // the order of the web's list of songs (localeCompare in web/lib/peek-songs.mjs): by letter, capitals next to their small letter
    private static StringComparer NameOrder { get; } = StringComparer.Create(CultureInfo.InvariantCulture, CompareOptions.None);

    /// <summary>The short form of a revision id: eight characters without "node:", or "-" when there is none.</summary>
    /// <param name="id">The id.</param>
    /// <returns>The short id.</returns>
    public static string ShortId(string? id)
    {
        if (string.IsNullOrEmpty(id)) return "-";
        string bare = id.StartsWith("node:", StringComparison.Ordinal) ? id[5..] : id;
        return bare.Length > 8 ? bare[..8] : bare;
    }

    /// <summary>What the samples of a checkpoint are now: "Not as in that checkpoint: kick.wav is missing, bass.wav is another file.", or nothing.</summary>
    /// <param name="changes">The samples that are gone or changed.</param>
    /// <param name="most">The most names.</param>
    /// <returns>The sentence, or an empty text.</returns>
    public static string SamplesText(IReadOnlyList<Ample.Storage.History.FileChange> changes, int most = 3)
    {
        ArgumentNullException.ThrowIfNull(changes);
        if (changes.Count == 0) return string.Empty;
        IEnumerable<string> names = changes.Take(most).Select(c => c.Path + (c.Change == "removed" ? " is missing" : " is another file"));
        string more = changes.Count > most ? FormattableString.Invariant($", and {changes.Count - most} more") : string.Empty;
        return "Not as in that checkpoint: " + string.Join(", ", names) + more + ".";
    }

    /// <summary>A time of the history in the time of this computer, cut to minutes ("2026-12-22 10:16"), or "-". The history itself keeps UTC.</summary>
    /// <param name="at">The time.</param>
    /// <param name="zone">The time zone, or null for the one of this computer.</param>
    /// <returns>The text.</returns>
    public static string TimeText(string? at, TimeZoneInfo? zone = null)
    {
        if (string.IsNullOrEmpty(at)) return "-";
        if (at.Contains('T', StringComparison.Ordinal) && DateTimeOffset.TryParse(at, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out DateTimeOffset moment))
        {
            return TimeZoneInfo.ConvertTime(moment, zone ?? TimeZoneInfo.Local).ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
        }

        string cut = at.Length > 16 ? at[..16] : at;
        int t = cut.IndexOf('T', StringComparison.Ordinal);
        return t < 0 ? cut : $"{cut[..t]} {cut[(t + 1)..]}";
    }

    /// <summary>The songs of a revision in the order Look only offers them: the open song first when the revision has it, then the others by name.</summary>
    /// <param name="paths">The files of the revision.</param>
    /// <param name="current">The project path of the open song, or null.</param>
    /// <returns>The song paths.</returns>
    public static IReadOnlyList<string> PeekSongs(IEnumerable<string>? paths, string? current)
    {
        List<string> songs =
        [
            .. (paths ?? []).Where(p => p.EndsWith(".amplet", StringComparison.OrdinalIgnoreCase)).OrderBy(p => p, NameOrder).ThenBy(p => p, StringComparer.Ordinal),
        ];
        return current is not null && songs.Remove(current) ? [current, .. songs] : songs;
    }

    /// <summary>Finds a revision.</summary>
    /// <param name="nodeId">The id.</param>
    /// <returns>The revision, or null.</returns>
    public OutlineNode? Node(string? nodeId) => nodeId is not null && byId.TryGetValue(nodeId, out OutlineNode? n) ? n : null;

    /// <summary>Finds a line.</summary>
    /// <param name="name">The name.</param>
    /// <returns>The line, or null.</returns>
    public OutlineLine? Line(string? name) => name is not null && lineByName.TryGetValue(name, out OutlineLine? l) ? l : null;

    /// <summary>The newest revision of a line, or null when there is no such line.</summary>
    /// <param name="name">The line.</param>
    /// <returns>The revision id.</returns>
    public string? HeadOf(string? name) => Line(name)?.Head;

    /// <summary>The line a revision belongs to, or null when no line reaches it.</summary>
    /// <param name="nodeId">The revision.</param>
    /// <returns>The name of the line.</returns>
    public string? LineOf(string? nodeId) => nodeId is not null && lineOf.TryGetValue(nodeId, out string? name) ? name : null;

    /// <summary>The revision an AMPLE Redux record belongs to: the one it made, or else the first one that was made after it (that one holds what the step changed).</summary>
    /// <param name="sequence">The number of the record.</param>
    /// <returns>The revision and whether the record made it, or null when no revision came after it.</returns>
    public (string NodeId, bool Exact)? RevisionOf(long sequence)
    {
        OutlineNode? at = History.Nodes.Where(n => n.Redux >= sequence).MinBy(n => n.Redux);
        return at is null ? null : (at.NodeId, at.Redux == sequence);
    }

    /// <summary>Whether a revision belongs to a line that was dropped.</summary>
    /// <param name="nodeId">The revision.</param>
    /// <returns>True when its line is archived.</returns>
    public bool IsArchived(string? nodeId) => Line(LineOf(nodeId))?.Archived == true;

    /// <summary>The tags on a revision.</summary>
    /// <param name="nodeId">The revision.</param>
    /// <returns>The names.</returns>
    public IReadOnlyList<string> TagsAt(string? nodeId) => nodeId is not null && tagsAt.TryGetValue(nodeId, out List<string>? names) ? names : [];

    /// <summary>The revisions that belong to a line, oldest first.</summary>
    /// <param name="name">The line.</param>
    /// <returns>The revisions.</returns>
    public IReadOnlyList<OutlineNode> NodesOf(string name) => [.. History.Nodes.Where(n => LineOf(n.NodeId) == name)];

    /// <summary>The kind of a checkpoint that AMPLE made by itself before a switch of branch.</summary>
    public const string AutomaticKind = "auto";

    private const string MergeKind = "merge";

    /// <summary>
    /// The revisions to draw: all of them in the advanced view, otherwise the recent ones and what matters (tips, studio, here, tags, the first). An automatic one is
    /// left out unless it matters.
    /// </summary>
    /// <param name="advanced">Whether the advanced view is on.</param>
    /// <returns>The revisions, oldest first.</returns>
    public IReadOnlyList<OutlineNode> VisibleNodes(bool advanced)
    {
        if (advanced) return History.Nodes;
        HashSet<string> tips = new(Lines.Where(l => !l.Archived).Select(l => l.Head), StringComparer.Ordinal);
        bool Matters(OutlineNode n) =>
            tips.Contains(n.NodeId) || n.NodeId == StudioId || n.NodeId == HereId || tagsAt.ContainsKey(n.NodeId) || n.ParentId is null;
        List<OutlineNode> nodes = [.. History.Nodes.Where(n => !IsArchived(n.NodeId) && (n.Kind != AutomaticKind || Matters(n)))];
        return [.. nodes.Where((n, i) => i >= nodes.Count - RecentNodes || Matters(n))];
    }

    /// <summary>The line a line was forked from (the line of the parent of its first revision), or null.</summary>
    /// <param name="name">The line.</param>
    /// <returns>The parent line.</returns>
    public string? Parent(string name)
    {
        // a line that has no revision of its own yet starts at a revision that belongs to another line
        string? owner = firstOfLine.TryGetValue(name, out OutlineNode? first) ? LineOf(first.ParentId) : LineOf(HeadOf(name));
        return owner == name ? null : owner;
    }

    /// <summary>The branches that start at a revision of another branch and have no revision of their own yet.</summary>
    /// <param name="nodeId">The revision.</param>
    /// <returns>The names, in the order of <see cref="Lines"/>.</returns>
    public IReadOnlyList<string> StartingAt(string nodeId) => [.. Lines.Where(l => !l.Archived && l.Head == nodeId && LineOf(nodeId) != l.Name).Select(l => l.Name)];

    /// <summary>The branch that the newest checkpoint of a branch was merged into, or null when it has something that no merge brought anywhere.</summary>
    /// <param name="name">The branch.</param>
    /// <returns>The name; of several, the branch of the newest merge.</returns>
    public string? MergedInto(string name)
    {
        if (HeadOf(name) is not { } head) return null;
        return History.Nodes.Where(n => n.Kind == MergeKind && n.OtherId == head && !n.Undone).Select(n => Holder(n, name))
            .LastOrDefault(into => into is not null && into != name && Line(into)?.Archived != true);
    }

    // The branch that holds a merge: the one it is drawn on when that one still has it, else the first open branch that has it (the branch it was made on took it
    // back with a restore, or was dropped, and a branch that was made after the merge kept it). A history that does not say who holds it: the branch it is drawn on.
    private string? Holder(OutlineNode merge, string merged)
    {
        string? drawn = LineOf(merge.NodeId);
        if (merge.HeldBy is not { } held) return drawn;
        return drawn is not null && held.Contains(drawn, StringComparer.Ordinal)
            ? drawn
            : Lines.Select(l => l.Name).FirstOrDefault(l => l != merged && held.Contains(l, StringComparer.Ordinal));
    }

    /// <summary>The path from the root line down to a line.</summary>
    /// <param name="name">The line.</param>
    /// <returns>The names, the root first.</returns>
    public IReadOnlyList<string> Chain(string name)
    {
        List<string> chain = [name];
        for (string? p = Parent(name); p is not null && !chain.Contains(p); p = Parent(p)) chain.Insert(0, p);
        return chain;
    }

    /// <summary>The lines forked directly from a line.</summary>
    /// <param name="name">The line.</param>
    /// <param name="withArchived">Whether dropped lines count.</param>
    /// <returns>The names in the order of <see cref="Lines"/>.</returns>
    public IReadOnlyList<string> Children(string name, bool withArchived) =>
        [.. Lines.Where(l => (withArchived || !l.Archived) && Parent(l.Name) == name).Select(l => l.Name)];

    /// <summary>Where "Go here" on a revision leads: the current line wins, a dropped line is never a place to go.</summary>
    /// <param name="nodeId">The revision.</param>
    /// <returns>What going there means.</returns>
    public HistoryGo GoTargets(string nodeId) => GoTargets(History.Lines, nodeId, History.Current);

    /// <summary>Where "Go here" on a revision leads, for a list of lines (see <see cref="GoTargets(string)"/>).</summary>
    /// <param name="lines">The lines.</param>
    /// <param name="nodeId">The revision.</param>
    /// <param name="current">The line the project is on.</param>
    /// <returns>What going there means.</returns>
    public static HistoryGo GoTargets(IEnumerable<OutlineLine> lines, string nodeId, string current)
    {
        string[] here = [.. (lines ?? []).Where(l => l.Head == nodeId && !l.Archived).Select(l => l.Name)];
        if (here.Contains(current)) return new HistoryGo(HistoryGoKind.Current, [current]);
        HistoryGoKind kind = here.Length switch { 0 => HistoryGoKind.None, 1 => HistoryGoKind.One, _ => HistoryGoKind.Many };
        return new HistoryGo(kind, here);
    }

    /// <summary>A reference that cannot be mistaken when a line and a tag share a name: <c>line:NAME</c> or <c>tag:NAME</c>; a revision id stays as it is.</summary>
    /// <param name="reference">The reference.</param>
    /// <returns>The qualified reference (null and empty stay as they are).</returns>
    public string? QualifyRef(string? reference)
    {
        if (string.IsNullOrEmpty(reference) || IsQualified(reference)) return reference;
        if (lineByName.ContainsKey(reference)) return "line:" + reference;
        return History.Tags.Any(t => t.Name == reference) ? "tag:" + reference : reference;
    }

    /// <summary>The revisions Compare lists: every named checkpoint, whatever its age, and the latest twenty of the others, in their order.</summary>
    /// <returns>The revisions.</returns>
    public IReadOnlyList<OutlineNode> ComparableNodes() =>
        [.. History.Nodes.Where((n, i) => i >= History.Nodes.Count - RecentComparable || n.Kind == "checkpoint")];

    /// <summary>The choices of the Compare pickers: the lines, the tags, the revisions, and an older revision that the action which opened Compare named.</summary>
    /// <param name="a">The first reference that was asked for, or null.</param>
    /// <param name="b">The second one, or null.</param>
    /// <returns>The choices.</returns>
    public IReadOnlyList<CompareRef> CompareRefs(string? a, string? b)
    {
        List<CompareRef> refs =
        [
            .. Lines.Select(l => new CompareRef("line:" + l.Name, $"branch {l.Name} (newest checkpoint)")),
            .. History.Tags.Select(t => new CompareRef("tag:" + t.Name, "tag " + t.Name)),
            .. ComparableNodes().Select(Choice),
        ];
        foreach (string? reference in new[] { QualifyRef(a), QualifyRef(b) })
        {
            if (string.IsNullOrEmpty(reference) || refs.Any(r => r.Reference == reference)) continue;
            refs.Add(Node(reference) is { } node ? Choice(node) : new CompareRef(reference, reference));
        }

        return refs;
    }

    /// <summary>The choice of a revision in a picker of Compare.</summary>
    /// <param name="n">The revision.</param>
    /// <returns>The choice.</returns>
    internal static CompareRef Choice(OutlineNode n) => new(n.NodeId, $"{ShortId(n.NodeId)} {n.Message}");

    private static bool IsQualified(string reference) =>
        reference.StartsWith("line:", StringComparison.Ordinal) || reference.StartsWith("tag:", StringComparison.Ordinal);

    private static int Rank(OutlineLine line) => line.Name switch { "studio" => 0, "garage" => 1, _ => 2 };
}
