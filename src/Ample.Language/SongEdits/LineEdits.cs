using System.Globalization;

namespace Ample.Language;

/// <summary>
/// The edits of a line of the Playlist: the effects of its chain, the line itself with its source, and the buses it plays into. Which blocks a line is made of is the
/// reading of the Playlist; an edit gets the names it needs and works on the text alone.
/// </summary>
public static class LineEdits
{
    /// <summary>Gets the edits of this family by type.</summary>
    internal static IEnumerable<KeyValuePair<string, SongEditRule>> Rules { get; } =
    [
        new("line.add-effect", (text, op, ctx) => AddEffect(text, ctx, op.Text("after"), op.Text("effect"))),
        new("line.remove-effect", (text, op, ctx) => RemoveEffect(text, ctx, op.Text("block"))),
        new("line.move-effect", (text, op, ctx) => MoveEffect(text, ctx, op.Texts("chain"), op.Text("block"), op.Whole("by"))),
        new("line.add", (text, op, ctx) => Add(text, ctx, op.Text("source"), op.TextOrNull("bus"), op.WholeOrNull("bars") ?? 4)),
        new("line.remove", (text, op, ctx) => Remove(text, ctx, op.Texts("blocks"), Cable(op))),
        new("line.route", (text, op, ctx) => Route(text, ctx, op.Text("from"), Cable(op), op.Text("to"))),
        new("line.send", (text, op, ctx) => Send(text, ctx, op.Text("from"), Cable(op), op.Text("to"))),
    ];

    /// <summary>Puts an effect behind a block of a line: everything that heard the block hears the effect.</summary>
    /// <param name="text">The song.</param>
    /// <param name="context">The language data and the parser.</param>
    /// <param name="after">The block before it.</param>
    /// <param name="effect">The type of the effect.</param>
    /// <returns>The result; the new block is chosen.</returns>
    public static SongEditResult AddEffect(string text, SongEditContext context, string after, string effect)
    {
        EditSteps steps = new(text, context);
        string name = FreshName(steps.Doc, $"{after}-{effect}");
        steps.Take((t, spec) => (Edits.InsertEffectAfter(t, spec, after, effect, name, [], out string? error), error));
        return steps.Result(SongSelection.Block(name));
    }

    /// <summary>Takes an effect out of its line and out of the song: what heard it hears what it heard. A sidechain key into it goes too.</summary>
    /// <param name="text">The song.</param>
    /// <param name="context">The language data and the parser.</param>
    /// <param name="block">The effect.</param>
    /// <returns>The result.</returns>
    public static SongEditResult RemoveEffect(string text, SongEditContext context, string block)
    {
        EditSteps steps = new(text, context);
        steps.Take((t, spec) => (Edits.BypassEffect(t, spec, block, out string? error), error));
        return steps.Result();
    }

    /// <summary>Moves an effect one place along the chain of its line: the two blocks change cables, and the text of both stays as it is written.</summary>
    /// <param name="text">The song.</param>
    /// <param name="context">The language data and the parser.</param>
    /// <param name="chain">The chain of the line, from the source to the bus.</param>
    /// <param name="block">The effect.</param>
    /// <param name="by">-1 for towards the source, 1 for towards the bus.</param>
    /// <returns>The result.</returns>
    public static SongEditResult MoveEffect(string text, SongEditContext context, IReadOnlyList<string> chain, string block, int by)
    {
        ArgumentNullException.ThrowIfNull(chain);
        List<string> steps = [.. chain];
        int at = steps.IndexOf(block), other = at + (by < 0 ? -1 : 1);
        if (at < 0) return SongEditResult.Refuse($"{block} is not a step of this chain.");
        if (other < 0) return SongEditResult.Refuse($"{block} is the first step of its chain.");
        if (other >= steps.Count) return SongEditResult.Refuse($"{block} is the last step of its chain.");
        return by < 0 ? Swap(text, context, steps[other], block) : Swap(text, context, block, steps[other]);
    }

