using System.Text.RegularExpressions;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>One block for the play lights: its id, type, the bars it plays, whether it is switched off, and the notes and bars of a MIDI clip (for note references).</summary>
/// <param name="Id">The block name.</param>
/// <param name="Type">The block type.</param>
/// <param name="Parts">The bars it plays (first bar, number of bars); empty when it plays wherever what it feeds plays.</param>
/// <param name="Disabled">Whether the block is switched off (the disabled flag).</param>
/// <param name="Notes">The notes parameter of a MIDI clip (a note pipeline names other clips), else empty.</param>
/// <param name="Bars">The bars parameter of a MIDI clip, or null.</param>
public sealed record ActivityNode(string Id, string Type, IReadOnlyList<(int At, int Length)> Parts, bool Disabled = false, string Notes = "", double? Bars = null);

/// <summary>One link for the play lights.</summary>
/// <param name="From">The block that sends.</param>
/// <param name="Output">Its output.</param>
/// <param name="To">The block that receives.</param>
/// <param name="Input">Its input.</param>
/// <param name="Type">The port type of the output (audio, midi, render, midi-sequence, text...).</param>
/// <param name="Disabled">Whether the link is kept but switched off.</param>
public sealed record ActivityLink(string From, string Output, string To, string Input, string Type, bool Disabled = false)
{
    /// <summary>Gets the key of the link, the same shape as in the browser (from:out>to:inp).</summary>
    public string Key => BlockActivity.LinkKey(From, Output, To, Input);
}

/// <summary>The graph the play lights read: the blocks and links of the song.</summary>
/// <param name="Nodes">The blocks.</param>
/// <param name="Links">The links.</param>
public sealed record ActivityGraph(IReadOnlyList<ActivityNode> Nodes, IReadOnlyList<ActivityLink> Links)
{
    /// <summary>Gets an empty graph.</summary>
    public static ActivityGraph Empty { get; } = new([], []);

    /// <summary>Makes the graph of a song from its model and the board graph (which knows the port types).</summary>
    /// <param name="doc">The parsed song.</param>
    /// <param name="graph">The board graph of the same text.</param>
    /// <returns>The graph.</returns>
    public static ActivityGraph From(AmpleDocument doc, BlockGraph graph)
    {
        ArgumentNullException.ThrowIfNull(doc);
        ArgumentNullException.ThrowIfNull(graph);
        Dictionary<string, GraphNode> board = graph.Nodes.GroupBy(n => n.Name, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        List<ActivityNode> nodes = [];
        List<ActivityLink> links = [];
        foreach (BlockNode block in doc.Blocks)
        {
            if (block.Skipped) continue;
            string notes = block.Type == "midi-clip" ? block.Parameters.FirstOrDefault(p => p.Name == "notes")?.Value ?? string.Empty : string.Empty;
            double? bars = block.Parameters.FirstOrDefault(p => p.Name == "bars")?.Value is { } b
                && double.TryParse(b, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double v) ? v : null;
            nodes.Add(new ActivityNode(block.Name, block.Type, [.. block.Parts.Select(p => (p.At, p.Length))], block.Flags.Contains("disabled"), notes, bars));
            foreach (FromLine from in block.Froms)
            {
                string type = board.TryGetValue(from.Block, out GraphNode? source) ? source.OutputType(from.Output) : string.Empty;
                links.Add(new ActivityLink(from.Block, from.Output, block.Name, from.Input, type, from.Disabled));
            }
        }

        return new ActivityGraph(nodes, links);
    }
}

/// <summary>What is lit at a moment: the blocks and the link keys.</summary>
/// <param name="Nodes">The lit blocks.</param>
/// <param name="Links">The lit link keys (and note-reference keys).</param>
public sealed record ActivityState(IReadOnlySet<string> Nodes, IReadOnlySet<string> Links);

/// <summary>A note reference: a clip whose notes another clip uses, and the bars (counted from the user's own first bar) where it uses them.</summary>
/// <param name="From">The clip whose notes are used.</param>
/// <param name="To">The clip that uses them.</param>
/// <param name="Spans">From (inclusive) and to (exclusive) bars.</param>
public sealed record NoteReference(string From, string To, IReadOnlyList<(double From, double To)> Spans);

/// <summary>
/// Which blocks and links of the board are audibly active at a moment of the song: the "play lights" (a port of web/lib/block-activity.mjs, so both Studios light the same blocks).
/// Pure: it reads the graph of the song and a position in bars.
/// </summary>
public static partial class BlockActivity
{
    /// <summary>The link types that carry sound or notes; text and data outputs (warnings, a lyrics line) are never lit.</summary>
    public static readonly IReadOnlySet<string> SignalTypes = new HashSet<string>(StringComparer.Ordinal) { "audio", "midi", "render", "midi-sequence" };

