namespace Ample.Language;

/// <summary>Why a block belongs to the blocks that are copied.</summary>
public enum BlockNeedKind
{
    /// <summary>A voice of a drum kit: without it the kit has no sound there.</summary>
    Voice,

    /// <summary>A block with the notes that are played.</summary>
    Notes,

    /// <summary>A block with a control that a value or an input reads.</summary>
    Control,

    /// <summary>An effect that the sound goes through, or a bus of its own.</summary>
    Effect,

    /// <summary>A send that the sound goes through.</summary>
    Send,

    /// <summary>A block whose sound goes into a copied block.</summary>
    Sound,

    /// <summary>A block that only gives the key of an effect, or the notes that choke an instrument.</summary>
    Key,
}

/// <summary>A block that is not chosen and belongs to the chosen ones.</summary>
/// <param name="Kind">Why; the strongest reason when there are more.</param>
/// <param name="Block">The block.</param>
/// <param name="By">The blocks that it is there for: chosen ones, or other needs.</param>
/// <param name="Own">Whether nothing outside the chosen blocks and their needs uses it.</param>
public sealed record BlockNeed(BlockNeedKind Kind, string Block, IReadOnlyList<string> By, bool Own);

/// <summary>An input of a mixer, bus or master that the sound of the chosen blocks ends in.</summary>
/// <param name="Block">The block that plays into it; the effects behind it count when they are not copied.</param>
/// <param name="Output">Its output, as written.</param>
/// <param name="Mixer">The mixer, bus or master.</param>
/// <param name="Slot">The input, 0 for audio1; -1 for a master.</param>
/// <param name="Gain">Its level as written, or null.</param>
/// <param name="Pan">Its place as written, or null.</param>
/// <param name="Mute">Whether it is silent, as written, or null.</param>
/// <param name="Passed">The effects between the block and the mixer that are not copied.</param>
public sealed record BlockLane(string Block, string Output, string Mixer, int Slot, string? Gain, string? Pan, string? Mute, IReadOnlyList<string> Passed)
{
    /// <summary>Gets the level of the input as a parameter of its own (<c>gain2</c>: a number, a curve or a control), or null: then <see cref="Gain"/> counts.</summary>
    public string? OwnGain { get; init; }

    /// <summary>Gets the place of the input as a parameter of its own (<c>pan2</c>), or null: then <see cref="Pan"/> counts.</summary>
    public string? OwnPan { get; init; }

    /// <summary>Gets what a control moves: "level", "pan", or both. It does not come along with the blocks.</summary>
    public IReadOnlyList<string> Steered { get; init; } = [];
}

/// <summary>
/// What some blocks of a song need to sound the same: the notes they play, the controls they read, the effects behind them, their input of the mixer, and the declarations they use.
/// It says what is there and changes nothing; <see cref="BlockPaste"/> chooses from it. The shared cases are in spec-tests/block-paste.
/// </summary>
public sealed class BlockNeeds
{
    private static readonly HashSet<string> Sums = new(StringComparer.Ordinal) { "mixer", "bus" };

    private readonly AmpleDocument document;
    private readonly SpecData spec;
    private readonly Dictionary<string, BlockNode> blocks = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<(int Line, BlockMention Mention)>> reads = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<(string Reader, FromLine Link)>> cables = new(StringComparer.Ordinal);

    private BlockNeeds(AmpleDocument document, SpecData spec, IEnumerable<string> chosen)
    {
        this.document = document;
        this.spec = document.Spec ?? spec;
        foreach (BlockNode b in document.Blocks.Where(b => b is { CloseLine: >= 0, Skipped: false })) blocks.TryAdd(b.Name, b);
        Func<string, string, bool> there = BlockMentions.Reads(document, spec);

        // a name of a block that is not in the text is a reader too: in a part of a song, or in text from outside, that link has to be named
        bool Known(string block, string output) => there(block, output) || (!there(block, string.Empty) && output is "" or "notes" or "sequence" or "level");
        foreach (BlockNode b in blocks.Values)
        {
            reads[b.Name] = [.. BlockMentions.Of(document, b, spec, Known)];
            foreach (FromLine f in b.Froms.Where(f => !f.Disabled))
            {
                if (!cables.TryGetValue(f.Block, out var into)) cables[f.Block] = into = [];
                into.Add((b.Name, f));
            }
        }

        HashSet<string> wanted = new(chosen, StringComparer.Ordinal);
        Chosen = [.. blocks.Values.Where(b => wanted.Contains(b.Name)).OrderBy(b => b.Line).Select(b => b.Name)];
        Needs = Walk();
    }

    /// <summary>Gets the chosen blocks that are there, in the order of the song.</summary>
    public IReadOnlyList<string> Chosen { get; }

    /// <summary>Gets the blocks that belong to them, in the order of the song.</summary>
    public IReadOnlyList<BlockNeed> Needs { get; }

