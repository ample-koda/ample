using Ample.Language;

namespace Ample.Serendipity;

/// <summary>What a block is for the walk from the mix back to the sources of a line.</summary>
public enum PlaylistKind
{
    /// <summary>The template of the block type is not known.</summary>
    Unknown,

    /// <summary>Makes sound from nothing audio (an instrument, a sampler, an imported file).</summary>
    Source,

    /// <summary>Takes audio and gives audio (an effect, a group, a module with inputs).</summary>
    Chain,

    /// <summary>Joins several audio inputs (bus, mixer, send, join).</summary>
    Merge,

    /// <summary>The master block at the end of the song.</summary>
    Tail,

    /// <summary>Changes notes on their way to an instrument (arpeggiator, chord, transpose ...).</summary>
    NoteStep,

    /// <summary>Makes notes (a midi-clip, a midi file).</summary>
    NoteSource,

    /// <summary>Makes a control curve (curve, follow, map ...).</summary>
    Control,

    /// <summary>Gives text or data (lyrics, a mood scene).</summary>
    Data,
}

/// <summary>A source of a line: the block (null when the chain starts with nothing) and the chain blocks between it and the line's own chain.</summary>
/// <param name="Block">The source block, or null.</param>
/// <param name="Pre">The blocks between the source and the merge it plays into.</param>
public sealed record PlaylistSource(string? Block, IReadOnlyList<string> Pre);

/// <summary>The note side of an instrument of a line: the instrument and its note blocks, the note source first.</summary>
/// <param name="Instrument">The instrument.</param>
/// <param name="Steps">The note blocks, the note source first.</param>
public sealed record PlaylistNoteSide(string Instrument, IReadOnlyList<string> Steps);

/// <summary>A clip of a line: one part of one block (the block that is placed: the source, or its note source when only that one has parts).</summary>
/// <param name="Block">The block whose part it is.</param>
/// <param name="Index">The index of the part.</param>
/// <param name="At">The first bar (1-based).</param>
/// <param name="Length">The length in bars.</param>
/// <param name="Auto">Whether the length is written as <c>auto</c>.</param>
/// <param name="Name">The name of the part, or empty.</param>
/// <param name="Implicit">Whether the block has no placement (it plays the whole song; the clip cannot be dragged).</param>
public sealed record PlaylistClip(string Block, int Index, int At, int Length, bool Auto, string Name, bool Implicit)
{
    /// <summary>Gets the instrument that plays the clip: the block itself, or the one its notes go to.</summary>
    public string Source { get; init; } = Block;

    /// <summary>Gets a value indicating whether the clip begins or ends inside a bar, so that <see cref="At"/> and <see cref="Length"/> are the bars it lies in (<see cref="PlacedClips"/>).</summary>
    public bool Fine { get; init; }

    /// <summary>Gets where the clip begins, in bars: 9.5 is halfway bar 9.</summary>
    public double Start { get; init; } = At;

    /// <summary>Gets how long the clip is, in bars.</summary>
    public double Span { get; init; } = Length;

    /// <summary>Gets the bars inside the clip in which no note begins, because what gives its notes has no clip there; empty when there are none.</summary>
    public IReadOnlyList<PlaylistSilence> Silent { get; init; } = [];
}

/// <summary>Bars inside a clip in which no note begins, because what gives its notes has no clip there.</summary>
/// <param name="At">The first bar of the song (1-based).</param>
/// <param name="Length">The length in bars.</param>
/// <param name="By">The blocks that give the notes and have no clip there.</param>
public sealed record PlaylistSilence(int At, int Length, IReadOnlyList<string> By);

/// <summary>A link between lines that is not the main route: a sidechain key, a send or a side input.</summary>
/// <param name="Kind">"key", "send" or "side".</param>
/// <param name="From">The block the link starts at.</param>
/// <param name="To">The block it goes to (null for a send into a line whose head is shared).</param>
/// <param name="FromLine">The id of the line of <paramref name="From"/>, or null.</param>
/// <param name="ToLine">The id of the line of <paramref name="To"/>, or null.</param>
public sealed record PlaylistLink(string Kind, string From, string? To, string? FromLine, string? ToLine);

/// <summary>A block that is on no line, with the reason.</summary>
/// <param name="Block">The block.</param>
/// <param name="Reason">Why it is loose.</param>
public sealed record PlaylistLoose(string Block, string Reason)
{
    /// <summary>Gets the block that reads this one by its name, or null when none does: then nothing hears it.</summary>
    public string? Reader { get; init; }
}

