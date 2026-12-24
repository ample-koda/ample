using System.Globalization;

namespace Ample.Language;

/// <summary>
/// The edits of a clip of the Playlist: a part of a block (<c>at 5 for 2</c>) that is added, or goes to another line, and a block that is copied from a clip.
/// </summary>
public static class ClipEdits
{
    /// <summary>The last bar a clip may end at.</summary>
    public const int LastBar = 256;

    /// <summary>Gets the edits of this family by type.</summary>
    internal static IEnumerable<KeyValuePair<string, SongEditRule>> Rules { get; } =
    [
        new("clip.add", (text, op, ctx) => Add(text, ctx, op.Text("block"), op.Whole("at"), op.Whole("length"), op.WholeOrNull("bars"))),
        new("clip.place", (text, op, ctx) => Place(text, ctx, op.Text("block"), op.Whole("at"), op.Whole("length"))),
        new("clip.to-line", (text, op, ctx) => ToLine(text, ctx, Move(op), op.WholeOrNull("bars"))),
        new("clip.copy-block", (text, op, ctx) => CopyBlock(text, ctx, op.Text("block"), op.TextOrNull("bus"))),
        new("clip.layout", (text, op, ctx) => ClipRepeats.Layout(text, ctx, op.Text("block"), [.. op.Objects("clips").Select(Wish)])),
        new("clip.unique", (text, op, ctx) => ClipRepeats.Unique(text, ctx, op.Text("block"), op.WholeOrNull("part") ?? 0)),
        new("clip.repeat", (text, op, ctx) => ClipRepeats.Repeat(
            text,
            ctx,
            op.Text("block"),
            op.Has("into") ? op.WholeOrNull("at") ?? 0 : op.Whole("at"),
            op.WholeOrNull("bars"),
            op.WholeOrNull("part") ?? 0,
            op.FlagOrNull("shared") ?? false,
            op.WholeOrNull("into"),
            op.FlagOrNull("restart") ?? false)),
    ];

    /// <summary>
    /// Adds a clip to a block, in the order of the bars. A block without a placement plays its <c>bars</c> (or the whole song) already: a clip on those bars is refused, so
    /// that nothing that sounds now goes silent.
    /// </summary>
    /// <param name="text">The song.</param>
    /// <param name="context">The language data and the parser.</param>
    /// <param name="block">The block.</param>
    /// <param name="at">The first bar.</param>
    /// <param name="length">How many bars.</param>
    /// <param name="bars">How many bars the song has, or null when that is not known.</param>
    /// <returns>The result.</returns>
    public static SongEditResult Add(string text, SongEditContext context, string block, int at, int length, int? bars = null)
    {
        EditSteps steps = new(text, context);
        if (steps.Doc.Blocks.FirstOrDefault(b => b.Name == block) is not { } node) return NoBlock(block);
        if (!Fits(at, length)) return SongEditResult.Refuse($"A clip starts at bar 1 or later and ends by bar {LastBar}.");
        List<Part> parts = Playing(node, bars);
        if (Overlaps(parts, at, length)) return Taken(node, at, length);
        steps.Do(d => Edits.SetParts(d, block, Sorted([.. parts, new Part(at, length, string.Empty)])));
        return steps.Result();
    }

    /// <summary>Gives a block without a placement its first one.</summary>
    /// <param name="text">The song.</param>
    /// <param name="context">The language data and the parser.</param>
    /// <param name="block">The block.</param>
    /// <param name="at">The first bar.</param>
    /// <param name="length">How many bars.</param>
    /// <returns>The result.</returns>
    public static SongEditResult Place(string text, SongEditContext context, string block, int at, int length)
    {
        EditSteps steps = new(text, context);
        if (steps.Doc.Blocks.FirstOrDefault(b => b.Name == block) is not { } node) return NoBlock(block);
        if (node.Parts.Count > 0) return SongEditResult.Refuse($"{block} already has a placement.");
        if (!Fits(at, length)) return SongEditResult.Refuse($"A placement starts at bar 1 or later and ends by bar {LastBar}.");
        steps.Do(d => Edits.SetParts(d, block, [new Part(at, length, string.Empty)]));
        return steps.Result();
    }

    /// <summary>
    /// Moves a clip to another line. When that line has a bus the clip keeps its own sound: the instrument that plays it goes to the bus (when it is alone on its line with
    /// this one clip), or a copy of it that plays only this clip. When it has none the part itself moves, and the block of the other line plays it.
    /// </summary>
    /// <param name="text">The song.</param>
    /// <param name="context">The language data and the parser.</param>
    /// <param name="clip">The clip and where it goes.</param>
    /// <param name="bars">How many bars the song has, or null when that is not known.</param>
    /// <returns>The result.</returns>
    public static SongEditResult ToLine(string text, SongEditContext context, ClipMove clip, int? bars = null)
    {
        ArgumentNullException.ThrowIfNull(clip);
        if (clip.Bus is { } bus) return ToBus(text, context, clip, bus);
        return clip.To is { } to ? ToBlock(text, context, clip.Block, clip.Part, to, bars) : SongEditResult.Refuse("The other line has no bus and no block to put the clip on.");
    }

