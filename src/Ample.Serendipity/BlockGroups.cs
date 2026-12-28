using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>
/// A group of blocks on the board, as the song's view block keeps it (<c>view { group g00 { title "Motifs"  member ...  x 20  y 10 } }</c>), the same groups the web
/// canvas reads and writes (web/app/graph.js).
/// </summary>
/// <param name="Id">The id (group-N for a new one).</param>
/// <param name="Title">The title ("" when the song gives none).</param>
/// <param name="Members">The blocks in it.</param>
/// <param name="Expanded">True when its card shows a small picture of its inside (the web's "show contents").</param>
public sealed record BoardGroup(string Id, string Title, IReadOnlyList<string> Members, bool Expanded = false)
{
    /// <summary>Gets the place of its card, or null when the song gives none (the card then sits at the middle of its blocks).</summary>
    public double? X { get; init; }

    /// <summary>Gets the place of its card, or null when the song gives none.</summary>
    public double? Y { get; init; }

    /// <summary>Gets the names given to its lines, by the web's key of the line (<c>block:output index</c>, or <c>bind:block:input</c>).</summary>
    public IReadOnlyDictionary<string, string> Labels { get; init; } = new Dictionary<string, string>(StringComparer.Ordinal);

    /// <summary>Gets the inputs of blocks inside that were made a line of the group by hand on the web (block, input, type).</summary>
    public IReadOnlyList<(string Block, string Input, string Type)> ExposedIns { get; init; } = [];

    /// <summary>Gets the outputs of blocks inside that were made a line of the group by hand on the web (block, output index, name, type).</summary>
    public IReadOnlyList<(string Block, int Out, string Name, string Type)> ExposedOuts { get; init; } = [];

    /// <summary>Gets where the inputs card and the outputs card sit inside the group, when they were moved.</summary>
    public (double X, double Y)? ProxyIn { get; init; }

    /// <summary>Gets where the outputs card sits inside the group, when it was moved.</summary>
    public (double X, double Y)? ProxyOut { get; init; }

    /// <summary>Gets whether the ports of its card are collapsed to one input point and one output point (the Studio's <c>collapsedPorts</c> field of the view block).</summary>
    public bool PortsCollapsed { get; init; }

    /// <summary>Gets the title shown on the card and in the breadcrumb (the id when the song gives none).</summary>
    public string Shown => Title.Length > 0 ? Title : Id;
}

/// <summary>The lines of a group to the blocks outside it: what comes in and what goes out (the ports of the group on the web).</summary>
/// <param name="Ins">The links from outside to a member.</param>
/// <param name="Outs">The links from a member to outside.</param>
public sealed record GroupLines(IReadOnlyList<GraphLink> Ins, IReadOnlyList<GraphLink> Outs);

/// <summary>
/// The groups of a song as the board shows them (web/app/graph.js pruneGroups, containerView): a group whose blocks are gone shrinks and goes below two. At the song level a
/// group is one card whose ports are the links that cross its edge; inside it its blocks show with an inputs card and an outputs card. Pure; the groups live in the view block of
/// the song and every change of them is an edit of <see cref="ViewEdits"/>.
/// </summary>
public static class BlockGroups
{
    /// <summary>The one input point of a card whose ports are collapsed.</summary>
    public const string InPoint = "group:all-in";

    /// <summary>The one output point of a card whose ports are collapsed.</summary>
    public const string OutPoint = "group:all-out";

    /// <summary>The hover text of a collapsed point.</summary>
    public const string CollapsedTip = "Show all ports to connect.";

    // the type of a collapsed point: the one type of its ports, or "" when they differ
    private static string MixedType(List<Port> ports) => ports.Select(q => q.Type).Distinct().Count() == 1 ? ports[0].Type : string.Empty;

    /// <summary>The name of the inputs card inside an open group (a colon is never in a block name).</summary>
    public const string InCard = "group:in";

    /// <summary>The name of the outputs card inside an open group.</summary>
    public const string OutCard = "group:out";

