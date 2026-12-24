namespace Ample.Language;

/// <summary>
/// The edits of a chain of effects: the straight line of sound between the source of a mixer lane and its input, or behind a block on the board. Every edit takes the cables
/// of the chain away and lays them again; a chain that is not one line is refused.
/// </summary>
public static class ChainEdits
{
    // the effects the board follows behind a block to find the end of its chain; any other block ends it
    private static readonly HashSet<string> BoardChain = new(StringComparer.Ordinal) { "eq", "filter", "compressor", "duck", "distortion", "delay", "reverb", "volume" };

    /// <summary>Gets the edits of this family by type.</summary>
    internal static IEnumerable<KeyValuePair<string, SongEditRule>> Rules { get; } =
    [
        new("chain.add", (text, op, ctx) => Add(text, ctx, op.Text("mixer"), op.Whole("lane"), op.Text("effect"))),
        new("chain.remove", (text, op, ctx) => Remove(text, ctx, op.Text("mixer"), op.Whole("lane"), op.Text("effect"))),
        new("chain.move", (text, op, ctx) => Move(text, ctx, op.Text("mixer"), op.Whole("lane"), op.Text("effect"), op.Whole("by"))),
        new("chain.enable", (text, op, ctx) => Enable(text, ctx, op.Text("block"), op.Flag("on"))),
        new("chain.append", (text, op, ctx) => Append(text, ctx, op.Text("block"), op.Text("effect"), op.WholeOrNull("x"), op.WholeOrNull("y"))),
    ];

    /// <summary>
    /// Adds an effect at the end of the chain of a mixer lane, just before the mixer (or the first send of the lane). It changes this lane only: another block that hears
    /// the old end of the chain still hears that.
    /// </summary>
    /// <param name="text">The song.</param>
    /// <param name="context">The language data and the parser.</param>
    /// <param name="mixer">The mixer or bus.</param>
    /// <param name="lane">The lane, 0 for audio1.</param>
    /// <param name="effect">The type of the effect.</param>
    /// <returns>The result; the new block is chosen.</returns>
    public static SongEditResult Add(string text, SongEditContext context, string mixer, int lane, string effect)
    {
        EditSteps steps = new(text, context);
        if (MixerLane.Of(steps.Doc, steps.Spec, mixer, lane) is not { } at) return NoSound(mixer, lane);
        if (!at.Straight) return SendBetween();
        if (!steps.Spec.Templates.TryGetValue(effect, out TemplateSpec? kind) || !EffectBlocks.IsEffect(kind)) return NoEffect();
        string added = NewEffect(steps, at.Source, effect);
        Rewire(steps, at.Source, at.Effects, [.. at.Effects, added], [LaneEnd(steps, at)]);
        return steps.Result(SongSelection.Block(added));
    }

    /// <summary>Takes an effect out of the chain of a mixer lane and out of the song.</summary>
    /// <param name="text">The song.</param>
    /// <param name="context">The language data and the parser.</param>
    /// <param name="mixer">The mixer or bus.</param>
    /// <param name="lane">The lane, 0 for audio1.</param>
    /// <param name="effect">The effect block.</param>
    /// <returns>The result.</returns>
    public static SongEditResult Remove(string text, SongEditContext context, string mixer, int lane, string effect) =>
        Reorder(text, context, mixer, lane, effect, (effects, at) =>
        {
            effects.RemoveAt(at);
            return null;
        });

    /// <summary>Moves an effect one place along the chain of a mixer lane.</summary>
    /// <param name="text">The song.</param>
    /// <param name="context">The language data and the parser.</param>
    /// <param name="mixer">The mixer or bus.</param>
    /// <param name="lane">The lane, 0 for audio1.</param>
    /// <param name="effect">The effect block.</param>
    /// <param name="by">-1 for earlier, 1 for later.</param>
    /// <returns>The result.</returns>
    public static SongEditResult Move(string text, SongEditContext context, string mixer, int lane, string effect, int by) =>
        Reorder(text, context, mixer, lane, effect, (effects, at) =>
        {
            int other = at + Math.Sign(by);
            if (other < 0 || other >= effects.Count) return "The effect is already at that end of the chain.";
            (effects[at], effects[other]) = (effects[other], effects[at]);
            return null;
        });