    /// <summary>The visual characters of an active block (drums beat, a bass is low, notes flicker, a filter sweeps, a reverb rings, dynamics squash, a mixer merges, the master glows).</summary>
    public static readonly IReadOnlyList<string> FxKinds = ["pulse", "low", "note", "wave", "sweep", "echo", "squash", "merge", "master", "quiet"];

    private static readonly Dictionary<string, string[]> KindOf = new(StringComparer.Ordinal)
    {
        ["pulse"] = ["drums", "drum-voice", "sampler", "scratch", "click", "orbitkick"],
        ["low"] = ["bass", "basskit"],
        ["note"] =
        [
            "midi-clip", "midi", "arpeggiator", "strum", "marbles", "chord", "quantize", "transpose", "midi-humanize", "piano", "guitar", "gm", "synth", "delay-llama",
            "miauw", "midi-render", "fire", "macro", "tracker", "mda-piano", "mda-epiano", "mda-dx10", "opl", "modal", "physical",
        ],
        ["wave"] = ["ace-music", "ai-voice", "choir", "voice-clone", "speech", "import-audio", "import-amplet", "ambience", "granular"],
        ["sweep"] =
        [
            "trim", "follow", "curve", "map", "rewind", "filter", "eq", "peq", "deesser", "denoise", "gate",
            "tremolo", "mda-leslie", "mda-loudness", "mda-subsynth", "ringmod", "phaser", "flanger", "chorus", "pitch", "autotune",
            "vocoder", "chop", "shift", "stretch", "reverse", "bitcrusher", "distortion", "tape", "normalize", "fade", "cut", "crossfade", "width", "pan", "volume", "meter",
            "talkbox",
        ],
        ["echo"] = ["delay", "reverb", "galactic", "convolution"],
        ["squash"] = ["compressor", "limiter", "duck"],
        ["merge"] = ["mixer", "bus", "join", "region-merge", "send", "splitter", "sequencer", "variants"],
        ["master"] = ["master"],
        ["quiet"] = ["group", "lyrics", "mood-scene", "scorer", "module", "silence"],
    };

    private static readonly Dictionary<string, string> KindByType = MakeKindByType();

    private static Dictionary<string, string> MakeKindByType()
    {
        Dictionary<string, string> kinds = KindOf.SelectMany(k => k.Value.Select(t => (Type: t, Kind: k.Key))).ToDictionary(p => p.Type, p => p.Kind, StringComparer.Ordinal);
        ExtendKinds(kinds);
        return kinds;
    }

    // the block types a build with plugins adds
    static partial void ExtendKinds(Dictionary<string, string> kinds);

    /// <summary>Gets the visual character of a block type (a type the table does not know gets the plain waveform look).</summary>
    /// <param name="type">The block type.</param>
    /// <returns>The character.</returns>
    public static string FxKind(string type) => KindByType.TryGetValue(type ?? string.Empty, out string? kind) ? kind : "wave";

    /// <summary>Gets every block type the table knows.</summary>
    public static IReadOnlyCollection<string> KnownTypes => KindByType.Keys;

