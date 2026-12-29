using System.Globalization;

namespace Ample.Language;

/// <summary>
/// The edits that lead a sound to the mixer: a new instrument, a sound file or a recording is heard at once, on an input of the mixer that leads to the master. Both Studios put
/// <c>route.auto</c> in the same list as the block they add, so the block and its cable are one step of Undo. Nothing here changes a cable that is there.
/// </summary>
public static class RouteEdits
{
    // inputs that take sound without making the block a step of a chain: a key, a voice to imitate
    private static readonly HashSet<string> SideInputs = new(StringComparer.Ordinal) { "key", "reference", "trigger" };

    /// <summary>Gets the edits of this family by type.</summary>
    internal static IEnumerable<KeyValuePair<string, SongEditRule>> Rules { get; } =
    [
        new("block.add", (text, op, ctx) => AddBlock(text, ctx, new BlockPlan(op.Text("blockType"), op.TextOrNull("name"), op.TextOrNull("version"))
        {
            Values = [.. op.Objects("values").Select(v => (v.Text("name"), v.Text("value")))],
            Placement = op.WholeOrNull("at") is { } at ? (at, op.WholeOrNull("bars") ?? 1) : null,
            Place = op.WholeOrNull("x") is { } x && op.WholeOrNull("y") is { } y ? (x, y) : null,
        })),
        new("route.track", (text, op, ctx) => Track(text, ctx, op.Text("block"), op.FlagOrNull("off") ?? false, op.WholeOrNull("to"))),
        new("route.auto", (text, op, ctx) => Auto(text, ctx, op.Text("block"), op.TextOrNull("mixer"), op.FlagOrNull("optional") ?? false)),
        new("route.input", (text, op, ctx) => Input(text, ctx, op.Text("mixer"), op.Whole("lane"), op.Whole("to"))),
    ];

    /// <summary>
    /// Adds a block a person asked for, with its values, its bars and its place on the board: one edit, so that a cable that is asked for in the same list belongs to it.
    /// </summary>
    /// <param name="text">The song.</param>
    /// <param name="context">The language data and the parser.</param>
    /// <param name="plan">The block.</param>
    /// <returns>The result; the block is chosen.</returns>
    public static SongEditResult AddBlock(string text, SongEditContext context, BlockPlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        EditSteps steps = new(text, context);
        string name = plan.Name ?? LineEdits.FreshName(steps.Doc, plan.Type[(plan.Type.LastIndexOf('.') + 1)..]);
        steps.Do(d => Edits.AddBlock(d, steps.Spec, plan.Type, name, plan.Version, starter: true));
        foreach ((string key, string value) in plan.Values) steps.Do(d => Edits.SetParameter(d, name, key, value, steps.Spec));
        if (plan.Placement is { } bars) steps.Do(d => Edits.SetParts(d, name, [new Part(bars.At, bars.Bars, string.Empty)]));
        if (plan.Place is { } place) steps.Do(d => Edits.SetLayout(d, name, place.X, place.Y));
        return steps.Result(SongSelection.Block(name));
    }

    /// <summary>
    /// Connects the sound of a block to the first free input of a mixer that leads to the master. A mixer without a free input gets one more, up to <see cref="MixChannels.Most"/>. A song without a mixer
    /// connects the block to its master when nothing plays into that yet. A block that something hears already stays as it is.
    /// </summary>
    /// <param name="text">The song.</param>
    /// <param name="context">The language data and the parser.</param>
    /// <param name="block">The block: an instrument, a sound file, a sequencer. An effect is refused, it belongs behind a sound.</param>
    /// <param name="mixer">The mixer or bus to use, or null for the one nearest to the master (the first of <see cref="Targets"/>).</param>
    /// <param name="optional">True: when it cannot be connected the song stays as it is and the summary says why, so that a list that adds the block is still made.</param>
    /// <returns>The result; the block is chosen and the summary says where it plays.</returns>
    public static SongEditResult Auto(string text, SongEditContext context, string block, string? mixer = null, bool optional = false)
    {
        SongEditResult made = Connect(text, context, block, mixer);
        return made.Ok || !optional ? made : SongEditResult.Of(text, SongSelection.Block(block)) with { Summary = $"{block} is not connected: {made.Error}" };
    }

