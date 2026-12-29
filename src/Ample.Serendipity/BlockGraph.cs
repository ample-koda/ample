using Ample.Language;

namespace Ample.Serendipity;

/// <summary>A block on the board: its name, type, place, ports, the bars it plays and the line where it starts in the song.</summary>
/// <param name="Name">The block name.</param>
/// <param name="Type">The block type (template).</param>
/// <param name="X">The left edge on the board.</param>
/// <param name="Y">The top edge on the board.</param>
/// <param name="Line">The first line of the block in the song (1-based).</param>
/// <param name="Placed">True when the song has a layout line for it (else the place was worked out).</param>
/// <param name="Inputs">The inputs shown on the left edge.</param>
/// <param name="Outputs">The outputs shown on the right edge.</param>
/// <param name="Parts">The bars the block plays: (first bar, number of bars); empty when it plays wherever its inputs do.</param>
public sealed record GraphNode(string Name, string Type, double X, double Y, int Line, bool Placed, IReadOnlyList<string> Inputs, IReadOnlyList<string> Outputs,
    IReadOnlyList<(int At, int Length)> Parts)
{
    /// <summary>Gets the title shown on the card instead of the name (a collapsed group card: its name is the group id); empty for a block.</summary>
    public string Title { get; init; } = string.Empty;

    /// <summary>Gets the port types of <see cref="Inputs"/> (same order; "" when the template does not say, e.g. a dynamic lane).</summary>
    public IReadOnlyList<string> InputTypes { get; init; } = [];

    /// <summary>Gets what the inputs are called on the card: the name a song writes (audio, render, region), not the internal one (in, render_in).</summary>
    public IReadOnlyList<string> InputLabels { get; init; } = [];

    /// <summary>Gets what the outputs are called on the card, as a song writes them.</summary>
    public IReadOnlyList<string> OutputLabels { get; init; } = [];

    /// <summary>The name an input shows on the card.</summary>
    public string InputLabel(string input) => IndexIn(Inputs, input) is var i and >= 0 && i < InputLabels.Count ? InputLabels[i] : input;

    /// <summary>The name an output shows on the card.</summary>
    public string OutputLabel(string output) => IndexIn(Outputs, output) is var i and >= 0 && i < OutputLabels.Count ? OutputLabels[i] : output;

    /// <summary>Gets the port types of <see cref="Outputs"/> (same order; "" when the template does not say).</summary>
    public IReadOnlyList<string> OutputTypes { get; init; } = [];

    /// <summary>Gets the role of the block for its colour: "source", "effect", "mix", "midi" or "other".</summary>
    public string Category { get; init; } = "other";

    /// <summary>Gets whether the block is on (not "enabled off" and no "disabled" flag); the power ring of its card shows it.</summary>
    public bool Enabled { get; init; } = true;

    /// <summary>Gets the version the block is pinned to ("" when none), shown as a pill on its card.</summary>
    public string Version { get; init; } = string.Empty;

    /// <summary>Gets whether the block is baked (its result is frozen into the project); its card says so.</summary>
    public bool Baked { get; init; }

    /// <summary>Gets the tint of the card (a name of <see cref="BlockTints"/>), or an empty text.</summary>
    public string Tint { get; init; } = string.Empty;

    /// <summary>Gets whether the block makes sound (an audio output): its card then has a footer with a play button and its waveform (never a group card).</summary>
    public bool HasAudio => !IsGroupPart && OutputTypes.Contains("audio");

    /// <summary>Gets whether this is a group card or the inputs or outputs card inside a group, not a block of the song.</summary>
    public bool IsGroupPart => Type is BlockGraph.GroupCardType or BlockGraph.GroupInType or BlockGraph.GroupOutType;

    /// <summary>Gets the blocks of a group card (empty for a block).</summary>
    public IReadOnlyList<string> GroupMembers { get; init; } = [];

    /// <summary>Gets the blocks of a group card that make its sound: those whose sound leaves the group, else the last ones inside (a master).</summary>
    public IReadOnlyList<string> Heard { get; init; } = [];

    /// <summary>Gets whether a group card shows a small picture of its inside (the web's "show contents").</summary>
    public bool Expanded { get; init; }

    /// <summary>Gets the boxes of that picture in board units of the inside (x, y, width, height, inputs or outputs card).</summary>
    public IReadOnlyList<(double X, double Y, double W, double H, bool Proxy)> PreviewBoxes { get; init; } = [];

    /// <summary>Gets the lines of that picture, as indexes into <see cref="PreviewBoxes"/>.</summary>
    public IReadOnlyList<(int From, int To)> PreviewLinks { get; init; } = [];

    /// <summary>Gets the block a port of a group card belongs to, per input (same order; "" when none): shown small and dimmed next to the port name.</summary>
    public IReadOnlyList<string> InputBlocks { get; init; } = [];

    /// <summary>Gets the block a port of a group card belongs to, per output (same order; "" when none).</summary>
    public IReadOnlyList<string> OutputBlocks { get; init; } = [];

    /// <summary>Gets the hover text of each input (same order; "" when the port name says it all): the full names behind a port of a group card.</summary>
    public IReadOnlyList<string> InputTips { get; init; } = [];

    /// <summary>Gets the hover text of each output (same order; "" when none).</summary>
    public IReadOnlyList<string> OutputTips { get; init; } = [];

    /// <summary>
    /// Gets whether the ports of a group card are collapsed to one input point and one output point: every link of a side ends at its point (whatever port name
    /// it carries), and no new link starts or ends there.
    /// </summary>
    public bool PortsCollapsed { get; init; }

    /// <summary>Gets the type of each link bundled into a collapsed point, by the port name the link carries.</summary>
    public IReadOnlyDictionary<string, string> BundledTypes { get; init; } = new Dictionary<string, string>(StringComparer.Ordinal);

    /// <summary>The block an input belongs to ("" when none).</summary>
    public string InputBlock(string input) => IndexIn(Inputs, input) is var i and >= 0 && i < InputBlocks.Count ? InputBlocks[i] : string.Empty;

    /// <summary>The block an output belongs to ("" when none).</summary>
    public string OutputBlock(string output) => IndexIn(Outputs, output) is var i and >= 0 && i < OutputBlocks.Count ? OutputBlocks[i] : string.Empty;

    /// <summary>The hover text of an input ("" when none).</summary>
    public string InputTip(string input) => IndexIn(Inputs, input) is var i and >= 0 && i < InputTips.Count ? InputTips[i] : string.Empty;

    /// <summary>The hover text of an output ("" when none).</summary>
    public string OutputTip(string output) => IndexIn(Outputs, output) is var i and >= 0 && i < OutputTips.Count ? OutputTips[i] : string.Empty;

    /// <summary>Gets the height a card adds under its ports (the picture of an expanded group).</summary>
    public double ExtraHeight { get; init; }

    /// <summary>The type of an input port ("" when unknown).</summary>
    public string InputType(string input) => IndexIn(Inputs, input) is var i and >= 0 && i < InputTypes.Count ? InputTypes[i] : BundledTypes.GetValueOrDefault(input, "");

    /// <summary>The type of an output port ("" when unknown).</summary>
    public string OutputType(string output) => IndexIn(Outputs, output) is var i and >= 0 && i < OutputTypes.Count ? OutputTypes[i] : BundledTypes.GetValueOrDefault(output, "");

    /// <summary>Gets the height of the block: the header and one row per port on its longest side.</summary>
    public double Height => BlockGraph.PortsTop + (Math.Max(1, Math.Max(Inputs.Count, Outputs.Count)) * BlockGraph.PortRow) + 8 + (HasAudio ? BlockGraph.WaveRow : 0) + ExtraHeight;

    private static int IndexIn(IReadOnlyList<string> list, string name)
    {
        for (int i = 0; i < list.Count; i++) if (list[i] == name) return i;
        return -1;
    }

    /// <summary>The centre of an input port (board coordinates), or null when the block does not show it.</summary>
    public (double X, double Y)? InputAt(string input, double x, double y) => (PortsCollapsed && Inputs.Count > 0 ? 0 : IndexIn(Inputs, input)) is var i and >= 0
        ? (x, y + BlockGraph.PortsTop + (i * BlockGraph.PortRow) + (BlockGraph.PortRow / 2))
        : null;

    /// <summary>The centre of an output port (board coordinates), or null when the block does not show it.</summary>
    public (double X, double Y)? OutputAt(string output, double x, double y) => (PortsCollapsed && Outputs.Count > 0 ? 0 : IndexIn(Outputs, output)) is var i and >= 0
        ? (x + BlockGraph.NodeWidth, y + BlockGraph.PortsTop + (i * BlockGraph.PortRow) + (BlockGraph.PortRow / 2))
        : null;
}