    /// <summary>Switches an effect off (a bypass: its <c>enabled off</c>) or on: then the setting goes, as an effect works without it, and off and on again gives the text back.</summary>
    /// <param name="text">The song.</param>
    /// <param name="context">The language data and the parser.</param>
    /// <param name="block">The effect block.</param>
    /// <param name="on">True when it works.</param>
    /// <returns>The result.</returns>
    public static SongEditResult Enable(string text, SongEditContext context, string block, bool on)
    {
        EditSteps steps = new(text, context);
        if (on && steps.Doc.Blocks.FirstOrDefault(b => b.Name == block)?.Parameters.FirstOrDefault(p => p.Name == "enabled") is { } there
            && Comments.WithoutTrailing(there.Value).Trim() == "on") return SongEditResult.Of(text);   // it works already, and says so
        steps.Do(d => on ? WithItsLine(d, Edits.RemoveParameter(d, block, "enabled")) : Edits.SetParameter(d, block, "enabled", "off"));
        return steps.Result();
    }

    /// <summary>
    /// Hangs a new block that sound passes through behind a block on the board: at the end of the effects behind it, so that everything that heard the end hears the new block.
    /// Where the effects behind the block are not one line, the new block reads the block itself and nothing hears it yet.
    /// </summary>
    /// <param name="text">The song.</param>
    /// <param name="context">The language data and the parser.</param>
    /// <param name="block">The block.</param>
    /// <param name="effect">The type of the new block.</param>
    /// <param name="x">Where the new block lies when nothing hears it, or null to leave that to the board.</param>
    /// <param name="y">Its other coordinate.</param>
    /// <returns>The result; the new block is chosen.</returns>
    public static SongEditResult Append(string text, SongEditContext context, string block, string effect, int? x = null, int? y = null)
    {
        EditSteps steps = new(text, context);
        if (steps.Doc.Blocks.All(b => b.Name != block)) return SongEditResult.Refuse($"There is no block named \"{block}\".");
        if (!steps.Spec.Templates.TryGetValue(effect, out TemplateSpec? kind) || EffectBlocks.AudioIn(kind) is null || EffectBlocks.AudioOut(kind) is null) return NoEffect();
        if (Port(steps, block, EffectBlocks.AudioOut) is null) return SongEditResult.Refuse($"\"{block}\" gives no sound.");
        if (Behind(steps, block) is { } chain)
        {
            string added = NewEffect(steps, block, effect);
            Rewire(steps, block, chain, [.. chain, added], Listeners(steps, chain.Count > 0 ? chain[^1] : block));
            if (steps.Error is null) return steps.Result(SongSelection.Block(added));
            steps = new(text, context);
        }

        string beside = FreeName(steps.Doc, block, effect);
        steps.Do(d => Edits.AddBlock(d, steps.Spec, effect, beside));
        if (x is { } left && y is { } top) steps.Do(d => Edits.SetLayout(d, beside, left, top));
        Connect(steps, block, beside, null);
        return steps.Result(SongSelection.Block(beside));
    }

    // an input that hears the end of a chain; a cable that is switched off goes along and stays off
    private sealed record Listener(string Block, string Input, bool Off);

    private static SongEditResult NoSound(string mixer, int lane) => SongEditResult.Refuse($"Input {lane + 1} of {mixer} has no sound.");

    private static SongEditResult SendBetween() => SongEditResult.Refuse("A send sits between the effects of this lane: change this chain on the board.");

    private static SongEditResult NoEffect() => SongEditResult.Refuse("Choose an effect with audio input and output.");

    private static SongEditResult Reorder(
        string text, SongEditContext context, string mixer, int lane, string effect, Func<List<string>, int, string?> change)
    {
        EditSteps steps = new(text, context);
        if (MixerLane.Of(steps.Doc, steps.Spec, mixer, lane) is not { } at) return NoSound(mixer, lane);
        if (!at.Straight) return SendBetween();

        // every effect of the chain feeds only the next one: an effect with a second listener cannot be moved or taken out safely
        foreach (string one in at.Effects)
        {
            if (steps.Doc.Blocks.Sum(b => b.Froms.Count(f => !f.Disabled && f.Block == one)) > 1)
            {
                return SongEditResult.Refuse($"{one} also feeds another block: change this chain on the board.");
            }
        }

        List<string> desired = [.. at.Effects];
        int place = desired.IndexOf(effect);
        if (place < 0) return SongEditResult.Refuse("The effect is no longer in this chain.");
        if (change(desired, place) is { } refused) return SongEditResult.Refuse(refused);
        Rewire(steps, at.Source, at.Effects, desired, [LaneEnd(steps, at)]);
        return steps.Result();
    }

    // the input of the lane itself hears the end of its chain; another block that hears the old end keeps hearing that
    private static Listener LaneEnd(EditSteps steps, MixerLane lane) => new(lane.Into, Read(steps.Doc, lane.Into, f => f.RawInput == lane.IntoInput), false);