    // a clip of clip.layout: lengths and places inside a bar in quarter notes
    private static ClipWish Wish(SongEditOp op)
    {
        long Micros(double beats) => Math.Abs(beats) < 1_000_000 ? (long)Math.Round((decimal)beats * NotePipeline.Beat) : throw new SongEditFieldException("clips", "a list of clips inside the song");
        return new(op.Whole("clip"), new ClipSpot(op.Whole("bar"), Micros(op.NumberOrNull("beat") ?? 0)), Micros(op.Number("beats")), Micros(op.NumberOrNull("skip") ?? 0));
    }

    // the clip and where it goes, as an edit from the web names them
    private static ClipMove Move(SongEditOp op) =>
        new(op.Text("block"), op.Whole("part"), op.TextOrNull("source") ?? op.Text("block"), op.TextOrNull("bus"), op.TextOrNull("to"), op.Flag("alone"));

    // the part leaves the one block and joins the other, which plays its own sound there
    private static SongEditResult ToBlock(string text, SongEditContext context, string block, int part, string to, int? bars)
    {
        if (block == to) return SongEditResult.Refuse("The clip is on that line already.");
        EditSteps steps = new(text, context);
        if (steps.Doc.Blocks.FirstOrDefault(b => b.Name == block) is not { } from) return NoBlock(block);
        if (steps.Doc.Blocks.FirstOrDefault(b => b.Name == to) is not { } other) return NoBlock(to);
        if (part < 0 || part >= from.Parts.Count) return NoPart(block, part);
        if (from.Parts.Count == 1) return SongEditResult.Refuse($"{block} has only this part: it would play the whole song without it. Move the block instead.");
        Part moved = from.Parts[part];
        List<Part> playing = Playing(other, bars);
        if (Overlaps(playing, moved.At, moved.Length)) return Taken(other, moved.At, moved.Length);
        steps.Do(d => Edits.SetParts(d, block, [.. from.Parts.Where((_, k) => k != part)]));
        steps.Do(d => Edits.SetParts(d, to, Sorted([.. playing, moved])));
        return steps.Result();
    }

    private static SongEditResult ToBus(string text, SongEditContext context, ClipMove clip, string bus)
    {
        EditSteps steps = new(text, context);
        if (steps.Doc.Blocks.FirstOrDefault(b => b.Name == clip.Block) is not { } from) return NoBlock(clip.Block);
        if (LineEdits.Bus(steps, bus, "bus", "mixer") is not { } target) return SongEditResult.Refuse($"There is no bus \"{bus}\".");
        if (Path(steps.Doc, clip.Block, clip.Source) is not { } path) return SongEditResult.Refuse($"{clip.Source} does not play {clip.Block}.");
        if (from.Parts.Count <= 1 && !clip.Alone) return SongEditResult.Refuse("That is the only clip of the block; move the whole line instead.");
        if (from.Parts.Count > 1 && (clip.Part < 0 || clip.Part >= from.Parts.Count)) return NoPart(clip.Block, clip.Part);
        if (LineEdits.Free(steps, target) is not { } free) return LineEdits.Taken(bus);
        if (from.Parts.Count <= 1)
        {
            (string Block, FromLine From)? cable = steps.Doc.Blocks
                .SelectMany(b => b.Froms.Where(f => f.Block == clip.Source && !f.Disabled && f.Input != "key").Select(f => ((string, FromLine)?)(b.Name, f))).FirstOrDefault();
            if (cable is not { } old) return SongEditResult.Refuse($"Nothing hears {clip.Source}.");
            steps.Do(d => Edits.Disconnect(d, old.Block, old.From.Input));
            LineEdits.Plug(steps, clip.Source, old.From.Output, bus, free);
            return steps.Result();
        }

        // the clip leaves its block, so another reader of that block would lose it as well
        if (path.Count > 1 && steps.Doc.Blocks.FirstOrDefault(b => !path.Contains(b.Name) && b.Dependencies().Any(f => f.Block == clip.Block)) is { } reader)
        {
            return SongEditResult.Refuse($"{reader.Name} plays {clip.Block} too and would lose this clip. Copy the notes first.");
        }

        string? before = null, copied = null;
        foreach (string step in path)
        {
            string name = LineEdits.FreshName(steps.Doc, step + "-moved");
            steps.Do(d => Edits.CopyBlock(d, step, name));
            if (before is null) steps.Do(d => Edits.SetParts(d, name, [from.Parts[clip.Part] with { Name = string.Empty }]));
            else Reread(steps, name, before, copied!);
            (before, copied) = (step, name);
        }

        steps.Do(d => Edits.SetParts(d, clip.Block, Sorted([.. from.Parts.Where((_, k) => k != clip.Part)])));
        LineEdits.Plug(steps, copied!, LineEdits.Output(steps, copied!, null), bus, free);
        return steps.Result();
    }