    /// <summary>The height of the picture of an expanded group card.</summary>
    public const double PreviewHeight = 92;

    /// <summary>The groups of a song text (its view block, or the older comment lines).</summary>
    /// <param name="view">The view of the song.</param>
    /// <returns>The groups in the order the song writes them.</returns>
    public static IReadOnlyList<BoardGroup> FromView(ViewData view)
    {
        ArgumentNullException.ThrowIfNull(view);
        return [.. view.GroupList.Select(FromView)];
    }

    /// <summary>A group of the view block as the board shows it.</summary>
    /// <param name="g">The group.</param>
    /// <returns>The group of the board.</returns>
    public static BoardGroup FromView(ViewGroup g)
    {
        ArgumentNullException.ThrowIfNull(g);
        Dictionary<string, string> labels = new(StringComparer.Ordinal);
        foreach ((string key, JsonNode? value) in g.Labels ?? new OrderedDictionary<string, JsonNode?>())
        {
            if (value is JsonValue v && v.GetValueKind() == JsonValueKind.String) labels[key] = v.GetValue<string>();
        }

        List<(string, string, string)> ins = [];
        if (g.Fields.TryGetValue("exposedIns", out JsonNode? exposedIns) && exposedIns is JsonArray inList)
        {
            foreach (JsonObject e in inList.OfType<JsonObject>())
            {
                if (Text(e, "block") is { } block && Text(e, "input") is { } input) ins.Add((block, input, Text(e, "type") ?? string.Empty));
            }
        }

        List<(string, int, string, string)> outs = [];
        if (g.Fields.TryGetValue("exposedOuts", out JsonNode? exposedOuts) && exposedOuts is JsonArray outList)
        {
            foreach (JsonObject e in outList.OfType<JsonObject>())
            {
                if (Text(e, "block") is { } block && e["out"] is JsonValue o && o.GetValueKind() == JsonValueKind.Number && ViewLines.ToDouble(o) is var index && index >= 0 && index < 1000)
                {
                    outs.Add((block, (int)index, Text(e, "name") ?? string.Empty, Text(e, "type") ?? string.Empty));
                }
            }
        }

        return new BoardGroup(g.Id, g.Title ?? string.Empty, [.. g.Members], g.Flag("expanded"))
        {
            X = Finite(g.Number("x")),
            Y = Finite(g.Number("y")),
            Labels = labels,
            ExposedIns = ins,
            ExposedOuts = outs,
            ProxyIn = ProxyPlace(g, "in"),
            ProxyOut = ProxyPlace(g, "out"),
            PortsCollapsed = g.Flag(ViewEdits.CollapsedPortsField),
        };
    }

    private static string? Text(JsonObject o, string key) => o[key] is JsonValue v && v.GetValueKind() == JsonValueKind.String ? v.GetValue<string>() : null;

    private static double? Finite(double? d) => d is { } v && double.IsFinite(v) ? v : null;

    private static (double X, double Y)? ProxyPlace(ViewGroup g, string which)
    {
        if (!g.Fields.TryGetValue("proxyPos", out JsonNode? pos) || pos is not JsonObject places || places[which] is not JsonObject at) return null;
        double? x = at["x"] is JsonValue xv && xv.GetValueKind() == JsonValueKind.Number ? ViewLines.ToDouble(xv) : null;
        double? y = at["y"] is JsonValue yv && yv.GetValueKind() == JsonValueKind.Number ? ViewLines.ToDouble(yv) : null;
        return Finite(x) is { } fx && Finite(y) is { } fy ? (fx, fy) : null;
    }