/// <summary>A connection: from an output of one block to an input of another.</summary>
/// <param name="From">The block that sends.</param>
/// <param name="Output">Its output.</param>
/// <param name="To">The block that receives.</param>
/// <param name="Input">Its input.</param>
public sealed record GraphLink(string From, string Output, string To, string Input);

/// <summary>
/// The block graph of a song as the board shows it (no WPF types). The places come from the song's layout lines (the same lines the web Studio writes);
/// a block without one gets a place from its depth in the chain, so a new song is readable at once. The ports come from the block's template, the ones a
/// song uses (a lane of a sequencer, the fifth input of a mixer) included.
/// </summary>
public sealed class BlockGraph
{
    /// <summary>The width of a block on the board.</summary>
    public const double NodeWidth = 220;

    /// <summary>The height of the header of a block.</summary>
    public const double HeadHeight = 30;

    /// <summary>The height of the tool row under the header (the type, the version, the source button), as on the cards of the web Studio.</summary>
    public const double ToolbarHeight = 26;

    /// <summary>Where the first port row starts (under the header and the tool row).</summary>
    public const double PortsTop = HeadHeight + ToolbarHeight;

    /// <summary>The height of the footer of a block that makes sound (the play button and its waveform).</summary>
    public const double FooterHeight = 36;

