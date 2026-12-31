using System.Globalization;
using System.Text.RegularExpressions;

namespace Ample.Language;

/// <summary>
/// The edits of a clip of the Playlist: a part of a block (<c>at 5 for 2</c>) that is added, or goes to another line, and a block that is copied from a clip.
/// </summary>
public static partial class ClipEdits
{
    /// <summary>The last bar a clip may end at.</summary>
    public const int LastBar = 256;

    /// <summary>Gets the edits of this family by type.</summary>
    internal static IEnumerable<KeyValuePair<string, SongEditRule>> Rules { get; } =
    [
        new("clip.add", (text, op, ctx) => Add(text, ctx, op.Text("block"), op.Whole("at"), op.Whole("length"), op.WholeOrNull("bars"))),
        new("clip.paste", (text, op, ctx) => Paste(
            text, ctx, op.Text("block"), op.Whole("at"), op.Text("copied"), op.Whole("part"), op.FlagOrNull("restart") ?? false, op.FlagOrNull("cut") ?? false)),
        new("clip.place", (text, op, ctx) => Place(text, ctx, op.Text("block"), op.Whole("at"), op.Whole("length"))),
        new("clip.to-line", (text, op, ctx) => ToLine(text, ctx, Move(op), op.WholeOrNull("bars"))),
        new("clip.copy-block", (text, op, ctx) => CopyBlock(text, ctx, op.Text("block"), op.TextOrNull("bus"))),
        new("clip.layout", (text, op, ctx) => ClipRepeats.Layout(text, ctx, op.Text("block"), [.. op.Objects("clips").Select(Wish)])),
        new("clip.arrange", (text, op, ctx) => ClipRepeats.Arrange(
            text, ctx, op.Text("block"), [.. op.Objects("clips").Select(c => new ClipBarsWish(c.Whole("clip"), c.Whole("at"), c.Whole("bars"), c.FlagOrNull("moved") == true))],
            op.Objects("seen") is { Count: > 0 } seen ? [.. seen.Select(c => new Part(c.Whole("at"), c.Whole("bars"), string.Empty))] : null)),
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
        return ClipRepeats.Added(steps, context, block, parts, [new Part(at, length, string.Empty)]);
    }