    /// <summary>The key of a link (from:out>to:inp).</summary>
    /// <param name="from">The sending block.</param>
    /// <param name="output">Its output.</param>
    /// <param name="to">The receiving block.</param>
    /// <param name="input">Its input.</param>
    /// <returns>The key.</returns>
    public static string LinkKey(string from, string output, string to, string input) => $"{from}:{output}>{to}:{input}";

    /// <summary>The key of the dotted line from a clip to the clip that uses its notes.</summary>
    /// <param name="from">The clip whose notes are used.</param>
    /// <param name="to">The clip that uses them.</param>
    /// <returns>The key.</returns>
    public static string RefKey(string from, string to) => $"{from}:ref>{to}:ref";

    /// <summary>Seconds in one bar.</summary>
    /// <param name="tempo">Beats per minute (a value of 0 or less is 120).</param>
    /// <param name="beatsPerBar">Beats in a bar.</param>
    /// <returns>The seconds.</returns>
    /// <summary>
    /// The bar of the song that a position in the take of one block is at (a block played on its own). A take as long as the parts of the block holds only those bars one after the
    /// other, so the position walks through the parts; any other take runs from bar 1.
    /// </summary>
    /// <param name="takeSeconds">The length of the take.</param>
    /// <param name="position">The position in the take (seconds).</param>
    /// <param name="tempo">The tempo.</param>
    /// <param name="parts">The parts of the block (first bar, number of bars), or none.</param>
    /// <param name="beatsPerBar">The beats in a bar.</param>
    /// <returns>The song bar (1-based, fractional).</returns>
    public static double SoloBar(double takeSeconds, double position, double tempo, IReadOnlyList<(int At, int Length)>? parts = null, int beatsPerBar = 4)
    {
        double spb = SecondsPerBar(tempo, beatsPerBar), local = Math.Max(0, position) / spb;
        int total = parts?.Sum(p => p.Length) ?? 0;
        if (total > 0 && Math.Abs(takeSeconds - (total * spb)) < spb * 0.5)
        {
            foreach ((int at, int length) in parts!.OrderBy(p => p.At))
            {
                if (local < length) return at + local;
                local -= length;
            }

            (int lastAt, int lastLength) = parts!.OrderBy(p => p.At).Last();
            return lastAt + lastLength;   // at the very end of the take
        }

        return 1 + local;
    }

    /// <summary>The block and every block that feeds it over a link of sound or notes (what a block played on its own needs, and what lights up with it).</summary>
    /// <param name="graph">The graph.</param>
    /// <param name="target">The block.</param>
    /// <returns>The block and its sources.</returns>
    public static HashSet<string> ChainOf(ActivityGraph graph, string target)
    {
        ArgumentNullException.ThrowIfNull(graph);
        HashSet<string> chain = new(StringComparer.Ordinal) { target };
        Queue<string> queue = new([target]);
        while (queue.Count > 0)
        {
            string to = queue.Dequeue();
            foreach (ActivityLink link in graph.Links.Where(l => l.To == to && !l.Disabled && SignalTypes.Contains(l.Type)))
            {
                if (chain.Add(link.From)) queue.Enqueue(link.From);
            }
        }

        return chain;
    }

    public static double SecondsPerBar(double tempo, int beatsPerBar = 4) => Math.Max(1, beatsPerBar) * 60.0 / (tempo > 0 ? tempo : 120);

    /// <summary>The song position in bars (1-based, fractional) for a playback time.</summary>
    /// <param name="seconds">The playback time.</param>
    /// <param name="tempo">Beats per minute.</param>
    /// <param name="firstBar">The first bar of what plays (1 for the whole song).</param>
    /// <param name="beatsPerBar">Beats in a bar.</param>
    /// <returns>The bar.</returns>
    public static double SongBar(double seconds, double tempo, double firstBar = 1, int beatsPerBar = 4) =>
        (firstBar > 0 ? firstBar : 1) + (Math.Max(0, double.IsFinite(seconds) ? seconds : 0) / SecondsPerBar(tempo, beatsPerBar));