    /// <summary>Gets the height of that footer now: 0 when the waveform stands behind the text of the card (<see cref="BlockWaves"/>).</summary>
    public static double WaveRow => BlockWaves.InRow ? FooterHeight : 0;

    /// <summary>The height of one port row.</summary>
    public const double PortRow = 18;

    private const int ManyPorts = 6;   // a template with more ports than this shows the used ones and the next free one, not all (a mixer has 16 inputs)

    private BlockGraph(IReadOnlyList<GraphNode> nodes, IReadOnlyList<GraphLink> links, IReadOnlyList<string>? unconnected = null)
    {
        Nodes = nodes;
        Links = links;
        UnconnectedBlocks = new HashSet<string>(unconnected ?? Array.Empty<string>(), StringComparer.Ordinal);
    }

    /// <summary>The part of the graph with only these blocks and the links between them (the inside of a group on the board).</summary>
    /// <param name="names">The blocks.</param>
    /// <returns>The smaller graph.</returns>
    public BlockGraph Only(IReadOnlySet<string> names)
    {
        ArgumentNullException.ThrowIfNull(names);
        return new BlockGraph(
            [.. Nodes.Where(n => names.Contains(n.Name))],
            [.. Links.Where(l => names.Contains(l.From) && names.Contains(l.To))],
            [.. UnconnectedBlocks.Where(names.Contains)])
        {
            Badges = Badges.Where(b => names.Contains(b.Key)).ToDictionary(b => b.Key, b => b.Value, StringComparer.Ordinal),
        };
    }

    /// <summary>The type of the card that stands for a group on the board (the web's group node).</summary>
    public const string GroupCardType = "group";