    /// <summary>
    /// Pastes a clip from the song as it was when the clip was copied or cut, not by a number in a list that the next edit changes.
    /// A copied clip that is still there gives a new clip of its length (<c>clip.add</c>), or is played again (<c>clip.repeat</c>) where asked.
    /// One that is gone, or was cut, sounds as it did: on its own bar the placement goes back, on other bars the notes it played are written there.
    /// The notes are those of the song now, so it is refused when they changed since.
    /// </summary>
    /// <param name="text">The song.</param>
    /// <param name="context">The language data and the parser.</param>
    /// <param name="block">The block.</param>
    /// <param name="at">The first bar of the pasted clip.</param>
    /// <param name="copied">The song at the Copy or the Cut.</param>
    /// <param name="part">Which part of the block in <paramref name="copied"/>, 0 for the first.</param>
    /// <param name="restart">Whether a clip that is still there is repeated with <c>placements restart</c>, as <c>clip.repeat</c> takes it.</param>
    /// <param name="cut">Whether the clip was cut: every paste of it plays its notes, also the second one.</param>
    /// <returns>The result.</returns>
    public static SongEditResult Paste(
        string text, SongEditContext context, string block, int at, string copied, int part, bool restart = false, bool cut = false)
    {
        EditSteps steps = new(text, context), before = new(copied, context);
        if (steps.Doc.Blocks.FirstOrDefault(b => b.Name == block) is not { } node) return NoBlock(block);
        if (before.Doc.Blocks.FirstOrDefault(b => b.Name == block) is not { } then || part < 0 || part >= then.Parts.Count)
        {
            return SongEditResult.Refuse($"The copy has no such clip of {block}.");
        }

        Part clip = then.Parts[part];
        if (node.Parts.Contains(clip))
        {
            // a plain Copy means what it meant: a new clip of that length that goes on in the notes, unless the clips of this block are repeated
            if (!restart && !cut) return Add(text, context, block, at, clip.Length);
            int there = ClipRepeats.Counted(steps, node).Parts.ToList().IndexOf(clip);
            if (there < 0) return SongEditResult.Refuse($"The clips of {block} and of the block that plays it differ; repeat the clip instead.");
            return Named(ClipRepeats.Repeat(text, context, block, at, null, there, false, null, restart), context, block, at, cut ? clip.Name : string.Empty);
        }

        if (!Fits(at, clip.Length)) return SongEditResult.Refuse($"A clip starts at bar 1 or later and ends by bar {LastBar}.");
        if (node.Parts.Count == 0 || Overlaps(node.Parts, at, clip.Length)) return Taken(node, at, clip.Length);

        BlockNode? notes = ClipRepeats.NotesOf(steps, node), were = ClipRepeats.NotesOf(before, then);
        bool same = notes is null || were is null ? notes == were : notes.Name == were.Name && Says(steps.Doc, notes).SequenceEqual(Says(before.Doc, were));

        // on its own bar among the same clips the placement says it all, and the text is what it was
        if (same && at == clip.At && node.Parts.SequenceEqual(then.Parts.Where((_, k) => k != part)))
        {
            steps.Do(d => Edits.SetParts(d, block, Sorted([.. node.Parts, clip])));
            return steps.Result();
        }

        bool again = Restarts(steps.Doc, node);
        if ((notes is null || were is null) && again)
        {
            // a block with its own sound that begins again in every clip
            steps.Do(d => Edits.SetParts(d, block, Sorted([.. node.Parts, clip with { At = at }])));
            return steps.Result();
        }

        if (notes is null || were is null)
        {
            return SongEditResult.Refuse($"The notes of {block} cannot be written on other bars, so a cut clip of it goes back to bar {Text(clip.At)} only.");
        }

        if (PlacedClips.Of(steps.Doc, node) is not null)
        {
            return SongEditResult.Refuse($"{block} has a clip that begins inside a bar now, so a cut clip of it cannot be pasted. Undo brings it back.");
        }

        if (!same)
        {
            if (Back(new EditSteps(text, context), context, block, at, before, part) is { } back) return back;
            return SongEditResult.Refuse($"The notes of {were.Name}, or what they are made of, changed since the clip was cut, so it would play other notes. Undo brings it back.");
        }

        ClipBars now = ClipBars.Of(steps.Doc.Project, 1), was = ClipBars.Of(before.Doc.Project, 1);
        if (Enumerable.Range(0, clip.Length).Any(k => now.Length(at + k) != was.Length(clip.At + k)))
        {
            return SongEditResult.Refuse($"The bars there are not as long as the bars the clip was cut from (another meter), so it would not sound the same.");
        }

        int from = again ? 0 : clip.At - then.Parts.Min(p => p.At);
        return Named(ClipRepeats.Again(text, context, block, at, from, clip.Length, again), context, block, at, clip.Name);
    }