    /// <summary>Whether a block's parts cover a bar; a block without parts is there for the whole song.</summary>
    /// <param name="parts">The parts.</param>
    /// <param name="bar">The bar.</param>
    /// <returns>True when covered.</returns>
    public static bool InParts(IReadOnlyList<(int At, int Length)>? parts, double bar) => parts is null || parts.Count == 0 || parts.Any(p => bar >= p.At && bar < p.At + p.Length);

    /// <summary>The bar of a block counted from its own first bar (0 is the first), through its parts one after the other; -1 outside its parts.</summary>
    /// <param name="parts">The parts.</param>
    /// <param name="bar">The bar.</param>
    /// <returns>The local bar.</returns>
    public static int LocalBar(IReadOnlyList<(int At, int Length)>? parts, double bar)
    {
        if (parts is null || parts.Count == 0) return Math.Max(0, (int)Math.Floor(bar) - 1);
        int before = 0;
        foreach ((int at, int length) in parts.OrderBy(p => p.At))
        {
            if (bar >= at && bar < at + length) return before + (int)Math.Floor(bar) - at;
            before += length;
        }

        return -1;
    }

    /// <summary>
    /// Where in a block's take (seconds) a song position is. A take as long as the bars of the block's parts together holds only those bars one after the other; otherwise it is a stretch
    /// of the song that starts at <paramref name="firstBar"/>. -1 when the bar is not in the take.
    /// </summary>
    /// <param name="takeSeconds">The length of the take.</param>
    /// <param name="bar">The song bar.</param>
    /// <param name="tempo">Beats per minute.</param>
    /// <param name="firstBar">The first bar of the take when it is a stretch of the song.</param>
    /// <param name="parts">The parts of the block.</param>
    /// <param name="beatsPerBar">Beats in a bar.</param>
    /// <returns>The time in the take, or -1.</returns>
    public static double TakeTime(double takeSeconds, double bar, double tempo, double firstBar = 1, IReadOnlyList<(int At, int Length)>? parts = null, int beatsPerBar = 4)
    {
        double spb = SecondsPerBar(tempo, beatsPerBar);
        int total = parts?.Sum(p => p.Length) ?? 0;
        if (total > 0 && Math.Abs(takeSeconds - (total * spb)) < spb * 0.5)
        {
            int before = 0;
            foreach ((int at, int length) in parts!.OrderBy(p => p.At))
            {
                if (bar >= at && bar < at + length) return (before + bar - at) * spb;
                before += length;
            }

            return -1;
        }

        return (bar - (firstBar > 0 ? firstBar : 1)) * spb;
    }

    /// <summary>The time in a take at a bar (the other <c>TakeTime</c>) in a song whose tempo or meter changes. -1 when the bar is not in the take.</summary>
    /// <param name="takeSeconds">The length of the take.</param>
    /// <param name="bar">The song bar.</param>
    /// <param name="project">The composition line.</param>
    /// <param name="parts">The parts of the block.</param>
    /// <returns>The time in the take, or -1.</returns>
    public static double TakeTime(double takeSeconds, double bar, ProjectInfo project, IReadOnlyList<(int At, int Length)>? parts)
    {
        if (!OnlyItsParts(takeSeconds, project, parts)) return SongPlaces.SecondsAt(project, bar);
        double before = 0;
        foreach ((int at, int length) in parts!.OrderBy(p => p.At))
        {
            if (bar >= at && bar < at + length) return before + SongPlaces.SecondsAt(project, bar) - SongPlaces.SecondsAt(project, at);
            before += SpanOf(project, at, length);
        }

        return -1;
    }