    /// <summary>
    /// Makes a new line: a source of a type on a bus of its own, which plays into a bus of the song. A source that plays notes gets a clip for them (four bars from bar 1), any
    /// other source plays from bar 1 to the end of the song. A tracker brings its own music, so it starts with a small tune and gets no clip.
    /// </summary>
    /// <param name="text">The song.</param>
    /// <param name="context">The language data and the parser.</param>
    /// <param name="source">The type of the source.</param>
    /// <param name="bus">
    /// The bus it plays into, or null for the mixer nearest to the master, else the bus nearest to it (the Playlist names no bus while a mixer has one sound). Without either the
    /// line is made; the summary says that it is silent, and why.
    /// </param>
    /// <param name="bars">How many bars the song has.</param>
    /// <returns>The result; the new source is chosen.</returns>
    public static SongEditResult Add(string text, SongEditContext context, string source, string? bus, int bars)
    {
        EditSteps steps = new(text, context);
        if (!steps.Spec.Templates.TryGetValue(source, out TemplateSpec? kind)) return SongEditResult.Refuse($"There is no block type \"{source}\".");
        if (EffectBlocks.AudioOut(kind) is not { } output) return SongEditResult.Refuse($"A {source} has no audio output.");
        (string Name, int Grow)? free = null;
        bool named = bus is not null;
        (BlockNode? way, bool heard) = named ? (null, true) : WayOut(steps.Doc);
        bus ??= way?.Name;
        if (bus is not null)
        {
            if (Bus(steps, bus, "bus", "mixer") is not { } target) return SongEditResult.Refuse($"There is no bus \"{bus}\".");
            free = Free(steps, target);
            if (free is null) return Taken(bus);
        }

        string name = FreshName(steps.Doc, source == "import-audio" ? "audio" : source);
        steps.Do(d => Edits.AddBlock(d, steps.Spec, source, name, starter: true));   // a tracker gets music to begin with
        PortSpec? played = source == "tracker" ? null   // it brings its own music; its notes input is for a person who wants to play along
            : kind.Inputs.FirstOrDefault(p => p.Type is "midi" or "midi-sequence" && (p.Required || p.Name == "notes"));
        if (played is { } notesIn)
        {
            string notes = FreshName(steps.Doc, name + "-notes");
            steps.Do(d => Edits.AddBlock(d, steps.Spec, "midi-clip", notes));
            steps.Do(d => Edits.SetParts(d, notes, [new Part(1, 4, string.Empty)]));
            steps.Do(d => Edits.Connect(d, steps.Spec, notes, "notes", name, notesIn.Name));
        }
        else
        {
            steps.Do(d => Edits.SetParts(d, name, [new Part(1, Math.Clamp(bars, 1, ClipEdits.LastBar), string.Empty)]));
        }

        string own = FreshName(steps.Doc, name + "-bus");
        steps.Do(d => Edits.AddBlock(d, steps.Spec, "bus", own));
        steps.Do(d => Edits.Connect(d, steps.Spec, name, output.Name, own, SendEdits.Input(0)));
        if (free is { } input) Plug(steps, own, "audio", bus!, input);
        SongEditResult made = steps.Result(SongSelection.Block(name));
        if (!made.Ok || (bus is not null && heard)) return made;
        string why = bus is not null ? $"It plays into {bus}, but {bus} does not lead to the master yet: connect it to hear the line."
            : steps.Doc.Blocks.Any(b => b.Type == "bus" && b.Name != own && !b.Skipped)
                ? "It is not connected yet: no bus of the song leads to the master. Connect one, then route the line to it."
                : "It is not connected yet: the song has no bus for it.";
        return made with { Summary = $"Made {name}. {why}" };
    }

    // where a line goes when nobody names a bus, and whether the master hears it there: the mixer nearest to the master, else the bus nearest to it (#3227). In a song
    // without a way to the master a mixer that nothing hears comes first, since that is the outer one (#3229); a loose bus may be the own bus of another line, so it is not taken
    private static (BlockNode? Block, bool Heard) WayOut(AmpleDocument doc)
    {
        IReadOnlyList<BlockNode> heard = RouteEdits.Targets(doc);
        if (heard.Count > 0) return (heard.FirstOrDefault(b => b.Type == "mixer") ?? heard[0], true);
        return (doc.Blocks.Where(b => b.Type == "mixer" && !b.Skipped).OrderBy(b => doc.Blocks.Any(r => r.Froms.Any(f => f.Block == b.Name))).FirstOrDefault(), false);
    }