/// <summary>A group of lines: a board group that holds the line, or a computed one (never written to the song).</summary>
/// <param name="Title">The title.</param>
/// <param name="Custom">Whether it is a group of the board.</param>
/// <param name="Partial">Whether the board group holds only a part of one of its lines.</param>
/// <param name="Lines">The ids of its lines, in row order.</param>
public sealed record PlaylistGroup(string Title, bool Custom, bool Partial, IReadOnlyList<string> Lines);

/// <summary>One line of the Playlist: a chain from its sources to the bus it plays into.</summary>
public sealed class PlaylistLine
{
    /// <summary>Gets the id (line-1, line-2 ...; stable for one song text).</summary>
    public required string Id { get; init; }

    /// <summary>Gets the bus the line plays into, or null for a song without a bus.</summary>
    public string? Terminal { get; init; }

    /// <summary>Gets the input of the terminal the line plays into (audio3), or null.</summary>
    public string? Input { get; init; }

    /// <summary>Gets the number of that input (3 for audio3; 0 without).</summary>
    public int Port { get; init; }

    /// <summary>Gets the chain, the source side first and the block that feeds the terminal last.</summary>
    public List<string> Chain { get; } = [];

    /// <summary>Gets the sources.</summary>
    public List<PlaylistSource> Sources { get; } = [];

    /// <summary>Gets the note sides of the instruments.</summary>
    public List<PlaylistNoteSide> NoteSides { get; } = [];

    /// <summary>Gets the control and data blocks that steer or feed the line.</summary>
    public List<string> Lanes { get; } = [];

    /// <summary>Gets or sets the name (a <c>line</c> line of the view block, else computed).</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Gets or sets whether the name comes from the view block.</summary>
    public bool CustomName { get; set; }

    /// <summary>Gets or sets the block the name is kept on (the first of the line in chain order that has one, else the block that feeds the terminal).</summary>
    public string NameBlock { get; set; } = string.Empty;

    /// <summary>Gets the clips.</summary>
    public List<PlaylistClip> Clips { get; } = [];

    /// <summary>Gets or sets the title of the group of the line.</summary>
    public string Group { get; set; } = string.Empty;

    /// <summary>Gets or sets the row (0-based, in the order the lines are shown).</summary>
    public int Row { get; set; }

    /// <summary>Gets the instruments whose note source also feeds another line.</summary>
    public List<string> SharedNotes { get; } = [];

    /// <summary>Gets every block of the line: chain, sources, note blocks and lanes.</summary>
    public IEnumerable<string> Blocks => Chain.Concat(Sources.Select(s => s.Block).OfType<string>()).Concat(NoteSides.SelectMany(n => n.Steps)).Concat(Lanes).Distinct(StringComparer.Ordinal);

    /// <summary>Gets the block whose sound stands for the line on its own: the last block of its chain, else its first source.</summary>
    public string? TakeBlock => Chain.Count > 0 ? Chain[^1] : Sources.FirstOrDefault(s => s.Block is not null)?.Block;
}

/// <summary>The lines of a song, its tail and what fits nowhere.</summary>
/// <param name="Lines">The lines in row order.</param>
/// <param name="Tail">The blocks after the final bus (the master chain).</param>
/// <param name="Terminals">The buses the lines play into, the final one first.</param>
/// <param name="Links">The keys, sends and side links.</param>
/// <param name="Loose">The blocks on no line.</param>
/// <param name="Groups">The groups of lines.</param>
/// <param name="SongBars">The bars of the song (the end of its last part).</param>
public sealed record PlaylistLayout(
    IReadOnlyList<PlaylistLine> Lines,
    IReadOnlyList<string> Tail,
    IReadOnlyList<string> Terminals,
    IReadOnlyList<PlaylistLink> Links,
    IReadOnlyList<PlaylistLoose> Loose,
    IReadOnlyList<PlaylistGroup> Groups,
    int SongBars)
{
    /// <summary>Gets an empty layout.</summary>
    public static PlaylistLayout Empty { get; } = new([], [], [], [], [], [], 1);

    /// <summary>Gets the block whose sound is the whole mix: the last block of the tail, else the final bus, else null (a song without a bus has no mix block).</summary>
    public string? MixBlock => Tail.Count > 0 ? Tail[^1] : Terminals.Count > 0 ? Terminals[0] : null;
}