    /// <summary>Works out what some blocks need.</summary>
    /// <param name="document">The song.</param>
    /// <param name="spec">The language data.</param>
    /// <param name="chosen">The blocks.</param>
    /// <returns>What they need.</returns>
    public static BlockNeeds Of(AmpleDocument document, SpecData spec, IEnumerable<string> chosen)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(spec);
        ArgumentNullException.ThrowIfNull(chosen);
        return new(document, spec, chosen);
    }

    /// <summary>The chosen blocks with the needs that are wanted, each only when a block that is taken asks for it.</summary>
    /// <param name="wanted">Whether a need is taken.</param>
    /// <returns>The blocks, in the order of the song.</returns>
    public IReadOnlyList<string> Take(Func<BlockNeed, bool> wanted)
    {
        ArgumentNullException.ThrowIfNull(wanted);
        HashSet<string> taken = [.. Chosen];
        List<BlockNeed> left = [.. Needs.Where(wanted)];
        while (left.RemoveAll(n => n.By.Any(taken.Contains) && taken.Add(n.Block)) > 0)
        {
        }

        return [.. taken.OrderBy(name => blocks[name].Line)];
    }

    /// <summary>The inputs of mixers, buses and masters that the sound of some blocks ends in.</summary>
    /// <param name="taken">The blocks that are copied.</param>
    /// <returns>One for each output that leaves the copy; the effects that are passed are named.</returns>
    public IReadOnlyList<BlockLane> Lanes(IReadOnlyCollection<string> taken)
    {
        ArgumentNullException.ThrowIfNull(taken);
        List<BlockLane> lanes = [];
        foreach (string name in taken)
        {
            foreach ((string reader, FromLine link) in cables.GetValueOrDefault(name, []))
            {
                if (taken.Contains(reader) || !IsSound(reader, link) || lanes.Any(l => l.Block == name && l.Output == link.RawOutput)) continue;
                if (blocks.GetValueOrDefault(name)?.Type == "send" && link.Output == "send") continue;   // the way to the shared effect is no lane
                if (Follow(name, link.RawOutput, reader, link) is { } lane) lanes.Add(lane);
            }
        }

        return lanes;
    }

    /// <summary>Whether the sound of a copied block comes from a block that is not copied: an effect without its instrument. A mixer or bus keeps no such cable in a copy.</summary>
    /// <param name="block">The block.</param>
    /// <param name="taken">The blocks that are copied.</param>
    /// <returns>True when it does, also through other copied blocks.</returns>
    public bool HearsOthers(string block, IReadOnlyCollection<string> taken)
    {
        ArgumentNullException.ThrowIfNull(taken);
        HashSet<string> seen = new(StringComparer.Ordinal);
        Queue<string> ahead = new([block]);
        while (ahead.TryDequeue(out string? name))
        {
            if (!seen.Add(name) || !blocks.TryGetValue(name, out BlockNode? node)) continue;
            foreach (FromLine f in SoundInto(node))
            {
                if (taken.Contains(f.Block)) ahead.Enqueue(f.Block);
                else if (!Sums.Contains(node.Type)) return true;
            }
        }

        return false;
    }

    /// <summary>The bus that a send plays into and the type of the effect behind it.</summary>
    /// <param name="send">The send.</param>
    /// <returns>The bus and the type, or null when it goes nowhere.</returns>
    public (string Bus, string? Effect)? SendOf(string send) =>
        cables.GetValueOrDefault(send, []).Where(c => c.Link.Output == "send").Select(c => ((string, string?)?)(c.Reader, SendEdits.KindOf(document, send))).FirstOrDefault();

    /// <summary>The cables that leave a block.</summary>
    /// <param name="block">The block.</param>
    /// <returns>The reader and its cable.</returns>
    internal IReadOnlyList<(string Reader, FromLine Link)> Cables(string block) => cables.GetValueOrDefault(block, []);

    /// <summary>The blocks that a block names, with the line of each place.</summary>
    /// <param name="block">The block.</param>
    /// <returns>The places.</returns>
    internal IReadOnlyList<(int Line, BlockMention Mention)> Read(string block) => reads.GetValueOrDefault(block, []);

    private BlockLane? Follow(string block, string output, string reader, FromLine link)
    {
        List<string> passed = [];
        HashSet<string> seen = new(StringComparer.Ordinal) { block };
        while (seen.Add(reader) && blocks.TryGetValue(reader, out BlockNode? node))
        {
            if (Sums.Contains(node.Type))
            {
                int slot = PortNames.LaneOf(link.Input);
                if (slot < 0) return null;
                (string? gain, string? pan, string? mute) = (SendEdits.Item(node, "gains", slot), SendEdits.Item(node, "pan", slot), SendEdits.Item(node, "mutes", slot));
                string? Own(string kind) => MixChannels.Own(name => node.Parameters.LastOrDefault(p => p.Name == name)?.Value, kind, slot + 1);
                bool Moves(string kind) => MixChannels.Steered(node, MixChannels.Name(kind, slot + 1));
                return new(block, output, reader, slot, gain, pan, mute, passed)
                {
                    OwnGain = Moves("gain") ? null : Own("gain"),
                    OwnPan = Moves("pan") ? null : Own("pan"),
                    Steered = [.. new[] { ("gain", "level"), ("pan", "pan") }.Where(k => Moves(k.Item1)).Select(k => k.Item2)],
                };
            }

            if (node.Type == "master") return new(block, output, reader, -1, null, null, null, passed);
            passed.Add(reader);
            (string Reader, FromLine Link) next = cables.GetValueOrDefault(reader, [])
                .FirstOrDefault(c => IsSound(c.Reader, c.Link) && !(node.Type == "send" && c.Link.Output == "send"));
            if (next.Reader is null) return null;
            (reader, link) = next;
        }

        return null;
    }

    // upstream from every block that is found, downstream from the chosen blocks and the effects behind them
    private List<BlockNeed> Walk()
    {
        Dictionary<string, (BlockNeedKind Kind, List<string> By)> found = new(StringComparer.Ordinal);
        HashSet<string> chosen = [.. Chosen], sound = [.. Chosen], up = [], down = [];
        Queue<string> ahead = new(Chosen);

        void Need(BlockNeedKind kind, string block, string by)
        {
            if (chosen.Contains(block) || !blocks.TryGetValue(block, out BlockNode? node) || node.Type == "master") return;
            if (found.TryGetValue(block, out var was))
            {
                if (!was.By.Contains(by)) was.By.Add(by);
                if (kind < was.Kind) found[block] = (kind, was.By);
            }
            else
            {
                found[block] = (kind, [by]);
            }

            ahead.Enqueue(block);
        }

        while (ahead.TryDequeue(out string? name))
        {
            if (up.Add(name))
            {
                // the sound that an effect behind a chosen block gets from that block is no need
                foreach ((BlockNeedKind kind, string block) in Upstream(name)) if (!sound.Contains(block)) Need(kind, block, name);
            }

            if (!sound.Contains(name) || !down.Add(name) || blocks[name].Type == "mixer") continue;
            foreach ((string reader, FromLine link) in cables.GetValueOrDefault(name, []))
            {
                if (chosen.Contains(reader) || !blocks.TryGetValue(reader, out BlockNode? node) || !IsSound(reader, link)) continue;
                if (blocks[name].Type == "send" && link.Output == "send") continue;
                bool bus = node.Type == "bus", send = node.Type == "send";
                if (node.Type is "mixer" or "master" || !(bus || send || GoesOn(node))) continue;
                if (bus && !SoundInto(node).All(f => sound.Contains(f.Block))) continue;   // a bus of more lines ends the chain, as a mixer does
                sound.Add(reader);
                Need(send ? BlockNeedKind.Send : BlockNeedKind.Effect, reader, name);
            }
        }

        HashSet<string> all = [.. chosen, .. found.Keys];
        bool Own(string block, BlockNeedKind kind) => kind is BlockNeedKind.Effect or BlockNeedKind.Send
            ? SoundInto(blocks[block]).All(f => sound.Contains(f.Block))
            : !reads.Any(r => !all.Contains(r.Key) && r.Value.Any(m => m.Mention.Block == block));
        return [.. found.OrderBy(f => blocks[f.Key].Line).Select(f => new BlockNeed(f.Value.Kind, f.Key, [.. f.Value.By.OrderBy(b => blocks[b].Line)], Own(f.Key, f.Value.Kind)))];
    }

    private IEnumerable<(BlockNeedKind Kind, string Block)> Upstream(string name)
    {
        BlockNode node = blocks[name];
        TemplateSpec? kind = BlockTemplates.Of(document, node, spec);
        foreach (FromLine f in node.Froms.Where(f => !f.Disabled && f.Block != name))
        {
            string? type = kind?.Inputs.FirstOrDefault(i => i.Name == f.Input)?.Type;
            BlockNeedKind why = f.Input is "key" or "choke" ? BlockNeedKind.Key
                : type is null || ControlTypes.Is(type) ? BlockNeedKind.Control
                : type == "midi" || NoteOutputs.Is(f.Output) ? BlockNeedKind.Notes
                : BlockNeedKind.Sound;
            yield return (why, f.Block);
        }

        foreach ((_, BlockMention m) in reads[name].Where(r => r.Mention.Kind != BlockMentionKind.Link && r.Mention.Block != name))
        {
            yield return (m.Kind == BlockMentionKind.Voice ? BlockNeedKind.Voice : NoteOutputs.Is(m.Output) ? BlockNeedKind.Notes : BlockNeedKind.Control, m.Block);
        }
    }

    // sound in and sound out: an effect, or a volume
    private bool GoesOn(BlockNode node) =>
        BlockTemplates.Of(document, node, spec) is { } kind && EffectBlocks.AudioIn(kind) is not null && EffectBlocks.AudioOut(kind) is not null;

    // whether a cable carries the sound on: not a key, not a control, not notes
    private bool IsSound(string reader, FromLine link) =>
        link.Input != "key" && blocks.TryGetValue(reader, out BlockNode? node)
        && BlockTemplates.Of(document, node, spec)?.Inputs.FirstOrDefault(i => i.Name == link.Input)?.Type == "audio";

    private IEnumerable<FromLine> SoundInto(BlockNode node) => node.Froms.Where(f => !f.Disabled && IsSound(node.Name, f));
}