    /// <summary>
    /// Gives a sound another input of its mixer. What stood on that input comes to the old one, and the level, place, mute and solo of both go along: the song sounds the same,
    /// only the order of the strips is another.
    /// </summary>
    /// <param name="text">The song.</param>
    /// <param name="context">The language data and the parser.</param>
    /// <param name="mixer">The mixer or bus.</param>
    /// <param name="lane">The input it is on, 0 for audio1.</param>
    /// <param name="to">The input it goes to, 0 for audio1.</param>
    /// <returns>The result.</returns>
    public static SongEditResult Input(string text, SongEditContext context, string mixer, int lane, int to)
    {
        EditSteps steps = new(text, context);
        if (LineEdits.Bus(steps, mixer, "mixer", "bus") is not { } node) return SongEditResult.Refuse($"There is no mixer \"{mixer}\".");
        if (to is < 0 or >= SendEdits.MostInputs) return SongEditResult.Refuse($"A mixer has the inputs 1 to {SendEdits.MostInputs}.");
        if (On(node, lane) is null) return SongEditResult.Refuse(string.Create(CultureInfo.InvariantCulture, $"Nothing plays into input {lane + 1} of {mixer}."));
        if (lane == to) return SongEditResult.Of(text);
        SendEdits.Grow(steps, mixer, Math.Max(lane, to) + 1);
        foreach ((string list, string fill) in new[] { ("gains", "0"), ("pan", "c"), ("mutes", "off"), ("solos", "off") })
        {
            steps.Do(d => Swapped(d, mixer, list, fill, lane, to));
        }

        steps.Do(d =>
        {
            BlockNode now = d.Blocks.First(b => b.Name == mixer);
            List<TextEdit> edits = [Into(d, On(now, lane)!, SendEdits.Input(to))];
            if (On(now, to) is { } other) edits.Add(Into(d, other, SendEdits.Input(lane)));
            return EditResult.Of([.. edits]);
        });
        return steps.Result();
    }

    /// <summary>The strip of a mixer or bus that a sound lands on, through the effects behind it; null when it reaches none, or when more than one block hears it on the way.</summary>
    /// <param name="doc">The song.</param>
    /// <param name="spec">The language data.</param>
    /// <param name="block">The block that makes the sound.</param>
    /// <returns>The mixer and its input, 0 for audio1.</returns>
    public static (string Mixer, int Lane)? TrackOf(AmpleDocument doc, SpecData spec, string block)
    {
        ArgumentNullException.ThrowIfNull(doc);
        string now = block;
        HashSet<string> seen = new(StringComparer.Ordinal);
        while (seen.Add(now))
        {
            List<(BlockNode Reader, FromLine From)> hears = [.. doc.Blocks.SelectMany(b => b.Froms.Where(f => !f.Disabled && f.Block == now && f.Input != "key").Select(f => (b, f)))];
            foreach ((BlockNode reader, FromLine from) in hears)
            {
                if (reader.Type is "mixer" or "bus" && PortNames.LaneOf(from.Input) is >= 0 and int lane) return (reader.Name, lane);
            }

            List<string> effects = [.. hears.Where(h => EffectBlocks.IsEffect(BlockTemplates.Of(doc, h.Reader, spec))).Select(h => h.Reader.Name).Distinct()];
            if (effects.Count != 1) return null;
            now = effects[0];
        }

        return null;
    }

    /// <summary>
    /// Whether a sound without a strip is heard all the same: it goes straight to the master, through the effects behind it. A strip of a mixer comes first (<see cref="TrackOf"/>).
    /// </summary>
    /// <param name="doc">The song.</param>
    /// <param name="spec">The language data.</param>
    /// <param name="block">The block that makes the sound.</param>
    /// <returns>True when it reaches a master and is on no strip.</returns>
    public static bool GoesToMaster(AmpleDocument doc, SpecData spec, string block)
    {
        if (TrackOf(doc, spec, block) is not null) return false;
        List<string> ahead = [block];
        for (int i = 0; i < ahead.Count; i++)
        {
            foreach (BlockNode reader in doc.Blocks.Where(b => b.Froms.Any(f => !f.Disabled && f.Block == ahead[i] && f.Input != "key")))
            {
                if (reader.Type == "master") return true;
                if (EffectBlocks.IsEffect(BlockTemplates.Of(doc, reader, spec)) && !ahead.Contains(reader.Name)) ahead.Add(reader.Name);
            }
        }

        return false;
    }