/// <summary>
/// How a parsed song becomes the lines of the Playlist (plan/playlist-view/README.md section 4): the native twin of web/lib/playlist-model.mjs. A pure function of the parsed
/// document, the templates, the board groups and the view lines, so it is tested without a window. Every block of the song appears exactly once: in a line (chain, source,
/// note side, lane), in the tail, as a terminal, or as a loose block with the reason.
/// </summary>
public static class PlaylistModel
{
    // the categories of the spec that the walk needs (spec/templates/*.json "category"; the C# template does not carry it): a test compares this table with the spec files
    internal static readonly IReadOnlySet<string> MidiEffects = new HashSet<string>(StringComparer.Ordinal) { "arpeggiator", "strum", "chord", "midi-humanize", "quantize", "transpose", "marbles" };
    internal static readonly IReadOnlySet<string> Controls = new HashSet<string>(StringComparer.Ordinal) { "curve", "fire", "follow", "group", "map", "scorer", "variants" };
    internal static readonly IReadOnlySet<string> DataTypes = new HashSet<string>(StringComparer.Ordinal) { "lyrics", "mood-scene" };

    private static readonly string[] StatusOrder = ["failed", "building", "not built", "stale", "built", "cache hit", "frozen"];

    private static readonly Dictionary<string, string> TypeGroup = new(StringComparer.Ordinal)
    {
        ["drums"] = "Drums",
        ["sampler"] = "Samples",
        ["synth"] = "Instruments",
        ["bass"] = "Instruments",
        ["piano"] = "Instruments",
        ["guitar"] = "Instruments",
        ["gm"] = "Instruments",
        ["midi-render"] = "Instruments",
        ["import-audio"] = "Audio",
        ["ai-voice"] = "Voices",
        ["choir"] = "Voices",
        ["ace-music"] = "Voices",
    };

    /// <summary>Gives what a block type is for the walk.</summary>
    /// <param name="type">The block type.</param>
    /// <param name="template">Its template, or null when it is not known.</param>
    /// <returns>The kind.</returns>
    public static PlaylistKind KindOf(string type, TemplateSpec? template)
    {
        if (template is null) return PlaylistKind.Unknown;
        if (type == "master") return PlaylistKind.Tail;
        if (type is "bus" or "mixer" or "send" or "join") return PlaylistKind.Merge;
        if (type is "group" or "variants") return PlaylistKind.Chain;
        IReadOnlyList<PortSpec> ins = template.Inputs, outs = template.Outputs;
        bool audioOut = outs.Any(p => p.Type == "audio");
        if (MidiEffects.Contains(type)) return PlaylistKind.NoteStep;
        if (Controls.Contains(type)) return PlaylistKind.Control;
        if (outs.Count > 0 && outs.All(p => p.Type is "midi" or "midi-sequence") && !ins.Any(p => p.Type == "audio")) return ins.Count > 0 ? PlaylistKind.NoteStep : PlaylistKind.NoteSource;
        if (type is "midi" or "midi-clip") return PlaylistKind.NoteSource;
        if (DataTypes.Contains(type)) return PlaylistKind.Data;
        if (!audioOut) return outs.Any(p => p.Type is "text" or "data") ? PlaylistKind.Data : PlaylistKind.Unknown;
        return ins.Any(p => p.Type == "audio" && p.Name != "key") ? PlaylistKind.Chain : PlaylistKind.Source;   // an effect when audio comes in (a key does not count)
    }

    private static int PortNumber(string? name)
    {
        if (string.IsNullOrEmpty(name)) return 0;
        int end = name.Length, start = end;
        while (start > 0 && char.IsAsciiDigit(name[start - 1])) start--;
        return start < end && int.TryParse(name.AsSpan(start, Math.Min(9, end - start)), out int n) ? n : 0;
    }

    private static bool IsKey(string input) => input == "key";

    private static bool IsMainAudio(string input, TemplateSpec? template)
    {
        PortSpec? port = template?.Inputs.FirstOrDefault(p => p.Name == input);
        return (port is null || port.Type is "audio" or "render" or "region") && !IsKey(input);
    }

    private sealed record Node(string Name, string Type, TemplateSpec? Template, IReadOnlyList<FromLine> Froms, IReadOnlyList<Part> Parts, IReadOnlyList<Parameter> Parameters, bool Disabled);

    private sealed record Edge(string From, string Output, string To, string Input);