    /// <summary>
    /// The group cards the play lights light: a card whose blocks are not drawn glows while one of its blocks plays, at the level of its loudest block (a block whose
    /// level is not known counts as 0.5, as the lights of a block do).
    /// </summary>
    /// <param name="shown">What the board shows.</param>
    /// <param name="lit">The blocks that play now.</param>
    /// <param name="levels">The level of the blocks whose own sound is known.</param>
    /// <returns>The lit cards and their levels.</returns>
    public static IReadOnlyDictionary<string, double> LitCards(BlockGraph? shown, IReadOnlyCollection<string> lit, IReadOnlyDictionary<string, double> levels)
    {
        Dictionary<string, double> cards = new(StringComparer.Ordinal);
        if (shown is null || lit is null || lit.Count == 0) return cards;
        HashSet<string> playing = lit as HashSet<string> ?? [.. lit];
        foreach (GraphNode card in shown.Nodes)
        {
            if (card.Type != BlockGraph.GroupCardType) continue;
            double level = -1;
            foreach (string m in card.GroupMembers)
            {
                if (playing.Contains(m)) level = Math.Max(level, levels?.GetValueOrDefault(m, 0.5) ?? 0.5);
            }

            if (level >= 0) cards[card.Name] = level;
        }

        return cards;
    }

    /// <summary>Drops members that no longer exist (deleted or renamed in the source) and groups with fewer than two members.</summary>
    /// <param name="groups">The groups.</param>
    /// <param name="blocks">The blocks of the song.</param>
    /// <returns>The groups that still hold.</returns>
    public static IReadOnlyList<BoardGroup> Prune(IReadOnlyList<BoardGroup> groups, IEnumerable<string> blocks)
    {
        HashSet<string> names = new(blocks ?? [], StringComparer.Ordinal);
        List<BoardGroup> kept = [];
        foreach (BoardGroup g in groups ?? [])
        {
            if (g.Members.All(names.Contains))
            {
                if (g.Members.Count >= 2) kept.Add(g);
                continue;
            }

            List<string> members = [.. g.Members.Where(names.Contains)];
            if (members.Count >= 2) kept.Add(g with { Members = members });
        }

        return kept;
    }

    /// <summary>The group a block is in, or null.</summary>
    /// <param name="groups">The groups.</param>
    /// <param name="block">The block.</param>
    /// <returns>The group.</returns>
    public static BoardGroup? Of(IReadOnlyList<BoardGroup> groups, string block) => (groups ?? []).FirstOrDefault(g => g.Members.Contains(block));

    /// <summary>The lines of a group to the outside: the links that cross its edge.</summary>
    /// <param name="group">The group.</param>
    /// <param name="links">The links of the song.</param>
    /// <returns>The lines in and out.</returns>
    public static GroupLines Lines(BoardGroup group, IEnumerable<GraphLink> links)
    {
        ArgumentNullException.ThrowIfNull(group);
        HashSet<string> inside = new(group.Members, StringComparer.Ordinal);
        List<GraphLink> all = [.. links ?? []];
        return new GroupLines(
            [.. all.Where(l => !inside.Contains(l.From) && inside.Contains(l.To))],
            [.. all.Where(l => inside.Contains(l.From) && !inside.Contains(l.To))]);
    }

    /// <summary>A short text of the lines of a group: "2 in, 1 out".</summary>
    /// <param name="lines">The lines.</param>
    /// <returns>The text.</returns>
    public static string LinesText(GroupLines lines) => $"{lines?.Ins.Count ?? 0} in, {lines?.Outs.Count ?? 0} out";

    private sealed class Port(string name, string key, string fallback, string type, string? boundBlock = null, string? boundInput = null)
    {
        public string Name { get; } = name;

        public string Key { get; } = key;

        public string Fallback { get; } = fallback;

        public string Type { get; } = type;

        public string? BoundBlock { get; } = boundBlock;

        public string? BoundInput { get; } = boundInput;

        // the blocks inside behind the port (the blocks an input feeds; the block an output comes from)
        public List<string> Inner { get; } = [];

        // the blocks outside at the other end (the block an input comes from; the blocks an output feeds)
        public List<string> Outside { get; } = [];

        public void Note(string inner, string outside)
        {
            if (!Inner.Contains(inner)) Inner.Add(inner);
            if (!Outside.Contains(outside)) Outside.Add(outside);
        }
    }