    /// <summary>
    /// Takes a line out of the song: its cables into the buses, mixers, sends and joins of other lines go, then its blocks, each after the blocks that hear it. A block that
    /// something outside the line still reads (the key of a compressor, a control, notes that two lines share) stays, with everything that feeds it.
    /// </summary>
    /// <param name="text">The song text.</param>
    /// <param name="context">How the song is read.</param>
    /// <param name="blocks">The blocks of the line: its chain, its sources, its notes and its lanes.</param>
    /// <param name="cable">The input the line plays into, or null for a line without one.</param>
    /// <returns>The result, with the blocks that stayed in its summary; it is refused when every block has to stay and no cable goes.</returns>
    public static SongEditResult Remove(string text, SongEditContext context, IReadOnlyList<string> blocks, (string Bus, string Input)? cable)
    {
        ArgumentNullException.ThrowIfNull(blocks);
        EditSteps steps = new(text, context);
        if (cable is { } into) steps.Do(d => Edits.Disconnect(d, into.Bus, into.Input));
        if (steps.Error is not null) return steps.Result();
        AmpleDocument doc = steps.Doc;
        HashSet<string> own = [.. blocks];
        (string Reader, FromLine From)[] reads =
        [
            .. doc.Blocks.SelectMany(b => b.Dependencies().Where(f => f.Block != b.Name).Select(f => (b.Name, f))),
            .. doc.Uses.SelectMany(u => u.Froms.Select(f => (u.Instance, f))),
        ];
        HashSet<string> sums = [.. doc.Blocks.Where(IsBus).Select(b => b.Name)];
        bool Sums((string Reader, FromLine From) read) => sums.Contains(read.Reader) && PortNames.LaneOf(read.From.Input) >= 0;
        (string Reader, FromLine From)[] leaving = [.. reads.Where(r => own.Contains(r.From.Block) && !own.Contains(r.Reader))];
        HashSet<string> keep = [.. leaving.Where(r => !Sums(r)).Select(r => r.From.Block)];
        for (int before = -1; before != keep.Count;)   // what feeds a block that stays has to stay as well
        {
            before = keep.Count;
            keep.UnionWith(reads.Where(r => keep.Contains(r.Reader) && own.Contains(r.From.Block)).Select(r => r.From.Block).ToList());
        }

        List<string> left = [.. blocks.Where(b => !keep.Contains(b)).Distinct(StringComparer.Ordinal)];
        if (left.Count == 0 && cable is null && !leaving.Any(Sums)) return SongEditResult.Refuse("Other blocks read every block of this line.");
        foreach ((string reader, FromLine from) in leaving.Where(Sums)) steps.Do(d => Edits.Disconnect(d, reader, from.Input));
        while (left.Count > 0 && steps.Error is null)
        {
            string next = left.FirstOrDefault(name => !reads.Any(r => r.From.Block == name && left.Contains(r.Reader))) ?? left[0];
            left.Remove(next);
            steps.Do(d => Edits.RemoveBlock(d, next));
        }

        SongEditResult made = steps.Result();
        string stay = string.Join(", ", doc.Blocks.Select(b => b.Name).Where(keep.Contains));
        return made.Ok && stay.Length > 0 ? made with { Summary = $"Kept because other blocks read them: {stay}." } : made;
    }

    /// <summary>Lets a line play into another bus: the old cable goes and the new one comes, or nothing changes.</summary>
    /// <param name="text">The song.</param>
    /// <param name="context">The language data and the parser.</param>
    /// <param name="from">The last block of the line.</param>
    /// <param name="cable">The input it plays into now, or null for a line without one.</param>
    /// <param name="to">The other bus.</param>
    /// <returns>The result.</returns>
    public static SongEditResult Route(string text, SongEditContext context, string from, (string Bus, string Input)? cable, string to)
    {
        if (cable?.Bus == to) return SongEditResult.Refuse($"This line plays into {to} already.");
        EditSteps steps = new(text, context);
        if (Bus(steps, to, "bus", "mixer") is not { } target) return SongEditResult.Refuse($"There is no bus \"{to}\".");
        if (Hears(steps.Doc, from, to)) return Own(to);
        if (Free(steps, target) is not { } free) return Taken(to);
        string output = Output(steps, from, cable);
        if (cable is { } old) steps.Do(d => Edits.Disconnect(d, old.Bus, old.Input));
        Plug(steps, from, output, to, free);
        return steps.Result();
    }

