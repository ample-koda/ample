namespace Ample.Serendipity;

/// <summary>A branch as the Branches tab draws it.</summary>
/// <param name="Line">The branch.</param>
/// <param name="Parent">The box its line comes from, or null for a root.</param>
/// <param name="X">The left edge.</param>
/// <param name="Y">The top edge.</param>
/// <param name="Tip">The newest revision, or null when it is not in the history.</param>
/// <param name="Dots">The latest revisions of the branch, oldest first.</param>
/// <param name="HasChildren">Whether branches were forked from it (that are shown).</param>
/// <param name="Folded">Whether its branches are folded away.</param>
/// <param name="OnPath">Whether it is on the path from the root to the chosen branch.</param>
/// <param name="Match">Whether the search found it; null when nothing is searched.</param>
public sealed record BranchBox(
    OutlineLine Line, string? Parent, double X, double Y, OutlineNode? Tip, IReadOnlyList<OutlineNode> Dots,
    bool HasChildren, bool Folded, bool OnPath, bool? Match)
{
    /// <summary>Gets the branch that has everything of this one through a merge, or null.</summary>
    public string? MergedInto { get; init; }
}

/// <summary>The tree of the Branches tab, laid out (the twin of <c>branchTree</c> in <c>web/app/history-layout.js</c>): one row per branch, one column per level.</summary>
/// <param name="Boxes">The branches from top to bottom.</param>
/// <param name="Width">The width of the drawing.</param>
/// <param name="Height">The height of the drawing.</param>
public sealed record BranchTree(IReadOnlyList<BranchBox> Boxes, double Width, double Height)
{
    /// <summary>The width of a box.</summary>
    public const double BoxWidth = 220;

    /// <summary>The height of a box.</summary>
    public const double BoxHeight = 112;

    /// <summary>The most dots a box shows.</summary>
    public const int MaxDots = 8;

    private const double Margin = 20, LevelWidth = 260, RowHeight = 130;

    /// <summary>Lays the branches out.</summary>
    /// <param name="model">The history.</param>
    /// <param name="chosen">The chosen branch (its path to the root is marked).</param>
    /// <param name="folded">The branches whose own branches are folded away.</param>
    /// <param name="withDropped">Whether dropped branches are shown.</param>
    /// <param name="query">The search: a part of a name or of the message of the tip.</param>
    /// <returns>The tree.</returns>
    public static BranchTree Of(HistoryModel model, string? chosen, IReadOnlySet<string> folded, bool withDropped, string? query)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(folded);
        string needle = (query ?? string.Empty).Trim();
        HashSet<string> path = model.Line(chosen) is null ? [] : [.. model.Chain(chosen!)];
        List<BranchBox> boxes = [];
        void Walk(OutlineLine line, string? parent, int depth)
        {
            OutlineNode? tip = model.Node(line.Head);
            List<OutlineLine> children = ShownChildren(model, line.Name, withDropped);
            bool shut = folded.Contains(line.Name) && children.Count > 0;
            bool? match = needle.Length == 0 ? null
                : line.Name.Contains(needle, StringComparison.OrdinalIgnoreCase) || tip?.Message.Contains(needle, StringComparison.OrdinalIgnoreCase) == true;
            boxes.Add(new BranchBox(
                line, parent, Margin + (depth * LevelWidth), Margin + (boxes.Count * RowHeight), tip, [.. model.NodesOf(line.Name).TakeLast(MaxDots)],
                children.Count > 0, shut, path.Contains(line.Name), match)
            {
                MergedInto = model.MergedInto(line.Name),
            });
            if (shut) return;
            foreach (OutlineLine child in children) Walk(child, line.Name, depth + 1);
        }