    /// <summary>Derives the lines of a song.</summary>
    /// <param name="doc">The parsed song.</param>
    /// <param name="spec">The templates (the song's own spec, with its components, when it has one).</param>
    /// <param name="boardGroups">The groups of the board (they win over the computed groups), or null.</param>
    /// <param name="view">The names and the order of the view block, or null.</param>
    /// <param name="statusOf">The build state of a block, or null.</param>
    /// <returns>The layout.</returns>
    public static PlaylistLayout Derive(AmpleDocument doc, SpecData spec, IReadOnlyList<BoardGroup>? boardGroups = null, PlaylistViewLines? view = null, Func<string, string?>? statusOf = null)
    {
        ArgumentNullException.ThrowIfNull(doc);
        ArgumentNullException.ThrowIfNull(spec);
        Dictionary<string, Node> blocks = new(StringComparer.Ordinal);
        foreach (BlockNode b in doc.Blocks)
        {
            if (b.Skipped || b.Name.Length == 0 || blocks.ContainsKey(b.Name)) continue;
            bool disabled = b.Flags.Contains("disabled") || b.Parameters.Any(p => p.Name == "enabled" && p.Value.Trim() is "off" or "false");
            blocks[b.Name] = new Node(b.Name, b.Type, spec.Templates.GetValueOrDefault(b.Type), b.Froms, b.Parts, b.Parameters, disabled);
        }

        foreach (UseNode u in doc.Uses)
        {
            if (u.Instance.Length == 0 || blocks.ContainsKey(u.Instance)) continue;
            // a module instance: the parse does not carry its ports, so its own inputs say it all (none: a source, some: a step of a chain)
            List<PortSpec> ins = [.. u.Froms.Select(f => new PortSpec(f.Input, "audio", false))];
            TemplateSpec template = new("module", u.Module, "stable", u.Version, false, null, ins, [new PortSpec("audio", "audio", false)],
                new Dictionary<string, string>(), new Dictionary<string, TemplateParameterSpec>(), string.Empty);
            blocks[u.Instance] = new Node(u.Instance, "module", template, u.Froms, [], u.Parameters, false);
        }

        static PlaylistKind KindOfNode(Node n) => n.Type == "module" ? (n.Froms.Count == 0 ? PlaylistKind.Source : PlaylistKind.Chain) : KindOf(n.Type, n.Template);
        Dictionary<string, PlaylistKind> kind = blocks.ToDictionary(p => p.Key, p => KindOfNode(p.Value), StringComparer.Ordinal);
        List<Edge> edges = [];
        foreach (Node b in blocks.Values)
        {
            foreach (FromLine f in b.Froms)
            {
                if (blocks.ContainsKey(f.Block) && !f.Disabled) edges.Add(new Edge(f.Block, f.Output, b.Name, f.Input));
            }
        }

        Dictionary<string, List<Edge>> inputsOf = blocks.Keys.ToDictionary(n => n, _ => new List<Edge>(), StringComparer.Ordinal);
        Dictionary<string, List<Edge>> consumersOf = blocks.Keys.ToDictionary(n => n, _ => new List<Edge>(), StringComparer.Ordinal);
        foreach (Edge e in edges)
        {
            inputsOf[e.To].Add(e);
            consumersOf[e.From].Add(e);
        }

        List<Edge> MainIn(string name) => [.. inputsOf[name].Where(e => IsMainAudio(e.Input, blocks[name].Template))
            .OrderBy(e => e.Input == "audio" ? 0 : 1).ThenBy(e => PortNumber(e.Input))];
        static bool Audio(PlaylistKind k) => k is PlaylistKind.Source or PlaylistKind.Chain or PlaylistKind.Merge or PlaylistKind.Tail;

        // 1. terminals and tail: from every audio sink back through single-input steps to the first merge
        List<string> sinks = [.. blocks.Keys.Where(n => Audio(kind[n]) && !consumersOf[n].Any(e => Audio(kind[e.To]) && IsMainAudio(e.Input, blocks[e.To].Template)))];
        List<string> terminals = [];
        Dictionary<string, List<string>> tailOf = new(StringComparer.Ordinal);
        HashSet<string> claimed = new(StringComparer.Ordinal);
        foreach (string sink in sinks)
        {
            List<string> tail = [];
            string? cur = sink;
            int guard = 0;
            while (cur is not null && guard++ < 1000)
            {
                List<Edge> ins = MainIn(cur);
                if (kind[cur] == PlaylistKind.Merge && ins.Count >= 2) break;
                if (kind[cur] == PlaylistKind.Source) { cur = null; break; }
                tail.Insert(0, cur);
                cur = ins.Count > 0 ? ins[0].From : null;
                if (cur is not null && tail.Contains(cur)) cur = null;   // a loop in the graph
            }

            if (cur is not null && kind[cur] == PlaylistKind.Merge && !terminals.Contains(cur))
            {
                terminals.Add(cur);
                tailOf[cur] = tail;
            }
        }

        // the final bus is the one with the most inputs when several qualify; the order of discovery otherwise
        terminals = [.. terminals.Select((t, i) => (t, i)).OrderByDescending(x => inputsOf[x.t].Count).ThenBy(x => x.i).Select(x => x.t)];
        List<string> tailBlocks = [.. terminals.SelectMany(t => tailOf[t]).Distinct(StringComparer.Ordinal)];
        foreach (string n in tailBlocks) claimed.Add(n);
        foreach (string n in terminals) claimed.Add(n);

        // 2. walk back from every input of a terminal
        List<PlaylistLine> lines = [];
        Dictionary<string, (PlaylistLine Line, string Role)> lineOf = new(StringComparer.Ordinal);
        List<(string From, string? To, PlaylistLine? Line)> sends = [];
        List<(string From, string To)> sides = [];
        bool Assign(string name, PlaylistLine line, string role)
        {
            if (lineOf.ContainsKey(name)) return false;
            lineOf[name] = (line, role);
            claimed.Add(name);
            return true;
        }

        void Collect(string head, PlaylistLine line)
        {
            List<string> chain = [];
            List<PlaylistSource> sources = [];
            int guard = 0;
            void Walk(string name, List<string> path)
            {
                if (guard++ > 5000) return;
                if (claimed.Contains(name))
                {
                    if (!lineOf.ContainsKey(name)) sends.Add((name, null, line));   // a bus of its own; a cable from another line is found in step 7
                    return;
                }

                PlaylistKind k = kind[name];
                if (k == PlaylistKind.Source)
                {
                    Assign(name, line, "source");
                    sources.Add(new PlaylistSource(name, path));
                    return;
                }

                Assign(name, line, k == PlaylistKind.Merge ? "bus" : "chain");
                List<Edge> ins = [.. MainIn(name).OrderBy(e => PortNumber(e.Input))];
                chain.Insert(0, name);
                if (k == PlaylistKind.Merge || ins.Count > 1)
                {
                    // a merge inside a line (the bus of a kick with two halves): its inputs are sources of this line; another step with two inputs keeps the first as the route
                    for (int i = 0; i < ins.Count; i++)
                    {
                        if (k == PlaylistKind.Merge) Walk(ins[i].From, []);
                        else if (i == 0) Walk(ins[i].From, [name, .. path]);
                        else sides.Add((ins[i].From, name));
                    }

                    return;
                }

                if (ins.Count > 0) Walk(ins[0].From, path);
                else sources.Add(new PlaylistSource(null, path));
            }

            Walk(head, []);
            line.Chain.AddRange(chain);
            line.Sources.AddRange(sources);
        }

        foreach (string terminal in terminals)
        {
            foreach (Edge e in inputsOf[terminal].Where(e => IsMainAudio(e.Input, blocks[terminal].Template)).OrderBy(e => PortNumber(e.Input)))
            {
                PlaylistLine line = new() { Id = $"line-{lines.Count + 1}", Terminal = terminal, Input = e.Input, Port = PortNumber(e.Input) };
                if (claimed.Contains(e.From)) { sends.Add((e.From, terminal, null)); continue; }   // it is on another line, or it is a bus of its own
                Collect(e.From, line);
                lines.Add(line);
            }
        }

        // a song without a bus: each sink chain is a line of its own
        if (terminals.Count == 0)
        {
            foreach (string sink in sinks)
            {
                if (claimed.Contains(sink)) continue;
                PlaylistLine line = new() { Id = $"line-{lines.Count + 1}" };
                Collect(sink, line);
                lines.Add(line);
            }
        }

        // 3. the note side of every instrument: its midi input, back to the note source
        Dictionary<string, HashSet<string>> noteUsers = new(StringComparer.Ordinal);
        foreach (PlaylistLine line in lines)
        {
            foreach (PlaylistSource s in line.Sources)
            {
                if (s.Block is not { } instrument) continue;
                HashSet<string> midiIn = [.. (blocks[instrument].Template?.Inputs ?? []).Where(p => p.Type is "midi" or "midi-sequence").Select(p => p.Name)];
                foreach (Edge e in inputsOf[instrument].Where(x => midiIn.Contains(x.Input)))
                {
                    List<string> steps = [];
                    string? cur = e.From;
                    int guard = 0;
                    while (cur is not null && guard++ < 1000 && kind[cur] is PlaylistKind.NoteStep or PlaylistKind.NoteSource or PlaylistKind.Control && !steps.Contains(cur))
                    {
                        steps.Insert(0, cur);
                        if (kind[cur] == PlaylistKind.NoteSource) break;
                        cur = inputsOf[cur].Count > 0 ? inputsOf[cur][0].From : null;
                    }

                    // notes that say where the clips of this line lie read the pattern: that one is what a person opens and changes, so it comes first
                    if (steps.Count > 0 && doc.Blocks.FirstOrDefault(b => b.Name == instrument) is { } heard && PlacedClips.Of(doc, heard) is { } spots
                        && spots.Holder == steps[0] && blocks.ContainsKey(spots.Pattern) && !steps.Contains(spots.Pattern)) steps.Insert(0, spots.Pattern);
                    line.NoteSides.Add(new PlaylistNoteSide(instrument, steps));
                    foreach (string step in steps)
                    {
                        if (!noteUsers.TryGetValue(step, out HashSet<string>? users)) noteUsers[step] = users = new(StringComparer.Ordinal);
                        users.Add(line.Id);
                        if (!lineOf.ContainsKey(step)) Assign(step, line, "note");
                    }
                }
            }
        }

        HashSet<string> sharedNotes = [.. noteUsers.Where(p => p.Value.Count > 1).Select(p => p.Key)];

        // 4. keys: a key is not part of a chain, it links the line of its source to the line that is ducked
        List<PlaylistLink> links = [];
        foreach (Edge e in edges.Where(e => IsKey(e.Input)))
        {
            links.Add(new PlaylistLink("key", e.From, e.To, lineOf.GetValueOrDefault(e.From).Line?.Id, lineOf.GetValueOrDefault(e.To).Line?.Id));
        }

        // 5. control and data blocks are lanes of the line they steer or feed (the consumer first, else the block they read)
        PlaylistLine? LaneFor(string name)
        {
            foreach (Edge c in consumersOf[name]) if (lineOf.TryGetValue(c.To, out var l)) return l.Line;
            foreach (BlockNode b in doc.Blocks.Where(b => b.ControlRefs.Any(r => r.Block == name))) if (lineOf.TryGetValue(b.Name, out var l)) return l.Line;
            foreach (Edge i in inputsOf[name]) if (lineOf.TryGetValue(i.From, out var l)) return l.Line;
            return null;
        }

        foreach ((string name, PlaylistKind k) in kind)
        {
            if (claimed.Contains(name) || k is not (PlaylistKind.Control or PlaylistKind.Data)) continue;
            if (LaneFor(name) is { } line)
            {
                line.Lanes.Add(name);
                Assign(name, line, "lane");
            }
        }

        // 6. everything else is loose, with the reason
        List<PlaylistLoose> loose = [];
        ILookup<string, string> readers = doc.Blocks.SelectMany(b => BlockMentions.Named(b).Where(n => n != b.Name).Select(n => (Name: n, By: b.Name)))
            .ToLookup(r => r.Name, r => r.By, StringComparer.Ordinal);
        foreach ((string name, Node b) in blocks)
        {
            if (claimed.Contains(name)) continue;
            string reason = kind[name] == PlaylistKind.Unknown ? "the template of this block type is not known"
                : b.Disabled ? "the block is switched off"
                : readers[name].FirstOrDefault() is { } by ? "read by " + by
                : consumersOf[name].Count == 0 && inputsOf[name].Count == 0 ? "it is not connected to anything"
                : "it does not reach the mix";
            loose.Add(new PlaylistLoose(name, reason) { Reader = readers[name].FirstOrDefault() });
        }

        // 7. sends: an edge from a line to a block of another line that is not the route into a terminal; and the lines whose head was already on a line
        foreach (Edge e in edges)
        {
            if (IsKey(e.Input) || !lineOf.TryGetValue(e.From, out var from) || !lineOf.TryGetValue(e.To, out var to)) continue;
            if (from.Line == to.Line || from.Role == "note" || to.Role == "lane") continue;
            links.Add(new PlaylistLink("send", e.From, e.To, from.Line.Id, to.Line.Id));
        }

        foreach ((string from, string? to, PlaylistLine? line) in sends) links.Add(new PlaylistLink("send", from, to, lineOf.GetValueOrDefault(from).Line?.Id, line?.Id));
        foreach ((string from, string to) in sides) links.Add(new PlaylistLink("side", from, to, lineOf.GetValueOrDefault(from).Line?.Id, lineOf.GetValueOrDefault(to).Line?.Id));

        // 8. clips: the parts of a source (or of its note source when only that one is placed), else the whole song
        int songBars = Math.Max(1, blocks.Values.SelectMany(b => b.Parts).Select(p => p.At + p.Length - 1).DefaultIfEmpty(1).Max());
        IEnumerable<PlaylistClip> ClipsOf(string name, PlaylistLine line)
        {
            Node b = blocks[name];
            if (doc.Blocks.FirstOrDefault(x => x.Name == name) is { } heard && PlacedClips.Of(doc, heard) is { } spots)
            {
                return spots.Clips.Select((c, i) =>
                {
                    double start = 1 + (c.At.Time(spots.Bar) / (double)spots.Bar), span = c.Length / (double)spots.Bar;
                    return new PlaylistClip(name, i, c.At.Bar, (int)Math.Ceiling(start + span - 1e-9) - c.At.Bar, false, string.Empty, false) { Fine = true, Start = start, Span = span };
                });
            }

            if (b.Parts.Count == 0)
            {
                string? placed = line.NoteSides.Where(n => n.Instrument == name).SelectMany(n => n.Steps).FirstOrDefault(s => blocks[s].Parts.Count > 0);
                if (placed is not null) b = blocks[placed];
            }

            if (b.Parts.Count > 0) return b.Parts.Select((p, i) => new PlaylistClip(b.Name, i, p.At, Math.Max(1, p.Length), p.Auto, p.Name, false) { Source = name });
            int bars = b.Parameters.FirstOrDefault(p => p.Name == "bars")?.Number is { } n && n > 0 ? (int)n : songBars;
            return [new PlaylistClip(name, 0, 1, bars, false, string.Empty, true)];
        }

        // the bars inside a clip in which no note begins, because what gives its notes has no clip there
        Func<string, int, int, IReadOnlyList<NoteGap>> silentIn = NoteGaps.In(doc);
        PlaylistClip WithSilence(PlaylistClip clip) => clip.Fine || clip.Auto ? clip
            : clip with { Silent = [.. silentIn(clip.Source, clip.At, clip.Length).Select(g => new PlaylistSilence(g.At, g.Length, g.By))] };

        // 9. names, order, groups
        IReadOnlyDictionary<string, string> names = view?.Names ?? new Dictionary<string, string>();
        foreach (PlaylistLine line in lines)
        {
            string? firstSource = line.Sources.FirstOrDefault(s => s.Block is not null)?.Block;
            string? root = Enumerable.Reverse(line.Chain).FirstOrDefault(n => blocks[n].Type is "bus" or "mixer") ?? (line.Chain.Count > 0 ? line.Chain[^1] : firstSource);
            string? custom = Enumerable.Reverse(line.Chain).Concat(line.Sources.Select(s => s.Block).OfType<string>()).FirstOrDefault(names.ContainsKey);
            line.Name = custom is not null ? names[custom] : root is not null ? (root.EndsWith("-bus", StringComparison.Ordinal) ? root[..^4] : root) : line.Id;
            line.CustomName = custom is not null;
            line.NameBlock = custom ?? root ?? string.Empty;
            foreach (PlaylistSource s in line.Sources) if (s.Block is { } source) line.Clips.AddRange(ClipsOf(source, line).Select(WithSilence));
            line.SharedNotes.AddRange(line.NoteSides.Where(n => n.Steps.Any(sharedNotes.Contains)).Select(n => n.Instrument));
        }

        IReadOnlyList<string> order = view?.Order ?? [];
        int OrderIndex(PlaylistLine line)
        {
            int best = int.MaxValue;
            foreach (string n in line.Blocks)
            {
                int i = IndexOf(order, n);
                if (i >= 0 && i < best) best = i;
            }

            return best;
        }

        lines = [.. lines.OrderBy(OrderIndex).ThenBy(l => l.Port).ThenBy(l => l.Name, StringComparer.OrdinalIgnoreCase)];
        for (int i = 0; i < lines.Count; i++) lines[i].Row = i;
        IReadOnlyList<PlaylistGroup> groups = GroupLines(lines, blocks, boardGroups ?? []);
        return new PlaylistLayout(lines, tailBlocks, terminals, links, loose, groups, songBars);
    }