    /// <summary>Puts a sound on a strip of the mixer: the one that is asked for (what stood there changes places with it), the first free one, or none.</summary>
    /// <param name="text">The song.</param>
    /// <param name="context">The language data and the parser.</param>
    /// <param name="block">The block that makes the sound.</param>
    /// <param name="off">True to take it out of the mixer.</param>
    /// <param name="to">The input, 0 for audio1, or null for the first free one.</param>
    /// <returns>The result; the summary says where it plays.</returns>
    public static SongEditResult Track(string text, SongEditContext context, string block, bool off, int? to)
    {
        EditSteps steps = new(text, context);
        if (steps.Doc.Blocks.All(b => b.Name != block)) return SongEditResult.Refuse($"There is no block named \"{block}\".");
        (string Mixer, int Lane)? now = TrackOf(steps.Doc, steps.Spec, block);
        if (off)
        {
            if (now is not { } on) return SongEditResult.Of(text) with { Summary = $"{block} is on no strip." };
            string input = On(steps.Doc.Blocks.First(b => b.Name == on.Mixer), on.Lane)!.Input;
            steps.Do(d => Edits.Disconnect(d, on.Mixer, input));
            return steps.Result(SongSelection.Block(block)) is { Ok: true } gone ? gone with { Summary = $"{block} does not play into {on.Mixer} any more, so it is not heard." } : steps.Result();
        }

        if (now is null)
        {
            SongEditResult plugged = Auto(text, context, block);
            if (!plugged.Ok || to is null) return plugged;
            // the strip that was asked for, when the free one is another
            return TrackOf(context.Parse(plugged.Text!), steps.Spec, block) is not { } free
                ? plugged : Said(Input(plugged.Text!, context, free.Mixer, free.Lane, to.Value), block, free.Mixer, to.Value);
        }

        int lane = to ?? -1;
        if (to is null)
        {
            if (LineEdits.Free(steps, steps.Doc.Blocks.First(b => b.Name == now.Value.Mixer)) is not { } next) return LineEdits.Taken(now.Value.Mixer);
            lane = PortNames.LaneOf(next.Name);
        }

        return Said(Input(text, context, now.Value.Mixer, now.Value.Lane, lane), block, now.Value.Mixer, lane);
    }

    private static SongEditResult Said(SongEditResult made, string block, string mixer, int lane) => !made.Ok ? made
        : made with { Selection = SongSelection.Block(block), Summary = string.Create(CultureInfo.InvariantCulture, $"{block} plays on strip {lane + 1} of {mixer}.") };

    /// <summary>The mixers and buses that lead to the master, the nearest first: where a new sound can go. The editors ask when a song has more than one mixer.</summary>
    /// <param name="doc">The song.</param>
    /// <returns>The blocks.</returns>
    public static IReadOnlyList<BlockNode> Targets(AmpleDocument doc)
    {
        ArgumentNullException.ThrowIfNull(doc);
        List<BlockNode> found = [];
        HashSet<string> seen = new(StringComparer.Ordinal);
        Queue<BlockNode> ahead = new(doc.Blocks.Where(b => b.Type == "master" && !b.Skipped));
        while (ahead.TryDequeue(out BlockNode? node))
        {
            if (!seen.Add(node.Name)) continue;
            if (node.Type is "mixer" or "bus") found.Add(node);
            foreach (FromLine from in node.Froms.Where(f => !f.Disabled && f.Input != "key"))
            {
                if (doc.Blocks.FirstOrDefault(b => b.Name == from.Block) is { } before) ahead.Enqueue(before);
            }
        }

        return found;
    }

    /// <summary>Whether a block is a sound of its own: it gives audio and takes none, apart from a key or a voice to imitate. Only such a block is connected on its own.</summary>
    /// <param name="template">The template of the block, or null.</param>
    /// <returns>True when it is.</returns>
    public static bool IsSound(TemplateSpec? template) =>
        template is not null && template.Id is not ("mixer" or "bus" or "master" or "send" or "join")
        && EffectBlocks.AudioOut(template) is not null
        && template.Inputs.All(p => p.Type is not ("audio" or "render" or "region") || SideInputs.Contains(p.Name));