        foreach (OutlineLine root in model.Lines.Where(l => Shown(l, withDropped) && ShownParent(model, l.Name, withDropped) is null)) Walk(root, null, 0);
        return new BranchTree(
            boxes,
            boxes.Count == 0 ? 0 : boxes.Max(b => b.X) + LevelWidth + Margin,
            boxes.Count == 0 ? 0 : boxes.Max(b => b.Y) + RowHeight + Margin);
    }

    /// <summary>The branches that have branches of their own (what "Fold all" folds).</summary>
    /// <param name="model">The history.</param>
    /// <param name="withDropped">Whether dropped branches count.</param>
    /// <returns>The names.</returns>
    public static IReadOnlyList<string> Foldable(HistoryModel model, bool withDropped)
    {
        ArgumentNullException.ThrowIfNull(model);
        return [.. model.Lines.Where(l => ShownChildren(model, l.Name, withDropped).Count > 0).Select(l => l.Name)];
    }

    /// <summary>Finds the box of a branch.</summary>
    /// <param name="name">The branch.</param>
    /// <returns>The box, or null when it is folded away or not shown.</returns>
    public BranchBox? Box(string? name) => Boxes.FirstOrDefault(b => b.Line.Name == name);

    /// <summary>Where an arrow key goes: up and down through the boxes, left to the parent and right to the first branch forked from it.</summary>
    /// <param name="from">The branch that has the focus.</param>
    /// <param name="step">The key.</param>
    /// <returns>The branch to go to, or null to stay.</returns>
    public string? Next(string? from, BranchStep step)
    {
        int at = Boxes.ToList().FindIndex(b => b.Line.Name == from);
        if (at < 0) return Boxes.Count > 0 ? Boxes[0].Line.Name : null;
        return step switch
        {
            BranchStep.Up => at > 0 ? Boxes[at - 1].Line.Name : null,
            BranchStep.Down => at + 1 < Boxes.Count ? Boxes[at + 1].Line.Name : null,
            BranchStep.Out => Boxes[at].Parent,
            _ => Boxes.FirstOrDefault(b => b.Parent == from)?.Line.Name,
        };
    }

    private static bool Shown(OutlineLine line, bool withDropped) => withDropped || !line.Archived;

    // a branch whose parent was dropped still exists: it hangs under the nearest branch that is shown
    private static string? ShownParent(HistoryModel model, string name, bool withDropped)
    {
        string? parent = model.Parent(name);
        while (parent is not null && model.Line(parent) is { } line && !Shown(line, withDropped)) parent = model.Parent(parent);
        return parent;
    }

    private static List<OutlineLine> ShownChildren(HistoryModel model, string name, bool withDropped) =>
        [.. model.Lines.Where(l => Shown(l, withDropped) && ShownParent(model, l.Name, withDropped) == name)];
}

/// <summary>An arrow key in the tree of branches.</summary>
public enum BranchStep
{
    /// <summary>The box above.</summary>
    Up,

    /// <summary>The box below.</summary>
    Down,

    /// <summary>The branch it was forked from.</summary>
    Out,

    /// <summary>The first branch forked from it.</summary>
    In,
}

/// <summary>A piece of a line between a revision and the next place of the graph.</summary>
/// <param name="From">The lane it starts in.</param>
/// <param name="To">The lane it ends in.</param>
/// <param name="Branch">The branch whose colour it has.</param>
/// <param name="Dashed">Whether revisions between the two are left out.</param>
public sealed record RevisionLink(int From, int To, string Branch, bool Dashed)
{
    /// <summary>Gets a value indicating whether it is the line of a merge: from the checkpoint of the other branch to the one it came into.</summary>
    public bool Merge { get; init; }
}