    private sealed class Ports
    {
        public List<Port> Ins { get; } = [];

        public List<Port> Outs { get; } = [];

        public List<GraphLink> Inner { get; } = [];
    }

    /// <summary>
    /// What the board shows (web/app/graph.js containerView): at the song level (<paramref name="open"/> null) every group is one card and only the blocks in no group
    /// show; inside a group its blocks, an inputs card and an outputs card. The ports of a card are the links that cross its edge: one output per output of a block
    /// inside that leaves, one input per source outside that comes in (and the lines made by hand on the web). The blocks of a group are not laid out or drawn at the
    /// song level, only its card.
    /// </summary>
    /// <param name="graph">The whole graph of the song.</param>
    /// <param name="groups">The groups (pruned to the blocks of the song).</param>
    /// <param name="open">The open group, or null for the song level.</param>
    /// <returns>The graph the board shows.</returns>
    public static BlockGraph Shown(BlockGraph graph, IReadOnlyList<BoardGroup> groups, string? open)
    {
        ArgumentNullException.ThrowIfNull(graph);
        groups ??= [];
        if (groups.Count == 0) return graph;
        Dictionary<string, GraphNode> byName = new(graph.Nodes.Count, StringComparer.Ordinal);
        foreach (GraphNode n in graph.Nodes) byName[n.Name] = n;
        Dictionary<string, string> groupOf = new(StringComparer.Ordinal);
        foreach (BoardGroup g in groups)
        {
            foreach (string m in g.Members) groupOf[m] = g.Id;
        }

        Dictionary<string, Ports> ports = new(StringComparer.Ordinal);
        foreach (BoardGroup g in groups) ports[g.Id] = Exposed(g, byName);
        List<GraphLink> root = [];
        HashSet<GraphLink> seen = [], many = [];
        Dictionary<GraphLink, GraphLink> real = [];
        Dictionary<GraphLink, string> tips = [];
        Dictionary<GraphLink, List<string>> behind = [];   // the links of the song behind a link of a card, as hover text
        HashSet<string> collapsed = new(groups.Where(g => g.PortsCollapsed && g.Id != open).Select(g => g.Id), StringComparer.Ordinal);
        Dictionary<string, Dictionary<string, string>> bundledTypes = groups.ToDictionary(g => g.Id, _ => new Dictionary<string, string>(StringComparer.Ordinal), StringComparer.Ordinal);
        foreach (GraphLink l in graph.Links)
        {
            string? ga = groupOf.GetValueOrDefault(l.From), gb = groupOf.GetValueOrDefault(l.To);
            if (ga is not null && ga == gb)
            {
                ports[ga].Inner.Add(l);
                continue;
            }

            if (ga is null && gb is null)
            {
                root.Add(l);
                continue;
            }

            string key = OutKey(byName, l.From, l.Output);
            string a = l.From, ap = l.Output, b = l.To, bp = l.Input;
            if (ga is not null)
            {
                Ports p = ports[ga];
                Port? port = p.Outs.Find(q => q.Key == key);
                if (port is null)
                {
                    port = new Port($"{l.From}.{l.Output}", key, l.Output, byName.GetValueOrDefault(l.From)?.OutputType(l.Output) ?? string.Empty);
                    p.Outs.Add(port);
                }

                p.Inner.Add(new GraphLink(l.From, l.Output, OutCard, port.Name));
                port.Note(l.From, l.To);
                a = ga;
                ap = collapsed.Contains(ga) ? Bundled(OutPoint, l.From, l.Output) : port.Name;
                if (collapsed.Contains(ga)) bundledTypes[ga][ap] = port.Type;
            }

            if (gb is not null)
            {
                Ports p = ports[gb];
                Port? port = p.Ins.Find(q => q.BoundBlock == l.To && q.BoundInput == l.Input) ?? p.Ins.Find(q => q.Key == key);   // a line made by hand to this input takes the link
                if (port is null)
                {
                    port = new Port($"{l.From}.{l.Output}", key, l.Input, byName.GetValueOrDefault(l.From)?.OutputType(l.Output) ?? string.Empty);
                    p.Ins.Add(port);
                }

                p.Inner.Add(new GraphLink(InCard, port.Name, l.To, l.Input));
                port.Note(l.To, l.From);
                b = gb;
                bp = collapsed.Contains(gb) ? Bundled(InPoint, l.To, l.Input) : port.Name;
                if (collapsed.Contains(gb)) bundledTypes[gb][bp] = port.Type;
            }

            GraphLink shown = new(a, ap, b, bp);
            if (seen.Add(shown))
            {
                root.Add(shown);
                real[shown] = l;
            }
            else
            {
                real.Remove(shown);   // a link of a card that stands for several links of the song: none of them is removed through it
                many.Add(shown);
            }

            if (!behind.TryGetValue(shown, out List<string>? texts)) behind[shown] = texts = [];
            texts.Add(BundledTip(byName, l, ga, gb));
            if (collapsed.Contains(ga ?? string.Empty) || collapsed.Contains(gb ?? string.Empty)) tips[shown] = texts[0];
        }

        foreach (GraphLink twice in many)
        {
            real.Remove(twice);
            tips[twice] = ManyTip(behind[twice]);   // a line that stands for several links names them all
        }

        if (open is not null && groups.FirstOrDefault(g => g.Id == open) is { } inside)
        {
            (List<GraphNode> nodes, List<GraphLink> links) = Inside(inside, ports[inside.Id], byName);
            return graph.With(nodes, links);
        }

        List<GraphNode> shownNodes = [.. graph.Nodes.Where(n => !groupOf.ContainsKey(n.Name))];
        foreach (BoardGroup g in groups)
        {
            if (Card(g, ports[g.Id], byName, bundledTypes[g.Id]) is { } card) shownNodes.Add(card);
        }

        return graph.With(shownNodes, root, real, tips);
    }