    /// <summary>Lets a line also play into another bus or send.</summary>
    /// <param name="text">The song.</param>
    /// <param name="context">The language data and the parser.</param>
    /// <param name="from">The last block of the line.</param>
    /// <param name="cable">The input the line plays into, which says which output it plays from, or null for a line without one.</param>
    /// <param name="to">The bus, mixer or send.</param>
    /// <returns>The result.</returns>
    public static SongEditResult Send(string text, SongEditContext context, string from, (string Bus, string Input)? cable, string to)
    {
        EditSteps steps = new(text, context);
        if (Bus(steps, to, "bus", "mixer", "send") is not { } target) return SongEditResult.Refuse($"There is no bus or send \"{to}\".");
        if (Hears(steps.Doc, from, to)) return Own(to);
        if (target.Froms.Any(f => f.Block == from)) return SongEditResult.Refuse($"{from} feeds {to} already.");
        if (Free(steps, target) is not { } free) return Taken(to);
        Plug(steps, from, Output(steps, from, cable), to, free);
        return steps.Result();
    }

    /// <summary>The output a line plays its sound from: the one its bus reads, else the first with audio (a send has <c>through</c>, a voice <c>vocal</c>).</summary>
    /// <param name="steps">The song.</param>
    /// <param name="from">The last block of the line.</param>
    /// <param name="cable">The input the line plays into, or null.</param>
    /// <returns>The name of the output.</returns>
    internal static string Output(EditSteps steps, string from, (string Bus, string Input)? cable)
    {
        if (cable is { } into && steps.Doc.Blocks.FirstOrDefault(b => b.Name == into.Bus)?.Froms.FirstOrDefault(f => f.Input == into.Input) is { } heard && heard.Block == from)
        {
            return heard.Output;
        }

        return steps.Doc.Blocks.FirstOrDefault(b => b.Name == from) is { } block && BlockTemplates.Of(steps.Doc, block, steps.Spec) is { } kind
            ? EffectBlocks.AudioOut(kind)?.Name ?? "audio"
            : "audio";
    }

    /// <summary>A name no block and no instance of a component has: the stem, then stem-2, stem-3 ...</summary>
    /// <param name="doc">The song.</param>
    /// <param name="stem">The name that is wanted.</param>
    /// <returns>The name.</returns>
    internal static string FreshName(AmpleDocument doc, string stem)
    {
        HashSet<string> taken = [.. doc.Blocks.Select(b => b.Name), .. doc.Uses.Select(u => u.Instance)];
        string name = stem;
        for (int n = 2; taken.Contains(name); n++) name = string.Create(CultureInfo.InvariantCulture, $"{stem}-{n}");
        return name;
    }

    /// <summary>The free input of a bus, mixer or send: its name, and how many inputs the block must get for it (0: it has them).</summary>
    /// <param name="steps">The edit.</param>
    /// <param name="bus">The bus.</param>
    /// <returns>The input, or null when every input is taken (the most of a bus or mixer, those of its type for a send).</returns>
    internal static (string Name, int Grow)? Free(EditSteps steps, BlockNode bus)
    {
        bool grows = bus.Type is "bus" or "mixer";
        int slot = SendEdits.FreeInput(bus);
        int most = grows ? SendEdits.MostInputs : BlockTemplates.Of(steps.Doc, bus, steps.Spec)?.Inputs.Count(p => p.Type == "audio") ?? 0;
        return slot >= most ? null : (SendEdits.Input(slot), grows ? slot + 1 : 0);
    }

    /// <summary>Lays a cable into the free input of a bus.</summary>
    /// <param name="steps">The edit.</param>
    /// <param name="from">The block that is heard.</param>
    /// <param name="output">Its output.</param>
    /// <param name="bus">The bus.</param>
    /// <param name="free">The input, from <see cref="Free"/>.</param>
    internal static void Plug(EditSteps steps, string from, string output, string bus, (string Name, int Grow) free)
    {
        if (free.Grow > 0) SendEdits.Grow(steps, bus, free.Grow);
        steps.Do(d => Edits.Connect(d, steps.Spec, from, output, bus, free.Name));
    }

    /// <summary>A block of the song when it has one of the given types.</summary>
    /// <param name="steps">The edit.</param>
    /// <param name="name">The block.</param>
    /// <param name="types">The types.</param>
    /// <returns>The block, or null.</returns>
    internal static BlockNode? Bus(EditSteps steps, string name, params string[] types) => steps.Doc.Blocks.FirstOrDefault(b => b.Name == name && types.Contains(b.Type));

    /// <summary>The refusal of a bus without a free input.</summary>
    /// <param name="bus">The bus.</param>
    /// <returns>The refusal.</returns>
    internal static SongEditResult Taken(string bus) => SongEditResult.Refuse($"Every input of {bus} is taken.");