    // a setting that is taken away with the line it had to itself, so that no empty line stays
    private static EditResult WithItsLine(AmpleDocument doc, EditResult removed) =>
        removed is { Ok: true, Edits: [{ StartCol: 1, NewText: "" } e] } && e.EndLine == e.StartLine && e.EndCol > doc.Lines[e.StartLine - 1].Length
            ? EditResult.Of(new TextEdit(e.StartLine, 1, e.StartLine + 1, 1, string.Empty))
            : removed;

    private static List<Listener> Listeners(EditSteps steps, string block)
    {
        string? output = Port(steps, block, EffectBlocks.AudioOut)?.Name;
        return [.. steps.Doc.Blocks.SelectMany(b => b.Froms.Where(f => f.Block == block && f.Output == output).Select(f => new Listener(b.Name, f.Input, f.Disabled)))];
    }

    // the effects behind a block, or null when they are not one line
    private static List<string>? Behind(EditSteps steps, string block)
    {
        List<string> chain = [];
        for (string? at = block; at is not null; at = chain.Count > 0 && chain[^1] != at ? chain[^1] : null)
        {
            string from = at;
            List<BlockNode> next = [.. steps.Doc.Blocks.Where(b => BoardChain.Contains(b.Type) && b.Froms.Any(f => !f.Disabled && f.Block == from))];
            if (next.Count > 1 || next.Count == 1 && chain.Contains(next[0].Name)) return null;
            if (next.Count == 1) chain.Add(next[0].Name);
        }

        return chain;
    }

    // takes the old cables of the chain away (and the blocks that are no longer in it), then wires source, effects and listeners again
    private static void Rewire(EditSteps steps, string source, IReadOnlyList<string> old, List<string> desired, List<Listener> ends)
    {
        foreach (string effect in old)
        {
            string? input = Port(steps, effect, EffectBlocks.AudioIn)?.Name;
            steps.Do(d => Edits.Disconnect(d, effect, Read(d, effect, f => f.Input == input || f.Input is "audio" or "in")));
        }

        foreach (Listener end in ends) steps.Do(d => Edits.Disconnect(d, end.Block, end.Input));
        foreach (string gone in old.Except(desired)) steps.Do(d => Edits.RemoveBlock(d, gone));
        string from = source;
        foreach (string effect in desired)
        {
            Connect(steps, from, effect, null);
            from = effect;
        }

        foreach (Listener end in ends)
        {
            Connect(steps, from, end.Block, end.Input);
            if (end.Off) steps.Do(d => Edits.SetConnectionDisabled(d, end.Block, end.Input, true));
        }
    }

    private static void Connect(EditSteps steps, string from, string to, string? input)
    {
        if (steps.Error is not null) return;
        string output = Port(steps, from, EffectBlocks.AudioOut)?.Name ?? "audio", into = input ?? Port(steps, to, EffectBlocks.AudioIn)?.Name ?? "audio";
        steps.Do(d => Edits.Connect(d, steps.Spec, from, output, to, into));
    }

    private static string NewEffect(EditSteps steps, string source, string effect)
    {
        string name = FreeName(steps.Doc, source, effect);
        steps.Do(d => Edits.AddBlock(d, steps.Spec, effect, name));
        foreach ((string setting, string value) in EffectBlocks.NeutralSettings(effect)) steps.Do(d => Edits.SetParameter(d, name, setting, value));
        return name;
    }

    private static string FreeName(AmpleDocument doc, string source, string effect)
    {
        HashSet<string> taken = [.. doc.Blocks.Select(b => b.Name)];
        string root = new([.. $"{source}-{effect}".Select(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-' ? c : '-')]);
        root = root[..Math.Min(54, root.Length)];
        string name = root;
        for (int n = 2; taken.Contains(name); n++) name = $"{root}-{n}";
        return name;
    }

    private static PortSpec? Port(EditSteps steps, string block, Func<TemplateSpec, PortSpec?> which) =>
        steps.Doc.Blocks.FirstOrDefault(b => b.Name == block) is { } node && BlockTemplates.Of(steps.Doc, node, steps.Spec) is { } template ? which(template) : null;

    // the name the parser keeps for an input (in1 for audio1), which Edits.Disconnect looks for
    private static string Read(AmpleDocument doc, string block, Func<FromLine, bool> which) =>
        doc.Blocks.FirstOrDefault(b => b.Name == block)?.Froms.FirstOrDefault(f => !f.Disabled && which(f))?.Input ?? string.Empty;
}