/// <summary>A revision in the graph: its lane, the lines that leave its place, and its marks.</summary>
/// <param name="Node">The revision.</param>
/// <param name="Branch">Its branch, or null when no branch reaches it any more.</param>
/// <param name="Lane">Its lane.</param>
/// <param name="Links">The lines from this place to the next one.</param>
/// <param name="Here">Whether the project is at this revision.</param>
/// <param name="Studio">Whether studio is at this revision.</param>
/// <param name="Dropped">Whether its branch was dropped.</param>
/// <param name="Tags">The tags on it.</param>
/// <param name="Above">Whether its label is drawn above the dot (every other one, so a label has the room of two).</param>
public sealed record GraphSlot(
    OutlineNode Node, string? Branch, int Lane, IReadOnlyList<RevisionLink> Links, bool Here, bool Studio, bool Dropped, IReadOnlyList<string> Tags, bool Above)
{
    /// <summary>Gets a value indicating whether it is the last place of the graph.</summary>
    public bool Last { get; init; }

    /// <summary>Gets the revision its line runs to (the nearest one before it that is drawn), or null.</summary>
    public string? Parent { get; init; }

    /// <summary>Gets a value indicating whether revisions between it and <see cref="Parent"/> are left out.</summary>
    public bool Dashed { get; init; }

    /// <summary>Gets the revision of the other branch that was merged in (the nearest one that is drawn), or null.</summary>
    public string? Merged { get; init; }

    /// <summary>Gets a value indicating whether revisions between it and <see cref="Merged"/> are left out.</summary>
    public bool MergedDashed { get; init; }

    /// <summary>Gets what a screen reader says and the list shows on a hover.</summary>
    public string Name => $"Checkpoint {HistoryModel.ShortId(Node.NodeId)}: {Node.Message} ({Branch ?? "no branch"})";

    /// <summary>Gets the branches that start here and have no checkpoint of their own yet.</summary>
    public IReadOnlyList<string> Starts { get; init; } = [];

    /// <summary>Gets the labels at the dot: the start of the message, then the branches that start here and the tags.</summary>
    public IReadOnlyList<string> Labels =>
        [Node.Message.Length > 21 ? Node.Message[..20] + "…" : Node.Message, .. Starts.Select(b => "branch " + b), .. Tags.Select(t => "tag " + t)];

    /// <summary>Gets a value indicating whether AMPLE made it by itself before a switch.</summary>
    public bool Automatic => Node.Kind == HistoryModel.AutomaticKind;

    /// <summary>Gets the second line of the list view: the id, what the revision is, and its time.</summary>
    public string Meta
    {
        get
        {
            IEnumerable<string?> labels =
            [
                Branch ?? "no branch", .. Starts.Select(b => "branch: " + b), Here ? "here" : null, Studio ? "★ studio" : null, Node.ReduxRef,
                .. Tags.Select(t => "tag: " + t),
            ];
            return $"{HistoryModel.ShortId(Node.NodeId)}  {string.Join(" · ", labels.OfType<string>())}  ·  {HistoryModel.TimeText(Node.At)}";
        }
    }
}