    // the blocks from the one that holds the clip to the instrument that plays it, or null when the instrument does not hear it
    private static List<string>? Path(AmpleDocument doc, string block, string source)
    {
        Dictionary<string, string?> to = new(StringComparer.Ordinal) { [source] = null };
        Queue<string> ahead = new([source]);
        while (ahead.TryDequeue(out string? name) && name != block)
        {
            foreach (FromLine f in doc.Blocks.FirstOrDefault(b => b.Name == name)?.Froms.Where(f => !f.Disabled) ?? []) if (to.TryAdd(f.Block, name)) ahead.Enqueue(f.Block);
        }

        if (!to.ContainsKey(block)) return null;
        List<string> path = [];
        for (string? at = block; at is not null; at = to[at]) path.Add(at);
        return path;
    }

    // a copy that read a block reads the copy of that block
    internal static void Reread(EditSteps steps, string block, string from, string copy)
    {
        foreach (FromLine cable in steps.Doc.Blocks.FirstOrDefault(b => b.Name == block)?.Froms.Where(f => f.Block == from).ToList() ?? [])
        {
            steps.Do(d => Edits.Disconnect(d, block, cable.Input));
            steps.Do(d => Edits.Connect(d, steps.Spec, copy, cable.RawOutput, block, cable.RawInput));
        }
    }

    /// <summary>Copies the block of a clip with its settings, notes and inputs under a new name, onto the bus of its line.</summary>
    /// <param name="text">The song.</param>
    /// <param name="context">The language data and the parser.</param>
    /// <param name="block">The block.</param>
    /// <param name="bus">The bus of the line, or null.</param>
    /// <returns>The result, with what was made in its summary; a copy that finds no free input is not connected.</returns>
    public static SongEditResult CopyBlock(string text, SongEditContext context, string block, string? bus)
    {
        EditSteps steps = new(text, context);
        string name = LineEdits.FreshName(steps.Doc, block + "-copy");
        (string Name, int Grow)? free = bus is not null && LineEdits.Bus(steps, bus, "bus", "mixer") is { } target ? LineEdits.Free(steps, target) : null;
        steps.Do(d => Edits.CopyBlock(d, block, name));
        if (free is { } input) LineEdits.Plug(steps, name, LineEdits.Output(steps, name, null), bus!, input);
        SongEditResult made = steps.Result();
        return made.Ok ? made with { Summary = free is null ? $"Copied as {name}. It is not connected yet." : $"Copied as {name}, on the bus {bus}." } : made;
    }

    internal static SongEditResult NoBlock(string block) => SongEditResult.Refuse($"There is no block named \"{block}\".");

    private static SongEditResult NoPart(string block, int part) => SongEditResult.Refuse(string.Create(CultureInfo.InvariantCulture, $"{block} has no part {part + 1}."));

    internal static bool Fits(int at, int length) => at >= 1 && length >= 1 && (long)at + length - 1 <= LastBar;

    // the bars a block without a placement says it plays
    internal static int? OwnBars(BlockNode node) =>
        int.TryParse(node.Parameters.FirstOrDefault(p => p.Name == "bars")?.Value, NumberStyles.None, CultureInfo.InvariantCulture, out int bars) && bars > 0 ? bars : null;

    // the clips a block has, or for one without a placement the bars it plays all the same
    internal static List<Part> Playing(BlockNode node, int? bars) => node.Parts.Count > 0 ? [.. node.Parts] : [new Part(1, OwnBars(node) ?? bars ?? LastBar, string.Empty)];

    internal static SongEditResult Taken(BlockNode node, int at, int length)
    {
        if (node.Parts.Count > 0) return SongEditResult.Refuse(string.Create(CultureInfo.InvariantCulture, $"Bars {at} to {at + length - 1} overlap a clip of {node.Name}."));
        string plays = OwnBars(node) is { } own ? string.Create(CultureInfo.InvariantCulture, $"bars 1 to {own}") : "the whole song";
        return SongEditResult.Refuse($"{node.Name} has no placement, so it plays {plays} already. Give it a placement first.");
    }

    internal static bool Overlaps(IEnumerable<Part> parts, int at, int length) => parts.Any(p => at <= p.At + p.Length - 1 && p.At <= at + length - 1);

    internal static List<Part> Sorted(List<Part> parts) => [.. parts.OrderBy(p => p.At)];
}

/// <summary>A clip that goes to another line, and what the Playlist knows of the two lines.</summary>
/// <param name="Block">The block that holds the clip.</param>
/// <param name="Part">Which part of it, 0 for the first.</param>
/// <param name="Source">The instrument that plays the clip: the block itself, or the one its notes go to.</param>
/// <param name="Bus">The bus of the other line, or null when it has none.</param>
/// <param name="To">The block that holds the clips of the other line, or null.</param>
/// <param name="Alone">Whether the instrument is the only source of its line, with nothing between it and the chain.</param>
public sealed record ClipMove(string Block, int Part, string Source, string? Bus, string? To, bool Alone);