    // the web's key of an output: the block and the index of the output (what labels and playOut name)
    private static string OutKey(Dictionary<string, GraphNode> byName, string block, string output)
    {
        int index = -1;
        if (byName.TryGetValue(block, out GraphNode? node))
        {
            for (int i = 0; i < node.Outputs.Count; i++)
            {
                if (node.Outputs[i] == output) { index = i; break; }
            }
        }

        return index >= 0 ? $"{block}:{index}" : $"{block}:{output}";
    }

    // the lines of a group made by hand on the web come first, as there
    private static Ports Exposed(BoardGroup g, Dictionary<string, GraphNode> byName)
    {
        Ports p = new();
        foreach ((string block, string input, string type) in g.ExposedIns)
        {
            p.Ins.Add(new Port($"{block}.{input}", $"bind:{block}:{input}", input, type, block, input));
        }

        foreach ((string block, int index, string name, string type) in g.ExposedOuts)
        {
            string output = byName.TryGetValue(block, out GraphNode? node) && index < node.Outputs.Count ? node.Outputs[index] : name;
            p.Outs.Add(new Port($"{block}.{output}", $"{block}:{index}", name, type, block));
        }

        return p;
    }

    // what a port of a group shows: its own name (given on the web) alone, else the port name and, small and dimmed, the block inside it belongs to; and the full
    // names for the hover text
    private static (string Name, string Block, string Tip) LabelOf(BoardGroup g, Port p, Dictionary<string, GraphNode> byName, bool input)
    {
        string? block = p.BoundBlock ?? p.Inner.FirstOrDefault();
        GraphNode? node = block is null ? null : byName.GetValueOrDefault(block);
        string name = input
            ? node?.InputLabel(p.BoundInput ?? p.Fallback) ?? p.Fallback
            : PortLabels.OutputName(node, p.Fallback, p.BoundBlock is not null);
        string blocks = string.Join(", ", p.Inner.Count > 0 ? p.Inner : block is null ? [] : [block]);
        string tip = blocks.Length == 0 ? name : input ? $"{name} · {blocks}" : $"{blocks} · {name}";
        if (p.Outside.Count > 0) tip += input ? $" (from {string.Join(", ", p.Outside)})" : $" (to {string.Join(", ", p.Outside)})";
        if (g.Labels.TryGetValue(p.Key, out string? own) && own.Length > 0) return (own, string.Empty, $"{own}: {tip}");
        string shownBlock = block is null ? string.Empty : p.Inner.Count > 1 ? $"{block} +{p.Inner.Count - 1}" : block;
        return (name, shownBlock, tip);
    }