    /// <summary>The type of the card of the lines that come into an open group.</summary>
    public const string GroupInType = "group-in";

    /// <summary>The type of the card of the lines that leave an open group.</summary>
    public const string GroupOutType = "group-out";

    /// <summary>The same graph with other nodes and links (group cards, the inside of a group); the badges and the unheard marks of the blocks that stay are kept.</summary>
    /// <param name="nodes">The nodes.</param>
    /// <param name="links">The links.</param>
    /// <returns>The graph.</returns>
    /// <param name="real">The link of the song behind each shown link that stands for exactly one (a link to or from a group card).</param>
    /// <param name="tips">The hover text of a shown link (a link bundled into a collapsed point: the port it really ends at).</param>
    public BlockGraph With(
        IReadOnlyList<GraphNode> nodes, IReadOnlyList<GraphLink> links, IReadOnlyDictionary<GraphLink, GraphLink>? real = null, IReadOnlyDictionary<GraphLink, string>? tips = null)
    {
        ArgumentNullException.ThrowIfNull(nodes);
        HashSet<string> left = [.. nodes.Select(n => n.Name)];
        Dictionary<string, BlockBadge> kept = new(StringComparer.Ordinal);
        foreach (GraphNode node in nodes)
        {
            // a closed group card adds up the badges of its blocks (made here, once per showing of the board, not while drawing)
            // (a graph that already shows the group keeps the group's own badge: its blocks are not in it)
            BlockBadge? badge = (node.Type == GroupCardType ? BlockBadges.ForGroup(node.GroupMembers, Badges) : null) ?? Badges.GetValueOrDefault(node.Name);
            if (badge is not null) kept[node.Name] = badge;
        }

        return new BlockGraph(nodes, links ?? [], [.. UnconnectedBlocks.Where(left.Contains)])
        {
            Badges = kept,
            RealLinks = real ?? new Dictionary<GraphLink, GraphLink>(),
            LinkTips = tips ?? new Dictionary<GraphLink, string>(),
        };
    }

    /// <summary>Gets the link of the song behind a shown link to or from a group card, when it stands for exactly one (to remove that link).</summary>
    public IReadOnlyDictionary<GraphLink, GraphLink> RealLinks { get; private init; } = new Dictionary<GraphLink, GraphLink>();

    /// <summary>Gets the hover text of a shown link (one bundled into a collapsed point of a group card).</summary>
    public IReadOnlyDictionary<GraphLink, string> LinkTips { get; private init; } = new Dictionary<GraphLink, string>();

    /// <summary>Gets the names of the blocks whose sound goes nowhere (see <see cref="Unconnected"/>); the board marks them.</summary>
    public IReadOnlySet<string> UnconnectedBlocks { get; }

    /// <summary>The same graph with the badges made from the messages the Error List shows (the ones ignored for this session left out, Z17).</summary>
    /// <param name="blocks">The blocks of the song.</param>
    /// <param name="shown">The messages of the Error List.</param>
    public BlockGraph WithBadges(IReadOnlyList<BlockNode> blocks, IReadOnlyList<Diagnostic> shown) =>
        new(Nodes, Links, [.. UnconnectedBlocks]) { Badges = BlockBadges.For(blocks, shown, UnconnectedBlocks) };

    /// <summary>Gets the badge of each block that is not heard: its severity and hint follow the song's message for it (Z17).</summary>
    public IReadOnlyDictionary<string, BlockBadge> Badges { get; private init; } = new Dictionary<string, BlockBadge>(StringComparer.Ordinal);

    /// <summary>Gets the blocks.</summary>
    public IReadOnlyList<GraphNode> Nodes { get; }

    /// <summary>Gets the connections between blocks that are both on the board.</summary>
    public IReadOnlyList<GraphLink> Links { get; }

    /// <summary>An empty board.</summary>
    public static BlockGraph Empty { get; } = new([], []);