    /// <summary>The bar a position in a take is at (the other <c>SoloBar</c>) in a song whose tempo or meter changes.</summary>
    /// <param name="takeSeconds">The length of the take.</param>
    /// <param name="position">The position in the take (seconds).</param>
    /// <param name="project">The composition line.</param>
    /// <param name="parts">The parts of the block.</param>
    /// <returns>The song bar (1-based, fractional).</returns>
    public static double SoloBar(double takeSeconds, double position, ProjectInfo project, IReadOnlyList<(int At, int Length)>? parts)
    {
        double left = Math.Max(0, position);
        if (!OnlyItsParts(takeSeconds, project, parts)) return SongPlaces.BarsAt(project, left);
        int end = 1;
        foreach ((int at, int length) in parts!.OrderBy(p => p.At))
        {
            double span = SpanOf(project, at, length);
            if (left < span) return SongPlaces.BarsAt(project, SongPlaces.SecondsAt(project, at) + left);
            left -= span;
            end = at + length;
        }

        return end;   // at the very end of the take
    }

    // whether a take is as long as the parts of its block, within half a bar: it holds only those bars, one after the other
    private static bool OnlyItsParts(double takeSeconds, ProjectInfo project, IReadOnlyList<(int At, int Length)>? parts)
    {
        double total = parts?.Sum(p => SpanOf(project, p.At, p.Length)) ?? 0;
        return total > 0 && Math.Abs(takeSeconds - total) < SpanOf(project, parts![0].At, 1) * 0.5;
    }

    private static double SpanOf(ProjectInfo project, int at, int length) => SongPlaces.SecondsAt(project, at + length) - SongPlaces.SecondsAt(project, at);

    /// <summary>
    /// The loudness (0 to 1) of a take at a song position from its peaks: the loudest point from <paramref name="hold"/> seconds ago up to now, so a drum between two hits still counts.
    /// Null when the peaks say nothing (no columns, no length); 0 outside the take.
    /// </summary>
    /// <param name="peaks">The peaks of the take.</param>
    /// <param name="bar">The song bar.</param>
    /// <param name="tempo">Beats per minute.</param>
    /// <param name="firstBar">The first bar of the take when it is a stretch of the song.</param>
    /// <param name="hold">How far back the loudest point counts (seconds).</param>
    /// <param name="parts">The parts of the block.</param>
    /// <param name="beatsPerBar">Beats in a bar.</param>
    /// <returns>The level, or null.</returns>
    public static double? LevelAt(WavePeaks? peaks, double bar, double tempo, double firstBar = 1, double hold = 0.5, IReadOnlyList<(int At, int Length)>? parts = null, int beatsPerBar = 4)
    {
        if (peaks is null || peaks.Columns == 0 || !(peaks.Seconds > 0)) return null;
        return LevelAtTime(peaks, TakeTime(peaks.Seconds, bar, tempo, firstBar, parts, beatsPerBar), hold);
    }

    /// <summary>The loudness of a take at a song position (the other <c>LevelAt</c>) in a song whose tempo or meter changes.</summary>
    /// <param name="peaks">The peaks of the take.</param>
    /// <param name="bar">The song bar.</param>
    /// <param name="project">The composition line.</param>
    /// <param name="hold">How far back the loudest point counts (seconds).</param>
    /// <param name="parts">The parts of the block.</param>
    /// <returns>The level, or null.</returns>
    public static double? LevelAt(WavePeaks? peaks, double bar, ProjectInfo project, double hold, IReadOnlyList<(int At, int Length)>? parts)
    {
        if (peaks is null || peaks.Columns == 0 || !(peaks.Seconds > 0)) return null;
        return LevelAtTime(peaks, TakeTime(peaks.Seconds, bar, project, parts), hold);
    }