    // the name a link bundled into a collapsed point carries: the point and the port it really ends at, so each link of the song is one link on the board
    private static string Bundled(string point, string block, string port) => $"{point}|{block}.{port}";

    // the hover text of a bundled link: the port at each end that is inside a group
    /// <summary>The hover text of a line of a card that stands for several links of the song ("3 links: a → b; ...").</summary>
    /// <param name="texts">The text of each link.</param>
    /// <returns>The text.</returns>
    internal static string ManyTip(IReadOnlyList<string> texts)
    {
        const int Shown = 6;
        string list = string.Join("; ", texts.Take(Shown));
        return $"{texts.Count} links: {list}{(texts.Count > Shown ? "; …" : string.Empty)}";
    }

    private static string BundledTip(Dictionary<string, GraphNode> byName, GraphLink l, string? ga, string? gb)
    {
        string from = ga is null ? $"{l.From}.{l.Output}" : $"{l.From} · {PortLabels.OutputName(byName.GetValueOrDefault(l.From), l.Output, false)}";
        string to = gb is null ? $"{l.To}.{l.Input}" : $"{byName.GetValueOrDefault(l.To)?.InputLabel(l.Input) ?? l.Input} · {l.To}";
        return $"{from} → {to}";
    }

    private static GraphNode? Card(BoardGroup g, Ports p, Dictionary<string, GraphNode> byName, IReadOnlyDictionary<string, string> bundledTypes)
    {
        List<GraphNode> members = [.. g.Members.Where(byName.ContainsKey).Select(m => byName[m])];
        if (members.Count == 0) return null;
        double x = g.X ?? WebRounding.HalfUp(members.Average(n => n.X)), y = g.Y ?? WebRounding.HalfUp(members.Average(n => n.Y));
        List<(double, double, double, double, bool)> boxes = [];
        List<(int, int)> lines = [];
        if (g.Expanded)
        {
            (List<GraphNode> nodes, List<GraphLink> links) = Inside(g, p, byName);
            Dictionary<string, int> at = new(StringComparer.Ordinal);
            foreach (GraphNode n in nodes)
            {
                at[n.Name] = boxes.Count;
                boxes.Add((n.X, n.Y, BlockGraph.NodeWidth, 56, n.IsGroupPart));
            }

            foreach (GraphLink l in links)
            {
                if (at.TryGetValue(l.From, out int f) && at.TryGetValue(l.To, out int t)) lines.Add((f, t));
            }
        }

        List<(string Name, string Block, string Tip)> ins = [.. p.Ins.Select(q => LabelOf(g, q, byName, input: true))];
        List<(string Name, string Block, string Tip)> outs = [.. p.Outs.Select(q => LabelOf(g, q, byName, input: false))];
        bool shut = g.PortsCollapsed;
        return new GraphNode(
            g.Id,
            BlockGraph.GroupCardType,
            x,
            y,
            0,
            true,
            shut ? (p.Ins.Count > 0 ? [InPoint] : []) : [.. p.Ins.Select(q => q.Name)],
            shut ? (p.Outs.Count > 0 ? [OutPoint] : []) : [.. p.Outs.Select(q => q.Name)],
            [])
        {
            Title = g.Shown,
            InputTypes = shut ? [MixedType(p.Ins)] : [.. p.Ins.Select(q => q.Type)],
            OutputTypes = shut ? [MixedType(p.Outs)] : [.. p.Outs.Select(q => q.Type)],
            InputLabels = shut ? [$"{p.Ins.Count} in"] : [.. ins.Select(l => l.Name)],
            OutputLabels = shut ? [$"{p.Outs.Count} out"] : [.. outs.Select(l => l.Name)],
            InputBlocks = shut ? [] : [.. ins.Select(l => l.Block)],
            OutputBlocks = shut ? [] : [.. outs.Select(l => l.Block)],
            InputTips = shut ? [$"{p.Ins.Count} in. {CollapsedTip}"] : [.. ins.Select(l => l.Tip)],
            OutputTips = shut ? [$"{p.Outs.Count} out. {CollapsedTip}"] : [.. outs.Select(l => l.Tip)],
            PortsCollapsed = shut,
            BundledTypes = bundledTypes,
            GroupMembers = [.. members.Select(n => n.Name)],
            Heard = HeardOf(members, p),
            Expanded = g.Expanded,
            PreviewBoxes = boxes,
            PreviewLinks = lines,
            ExtraHeight = g.Expanded ? PreviewHeight : 0,
        };
    }