    /// <summary>Gives the worst build state of the blocks of a line (failed before building before not built ...), or null.</summary>
    /// <param name="line">The line.</param>
    /// <param name="statusOf">The state of a block, or null.</param>
    /// <returns>The state, or null.</returns>
    public static string? StatusOf(PlaylistLine line, Func<string, string?> statusOf)
    {
        ArgumentNullException.ThrowIfNull(line);
        ArgumentNullException.ThrowIfNull(statusOf);
        List<string> all = [.. line.Chain.Concat(line.Sources.Select(s => s.Block).OfType<string>()).Select(statusOf).OfType<string>()];
        return StatusOrder.FirstOrDefault(all.Contains) ?? all.FirstOrDefault();
    }

    // the build state that speaks for a line: the worst of its blocks (a failure first, the cache last)
    private static readonly CardBuildKind[] LineStateOrder =
    [
        CardBuildKind.Failed, CardBuildKind.Blocked, CardBuildKind.Running, CardBuildKind.Waiting, CardBuildKind.Stale, CardBuildKind.None,
        CardBuildKind.Done, CardBuildKind.Cached,
    ];

    /// <summary>Gives the build state of a line from the states of the cards: the worst of its chain, sources and note blocks, or null when none is known.</summary>
    /// <param name="line">The line.</param>
    /// <param name="states">The state of each block (the board's snapshot).</param>
    /// <returns>The state, or null.</returns>
    public static CardBuildState? LineState(PlaylistLine line, IReadOnlyDictionary<string, CardBuildState> states)
    {
        ArgumentNullException.ThrowIfNull(line);
        ArgumentNullException.ThrowIfNull(states);
        List<CardBuildState> known = [.. line.Blocks.Where(b => !line.Lanes.Contains(b)).Select(b => states.GetValueOrDefault(b)).OfType<CardBuildState>()];
        foreach (CardBuildKind kind in LineStateOrder)
        {
            if (known.FirstOrDefault(s => s.Kind == kind) is { } found) return found;
        }

        return null;
    }