    private static double LevelAtTime(WavePeaks peaks, double time, double hold)
    {
        int points = peaks.Columns;
        if (time < 0 || time >= peaks.Seconds) return 0;
        int first = Math.Max(0, (int)Math.Floor((time - hold) / peaks.Seconds * points));
        int last = Math.Min(points - 1, (int)Math.Floor((time + 0.05) / peaks.Seconds * points) + 1);
        double level = 0;
        for (int k = first; k <= last; k++) level = Math.Max(level, Math.Max(Math.Abs(peaks.Min[k]), Math.Abs(peaks.Max[k])));
        return Math.Min(1, level);
    }

    /// <summary>
    /// The blocks and links lit at a position in bars. A block is lit when it is not disabled, its parts cover the bar (or, without parts, what it feeds is there), it is a source or gets
    /// signal over an enabled link from a lit block, and (when the song has a master) it can reach the master. A link is lit when it carries sound or notes and both its ends are lit.
    /// </summary>
    /// <param name="graph">The graph.</param>
    /// <param name="bar">The song bar (1-based, fractional).</param>
    /// <returns>What is lit.</returns>
    public static ActivityState Activity(ActivityGraph graph, double bar)
    {
        ArgumentNullException.ThrowIfNull(graph);
        IReadOnlyList<ActivityNode> nodes = graph.Nodes;
        Dictionary<string, ActivityNode> byId = new(StringComparer.Ordinal);
        foreach (ActivityNode n in nodes) byId.TryAdd(n.Id, n);
        List<ActivityLink> links = [.. graph.Links.Where(l => !l.Disabled && SignalTypes.Contains(l.Type) && byId.ContainsKey(l.From) && byId.ContainsKey(l.To))];
        Dictionary<string, List<ActivityLink>> incoming = byId.Keys.ToDictionary(k => k, _ => new List<ActivityLink>(), StringComparer.Ordinal);
        Dictionary<string, List<string>> outgoing = byId.Keys.ToDictionary(k => k, _ => new List<string>(), StringComparer.Ordinal);
        foreach (ActivityLink l in links)
        {
            incoming[l.To].Add(l);
            outgoing[l.From].Add(l.To);
        }

        // a block that has a sound or notes input (even a disabled one) is never a source: it is dark when nothing lit feeds it
        HashSet<string> takesSignal = [.. graph.Links.Where(l => SignalTypes.Contains(l.Type)).Select(l => l.To)];

        Dictionary<string, bool> gates = new(StringComparer.Ordinal);
        bool Gate(ActivityNode n, HashSet<string> seen)
        {
            if (gates.TryGetValue(n.Id, out bool known)) return known;
            if (n.Disabled) return false;
            if (n.Parts.Count > 0)
            {
                bool inside = InParts(n.Parts, bar);
                gates[n.Id] = inside;
                return inside;
            }

            if (!seen.Add(n.Id)) return false;
            List<string> consumers = outgoing[n.Id];
            bool ok = consumers.Count == 0 || consumers.Any(id => Gate(byId[id], seen));
            gates[n.Id] = ok;
            return ok;
        }

        bool Placed(ActivityNode n) => Gate(n, new HashSet<string>(StringComparer.Ordinal));

        // the blocks that can reach the master (when there is one)
        HashSet<string> heard = new(StringComparer.Ordinal);
        List<string> masters = [.. byId.Values.Where(n => n.Type == "master").Select(n => n.Id)];
        if (masters.Count > 0)
        {
            Dictionary<string, List<string>> toward = byId.Keys.ToDictionary(k => k, _ => new List<string>(), StringComparer.Ordinal);
            foreach (ActivityLink l in links) toward[l.To].Add(l.From);
            Queue<string> queue = new(masters);
            foreach (string m in masters) heard.Add(m);
            while (queue.Count > 0)
            {
                foreach (string from in toward[queue.Dequeue()])
                {
                    if (heard.Add(from)) queue.Enqueue(from);
                }
            }
        }

        bool Audible(ActivityNode n) => masters.Count == 0 || heard.Contains(n.Id);

        HashSet<string> lit = new(StringComparer.Ordinal);
        bool changed = true;
        for (int round = 0; changed && round <= byId.Count; round++)
        {
            changed = false;
            foreach (ActivityNode n in byId.Values)
            {
                if (lit.Contains(n.Id) || !Placed(n) || !Audible(n)) continue;
                List<ActivityLink> feeds = incoming[n.Id];
                if ((feeds.Count == 0 && !takesSignal.Contains(n.Id)) || feeds.Any(l => lit.Contains(l.From)))
                {
                    lit.Add(n.Id);
                    changed = true;
                }
            }
        }

        HashSet<string> litLinks = [.. links.Where(l => lit.Contains(l.From) && lit.Contains(l.To)).Select(l => l.Key)];

        // a clip used in the notes of another clip lights with that clip in the bars where it uses it, and so does the dotted line between them
        foreach (NoteReference reference in NoteReferences(nodes))
        {
            if (!byId.TryGetValue(reference.To, out ActivityNode? consumer) || !byId.TryGetValue(reference.From, out ActivityNode? source) || source.Disabled) continue;
            if (!Placed(consumer) || !Audible(consumer) || !InParts(consumer.Parts, bar)) continue;
            int start = consumer.Parts.Count > 0 ? consumer.Parts.Min(p => p.At) : 1;
            double local = Math.Floor(bar) - start;
            if (!reference.Spans.Any(s => local >= s.From && local < s.To)) continue;
            lit.Add(reference.From);
            litLinks.Add(RefKey(reference.From, reference.To));
        }

        return new ActivityState(lit, litLinks);
    }