    private static SongEditResult Connect(string text, SongEditContext context, string block, string? mixer)
    {
        EditSteps steps = new(text, context);
        if (steps.Doc.Blocks.FirstOrDefault(b => b.Name == block) is not { } node) return SongEditResult.Refuse($"There is no block named \"{block}\".");
        TemplateSpec? kind = BlockTemplates.Of(steps.Doc, node, steps.Spec);
        if (kind is null) return SongEditResult.Refuse($"The type of {block} is not known.");
        if (EffectBlocks.AudioOut(kind) is not { } output) return SongEditResult.Refuse($"{block} has no audio output.");
        if (!IsSound(kind)) return SongEditResult.Refuse($"{block} works on the sound of another block: put it behind that block.");
        if (Hearing(steps.Doc, block, kind) is { } reader)
        {
            return SongEditResult.Of(text, SongSelection.Block(block)) with { Summary = $"{block} plays into {reader} already." };
        }

        BlockNode? target = mixer is null ? Targets(steps.Doc) is [var first, ..] ? first : null : LineEdits.Bus(steps, mixer, "mixer", "bus");
        if (target is not null)
        {
            if (LineEdits.Free(steps, target) is not { } free) return SongEditResult.Refuse($"Every input of {target.Name} is taken ({SendEdits.MostInputs} at most).");
            LineEdits.Plug(steps, block, output.Name, target.Name, free);
            return steps.Result(SongSelection.Block(block)) is { Ok: true } made
                ? made with { Summary = string.Create(CultureInfo.InvariantCulture, $"{block} plays on input {PortNames.LaneOf(free.Name) + 1} of {target.Name}.") }
                : steps.Result();
        }

        if (mixer is not null) return SongEditResult.Refuse($"There is no mixer \"{mixer}\".");
        if (steps.Doc.Blocks.FirstOrDefault(b => b.Type == "master" && !b.Skipped) is not { } master) return SongEditResult.Refuse("The song has no mixer and no master.");
        if (master.Froms.FirstOrDefault(f => f.Input != "key") is { } taken)
        {
            return SongEditResult.Refuse($"{master.Name} plays {taken.Block} already and the song has no mixer. Put a mixer in front of {master.Name}.");
        }

        steps.Do(d => Edits.Connect(d, steps.Spec, block, output.Name, master.Name, "audio"));
        return steps.Error is null ? steps.Result(SongSelection.Block(block)) with { Summary = $"{block} plays into {master.Name}." } : steps.Result();
    }

    // the block that hears a sound already; a cable that is switched off counts too, somebody did that on purpose
    private static string? Hearing(AmpleDocument doc, string block, TemplateSpec kind)
    {
        bool Audio(FromLine f) => f.Block == block && kind.Outputs.Any(p => p.Name == f.Output && p.Type is "audio" or "render");
        return doc.Blocks.FirstOrDefault(b => b.Froms.Any(Audio))?.Name ?? doc.Uses.FirstOrDefault(u => u.Froms.Any(Audio))?.Instance;
    }

    private static FromLine? On(BlockNode mixer, int lane) => mixer.Froms.FirstOrDefault(f => PortNames.LaneOf(f.Input) == lane);

    // two items of a list setting in each other's place; a list that is not written says the same for every input
    private static EditResult Swapped(AmpleDocument doc, string mixer, string list, string fill, int one, int other)
    {
        BlockNode node = doc.Blocks.First(b => b.Name == mixer);
        if (node.Parameters.All(p => p.Name != list)) return EditResult.Of();
        List<string> items = SendEdits.Items(node, list);
        if (items.Any(i => i.Contains('(', StringComparison.Ordinal))) return EditResult.Refuse($"The {list} of {mixer} hold a curve: change the order in the text.");
        while (items.Count <= Math.Max(one, other)) items.Add(fill);
        if (items[one] == items[other]) return EditResult.Of();
        (items[one], items[other]) = (items[other], items[one]);
        return Edits.SetParameter(doc, mixer, list, SendEdits.Quoted(items));
    }

    // a from line into another input, written in place: what stands before the arrow and after the name stays
    private static TextEdit Into(AmpleDocument doc, FromLine from, string input)
    {
        string raw = doc.Lines[from.Line].TrimEnd('\r');
        int arrow = raw.IndexOf("->", StringComparison.Ordinal), name = raw.IndexOf(from.RawInput, arrow, StringComparison.Ordinal);
        return new TextEdit(from.Line + 1, 1, from.Line + 1, raw.Length + 1, raw[..name] + input + raw[(name + from.RawInput.Length)..]);
    }
}

/// <summary>A block that a person adds.</summary>
/// <param name="Type">Its type (a component path for a component).</param>
/// <param name="Name">Its name, or null for the name of its type with a number when that is taken.</param>
/// <param name="Version">The version of a component that was chosen, or null.</param>
public sealed record BlockPlan(string Type, string? Name = null, string? Version = null)
{
    /// <summary>Gets the values it starts with, over those of its template.</summary>
    public IReadOnlyList<(string Name, string Value)> Values { get; init; } = [];

    /// <summary>Gets the bars it plays, or null for a block without a placement.</summary>
    public (int At, int Bars)? Placement { get; init; }

    /// <summary>Gets the place of its card on the board, or null.</summary>
    public (int X, int Y)? Place { get; init; }
}