    // the blocks that make the sound of a group: whose audio leaves it, or, when none does, whose audio goes to no other block inside
    private static List<string> HeardOf(IReadOnlyList<GraphNode> members, Ports p)
    {
        HashSet<string> leaves = new(p.Outs.Where(q => q.Type == "audio").SelectMany(q => q.BoundBlock is { } own ? [own] : q.Inner), StringComparer.Ordinal);
        if (leaves.Count > 0) return [.. members.Where(n => n.HasAudio && leaves.Contains(n.Name)).Select(n => n.Name)];
        HashSet<string> feeds = new(p.Inner.Where(l => l.From != l.To).Select(l => l.From), StringComparer.Ordinal);
        return [.. members.Where(n => n.HasAudio && !feeds.Contains(n.Name)).Select(n => n.Name)];
    }

    // the inside of a group: its blocks, the inputs card at their left and the outputs card at their right (or where they were moved), and the links to them
    private static (List<GraphNode> Nodes, List<GraphLink> Links) Inside(BoardGroup g, Ports p, Dictionary<string, GraphNode> byName)
    {
        List<GraphNode> members = [.. g.Members.Where(byName.ContainsKey).Select(m => byName[m])];
        double minX = members.Count > 0 ? members.Min(n => n.X) : 0, maxX = members.Count > 0 ? members.Max(n => n.X) : 0, minY = members.Count > 0 ? members.Min(n => n.Y) : 0;
        (double X, double Y) inAt = g.ProxyIn ?? (minX - BlockGraph.NodeWidth - 40, minY);
        (double X, double Y) outAt = g.ProxyOut ?? (maxX + BlockGraph.NodeWidth + 40, minY);
        GraphNode ins = new(InCard, BlockGraph.GroupInType, inAt.X, inAt.Y, 0, true, [], [.. p.Ins.Select(q => q.Name)], [])
        {
            Title = "inputs",
            OutputTypes = [.. p.Ins.Select(q => q.Type)],
            OutputLabels = [.. p.Ins.Select(q => LabelOf(g, q, byName, input: true).Name)],
            OutputBlocks = [.. p.Ins.Select(q => LabelOf(g, q, byName, input: true).Block)],
            OutputTips = [.. p.Ins.Select(q => LabelOf(g, q, byName, input: true).Tip)],
        };
        GraphNode outs = new(OutCard, BlockGraph.GroupOutType, outAt.X, outAt.Y, 0, true, [.. p.Outs.Select(q => q.Name)], [], [])
        {
            Title = "outputs",
            InputTypes = [.. p.Outs.Select(q => q.Type)],
            InputLabels = [.. p.Outs.Select(q => LabelOf(g, q, byName, input: false).Name)],
            InputBlocks = [.. p.Outs.Select(q => LabelOf(g, q, byName, input: false).Block)],
            InputTips = [.. p.Outs.Select(q => LabelOf(g, q, byName, input: false).Tip)],
        };
        return ([ins, outs, .. members], p.Inner);
    }
}