/// <summary>
/// The graph of revisions, laid out for the history graph (the twin of <c>revisionGraph</c> in <c>web/app/history-layout.js</c>): a place per
/// revision and a lane per branch. Each place knows the lines to the next one, so a view draws only the places it shows.
/// </summary>
/// <param name="Slots">The revisions in the order they are drawn.</param>
/// <param name="Lanes">The branch of each lane (an empty name for revisions that no branch reaches).</param>
public sealed record HistoryGraph(IReadOnlyList<GraphSlot> Slots, IReadOnlyList<string> Lanes)
{
    /// <summary>Lays the revisions out.</summary>
    /// <param name="model">The history.</param>
    /// <param name="advanced">Whether every revision is shown, also of dropped branches.</param>
    /// <param name="newestFirst">Whether the newest revision comes first (the list view); otherwise the oldest does (the graph).</param>
    /// <param name="only">The revisions that are shown and no others (a search looks in all of them), or null.</param>
    /// <returns>The graph.</returns>
    public static HistoryGraph Of(HistoryModel model, bool advanced, bool newestFirst, IReadOnlySet<string>? only = null)
    {
        ArgumentNullException.ThrowIfNull(model);
        List<OutlineNode> nodes = [.. only is null ? model.VisibleNodes(advanced) : model.History.Nodes.Where(n => only.Contains(n.NodeId))];
        if (newestFirst) nodes.Reverse();
        HashSet<string> used = [.. nodes.Select(n => model.LineOf(n.NodeId) ?? string.Empty)];
        List<string> lanes = [.. model.Lines.Select(l => l.Name).Where(used.Contains)];
        if (used.Contains(string.Empty)) lanes.Add(string.Empty);   // revisions that were left behind (their tag or branch is gone) keep a lane of their own
        Dictionary<string, int> laneOf = lanes.Select((name, i) => (name, i)).ToDictionary(p => p.name, p => p.i, StringComparer.Ordinal);
        Dictionary<string, int> place = new(StringComparer.Ordinal);
        for (int i = 0; i < nodes.Count; i++) place.TryAdd(nodes[i].NodeId, i);
        List<RevisionLink>[] links = [.. nodes.Select(_ => new List<RevisionLink>())];
        (string? Id, bool Dashed)[] parents = new (string?, bool)[nodes.Count], merged = new (string?, bool)[nodes.Count];
        for (int i = 0; i < nodes.Count; i++)
        {
            string branch = model.LineOf(nodes[i].NodeId) ?? string.Empty;
            (OutlineNode? parent, bool skipped) = Drawn(nodes[i].ParentId);
            merged[i] = MergeLine(i, parent?.NodeId);
            if (parent is null) continue;
            parents[i] = (parent.NodeId, skipped);
            int mine = laneOf[branch], from = laneOf[model.LineOf(parent.NodeId) ?? string.Empty], at = place[parent.NodeId];
            // the line runs in the lane of the child and turns to the lane of the parent right next to the parent
            if (at < i)
            {
                for (int c = at; c < i; c++) Add(links[c], new RevisionLink(c == at ? from : mine, mine, branch, skipped));
            }
            else
            {
                for (int c = i; c < at; c++) Add(links[c], new RevisionLink(mine, c == at - 1 ? from : mine, branch, skipped));
            }
        }

        // the nearest revision on the way back that has a place
        (OutlineNode? Node, bool Skipped) Drawn(string? id)
        {
            OutlineNode? node = model.Node(id);
            bool skipped = false;
            for (; node is not null && !place.ContainsKey(node.NodeId); node = model.Node(node.ParentId)) skipped = true;
            return (node, skipped);
        }

        // the line of a merge runs in the lane of the other branch and turns right next to the revision it came into
        (string? Id, bool Dashed) MergeLine(int i, string? parent)
        {
            (OutlineNode? other, bool skipped) = nodes[i].OtherId is { } id ? Drawn(id) : (null, false);
            if (other is null || other.NodeId == parent || other.NodeId == nodes[i].NodeId) return (null, false);
            string from = model.LineOf(other.NodeId) ?? string.Empty;
            int mine = laneOf[model.LineOf(nodes[i].NodeId) ?? string.Empty], theirs = laneOf[from], at = place[other.NodeId];
            for (int c = Math.Min(at, i); c < Math.Max(at, i); c++)
            {
                bool turns = at < i ? c == i - 1 : c == i;
                RevisionLink link = !turns ? new(theirs, theirs, from, skipped) : at < i ? new(theirs, mine, from, skipped) : new(mine, theirs, from, skipped);
                Add(links[c], link with { Merge = true });
            }

            return (other.NodeId, skipped);
        }

        return new HistoryGraph(
            [
                .. nodes.Select((n, i) => new GraphSlot(
                    n, model.LineOf(n.NodeId), laneOf[model.LineOf(n.NodeId) ?? string.Empty], links[i], n.NodeId == model.HereId, n.NodeId == model.StudioId,
                    model.IsArchived(n.NodeId), model.TagsAt(n.NodeId), i % 2 == 1)
                    {
                        Last = i == nodes.Count - 1,
                        Starts = model.StartingAt(n.NodeId),
                        Parent = parents[i].Id,
                        Dashed = parents[i].Dashed,
                        Merged = merged[i].Id,
                        MergedDashed = merged[i].Dashed,
                    }),
            ],
            lanes);
    }