    private static SongEditResult Own(string bus) => SongEditResult.Refuse($"{bus} is part of the line itself.");

    // whether a block hears another one, straight or through the blocks between them: a cable back would close a circle
    private static bool Hears(AmpleDocument doc, string block, string other)
    {
        HashSet<string> seen = new(StringComparer.Ordinal);
        Stack<string> ahead = new([block]);
        while (ahead.TryPop(out string? name))
        {
            if (name == other) return true;
            if (seen.Add(name) && doc.Blocks.FirstOrDefault(b => b.Name == name) is { } node) foreach (FromLine f in node.Froms) ahead.Push(f.Block);
        }

        return false;
    }

    // the input a line plays into, as an edit from the web names it: { bus, input }
    private static (string Bus, string Input)? Cable(SongEditOp op) => op.ObjectOrNull("cable") is { } cable ? (cable.Text("bus"), cable.Text("input")) : null;

    // first -> second becomes second -> first: second reads what first read, first reads second, and what read second reads first
    private static SongEditResult Swap(string text, SongEditContext context, string first, string second)
    {
        EditSteps steps = new(text, context);
        AmpleDocument doc = steps.Doc;
        BlockNode? a = doc.Blocks.FirstOrDefault(b => b.Name == first), b = doc.Blocks.FirstOrDefault(x => x.Name == second);
        if (a is null || b is null) return SongEditResult.Refuse("The blocks were not found.");
        if (IsBus(a) || IsBus(b)) return OnlyEffects();
        List<FromLine> intoFirst = [.. Heard(a)], intoSecond = [.. Heard(b)];
        if (intoFirst.Count != 1 || intoSecond.Count != 1 || intoSecond[0].Block != first)
        {
            return SongEditResult.Refuse($"{first} and {second} are not two plain steps of one chain.");
        }

        FromLine before = intoFirst[0], between = intoSecond[0];
        List<FromLine> after = [.. doc.Blocks.SelectMany(x => x.Froms.Where(f => f.Block == second && !f.Disabled))];
        if (after.Count == 0) return SongEditResult.Refuse($"Nothing reads {second}.");

        // a step that feeds something besides the next step (a sidechain key, a tap into another line) would make that branch hear another signal, and the
        // readers of different outputs of the second step would all get one: such a move is refused, the person decides where the branch goes
        string[] others = [.. doc.Blocks.Where(x => x.Froms.Any(f => f.Block == first && !f.Disabled && f != between)).Select(x => x.Name)];
        if (others.Length > 0) return SongEditResult.Refuse($"{first} also feeds {string.Join(", ", others)}: moving it would change what they hear. Move that branch first.");
        if (after.Select(f => f.Output).Distinct(StringComparer.Ordinal).Count() > 1)
        {
            return SongEditResult.Refuse($"{second} gives more than one output to the blocks after it: moving {first} past it is ambiguous.");
        }

        string firstName = a.RawName.Length > 0 ? a.RawName : first, secondName = b.RawName.Length > 0 ? b.RawName : second;
        List<TextEdit> edits = [Reads(doc, between, before.RawBlock, before.RawOutput), Reads(doc, before, secondName, after[0].RawOutput)];
        edits.AddRange(after.Select(f => Reads(doc, f, firstName, between.RawOutput)));
        return SongEditResult.Of(Edits.Apply(text, edits));
    }

    private static SongEditResult OnlyEffects() => SongEditResult.Refuse("A bus is not moved inside a chain.");

    private static bool IsBus(BlockNode block) => block.Type is "bus" or "mixer" or "send" or "join";

    private static IEnumerable<FromLine> Heard(BlockNode block) => block.Froms.Where(f => !f.Disabled && f.Input != "key" && !f.Input.StartsWith('~'));

    // a from line with another source, written in place: what follows the arrow stays
    private static TextEdit Reads(AmpleDocument doc, FromLine from, string block, string output)
    {
        string raw = doc.Lines[from.Line].TrimEnd('\r');
        int word = raw.IndexOf("from", StringComparison.Ordinal), arrow = raw.IndexOf("->", word, StringComparison.Ordinal);
        return new TextEdit(from.Line + 1, 1, from.Line + 1, raw.Length + 1, $"{raw[..(word + 4)]} {block}.{output} {raw[arrow..]}");
    }
}