    /// <summary>The board of a parsed song.</summary>
    /// <param name="doc">The parsed song.</param>
    /// <param name="spec">The templates (for the ports).</param>
    public static BlockGraph From(AmpleDocument doc, SpecData spec)
    {
        // two blocks with one name (a typing slip, the parser reports it): the board shows the first, one card per name
        List<BlockNode> blocks = [.. doc.Blocks.DistinctBy(b => b.Name, StringComparer.Ordinal)];
        HashSet<string> names = [.. blocks.Select(b => b.Name)];
        List<GraphLink> links = [.. blocks.SelectMany(b => b.Froms.Where(f => names.Contains(f.Block)).Select(f => new GraphLink(f.Block, f.Output, b.Name, f.Input)))];

        // depth: how many blocks feed this one in the longest chain (sources at 0), for blocks without a layout line
        Dictionary<string, int> depth = names.ToDictionary(n => n, _ => 0);
        for (int pass = 0; pass < names.Count; pass++)
        {
            bool changed = false;
            foreach (GraphLink link in links)
            {
                if (depth[link.To] < depth[link.From] + 1 && depth[link.From] + 1 < names.Count)
                {
                    depth[link.To] = depth[link.From] + 1;
                    changed = true;
                }
            }

            if (!changed) break;
        }

        Dictionary<int, double> columnBottom = [];
        List<GraphNode> nodes = [];
        foreach (BlockNode block in blocks)
        {
            TemplateSpec? template = ComponentTemplates.For(doc, block, spec);
            IReadOnlyList<string> inputs = Ports(template?.Inputs.Select(p => p.Name), links.Where(l => l.To == block.Name).Select(l => l.Input));
            IReadOnlyList<string> outputs = Ports(template?.Outputs.Select(p => p.Name), links.Where(l => l.From == block.Name).Select(l => l.Output));
            IReadOnlyList<(int, int)> parts = [.. block.Parts.Select(p => (p.At, p.Length))];
            GraphNode shaped = new(block.Name, block.Type, 0, 0, block.Line, false, inputs, outputs, parts)
            {
                InputTypes = Types(inputs, template?.Inputs),
                OutputTypes = Types(outputs, template?.Outputs),
                InputLabels = Labels(inputs, template?.Inputs),
                OutputLabels = Labels(outputs, template?.Outputs),
                Category = CategoryOf(block.Type, template),
                Enabled = !block.Flags.Contains("disabled")
                    && !block.Parameters.Any(p => p.Name == "enabled" && string.Equals(p.Value.Trim().Trim('"'), "off", StringComparison.OrdinalIgnoreCase)),
                Version = block.Version,
                Baked = block.Flags.Contains("bake"),
                Tint = BlockTints.NameOf(block.Parameters.LastOrDefault(p => p.Name == "tint")?.Value),
            };
            if (doc.Layout.TryGetValue(block.Name, out (int X, int Y) place))
            {
                nodes.Add(shaped with { X = place.X, Y = place.Y, Placed = true });
                continue;
            }

            int column = depth[block.Name];
            double top = columnBottom.TryGetValue(column, out double bottom) ? bottom : 40;
            columnBottom[column] = top + shaped.Height + 30;
            nodes.Add(shaped with { X = 40 + (column * (NodeWidth + 90)), Y = top });
        }

        IReadOnlyList<string> unconnected = Unconnected(doc, spec);
        return new BlockGraph(nodes, links, unconnected) { Badges = BlockBadges.For(doc.Blocks, doc.Diagnostics, unconnected) };
    }