    private static void Add(List<RevisionLink> links, RevisionLink link)
    {
        if (!links.Contains(link)) links.Add(link);   // two forks from one revision share the way to their lanes only when they are the same line
    }
}

/// <summary>What the detail pane says about a revision (the twin of <c>revisionFacts</c> and <c>goButton</c> in <c>web/app/history-layout.js</c>).</summary>
public static class RevisionDetail
{
    /// <summary>What a revision holds and what it does not.</summary>
    public const string Scope = "A checkpoint holds the source files of the project (songs, components, lyrics, sequences, text). "
        + "Audio samples and project settings are not part of it, so going back to it does not bring them back.";

    /// <summary>The facts of a revision.</summary>
    /// <param name="model">The history.</param>
    /// <param name="node">The revision.</param>
    /// <param name="advanced">Whether the ids are shown too.</param>
    /// <returns>The names and the values, in order.</returns>
    public static IReadOnlyList<(string Name, string Value)> Facts(HistoryModel model, OutlineNode node, bool advanced)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(node);
        string? branch = model.LineOf(node.NodeId);
        string isWhat = string.Join(", ", new[] { node.NodeId == model.HereId ? "here" : null, node.NodeId == model.StudioId ? "studio" : null }.OfType<string>());
        List<(string, string)> facts =
        [
            ("message", node.Message),
            ("branch", (branch ?? "none") + (model.HeadOf(branch) == node.NodeId ? " (tip)" : string.Empty) + (model.IsArchived(node.NodeId) ? " (dropped)" : string.Empty)),
            ("kind", node.Kind.Length > 0 ? node.Kind : "-"),
            ("time", HistoryModel.TimeText(node.At)),
            ("files", $"{node.Files} source file{(node.Files == 1 ? string.Empty : "s")}{(node.Reclaimed ? " (their content was removed by a clean-up)" : string.Empty)}"),
            ("AMPLE Redux", node.ReduxRef ?? "-"),
            ("is", isWhat.Length > 0 ? isWhat : "-"),
            ("tags", model.TagsAt(node.NodeId) is { Count: > 0 } tags ? string.Join(", ", tags) : "-"),
        ];
        if (advanced) facts.AddRange([("id", node.NodeId), ("parent", node.ParentId ?? "-")]);
        return facts;
    }

    /// <summary>The Go button of a revision: its text, its tip, and whether there is anywhere to go.</summary>
    /// <param name="go">Where going leads.</param>
    /// <returns>The button.</returns>
    public static (string Label, string Tip, bool Enabled) Go(HistoryGo go)
    {
        ArgumentNullException.ThrowIfNull(go);
        const string Switch = "Switch the open work to the branch that ends at this checkpoint. Open work is saved or put aside first.";
        return go.Kind switch
        {
            HistoryGoKind.Current => ("You are on this branch", "The project is at this checkpoint already.", false),
            HistoryGoKind.One => ("Switch to " + go.Names[0], Switch, true),
            HistoryGoKind.Many => ("Switch to a branch here...", Switch, true),
            _ => ("Create a branch here and switch...", "No branch ends at this checkpoint: a new branch is made from it and you switch to it. Open work is saved or put aside first.", true),
        };
    }

    /// <summary>The files of a revision, each with what happened to it since the revision before.</summary>
    /// <param name="files">The files with the id of their content.</param>
    /// <param name="before">The files of the revision before, or null for the first revision.</param>
    /// <returns>The files by path, the removed ones included.</returns>
    public static IReadOnlyList<(string Path, string Change)> Files(IReadOnlyDictionary<string, string> files, IReadOnlyDictionary<string, string>? before)
    {
        ArgumentNullException.ThrowIfNull(files);
        return
        [
            .. files.Keys.Union(before?.Keys ?? [], StringComparer.Ordinal).Order(StringComparer.Ordinal).Select(path => (path,
                !files.TryGetValue(path, out string? now) ? "removed"
                : before is null || !before.TryGetValue(path, out string? then) ? "added"
                : then == now ? string.Empty : "changed")),
        ];
    }
}