    /// <summary>The note references of the song: for every clip with a note pipeline, the clips whose notes it uses and the bars where it uses them.</summary>
    /// <param name="nodes">The blocks.</param>
    /// <returns>The references.</returns>
    public static IReadOnlyList<NoteReference> NoteReferences(IReadOnlyList<ActivityNode> nodes)
    {
        ArgumentNullException.ThrowIfNull(nodes);
        Dictionary<string, ActivityNode> byId = new(StringComparer.Ordinal);
        foreach (ActivityNode n in nodes) byId.TryAdd(n.Id, n);
        List<NoteReference> result = [];
        foreach (ActivityNode consumer in nodes)
        {
            string text = consumer.Type == "midi-clip" ? consumer.Notes : string.Empty;
            if (!SafeRegex.IsMatch(PipelineStart(), SafeRegex.Replace(CommentLine(), text, string.Empty))) continue;
            Dictionary<string, List<(double, double)>> per = new(StringComparer.Ordinal);
            foreach (Match m in SafeRegex.Matches(NoteUse(), text))
            {
                if (!byId.TryGetValue(m.Groups[1].Value, out ActivityNode? source) || ReferenceEquals(source, consumer) || source.Type != "midi-clip") continue;
                double length = source.Bars is { } bars && bars > 0 ? bars : source.Parts.Count > 0 ? source.Parts.Sum(p => p.Length) : double.PositiveInfinity;
                System.Globalization.CultureInfo invariant = System.Globalization.CultureInfo.InvariantCulture;
                double offset = m.Groups[2].Success && double.TryParse(m.Groups[2].Value, System.Globalization.NumberStyles.Float, invariant, out double o) ? o : 0;
                if (!per.TryGetValue(source.Id, out List<(double, double)>? spans)) per[source.Id] = spans = [];
                spans.Add((offset, offset + length));
            }

            foreach ((string from, List<(double, double)> spans) in per) result.Add(new NoteReference(from, consumer.Id, spans));
        }

        return result;
    }

    [GeneratedRegex(@"^\s*[A-Za-z(]", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex PipelineStart();

    [GeneratedRegex(@"#[^\n]*", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex CommentLine();

    [GeneratedRegex(@"([A-Za-z_][\w-]*)\.notes\b(?:\s*\|>\s*shift\(\s*(-?\d+(?:\.\d+)?)\s*bars?\s*\))?", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex NoteUse();
}