    /// <summary>
    /// The blocks that are not heard: their audio or MIDI outputs feed no other block. The master (type master) is the end of the chain and a block
    /// without audio or MIDI outputs has nothing to send, so neither is listed; a variants block is left out as well (the song check L001 does the same).
    /// </summary>
    /// <param name="doc">The parsed song.</param>
    /// <param name="spec">The templates (for the output types).</param>
    public static IReadOnlyList<string> Unconnected(AmpleDocument doc, SpecData spec)
    {
        ArgumentNullException.ThrowIfNull(doc);
        ArgumentNullException.ThrowIfNull(spec);
        HashSet<string> feeding = new(StringComparer.Ordinal);
        foreach (BlockNode reader in doc.Blocks)
        {
            foreach (var source in reader.Froms)
            {
                if (source.Block != reader.Name) feeding.Add(source.Block);
            }
        }

        List<string> result = [];
        foreach (BlockNode block in doc.Blocks)
        {
            if (block.Type is "master" or "variants" || feeding.Contains(block.Name)) continue;
            if (ComponentTemplates.For(doc, block, spec) is not { } template) continue;
            if (!template.Outputs.Any(o => o.Type == "audio" || IsNoteType(o.Type))) continue;
            if (!result.Contains(block.Name)) result.Add(block.Name);
        }

        return result;
    }

    /// <summary>The ports a block shows: all of its template's when there are few; else the used ones and the next free one, in the template's order.</summary>
    private static IReadOnlyList<string> Ports(IEnumerable<string>? template, IEnumerable<string> used)
    {
        List<string> all = [.. template ?? []];
        HashSet<string> inUse = [.. used];
        foreach (string extra in inUse.Where(u => !all.Contains(u))) all.Add(extra);   // a port the song uses that the template does not list (a dynamic lane)
        if (all.Count <= ManyPorts) return all;
        List<string> shown = [.. all.Where(inUse.Contains)];
        string? free = all.FirstOrDefault(p => !inUse.Contains(p));
        if (free is not null) shown.Add(free);
        return [.. all.Where(shown.Contains)];
    }

    /// <summary>The type of every shown port, from the template ("" for a port the template does not list).</summary>
    private static IReadOnlyList<string> Types(IReadOnlyList<string> shown, IReadOnlyList<PortSpec>? template)
    {
        string[] types = new string[shown.Count];
        for (int i = 0; i < shown.Count; i++)
        {
            types[i] = template?.FirstOrDefault(p => p.Name == shown[i])?.Type ?? "";
        }

        return types;
    }

    /// <summary>The name every shown port has on the card: the name a song writes (<see cref="PortNames.Written"/>), or its own for a port the template does not list.</summary>
    private static IReadOnlyList<string> Labels(IReadOnlyList<string> shown, IReadOnlyList<PortSpec>? template) =>
        [.. shown.Select(port => template?.FirstOrDefault(p => p.Name == port) is { } spec ? PortNames.Written(spec) : port)];

    /// <summary>True for a port type that carries notes (MIDI).</summary>
    internal static bool IsNoteType(string type) => type is "midi" or "midi-sequence" or "notes";

    /// <summary>The role of a block for its colour: mixing blocks by id, else from the template's port types.</summary>
    private static string CategoryOf(string type, TemplateSpec? template)
    {
        if (type is "mixer" or "bus" or "send" or "master") return "mix";
        if (template is null) return "other";
        bool audioIn = template.Inputs.Any(p => p.Type == "audio" && p.Name != "key"), audioOut = template.Outputs.Any(p => p.Type == "audio");
        if (audioOut && !audioIn) return "source";
        if (audioIn && audioOut) return "effect";
        if (template.Inputs.Concat(template.Outputs).Any(p => IsNoteType(p.Type))) return "midi";
        return "other";
    }

    /// <summary>
    /// The song text with a block that was just added put where the person dropped it: the point is the middle of the card, the card lands on the grid,
    /// as with a block type. The text is returned as it was when the place cannot be written (the block then stays where the board puts new blocks).
    /// </summary>
    /// <param name="text">The song text that already has the block.</param>
    /// <param name="block">The name of the new block.</param>
    /// <param name="centreX">The board x of the drop.</param>
    /// <param name="centreY">The board y of the drop.</param>
    /// <param name="parse">Parses a song text with the components it imports (the new import is in it).</param>
    /// <returns>The text with the layout line of the block.</returns>
    public static string Placed(string text, string block, double centreX, double centreY, Func<string, AmpleDocument> parse)
    {
        ArgumentNullException.ThrowIfNull(parse);
        double x = Math.Round((centreX - (NodeWidth / 2)) / 10) * 10, y = Math.Round((centreY - 30) / 10) * 10;
        return Moved(parse(text), text, block, x, y) ?? text;
    }