    // the first clip was cut: the notes of those that stayed were written on other bars, and those of the clip are in the copy only. The notes of the copy come back, and all
    // clips are placed in them. Null when the notes are not what the Cut left
    private static SongEditResult? Back(EditSteps steps, SongEditContext context, string block, int at, EditSteps before, int part)
    {
        SongEditResult gone = ClipRepeats.Without(before.Text, context, block, part);
        if (!gone.Ok) return null;
        EditSteps after = new(gone.Text!, context);
        BlockNode then = before.Doc.Blocks.First(b => b.Name == block), left = after.Doc.Blocks.First(b => b.Name == block), node = steps.Doc.Blocks.First(b => b.Name == block);
        if (ClipRepeats.NotesOf(steps, node) is not { } now || ClipRepeats.NotesOf(before, then) is not { } were || ClipRepeats.NotesOf(after, left) is not { } cut) return null;
        if (now.Name != cut.Name || !Says(steps.Doc, now).SequenceEqual(Says(after.Doc, cut))) return null;
        if (cut.Name == were.Name)
        {
            string old = string.Join('\n', before.Doc.Lines.Skip(were.Line).Take(were.CloseLine - were.Line + 1));
            steps.Do(d => EditResult.Of(new TextEdit(now.Line + 1, 1, now.CloseLine + 1, d.Lines[now.CloseLine].Length + 1, old)));
        }
        else
        {
            // the clip that the Cut put between the notes and the instrument goes again
            if (steps.Doc.Blocks.FirstOrDefault(b => b.Name == were.Name) is not { } source || !Says(steps.Doc, source).SequenceEqual(Says(before.Doc, were))) return null;
            foreach (string reader in steps.Doc.Blocks.Where(b => b.Froms.Any(f => f.Block == now.Name)).Select(b => b.Name).ToList()) Reread(steps, reader, now.Name, were.Name);
            steps.Do(d => Edits.RemoveBlock(d, now.Name));
        }

        if (steps.Error is not null) return null;
        Part clip = then.Parts[part];
        int origin = then.Parts.Min(p => p.At), moved = left.Parts.Min(p => p.At) - origin, first = node.Parts.Min(p => p.At);
        List<ClipRepeats.Put> put = [.. node.Parts.Select(p => new ClipRepeats.Put(p, p.At - first + moved, true)), new(clip with { At = at }, clip.At - origin, at == clip.At)];
        SongEditResult made = ClipRepeats.Arranged(steps, context, block, [.. put.OrderBy(p => p.Part.At)], origin, strict: true);
        // a block that was taken out leaves its empty line: the song that is back is the song that was copied
        return made.Text?.TrimEnd() == before.Text.TrimEnd() ? made with { Text = before.Text } : made;
    }

    // a clip leaves a block; the others sound as they did
    private static string? Leave(EditSteps steps, SongEditContext context, string block, int part)
    {
        string? said = null;
        steps.Take((text, _) =>
        {
            SongEditResult made = ClipRepeats.Without(text, context, block, part);
            said = made.Summary;
            return (made.Text, made.Error);
        });
        return said;
    }

    private static string Text(int bar) => bar.ToString(CultureInfo.InvariantCulture);

    // what the notes of a midi-clip are written as; notes that are worked out (a pipeline) also depend on the blocks they name, on what stands outside the blocks (a
    // constant, a helper, a section, the meter) and on the blocks that are named there
    private static List<string> Says(AmpleDocument doc, BlockNode clip)
    {
        List<string> says = [];
        HashSet<string> seen = new(StringComparer.Ordinal) { clip.Name };
        List<string>? outside = null;
        for (Queue<BlockNode> todo = new([clip]); todo.TryDequeue(out BlockNode? now);)
        {
            if (now != clip) says.Add(now.Type + " " + now.Name + " " + string.Join(',', now.Parts) + " " + string.Join(',', now.Froms.Select(f => f.Block + "." + f.Output)));
            says.AddRange(now.Parameters.Select(p => p.Name + " " + p.Value));
            string[] made = [.. now.Parameters.Where(p => p.Name == "notes" && NotePipeline.IsExpression(p.Value)).Select(p => p.Value)];
            string[] read = made.Length > 0 && outside is null ? [.. made, .. outside = Outside(doc)] : made;
            foreach (BlockNode other in doc.Blocks.Where(b => !seen.Contains(b.Name) && (now.Froms.Any(f => f.Block == b.Name) || read.Any(line => Names(line, b.Name)))))
            {
                if (seen.Add(other.Name)) todo.Enqueue(other);
            }
        }

        if (outside is null) return says;
        says.AddRange(outside);
        // a tempo only counts for notes that are moved or cut in seconds; what an imported file does is not seen here
        return doc.ComponentImports.Count + doc.Uses.Count > 0 || says.Any(line => Seconds().IsMatch(line)) ? says : [.. says.Select(line => Tempo().Replace(line, string.Empty))];
    }