/// <summary>
/// The groups the Studio kept before they lived in the song (one JSON file per song in the Studio's own folder, named by a hash of its project path, in a folder named by
/// a hash of the project folder). Only read now: the groups of a song without view groups show from here, and the first change of a group writes them into the song's
/// view block (as the web did with its browser groups); the file is then renamed to <c>.json.migrated</c>, never deleted.
/// </summary>
/// <param name="folder">The folder of this project.</param>
public sealed class GroupStore(string folder)
{
    private static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true };

    private sealed record Kept(string Id, string Title, List<string> Members, bool Collapsed);

    /// <summary>The most groups that are read for a song.</summary>
    public const int MaxGroups = 500;

    /// <summary>Gets the folder.</summary>
    public string Folder { get; } = folder;

    /// <summary>Gets the folder of the groups of a project, under the Studio's own folder.</summary>
    /// <param name="studioFolder">The Studio's own folder.</param>
    /// <param name="projectRoot">The project folder.</param>
    /// <returns>The folder.</returns>
    public static string FolderFor(string studioFolder, string projectRoot) =>
        Path.Combine(studioFolder, "groups", ReduxPatch.Hash(Path.GetFullPath(projectRoot).ToUpperInvariant())[..24]);

    /// <summary>Gets the file of a song.</summary>
    /// <param name="relativePath">The project path of the song.</param>
    /// <returns>The file.</returns>
    public string FileOf(string relativePath) => Path.Combine(Folder, ReduxPatch.Hash(relativePath ?? string.Empty)[..32] + ".json");

    /// <summary>The groups of a song (none when there is no file or it cannot be read); a group that was not collapsed shows its contents.</summary>
    /// <param name="relativePath">The project path of the song.</param>
    /// <returns>The groups.</returns>
    public IReadOnlyList<ViewGroup> Load(string relativePath)
    {
        try
        {
            string file = FileOf(relativePath);
            if (!File.Exists(file) || new FileInfo(file).Length > 4_000_000) return [];
            List<Kept>? read = JsonSerializer.Deserialize<List<Kept>>(File.ReadAllText(file), Json);
            return [.. (read ?? []).Where(g => g is { Id.Length: > 0, Title: not null, Members: not null }).Take(MaxGroups)
                .Select(Group)];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return [];
        }
    }

    private static ViewGroup Group(Kept kept)
    {
        ViewGroup group = new(kept.Id);
        group.Members.AddRange(kept.Members);
        if (kept.Title.Length > 0) group.Fields["title"] = kept.Title;
        if (!kept.Collapsed) group.Fields["expanded"] = true;
        return group;
    }

    /// <summary>Marks the groups of a song as moved into the song: the file is renamed to <c>.json.migrated</c> (kept, never deleted).</summary>
    /// <param name="relativePath">The project path of the song.</param>
    /// <returns>True when there is no file left to read.</returns>
    public bool MarkMigrated(string relativePath)
    {
        try
        {
            string file = FileOf(relativePath);
            if (!File.Exists(file)) return true;
            string kept = file + ".migrated";
            if (File.Exists(kept)) kept = file + "." + DateTime.UtcNow.ToString("yyyyMMddHHmmss", System.Globalization.CultureInfo.InvariantCulture) + ".migrated";
            File.Move(file, kept);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>Writes groups the old way (for a test of the migration).</summary>
    /// <param name="relativePath">The project path of the song.</param>
    /// <param name="groups">The groups (title, members, collapsed).</param>
    internal void SaveForTest(string relativePath, IEnumerable<(string Id, string Title, string[] Members, bool Collapsed)> groups)
    {
        Directory.CreateDirectory(Folder);
        File.WriteAllText(FileOf(relativePath), JsonSerializer.Serialize(groups.Select(g => new Kept(g.Id, g.Title, [.. g.Members], g.Collapsed))));
    }
}