    /// <summary>The song text with a block moved to a new place (its layout line changed or added), or null when the edit is refused.</summary>
    public static string? Moved(AmpleDocument doc, string text, string block, double x, double y)
    {
        EditResult result = Edits.SetLayout(doc, block, (int)Math.Round(x), (int)Math.Round(y));   // the board snaps (Alt places freely)
        return result.Ok ? Edits.Apply(text, result.Edits) : null;
    }

    /// <summary>The song text with a new connection, or the reason it was refused.</summary>
    public static (string? Text, string? Error) Connected(AmpleDocument doc, SpecData spec, string text, GraphLink link)
    {
        EditResult result = Edits.Connect(doc, spec, link.From, link.Output, link.To, link.Input);
        return result.Ok ? (Edits.Apply(text, result.Edits), null) : (null, result.Error);
    }

    /// <summary>The song text without a connection, or the reason it was refused.</summary>
    public static (string? Text, string? Error) Disconnected(AmpleDocument doc, string text, GraphLink link)
    {
        EditResult result = Edits.Disconnect(doc, link.To, link.Input);
        return result.Ok ? (Edits.Apply(text, result.Edits), null) : (null, result.Error);
    }

    /// <summary>The song text with a new block of a type, named after the type with the first free number, placed at a spot of the board.</summary>
    public static (string? Text, string? Error, string? Name) Added(AmpleDocument doc, SpecData spec, string text, string type, double x, double y, string? version = null)
    {
        HashSet<string> taken = [.. doc.Blocks.Select(b => b.Name)];
        string stem = new([.. type.Where(c => char.IsLetterOrDigit(c) || c == '_')]);
        if (stem.Length == 0 || !char.IsLetter(stem[0])) stem = "block";
        string name = stem;
        for (int n = 2; taken.Contains(name); n++) name = stem + n.ToString(System.Globalization.CultureInfo.InvariantCulture);
        return AddedAs(doc, spec, text, type, name, x, y, version, starter: true);
    }

    /// <summary>The song text with a new block of a type under a name the caller chose (free and valid, <see cref="FileBlocks.BlockName"/>), placed at a spot of the board.</summary>
    public static (string? Text, string? Error, string? Name) AddedAs(AmpleDocument doc, SpecData spec, string text, string type, string name, double x, double y,
        string? version = null, bool starter = false)
    {
        EditResult added = Edits.AddBlock(doc, spec, type, name, version, starter);
        if (!added.Ok) return (null, added.Error, null);
        string withBlock = Edits.Apply(text, added.Edits);
        string? placed = Moved(Parser.Parse(withBlock, spec), withBlock, name, Math.Round(x / 10) * 10, Math.Round(y / 10) * 10);   // a new block lands on the grid
        return (placed ?? withBlock, null, name);
    }

    /// <summary>The song text without a block, or the reason it was refused (another block still reads from it).</summary>
    public static (string? Text, string? Error) Removed(AmpleDocument doc, string text, string block)
    {
        EditResult result = Edits.RemoveBlock(doc, block);
        return result.Ok ? (Edits.Apply(text, result.Edits), null) : (null, result.Error);
    }

    /// <summary>The song text with a parameter set, or the reason it was refused.</summary>
    public static (string? Text, string? Error) WithParameter(AmpleDocument doc, string text, string block, string name, string value, SpecData? spec = null)
    {
        EditResult result = Edits.SetParameter(doc, block, name, value, spec);
        return result.Ok ? (Edits.Apply(text, result.Edits), null) : (null, result.Error);
    }
}