    // whether a text has the name as a word of its own
    private static bool Names(string text, string name)
    {
        static bool Part(char c) => char.IsLetterOrDigit(c) || c is '_' or '-';
        for (int at = text.IndexOf(name, StringComparison.Ordinal); at >= 0; at = text.IndexOf(name, at + 1, StringComparison.Ordinal))
        {
            int end = at + name.Length;
            if ((at == 0 || !Part(text[at - 1])) && (end == text.Length || !Part(text[end]))) return true;
        }

        return false;
    }

    [GeneratedRegex(@"[0-9]\s*m?s\b|\btime\s*\(", RegexOptions.CultureInvariant)]
    private static partial Regex Seconds();

    [GeneratedRegex(@"\btempo\s+[0-9.]+(\s+at\s+[0-9]+)?\s*", RegexOptions.CultureInvariant)]
    private static partial Regex Tempo();

    // the lines outside the blocks, without comments, empty lines and the view block (groups, names, order), which no note depends on
    internal static List<string> Outside(AmpleDocument doc)
    {
        List<string> lines = [];
        string[] all = SongLineEnds.Plain(doc.Text).Split('\n');
        for (int i = 0, open = 0; i < all.Length; i++)
        {
            if (doc.Blocks.Any(b => i >= b.Line && i <= b.CloseLine)) continue;   // both count from 0
            string line = NotePipeline.StripComments(all[i]).Trim();
            if (open == 0 && !line.StartsWith("view {", StringComparison.Ordinal))
            {
                if (line.Length > 0) lines.Add(line);
                continue;
            }

            open += line.Count(c => c == '{') - line.Count(c => c == '}');
        }

        return lines;
    }

    // the pasted clip has the name of the clip it was
    private static SongEditResult Named(SongEditResult made, SongEditContext context, string block, int at, string name)
    {
        if (!made.Ok || name.Length == 0) return made;
        EditSteps steps = new(made.Text!, context);
        if (steps.Doc.Blocks.FirstOrDefault(b => b.Name == block) is not { } node || node.Parts.All(p => p.At != at)) return made;
        steps.Do(d => Edits.SetParts(d, block, [.. node.Parts.Select(p => p.At == at ? p with { Name = name } : p)]));
        SongEditResult named = steps.Result(made.Selection);
        return named.Ok ? named with { Summary = made.Summary } : named;
    }

    // whether the notes of a block begin again at every clip (placements restart), on the block or on the midi-clip it reads
    private static bool Restarts(AmpleDocument doc, BlockNode node)
    {
        BlockNode? now = node;
        for (int steps = 0; now is not null && steps < 16; steps++)
        {
            if (now.Parameters.LastOrDefault(p => p.Name == "placements")?.Value.Trim() == "restart") return true;
            string? from = now.Froms.FirstOrDefault(f => !f.Disabled && f.Input == "notes")?.Block;
            now = doc.Blocks.FirstOrDefault(b => b.Name == from);
        }

        return false;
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
        string? said = Leave(steps, context, block, part);
        if (steps.Error is not null) return steps.Result();
        SongEditResult made = ClipRepeats.Added(steps, context, to, playing, [moved]);
        return made with { Summary = made.Ok && string.Join(' ', new[] { said, made.Summary }.OfType<string>()) is { Length: > 0 } both ? both : null };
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

        string? said = Leave(steps, context, clip.Block, clip.Part);
        LineEdits.Plug(steps, copied!, LineEdits.Output(steps, copied!, null), bus, free);
        return steps.Result() with { Summary = steps.Error is null ? said : null };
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