    private static int IndexOf(IReadOnlyList<string> list, string item)
    {
        for (int i = 0; i < list.Count; i++) if (list[i] == item) return i;
        return -1;
    }

    // a board group wins (the one that holds the block feeding the terminal, else any block of the line: partial); otherwise the type of the source, then a shared prefix, else "Lines"
    private static List<PlaylistGroup> GroupLines(List<PlaylistLine> lines, Dictionary<string, Node> blocks, IReadOnlyList<BoardGroup> boardGroups)
    {
        List<(string Title, bool Custom, bool Partial, List<string> Lines)> groups = [];
        void Put(string title, PlaylistLine line, bool custom, bool partial)
        {
            int i = groups.FindIndex(g => g.Title == title);
            if (i < 0) { groups.Add((title, custom, partial, [line.Id])); }
            else
            {
                groups[i].Lines.Add(line.Id);
                if (partial && !groups[i].Partial) groups[i] = groups[i] with { Partial = true };
            }

            line.Group = title;
        }

        Dictionary<string, (string? Type, string Prefix)> defaults = new(StringComparer.Ordinal);
        Dictionary<string, int> byPrefix = new(StringComparer.Ordinal);
        foreach (PlaylistLine line in lines)
        {
            string? feeder = line.Chain.Count > 0 ? line.Chain[^1] : null;
            List<string> own = [.. line.Chain, .. line.Sources.Select(s => s.Block).OfType<string>()];
            BoardGroup? found = boardGroups.FirstOrDefault(g => feeder is not null && g.Members.Contains(feeder)) ?? boardGroups.FirstOrDefault(g => own.Any(g.Members.Contains));
            if (found is not null)
            {
                Put(found.Title.Length > 0 ? found.Title : found.Id, line, true, !(feeder is not null && found.Members.Contains(feeder)));
                continue;
            }

            string? first = line.Sources.FirstOrDefault(s => s.Block is not null)?.Block;
            string? type = first is not null ? TypeGroup.GetValueOrDefault(blocks[first].Type) : null;
            string prefix = line.Name.Split('-', '_', ' ')[0];
            defaults[line.Id] = (type, prefix);
            byPrefix[prefix] = byPrefix.GetValueOrDefault(prefix) + 1;
        }

        Dictionary<string, int> typeCounts = new(StringComparer.Ordinal);
        foreach ((string? type, _) in defaults.Values) if (type is not null) typeCounts[type] = typeCounts.GetValueOrDefault(type) + 1;
        foreach (PlaylistLine line in lines)
        {
            if (!defaults.TryGetValue(line.Id, out var d)) continue;
            if (d.Type is not null && typeCounts[d.Type] >= 2) Put(d.Type, line, false, false);
            else if (d.Prefix.Length > 0 && byPrefix[d.Prefix] >= 2) Put(d.Prefix, line, false, false);
            else Put("Lines", line, false, false);
        }

        return [.. groups.Select(g => new PlaylistGroup(g.Title, g.Custom, g.Partial, g.Lines))];
    }
}
