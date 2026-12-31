using System.Globalization;
using System.Text.RegularExpressions;

namespace Ample.Language;

/// <summary>A clip on whole bars as it should become (<c>clip.arrange</c>).</summary>
/// <param name="Clip">The clip that is there, 0 for the first part of the block.</param>
/// <param name="At">Its first bar.</param>
/// <param name="Length">How many bars.</param>
/// <param name="Moved">Whether it was moved: then it takes its own notes along. Left out, another bar means that its edge was dragged: bars are only hidden or shown.</param>
public sealed record ClipBarsWish(int Clip, int At, int Length, bool Moved = false);

/// <summary>
/// The clips of a block that are moved or taken away (<c>clip.arrange</c>). A line counts its notes from its first clip, so when another bar becomes the first one, the
/// notes are written on the bars where the clips that stay need them: a clip that nobody touched sounds as it did.
/// </summary>
public static partial class ClipRepeats
{
    /// <summary>Gives a block the clips it should have; those that keep their bar keep their sound, and one that moves takes its notes along when the first clip changes.</summary>
    /// <param name="text">The song.</param>
    /// <param name="context">The language data and the parser.</param>
    /// <param name="block">The block that holds the clips.</param>
    /// <param name="wishes">All clips it should have.</param>
    /// <param name="seen">The clips that the numbers belong to, when an edit just before this one can have changed them already; else null.</param>
    /// <returns>The result. The summary says what could not stay as it was, or how the notes are written now; it is empty when there is nothing to say.</returns>
    public static SongEditResult Arrange(string text, SongEditContext context, string block, IReadOnlyList<ClipBarsWish> wishes, IReadOnlyList<Part>? seen = null)
    {
        ArgumentNullException.ThrowIfNull(wishes);
        EditSteps steps = new(text, context);
        if (steps.Doc.Blocks.FirstOrDefault(b => b.Name == block) is not { } node) return ClipEdits.NoBlock(block);
        if (seen is not null && !seen.Select(Bars).SequenceEqual(node.Parts.Select(Bars)))
        {
            wishes = Still(node, wishes, seen);
            if (wishes.Count == 0 || wishes.Select(w => (w.At, w.Length)).Order().SequenceEqual(node.Parts.Select(Bars).Order())) return SongEditResult.Of(text);
        }

        if (wishes.Count == 0) return SongEditResult.Refuse($"{block} would lose its only clip, and play the whole song then. Remove the line instead.");
        if (wishes.Any(w => w.Clip < 0 || w.Clip >= Math.Max(1, node.Parts.Count)) || wishes.DistinctBy(w => w.Clip).Count() != wishes.Count)
        {
            return SongEditResult.Refuse($"{block} has no such clip any more.");
        }

        // only what this edit makes is refused: a clip that was past the last bar stays there. Two clips over each other are allowed, as in the text (L004)
        bool Same(ClipBarsWish w) => w.Clip < node.Parts.Count && node.Parts[w.Clip].At == w.At && node.Parts[w.Clip].Length == w.Length;
        if (wishes.Any(w => !Same(w) && !ClipEdits.Fits(w.At, w.Length))) return SongEditResult.Refuse($"A clip starts at bar 1 or later and ends by bar {ClipEdits.LastBar}.");
        List<Put> put = [];
        int origin = node.Parts.Select(p => p.At).DefaultIfEmpty(1).Min();
        foreach (ClipBarsWish wish in wishes)
        {
            Part was = node.Parts.Count == 0 ? new Part(1, wish.Length, string.Empty) : node.Parts[wish.Clip];
            // a clip that moved plays what it played; an edge only hides or shows bars, so every bar keeps its own notes
            bool moved = wish.Moved && was.At != wish.At;
            Part part = was with { At = wish.At, Length = wish.Length, Auto = was.Auto && was.Length == wish.Length };
            put.Add(new Put(part, (moved ? was.At : wish.At) - origin, !moved, moved ? 0 : Math.Max(0, wish.At - was.At), wish.Clip));
        }

        List<(Part Now, Part? Was)> pairs = [.. wishes.Select((w, i) => (put[i].Part, node.Parts.ElementAtOrDefault(w.Clip)))];
        AmpleDocument before = steps.Doc;
        put = [.. put.OrderBy(p => p.Part.At)];
        return Unheard(Arranged(steps, context, block, put, origin, strict: false), before, context, node, pairs);
    }

    private static (int At, int Length) Bars(Part part) => (part.At, part.Length);

    // the clips of a block whose notes or instrument was changed just before in the same step, which can have changed these too: a clip is found by its bars, and one that is
    // gone already, or is where it should be, is done
    private static List<ClipBarsWish> Still(BlockNode node, IReadOnlyList<ClipBarsWish> wishes, IReadOnlyList<Part> seen)
    {
        List<ClipBarsWish> now = [.. node.Parts.Select((p, i) => new ClipBarsWish(i, p.At, p.Length))];
        if (wishes.Select(w => (w.At, w.Length)).Order().SequenceEqual(node.Parts.Select(Bars).Order())) return now;
        List<ClipBarsWish> free = [.. now];
        for (int i = 0; i < seen.Count; i++)
        {
            if (free.Find(c => (c.At, c.Length) == Bars(seen[i])) is not { } there) continue;
            free.Remove(there);
            now.Remove(there);
            if (wishes.FirstOrDefault(w => w.Clip == i) is { } wish) now.Add(wish with { Clip = there.Clip });
        }

        return now;
    }

    /// <summary>The same for a list of placements as a whole (what <see cref="Edits.SetParts"/> takes), where the first clip was moved or taken away.</summary>
    /// <param name="text">The song.</param>
    /// <param name="context">The language data and the parser.</param>
    /// <param name="block">The block that holds the clips.</param>
    /// <param name="parts">All placements it should have.</param>
    /// <param name="taken">Which of them (from 0) are clips that were moved and take their notes along; null for none.</param>
    /// <returns>The result; null when the first clip stays the first, or when the list is not made of the clips that are there: then the placements are written as they are.</returns>
    public static SongEditResult? Rearrange(string text, SongEditContext context, string block, IReadOnlyList<Part> parts, IReadOnlySet<int>? taken = null)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(parts);
        if (context.Parse(text).Blocks.FirstOrDefault(b => b.Name == block) is not { Parts.Count: > 0 } node || parts.Count == 0) return null;
        if (parts.Min(p => p.At) == node.Parts.Min(p => p.At) && taken is not { Count: > 0 }) return null;
        if (parts.Count > node.Parts.Count)
        {
            // new clips, one of them in front of the first
            List<Part> added = [.. parts];
            foreach (Part old in node.Parts) if (added.FindIndex(p => Bars(p) == Bars(old)) is >= 0 and int k) added.RemoveAt(k);
            return added.Count == parts.Count - node.Parts.Count ? Added(new EditSteps(text, context), context, block, node.Parts, added) : null;
        }

        List<int> free = [.. Enumerable.Range(0, node.Parts.Count)];
        List<ClipBarsWish> wishes = [];
        List<(Part Part, bool Taken)> moved = [];
        for (int i = 0; i < parts.Count; i++)
        {
            Part part = parts[i];
            int there = taken?.Contains(i) == true ? -1 : free.FindIndex(i => node.Parts[i].At == part.At && node.Parts[i].Length == part.Length);
            if (there < 0) { moved.Add((part, taken?.Contains(i) == true)); continue; }
            wishes.Add(new ClipBarsWish(free[there], part.At, part.Length));
            free.RemoveAt(there);
        }

        // one clip that is not where it was is the one that moved; of several it is not known which is which, unless all are there still or their names say it
        bool asked = moved.Any(m => m.Taken);
        if (moved.Count > 1 && moved.Count != free.Count && !asked) return null;
        foreach ((Part part, bool takes) in moved)
        {
            int[] named = [.. free.Where(k => part.Name.Length > 0 && node.Parts[k].Name == part.Name)];
            int[] alike = [.. free.Where(k => node.Parts[k].Name == part.Name && node.Parts[k].Length == part.Length)];
            int clip = named.Length == 1 ? named[0] : alike.Length > 0 ? alike[0] : free[0];
            bool fewer = moved.Count - wishes.Count(w => w.Moved) < free.Count;   // one of the clips is taken away
            if (asked && fewer && named.Length != 1 && alike.Length != 1 && free.Count > 1)
            {
                return SongEditResult.Refuse($"It is not clear which clip of {block} the part at bar {Number(part.At)} was. "
                    + "Give the parts the names of the clips, or take one away and move the others in two steps.");
            }

            // a clip that is as long as it was did not have its edge dragged
            wishes.Add(new ClipBarsWish(clip, part.At, part.Length, takes || (taken is not { Count: > 0 } && node.Parts[clip].Length == part.Length)));
            free.Remove(clip);
        }

        return Arrange(text, context, block, wishes);
    }

    /// <summary>Puts new clips on a block. One in front of the first plays the notes from their first bar, as the text means, and the clips behind it sound as they did.</summary>
    internal static SongEditResult Added(EditSteps steps, SongEditContext context, string block, List<Part> there, List<Part> added)
    {
        int origin = there.Min(p => p.At), first = Math.Min(origin, added.Min(p => p.At));
        List<Put> put = [.. there.Select(p => new Put(p, p.At - origin, true)), .. added.Select(p => new Put(p, p.At - (p.At < origin ? first : origin), false))];
        BlockNode node = steps.Doc.Blocks.First(b => b.Name == block);
        AmpleDocument before = steps.Doc;
        SongEditResult made = Arranged(steps, context, block, [.. put.OrderBy(p => p.Part.At)], origin, strict: false);
        return Unheard(made, before, context, node, [.. there.Select(p => (p, (Part?)p)), .. added.Select(p => (p, (Part?)null))]);
    }

    // says which clips of notes nobody hears any more, because every instrument that plays them ends before them; one that was not heard before the edit is left out
    private static SongEditResult Unheard(SongEditResult made, AmpleDocument before, SongEditContext context, BlockNode node, List<(Part Now, Part? Was)> clips)
    {
        if (!made.Ok || Sounds(before, context.Spec, node)) return made;
        AmpleDocument after = context.Parse(made.Text!);
        if (Last(after, context, node.Name, []) is not { } end) return made;
        (string Name, int Bars, int Bar)? ended = Last(before, context, node.Name, []);
        int first = clips.Min(c => c.Now.At), was = node.Parts.Select(p => p.At).DefaultIfEmpty(1).Min();
        List<string> said = [];
        foreach ((Part now, Part? old) in clips.OrderBy(c => c.Now.At))
        {
            if (now.At - first < end.Bars || (old is not null && ended is { } earlier && old.At - was >= earlier.Bars)) continue;
            said.Add($"{node.Name} at bar {Number(now.At)} is not heard: {end.Name} ends at bar {Number(end.Bar)}.");
        }

        return said.Count == 0 ? made : made with { Summary = string.Join(' ', said.Prepend(made.Summary ?? string.Empty)).Trim() };
    }

    // how many bars of the notes of a block are heard, with the block that ends there and its last bar; null when somebody plays all of them, or when it is not known who does
    private static (string Name, int Bars, int Bar)? Last(AmpleDocument doc, SongEditContext context, string block, HashSet<string> seen)
    {
        if (!seen.Add(block)) return null;
        BlockNode node = doc.Blocks.First(b => b.Name == block);
        BlockNode[] readers = [.. doc.Blocks.Where(b => b.Name != block && Reads(b, block))];
        if (readers.Length == 0 || Others(doc, new Line(node, readers)).Count > 0) return null;
        (string Name, int Bars, int Bar)? longest = null;
        foreach (BlockNode reader in readers)
        {
            (string Name, int Bars, int Bar)? own = null;
            if (reader.Parts.Count > 0)
            {
                int end = reader.Parts.Max(p => p.At + p.Length);
                own = (reader.Name, end - reader.Parts.Min(p => p.At), end - 1);
            }

            if (!Sounds(doc, context.Spec, reader) && Last(doc, context, reader.Name, [.. seen]) is { } next && (own is null || next.Bars < own.Value.Bars)) own = next;
            if (own is null) return null;
            if (longest is null || own.Value.Bars > longest.Value.Bars) longest = own;
        }

        return longest;
    }

    /// <summary>Takes one clip away; the others sound as they did.</summary>
    internal static SongEditResult Without(string text, SongEditContext context, string block, int part)
    {
        AmpleDocument doc = context.Parse(text);
        if (doc.Blocks.FirstOrDefault(b => b.Name == block) is not { } node) return ClipEdits.NoBlock(block);
        if (part < 0 || part >= node.Parts.Count) return SongEditResult.Refuse(string.Create(CultureInfo.InvariantCulture, $"{block} has no part {part + 1}."));
        return Arrange(text, context, block, [.. node.Parts.Select((p, i) => new ClipBarsWish(i, p.At, p.Length)).Where(w => w.Clip != part)]);
    }

    // a clip on its new bars, the bar of the notes (from 0) that it begins with, whether it is where it was, how many bars were cut off at its start, and
    // its number in the block (-1: not known, or new)
    internal sealed record Put(Part Part, int From, bool Stays, int Cut = 0, int Clip = -1);

    // bars of the notes and where they go, from 0
    private sealed record Piece(int From, int Length, int To);

    // was: the bar that the notes counted from; strict: refuse where the notes cannot follow, in place of saying what changes
    internal static SongEditResult Arranged(EditSteps steps, SongEditContext context, string block, List<Put> put, int was, bool strict)
    {
        BlockNode node = steps.Doc.Blocks.First(b => b.Name == block);
        List<Part> parts = [.. put.Select(p => p.Part)];
        int first = parts[0].At;
        Line? line = Line.Of(steps, node, out _);
        BlockNode owner = line?.Clip ?? node;
        // the notes stay as they are: the first clip stays the first, or all of them move alike
        if (put.All(p => p.From == p.Part.At - first))
        {
            steps.Do(d => Edits.SetParts(d, block, parts));
            return steps.Result();
        }

        // the start of the first clip was dragged: its bars are only hidden, or shown again (ClipWindow)
        bool edge = first != was && put.All(p => p.Stays) && node.Parts.ElementAtOrDefault(put[0].Clip) is { } dragged
            && dragged.At != first && dragged.At + dragged.Length == first + put[0].Part.Length;
        // what plays the notes of this block counts from its own first clip: it begins where they begin
        List<BlockNode> behind = [];
        if (node.Type == "midi-clip" || !Sounds(steps, node))
        {
            if (Behind(steps, node, first - was, out List<string> readers) is not { } found || (found.Count == 0 && node.Type == "midi-clip"))
            {
                steps.Do(d => Edits.SetParts(d, block, parts));
                int left = ClipWindow.Hidden(node) + first - was;
                if (edge && readers.Count == 0 && left >= 0 && ClipBars.Of(steps.Doc.Project, 1).Same && !ClipPlaces.Restarts(node)) Hide(steps, block, left);
                string? heard = readers.Count == 0 ? null : string.Join(' ', Curves(steps, [node, .. Named(steps.Doc, readers)], first, was).Append(Other(readers, block)));
                return steps.Result() with { Summary = steps.Error is null ? heard : null };
            }

            behind = found;
            if (node.Type == "midi-clip") line = new Line(node, [.. steps.Doc.Blocks.Where(b => Reads(b, block))]);
        }

        if (ClipPlaces.Restarts(owner)) return Restarted(steps, node, owner, line, put, behind, was);

        Put changed = put.First(p => p.From != p.Part.At - first);
        List<string> said = [.. Curves(steps, [.. line?.Blocks ?? [node], .. behind], first, was)];
        // other notes that this block hears (what chokes a sampler) count from its first clip too, and stay as they are
        foreach (string name in node.Froms.Where(f => !f.Disabled && line?.Blocks.Any(b => b.Name == f.Block) != true).Select(f => f.Block).Distinct(StringComparer.Ordinal))
        {
            if (steps.Doc.Blocks.FirstOrDefault(b => b.Name == name) is not { } other || Sounds(steps, other)) continue;
            said.Add($"The notes of {name} count from the first clip of {block}: {Now(steps.Doc, changed, first, was)}");
        }

        if (line?.Clip is { } clip)
        {
            EditSteps next = new(steps.Text, context);
            List<string> begins = [];
            next.Do(d => Edits.SetParts(d, block, parts));
            Follow(next, node, behind, put, was, begins);
            // a note effect between the notes and the instrument lets the notes through on the bars of its own clips
            bool between = true;
            foreach (BlockNode effect in line.Players.Where(p => p.Name != block && node != clip && p.Parts.Count > 0))
            {
                between &= !steps.Doc.Blocks.Any(b => Reads(b, effect.Name) && line.Players.All(p => p.Name != b.Name));
            }

            if (between && Follow(next, line, clip, put, was, node, edge, out bool hides, out string? how) && next.Error is null)
            {
                said.AddRange(begins);
                if (!hides) said.AddRange(Covered(steps, context, clip, put, was));
                if (how is not null) said.Add(how);
                return next.Result() with { Summary = said.Count == 0 ? null : string.Join(' ', said) };
            }

            if (strict) return SongEditResult.Refuse($"The notes of {clip.Name} cannot be written on those bars (another meter, or they cannot be worked out).");
            if (node == clip)
            {
                steps.Do(d => Edits.SetParts(d, block, parts));
                return steps.Result() with { Summary = steps.Error is null ? string.Join(' ', said.Append(Other([.. line.Players.Select(p => p.Name)], block))) : null };
            }

            // a clip that goes to bars of another meter plays the notes of those bars, as it does today; those that nobody touched keep theirs
            if (put.FirstOrDefault(p => !p.Stays && p.From != p.Part.At - was && p.Part.At >= was) is { } goes)
            {
                List<Put> there = [.. put.Select(p => p.Stays || p.Part.At < was ? p : p with { From = p.Part.At - was })];
                SongEditResult kept = Arranged(new EditSteps(steps.Text, context), context, block, there, was, strict);
                string other = $"Bar {Number(goes.Part.At)} has another meter than the bars this clip of {block} came from, so it now plays the notes that {clip.Name} has there.";
                return kept.Ok ? kept with { Summary = kept.Summary is null ? other : kept.Summary + " " + other } : kept;
            }

            said.Add($"The notes of {clip.Name} count from the first clip of {block}: {Now(steps.Doc, changed, first, was)}");
        }
        else if (!put.All(p => Begins(steps.Doc, node, new Copy(p.From, p.Part.Length, p.Part.At - first, p.Part.Length, 0, 0, false))))
        {
            said.Add($"{block} counts from its first clip: {Now(steps.Doc, changed, first, was)}");
        }

        Follow(steps, node, behind, put, was, said);

        steps.Do(d => Edits.SetParts(d, block, parts));
        SongEditResult made = steps.Result();
        return made.Ok ? made with { Summary = said.Count == 0 ? null : string.Join(' ', said) } : made;
    }

    private static bool SameBars(BlockNode a, BlockNode b) => a.Parts.Select(p => (p.At, p.Length)).SequenceEqual(b.Parts.Select(p => (p.At, p.Length)));

    private static bool Reads(BlockNode reader, string block) => reader.Froms.Any(f => !f.Disabled && f.Block == block);

    private static bool Sounds(EditSteps steps, BlockNode node) => Sounds(steps.Doc, steps.Spec, node);

    private static bool Sounds(AmpleDocument doc, SpecData spec, BlockNode node) => BlockTemplates.Of(doc, node, spec)?.Outputs.Any(p => p.Type == "audio") != false;

    private static IEnumerable<BlockNode> Named(AmpleDocument doc, IEnumerable<string> names) => doc.Blocks.Where(b => names.Contains(b.Name));

    // the clips of a block that has the same ones: each keeps the name it has there
    private static List<Part> Along(BlockNode block, List<Put> put, int was) =>
        [.. put.Select(p => p.Part with { Name = (block.Parts.ElementAtOrDefault(p.Clip)
            ?? block.Parts.FirstOrDefault(x => p.From + was >= x.At && p.From + was < x.At + x.Length))?.Name ?? string.Empty })];

    // everything that plays the notes of a block, through the note effects up to the instruments, when all of it can begin where the notes begin; else null, with who it is
    private static List<BlockNode>? Behind(EditSteps steps, BlockNode node, int by, out List<string> readers)
    {
        List<BlockNode> behind = [];
        HashSet<string> seen = new(StringComparer.Ordinal) { node.Name };
        bool can = true;
        readers = [];
        for (Queue<BlockNode> todo = new([node]); todo.TryDequeue(out BlockNode? now);)
        {
            BlockNode[] next = [.. steps.Doc.Blocks.Where(b => b.Name != now.Name && Reads(b, now.Name))];
            // a pipeline, a helper or a component that names the notes has no first clip that can go along
            List<string> named = Others(steps.Doc, new Line(now, next));
            can &= named.Count == 0;
            readers.AddRange(named);
            foreach (BlockNode block in next.Where(b => seen.Add(b.Name)))
            {
                bool plays = Sounds(steps, block);
                // a note effect without clips lets everything through; one that hears other notes as well would move those
                bool alone = block.Froms.Where(f => !f.Disabled && f.Block != now.Name).All(f => steps.Doc.Blocks.FirstOrDefault(b => b.Name == f.Block) is not { } other || Sounds(steps, other));
                bool along = block.Parts.Count > 0 && SameBars(block, node);
                // while the notes begin on the same bar, only a block with the same clips has to change
                can &= by == 0 ? alone || !along : alone && (block.Parts.Count == 0 ? !plays : along || From(block.Parts, by) is not null);
                if (plays) readers.Add(block.Name);
                else todo.Enqueue(block);
                behind.Add(block);
            }
        }

        return can ? behind : null;
    }

    // the blocks behind the notes begin where the notes begin
    private static void Follow(EditSteps steps, BlockNode node, List<BlockNode> behind, List<Put> put, int was, List<string> said)
    {
        int by = put[0].Part.At - was;
        foreach (BlockNode block in behind.Where(b => b.Parts.Count > 0))
        {
            if (SameBars(block, node))
            {
                steps.Do(d => Edits.SetParts(d, block.Name, Along(block, put, was)));
                continue;
            }

            if (by == 0) continue;

            steps.Do(d => Edits.SetParts(d, block.Name, From(block.Parts, by)!));
            said.Add($"{block.Name} now begins at bar {Number(block.Parts.Min(p => p.At) + by)}, with the first clip of {node.Name}.");
        }
    }

    // notes that begin again in every clip: the clips of the notes go along with those of the line, and the others begin where they did
    private static SongEditResult Restarted(EditSteps steps, BlockNode node, BlockNode owner, Line? line, List<Put> put, List<BlockNode> behind, int was)
    {
        int first = put[0].Part.At;
        List<string> said = [.. Curves(steps, [.. line?.Blocks ?? [node], .. behind], first, was)];
        List<string> others = line?.Clip is null || owner == node ? [] : Others(steps.Doc, line);
        steps.Do(d => Edits.SetParts(d, node.Name, [.. put.Select(p => p.Part)]));
        Follow(steps, node, behind, put, was, said);
        // the bar of the pattern that a bar of the line plays
        static int? Plays(List<Part> parts, int bar) =>
            parts.FirstOrDefault(p => bar >= p.At - parts.Min(x => x.At) && bar < p.At + p.Length - parts.Min(x => x.At)) is { } part ? bar + parts.Min(x => x.At) - part.At : null;
        bool Kept() => steps.Doc.Blocks.First(b => b.Name == owner.Name).Parts is var now
            && put.All(p => Enumerable.Range(0, p.Part.Length).All(k => Plays(owner.Parts, p.From + k) == Plays(now, p.Part.At - first + k)));
        if (owner != node && owner.Parts.Count > 0 && steps.Error is null && !Kept())
        {
            int start = Start(owner, 1), next = start + first - was >= 1 ? start + first - was : start;
            List<Part> mapped = Mapped(owner, Pieces(put, put.Max(p => p.From + p.Part.Length)), next, out int empty);
            if (others.Count == 0 && mapped.Count > 0 && empty == 0) steps.Do(d => Edits.SetParts(d, owner.Name, mapped));
            if (!Kept()) said.Add(Other([node.Name], owner.Name));
        }

        return steps.Result() with { Summary = steps.Error is null && said.Count > 0 ? string.Join(' ', said) : null };
    }

    // the clips that a block has of its own (the gaps in the notes, the bars a note effect lets through), on the bars where the pieces went. The first one begins with the line,
    // because everything counts from there; empty: the bars before it that had no clip
    private static List<Part> Mapped(BlockNode block, List<Piece> pieces, int start, out int empty)
    {
        int old = block.Parts.Min(p => p.At);
        List<(Part From, int At, int Length)> made = [];
        foreach (Piece piece in pieces)
        {
            foreach (Part part in block.Parts.OrderBy(p => p.At))
            {
                int from = Math.Max(part.At - old, piece.From), to = Math.Min(part.At - old + part.Length, piece.From + piece.Length), at = from - piece.From + piece.To;
                if (from >= to) continue;
                if (made.Count > 0 && made[^1] is var last && last.From == part && last.At + last.Length == at) made[^1] = last with { Length = last.Length + to - from };
                else made.Add((part, at, to - from));
            }
        }

        empty = made.Count == 0 ? 0 : made[0].At;
        if (empty > 0) made[0] = (made[0].From, 0, made[0].Length + empty);
        HashSet<Part> named = [];   // a clip that is in two pieces now has its name on the first
        return [.. made.Select(m => new Part(m.At + start, m.Length, named.Add(m.From) ? m.From.Name : string.Empty))];
    }

    // the bars of a clip that moved which lie under another clip now, where they had notes: nobody plays those any more
    private static IEnumerable<string> Covered(EditSteps steps, SongEditContext context, BlockNode clip, List<Put> put, int was)
    {
        int first = put[0].Part.At;
        if (put.All(p => p.Stays && p.Cut == 0)) yield break;
        HashSet<int>? noted = null;
        bool read = false;
        // the notes count from the first clip, so what is cut off before it has no place in them any more
        foreach (Put one in put.Where(p => p.Cut > 0 && p.Part.At == first))
        {
            (noted, read) = (Noted(steps, context, clip), true);
            int from = Math.Max(was, first - one.Cut);
            if (noted is not null && !Enumerable.Range(from - was, first - from).Any(noted.Contains)) continue;
            string name = one.Part.Name.Length > 0 ? one.Part.Name : $"the clip that was at bar {Number(first - one.Cut)}";
            yield return first - from == 1 ? $"Bar {Number(from)} of {name} is gone." : $"Bars {Number(from)} to {Number(first - 1)} of {name} are gone.";
        }

        // the bars that were hidden before a clip that is not the first any more
        if (ClipWindow.Hidden(clip) > 0 && put[0].From != 0 && put.FirstOrDefault(p => p.From == 0 && !p.Stays) is { } behind)
        {
            if (!read) (noted, read) = (Noted(steps, context, clip), true);
            if (noted?.Any(b => b < 0) != false)
            {
                yield return $"The bars that {(behind.Part.Name.Length > 0 ? behind.Part.Name : $"the clip that was at bar {Number(was)}")} hid at its start are gone.";
            }
        }

        Dictionary<int, Put> owners = [];
        foreach (Put one in put.OrderByDescending(p => p.Stays))
        {
            List<(int From, int To, Put Over)> under = [];
            for (int k = 0; k < one.Part.Length; k++)
            {
                int bar = one.Part.At + k;
                if (owners.TryAdd(bar, one) || one.Stays) continue;
                if (!read) (noted, read) = (Noted(steps, context, clip), true);
                if (under.Count > 0 && under[^1].Over == owners[bar] && under[^1].To == bar - 1) under[^1] = under[^1] with { To = bar };
                else under.Add((bar, bar, owners[bar]));
            }

            foreach ((int from, int to, Put over) in under)
            {
                // where the notes cannot be read it is said to be sure
                if (noted is not null && !Enumerable.Range(from, to - from + 1).Any(b => noted.Contains(one.From + b - one.Part.At))) continue;
                string bars = from == to ? $"Bar {Number(from)}" : $"Bars {Number(from)} to {Number(to)}", name = one.Part.Name, on = over.Part.Name;
                yield return $"{bars} of {(name.Length > 0 ? name : $"the clip that was at bar {Number(one.From + was)}")} {(from == to ? "lies" : "lie")} under "
                    + $"{(on.Length > 0 ? on : $"the clip at bar {Number(over.Part.At)}")} and {(from == to ? "is" : "are")} gone.";
            }
        }
    }

    // the bars (from 0) in which a note of a midi-clip begins; null when they cannot be read
    private static HashSet<int>? Noted(EditSteps steps, SongEditContext context, BlockNode clip)
    {
        string? Value(BlockNode node, string name) => node.Parameters.LastOrDefault(p => p.Name == name)?.Value;
        if (Value(clip, "loop") is { Length: > 0 } loop && loop.Trim() != "off") return null;
        BlockNode listed = clip;
        // counted from the first bar that is seen: what the clip hides lies before it
        int hidden = ClipWindow.Hidden(clip);
        if (Value(clip, "notes") is not { } written || NotePipeline.IsExpression(written))
        {
            EditSteps list = new(steps.Text, context);
            if (!Hide(list, clip.Name, 0) || !List(list, clip.Name)) return null;
            listed = list.Doc.Blocks.First(b => b.Name == clip.Name);
        }

        int ticks = int.TryParse(Value(listed, "ppq"), NumberStyles.None, CultureInfo.InvariantCulture, out int own) ? own : StructuredMidiNotes.MicrobeatsPerBeat;
        string text = string.Join(' ', Bare(Value(listed, "notes") ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        ClipBars meter = ClipBars.Of(steps.Doc.Project, Start(clip, 1));
        return StructuredMidiNotes.TryParse(text, ticks, out IReadOnlyList<StructuredMidiNote> read, meter) ? [.. read.Select(n => n.Bar - 1 - hidden)] : null;
    }

    private static string Other(List<string> readers, string clip) =>
        $"{string.Join(" and ", readers)} {(readers.Count == 1 ? "plays" : "play")} {clip} from {(readers.Count == 1 ? "its" : "their")} own first clip, so other notes can sound now.";

    // the clips of an instrument with another first bar, the others where they are; null when they cannot begin there
    private static List<Part>? From(List<Part> parts, int by)
    {
        if (parts.Count == 0) return null;
        int start = parts.Min(p => p.At) + by;
        if (start < 1) return null;
        List<Part> cut = [];
        foreach (Part part in parts.OrderBy(p => p.At))
        {
            int at = by < 0 && cut.Count == 0 ? start : Math.Max(part.At, start), length = part.At + part.Length - at;
            if (length > 0) cut.Add(at == part.At ? part : part with { At = at, Length = length, Auto = false });
        }

        return cut.Count > 0 && cut[0].At == start ? cut : null;
    }

    // what a clip plays after the first clip changed and nothing could be done about it
    private static string Now(AmpleDocument doc, Put clip, int first, int was)
    {
        // counted in beats: the bars on the way can have another meter
        (int bar, long into) = ClipBars.Of(doc.Project, was).Place(ClipBars.Of(doc.Project, first).Start(clip.Part.At - first + 1));
        string from = into == 0 ? $"bar {Number(was + bar - 1)} played" : $"began inside bar {Number(was + bar - 1)}";
        return $"bar {Number(clip.Part.At)} now plays what {from}.";
    }

    // the curves that count from the first clip of the line: in the notes, in the blocks that play them and in the effects behind those
    private static IEnumerable<string> Curves(EditSteps steps, IEnumerable<BlockNode> line, int first, int was)
    {
        if (first == was) yield break;
        List<BlockNode> blocks = [.. line.DistinctBy(b => b.Name)];
        HashSet<string> seen = [.. blocks.Select(b => b.Name)];
        for (int i = 0; i < blocks.Count; i++)
        {
            if (!Sounds(steps, blocks[i])) continue;
            // an effect without clips counts from the clips of the sound in it
            foreach (BlockNode effect in steps.Doc.Blocks.Where(b => b.Parts.Count == 0 && Reads(b, blocks[i].Name)))
            {
                if (EffectBlocks.IsEffect(BlockTemplates.Of(steps.Doc, effect, steps.Spec)) && seen.Add(effect.Name)) blocks.Add(effect);
            }
        }

        foreach (BlockNode block in blocks)
        {
            string[] names =
            [
                .. block.Parameters.Where(p => Curved(p) || (block.Type == "midi-clip" && ClipCurves.Contains(p.Name))).Select(p => p.Name)
                    .Concat(block.Sections.SelectMany(InSection)).Distinct(StringComparer.Ordinal),
            ];
            if (names.Length > 0) yield return $"The curve of {block.Name} ({string.Join(", ", names)}) counts from the first clip: it now begins at bar {Number(first)}.";
        }

        static IEnumerable<string> InSection(SectionNode section) =>
            section.Parameters.Where(Curved).Select(p => section.Path + "." + p.Name).Concat(section.Sections.SelectMany(InSection));
    }

    // writes the notes on the bars where the clips need them; false when that cannot be done. The steps have the new placement already
    private static bool Follow(EditSteps steps, Line line, BlockNode clip, List<Put> put, int was, BlockNode node, bool edge, out bool hides, out string? how)
    {
        how = null;
        hides = false;
        if (line.Players.Count == 0) return false;
        bool self = node == clip;
        int first = put[0].Part.At, start = Start(clip, 1);
        int total = Math.Max(clip.Parts.Count > 0 ? clip.Parts.Max(p => p.At + p.Length) - start : ClipEdits.OwnBars(clip) ?? clip.AutoBars ?? 8, put.Max(p => p.From + p.Part.Length));
        bool meters = !ClipBars.Of(steps.Doc.Project, 1).Same;
        List<string> others = Others(steps.Doc, line);
        // the bars that the clip hides at its start (ClipWindow), those it would hide now, and those that this line can bring back
        int hidden = ClipWindow.Hidden(clip), left = hidden + first - was;
        if (hidden > 0 && meters) return false;
        if (edge && !meters && left < 0 && hidden > 0 && others.Count > 0 && !self)
        {
            // the hidden bars come back and new ones in front of them: the notes move, so somebody else who plays them keeps the clip as it was
            string own = Copied(steps, line, clip.Name, out how);
            if (steps.Error is not null) return false;
            clip = steps.Doc.Blocks.First(b => b.Name == own);
            others = [];
        }

        hides = edge && !meters && left >= 0 && PlacedClips.Of(steps.Doc, line.Players[^1]) is null;
        List<Piece> pieces = Pieces(put, total, hides || others.Count == 0 ? hidden : 0);
        if (pieces.Count == 0) return false;
        int shown = Math.Max(0, -pieces[0].From);
        // the notes count their bars from where they are placed, or from bar 1: with another meter on the way they are placed where the instrument begins
        int next = clip.Parts.Count > 0 && start + first - was >= 1 ? start + first - was : clip.Parts.Count > 0 ? start : meters ? first : 1;
        // the notes and the note effects before the line keep the gaps that they have of their own; bars without a clip at the very start get no notes in place of that
        List<Part> kept = [];
        if (!self)
        {
            if (clip.Parts.Count > 0) kept = Mapped(clip, pieces, next, out _);
            int silent = clip.Parts.Count > 0 && AmpleVersions.Of(steps.Doc) >= 4 ? Gap(clip) : 0;
            foreach (BlockNode effect in line.Players.Where(p => p.Name != node.Name && p.Parts.Count > 0))
            {
                int own = effect.Parts.Min(p => p.At), at = own + first - was;
                List<Part> through = SameBars(effect, node) ? Along(effect, put, was) : Mapped(effect, pieces, at >= 1 ? at : own, out _);
                if (through.Count == 0) return false;
                silent = Math.Max(silent, SameBars(effect, node) ? 0 : Gap(effect));
                steps.Do(d => Edits.SetParts(d, effect.Name, through));
            }

            if (clip.Parts.Count > 0 && kept.Count == 0) return false;
            hides &= silent == 0;
            if (!hides && others.Count > 0) pieces = [.. pieces.Where(p => p.From >= 0)];
            pieces = [.. pieces.Select(p => silent <= p.To ? p : new Piece(p.From + silent - p.To, p.Length - silent + p.To, silent)).Where(p => p.Length > 0)];
            if (pieces.Count == 0) return false;
            int Gap(BlockNode block) { Mapped(block, pieces, 1, out int bars); return bars <= shown ? 0 : bars; }
        }

        string name = clip.Name;
        bool ticks = clip.Parameters.LastOrDefault(p => p.Name == "ppq") is { } ppq && ppq.Value.Trim() != "1000000";
        if (hides) return Window(steps, line, clip, pieces, kept, next, self, others, ticks, hidden, left, out how);

        // else the notes themselves go to other bars, with those that are hidden: these stay in front when the first clip is still the first
        int front = 0;
        if (hidden > 0 && others.Count == 0)
        {
            front = put[0].From == 0 ? hidden : 0;
            pieces = [.. pieces.Select(p => new Piece(p.From + hidden, p.Length, p.To + front))];
            if (front > 0) pieces = pieces[0] is { To: var to, From: var at } && to == hidden && at == hidden
                ? [new Piece(0, hidden + pieces[0].Length, 0), .. pieces.Skip(1)] : [new Piece(0, hidden, 0), .. pieces];
            total += hidden;
            Hide(steps, name, 0);
            if (!self) Longer(steps, name, hidden);
            clip = steps.Doc.Blocks.First(b => b.Name == name);
        }

        ClipBars read = ClipBars.Of(steps.Doc.Project, start), written = ClipBars.Of(steps.Doc.Project, next);
        if (pieces.Any(p => Enumerable.Range(1, p.Length).Any(k => read.Length(p.From + k) != written.Length(p.To + k)))) return false;
        // the line counts beats from its first clip: the bars of the notes and the bars of the song have to be as long, before and now
        ClipBars before = ClipBars.Of(steps.Doc.Project, was), after = ClipBars.Of(steps.Doc.Project, first);
        if (Enumerable.Range(1, pieces.Max(p => p.From + p.Length)).Any(k => read.Length(k) != before.Length(k))) return false;
        if (Enumerable.Range(1, pieces.Max(p => p.To + p.Length)).Any(k => written.Length(k) != after.Length(k))) return false;
        bool even = Enumerable.Range(1, total).All(k => read.Length(k) == written.Length(k));
        if (others.Count == 0 && Text(steps, clip, pieces, read)) return Fit(steps, name, pieces, kept, next, self, front);

        string? notes = clip.Parameters.LastOrDefault(p => p.Name == "notes")?.Value;
        if (even && others.Count == 0 && !self && notes is not null && Read(notes, pieces) is { } again)
        {
            // a clip that this edit made before: it reads the other bars of the same notes
            return steps.Do(d => Edits.SetParameter(d, name, "notes", again)) && Fit(steps, name, pieces, kept, next, self, front);
        }

        if (even && others.Count == 0 && pieces is [{ To: 0 }] && notes is not null && NotePipeline.IsExpression(notes) && !notes.Contains('\n', StringComparison.Ordinal))
        {
            string window = $"{notes.TrimEnd()} |> bars({Number(pieces[0].From + 1)}..={Number(pieces[0].From + pieces[0].Length)})";
            return steps.Do(d => Edits.SetParameter(d, name, "notes", window)) && Fit(steps, name, pieces, kept, next, self, front);
        }

        if (even && !ticks && !self)
        {
            string reads = Reader(steps, line, clip, Bars(Edits.Quote(name) + ".notes", pieces), kept, next, pieces.Max(p => p.To + p.Length) - front, front);
            how = how is null ? reads : how + " " + reads;
            return steps.Error is null;
        }

        // the notes themselves have to be written: in a clip of their own when somebody else plays this one
        if (others.Count > 0)
        {
            name = Copied(steps, line, name, out how);
            if (hidden > 0)
            {
                pieces = [.. pieces.Select(p => p with { From = p.From + hidden })];
                Hide(steps, name, 0);
                Longer(steps, name, hidden);
            }
        }

        if (steps.Error is not null) return false;
        if (!Text(steps, steps.Doc.Blocks.First(b => b.Name == name), pieces, read))
        {
            // written out over all bars it had, also those that no clip plays now
            if (self) steps.Do(d => Edits.SetParts(d, name, [new Part(start, total, string.Empty)]));
            bool listed = List(steps, name);
            if (self) steps.Do(d => Edits.SetParts(d, name, [.. put.Select(p => p.Part)]));
            if (!listed || !Text(steps, steps.Doc.Blocks.First(b => b.Name == name), pieces, read)) return false;
            string list = $"The notes of {name} are written out as a list, because {(even ? "its clips have other bars now" : "the meter of the song changes")}.";
            how = how is null ? list : how + " " + list;
        }

        return Fit(steps, name, pieces, kept, next, self, front);
    }

    // the clip begins later in its notes, or earlier again: the word says it and the notes stay as they are. Somebody else who plays them keeps what they had
    private static bool Window(EditSteps steps, Line line, BlockNode clip, List<Piece> pieces, List<Part> kept, int next, bool self, List<string> others, bool ticks, int hidden, int left,
        out string? how)
    {
        how = null;
        string name = clip.Name;
        if (others.Count > 0 && !ticks && !self && left >= hidden)
        {
            // the bars are named: notes that are another clip's and nothing more cannot be edited as a formula later on
            int bars = pieces.Max(p => p.To + p.Length);
            how = Reader(steps, line, clip, Bars(Edits.Quote(name) + ".notes", [new Piece(0, bars + left - hidden, 0)]), kept, next, bars, left - hidden);
            return steps.Error is null;
        }

        if (others.Count > 0) name = Copied(steps, line, name, out how);
        return Hide(steps, name, left) && Fit(steps, name, pieces, kept, next, self, 0);
    }

    // the first bars of the notes of a clip are hidden; 0: all of them are seen, and nothing is written about it
    private static bool Hide(EditSteps steps, string name, int bars)
    {
        if (steps.Error is not null) return false;
        if (bars > 0) return steps.Do(d => Edits.SetParameter(d, name, ClipWindow.Parameter, ClipWindow.Text(bars)));
        while (steps.Error is null && steps.Doc.Blocks.First(b => b.Name == name).Parameters.LastOrDefault(p => p.Name == ClipWindow.Parameter) is { } word)
        {
            // a line of its own goes as a whole, so that the text is the one from before the word
            bool alone = steps.Doc.Lines[word.Line].Trim() == $"{ClipWindow.Parameter} {word.Value}";
            steps.Do(d => alone ? EditResult.Of(new TextEdit(word.Line + 1, 1, word.Line + 2, 1, string.Empty)) : Edits.RemoveParameter(d, name, ClipWindow.Parameter));
        }

        return steps.Error is null;
    }

    // the notes are as long as before with the bars in front of them that were hidden
    private static void Longer(EditSteps steps, string name, int bars)
    {
        if (steps.Error is not null) return;
        BlockNode clip = steps.Doc.Blocks.First(b => b.Name == name);
        if (clip.Parts.Count > 0) steps.Do(d => Edits.SetParts(d, name, [.. clip.Parts.Select(p => p == clip.Parts[^1] ? p with { Length = p.Length + bars, Auto = false } : p)]));
        else if (ClipEdits.OwnBars(clip) is { } own) steps.Do(d => Edits.SetParameter(d, name, "bars", Number(own + bars)));
    }

    // a clip of the line's own that reads the notes of another one
    private static string Reader(EditSteps steps, Line line, BlockNode clip, string notes, List<Part> kept, int next, int bars, int hidden)
    {
        string name = clip.Name, reader = LineEdits.FreshName(steps.Doc, name + "-clips");
        string placed = kept.Count > 0 ? " at " + string.Join(", ", kept.Select(p => $"{Number(p.At)} for {Number(p.Length)}"))
            : next != 1 ? $" at {Number(next)} for {Number(bars)}" : string.Empty;
        List<string> made = [$"midi-clip {Edits.Quote(reader)}{placed} {{"];
        if (hidden > 0) made.Add($"  {ClipWindow.Parameter} {ClipWindow.Text(hidden)}");
        made.Add("  notes " + notes);
        made.AddRange(clip.Parameters.Where(p => !NoteSettings.Contains(p.Name) && p.Line == p.EndLine).Select(p => $"  {p.Name} {p.Value}"));
        if (placed.Length == 0) made.Add($"  bars {Number(bars)}");
        made.Add("}");
        steps.Do(d => Edits.InsertBlocks(d, string.Join('\n', made)));
        ClipEdits.Reread(steps, line.Players[0].Name, name, reader);
        return $"{line.Players[0].Name} now plays {name} through {reader}, which has the notes on the bars of the clips.";
    }

    // a copy of the notes for this line alone; gives its name
    private static string Copied(EditSteps steps, Line line, string name, out string? how)
    {
        string own = LineEdits.FreshName(steps.Doc, name + "-own");
        steps.Do(d => Edits.CopyBlock(d, name, own));
        ClipEdits.Reread(steps, line.Players[0].Name, name, own);
        how = $"{line.Players[0].Name} now plays {own}, a copy of {name}: a change in {name} does not change it.";
        return own;
    }

    // some bars of notes, each on its own place
    private static string Bars(string source, List<Piece> pieces)
    {
        string One(Piece p) => $"{source} |> bars({Number(p.From + 1)}..={Number(p.From + p.Length)})" + (p.To > 0 ? $" |> shift({Length(p.To)})" : string.Empty);
        return string.Concat(pieces.Select((p, i) => i == 0 ? One(p) : $" |> merge({One(p)})"));
    }

    // other bars of a clip that Bars wrote, counted in the notes that it reads; null when it is something else, or when no bar is left
    private static string? Read(string notes, List<Piece> pieces)
    {
        MatchCollection found = Window().Matches(notes);
        if (found.Count == 0) return null;
        string source = found[0].Groups[1].Value;
        List<Piece> old = [];
        foreach (Match m in found)
        {
            if (Whole(m.Groups[2]) is not { } from || Whole(m.Groups[3]) is not { } last) return null;
            int to = Whole(m.Groups[4]) ?? 0;
            old.Add(new Piece(from - 1, last - from + 1, to));
        }

        static int? Whole(Group g) => int.TryParse(g.Value, NumberStyles.None, CultureInfo.InvariantCulture, out int n) ? n : null;
        if (Bars(source, old) != notes.Trim()) return null;
        List<Piece> made = [];
        foreach (Piece piece in pieces)
        {
            foreach (Piece part in old.OrderBy(p => p.To))
            {
                int from = Math.Max(piece.From, part.To), to = Math.Min(piece.From + piece.Length, part.To + part.Length);
                if (from < to) made.Add(new Piece(from - part.To + part.From, to - from, from - piece.From + piece.To));
            }
        }

        return made.Count == 0 ? null : Bars(source, made);
    }

    [GeneratedRegex(@"((?:[\w-]+|""[^""]+"")\.notes) \|> bars\((\d+)\.\.=(\d+)\)(?: \|> shift\((\d+)bars?\))?", RegexOptions.CultureInvariant)]
    private static partial Regex Window();

    // a clip that stays keeps the notes behind it as well, up to the next clip: what sounded there sounds there still
    private static List<Piece> Pieces(List<Put> put, int total, int hidden = 0)
    {
        // every bar has one owner: the clips that stay, then those that moved (each gets the bars that are free), then the notes in the gaps, which nobody hears now
        SortedDictionary<int, int> from = [];
        int first = put[0].Part.At;
        foreach (Put clip in put.OrderByDescending(p => p.Stays)) for (int k = 0; k < clip.Part.Length; k++) from.TryAdd(clip.Part.At - first + k, clip.From + k);
        for (int i = 0; i < put.Count; i++)
        {
            if (!put[i].Stays) continue;
            int length = i + 1 < put.Count ? put[i + 1].Part.At - put[i].Part.At : total - put[i].From;
            for (int k = put[i].Part.Length; k < length; k++)
            {
                // a clip that moved took its notes along: nothing is left where it was
                int bar = put[i].From + k;
                if (!put.Any(p => !p.Stays && bar >= p.From && bar < p.From + p.Part.Length)) from.TryAdd(put[i].Part.At - first + k, bar);
            }
        }

        List<Piece> made = [];
        foreach ((int to, int bar) in from)
        {
            if (bar < -hidden) continue;   // a first clip that is drawn out to the left: there are no notes before the first bar
            if (made.Count > 0 && made[^1] is var last && last.To + last.Length == to && last.From + last.Length == bar) made[^1] = last with { Length = last.Length + 1 };
            else made.Add(new Piece(bar, 1, to));
        }

        return made;
    }

    // the placement or the length of the notes, for the bars they have now
    private static bool Fit(EditSteps steps, string name, List<Piece> pieces, List<Part> kept, int start, bool self, int hidden)
    {
        if (hidden > 0 && !Hide(steps, name, hidden)) return false;
        if (self) return steps.Error is null;   // its clips are the ones that were asked for
        int bars = pieces.Max(p => p.To + p.Length) - hidden;
        if (kept.Count > 0 || start != 1) return steps.Do(d => Edits.SetParts(d, name, kept.Count > 0 ? kept : [new Part(start, bars, string.Empty)]));
        return ClipEdits.OwnBars(steps.Doc.Blocks.First(b => b.Name == name)) is null || steps.Do(d => Edits.SetParameter(d, name, "bars", Number(bars)));
    }

    // the notes of a clip as they are written, on other bars; false when the text cannot say it
    private static bool Text(EditSteps steps, BlockNode clip, List<Piece> pieces, ClipBars read)
    {
        string? Value(string name) => clip.Parameters.LastOrDefault(p => p.Name == name)?.Value;
        if ((clip.Parts.Count > 1 && ClipPlaces.Restarts(clip)) || ClipWindow.Hidden(clip) > 0 || (Value("loop") is { Length: > 0 } loop && loop.Trim() != "off")) return false;
        if (clip.Parameters.LastOrDefault(p => p.Name == "notes") is { } notes)
        {
            return !NotePipeline.IsExpression(notes.Value) && Listed(notes.Source, pieces, read, Value("ppq")) is { } list && steps.Do(d => Edits.SetParameter(d, clip.Name, "notes", list));
        }

        if (pieces.Count > 1) return false;
        if (pieces[0].To > 0) return false;
        int gone = pieces[0].From;
        if (Value("melody") is { } melody && Bare(melody).Length > 0)
        {
            return read.Same && Rest(Bare(melody), gone * read.FirstBeats, ClipShorthand.IsLegacyLengths(Value("melody-lengths"))) is { } sung
                && steps.Do(d => Edits.SetParameter(d, clip.Name, "melody", "\"" + sung + "\""));
        }

        // a chord for every bar, round and round
        List<string> chords = ClipShorthand.ChordList(Value("chords"));
        if (chords.Count == 0 || Value("loop") is { Length: > 0 }) return false;
        return gone % chords.Count == 0 || steps.Do(d => Edits.SetParameter(d, clip.Name, "chords", string.Join(' ', chords.Skip(gone % chords.Count).Concat(chords.Take(gone % chords.Count)))));
    }

    // the words of a melody from a place on; null when a note lies over that place, or when words count on what stood before them
    private static string? Rest(string melody, double beats, bool legacy)
    {
        string[] words = melody.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Any(w => ClipShorthand.WordKind(w) is ClipShorthand.MelodyWordKind.BarLine or ClipShorthand.MelodyWordKind.Unknown)) return null;
        if (words.Any(w => w is "<" or ">" || ClipShorthand.DynamicMarkers.ContainsKey(w.ToLowerInvariant()))) return null;
        for (int i = 1; i < words.Length; i++)
        {
            double before = ClipShorthand.MelodyBeats(string.Join(' ', words[..i]), legacy);
            if (Math.Abs(before - beats) < 1e-9) return string.Join(' ', words[i..]);
            if (before > beats) return null;
        }

        return null;
    }

    // the notes of a list on their new bars; null when it cannot be read or nothing is left
    private static string? Listed(string value, List<Piece> pieces, ClipBars meter, string? ppq)
    {
        string[] entries = Bare(value).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (entries.Any(e => e.Contains('{', StringComparison.Ordinal) || e[0] == '#')) return null;
        int ticks = int.TryParse(ppq, NumberStyles.None, CultureInfo.InvariantCulture, out int own) ? own : StructuredMidiNotes.MicrobeatsPerBeat;
        if (!StructuredMidiNotes.TryParse(string.Join(' ', entries), ticks, out IReadOnlyList<StructuredMidiNote> read, meter)) return null;
        List<string> made = [];
        int ties = read.Select(n => n.TieId).Append(-1).Max();
        HashSet<int> used = [];
        foreach (Piece piece in pieces)
        {
            Dictionary<int, int> tied = [];   // bars that are written for the second time have ties of their own
            for (int i = 0; i < entries.Length; i++)
            {
                int inside = read[i].Bar - 1 - piece.From, tie = read[i].TieId;
                if (inside < 0 || inside >= piece.Length) continue;
                string entry = Number(piece.To + inside + 1) + entries[i][entries[i].IndexOf(':', StringComparison.Ordinal)..];
                if (tie >= 0 && !tied.ContainsKey(tie)) tied[tie] = used.Add(tie) ? tie : ++ties;
                made.Add(tie >= 0 && tied[tie] != tie ? Tied(entry, tied[tie]) : entry);
            }
        }

        string text = string.Join(' ', made);
        if (made.Count is 0 or > StructuredMidiNotes.MaximumNotes || ties > 2_000_000 || text.Length > StructuredMidiNotes.MaximumTextLength) return null;
        return value.Trim().StartsWith('"') ? "\"" + text + "\"" : text;
    }

    // a melody, chords or a pipeline as the list of notes it makes
    private static bool List(EditSteps steps, string name)
    {
        BlockNode clip = steps.Doc.Blocks.First(b => b.Name == name);
        if (clip.Parameters.LastOrDefault(p => p.Name == "notes") is { } notes)
        {
            if (!NotePipeline.IsExpression(notes.Value)) return false;
            steps.Take((text, spec) =>
            {
                try { return (NoteBake.Detach(text, spec, name, steps.NoteOptions(), steps.Cancellation).Text, null); }
                catch (NoteBakeException e) { return (null, e.Message); }
            });
            return steps.Error is null;
        }

        if (NoteFlow.ShorthandOf(clip, AmpleVersions.Of(steps.Doc), ClipBars.Of(steps.Doc.Project, clip)) is not { } made) return false;
        foreach (string word in new[] { "melody", "melody-lengths", "chords" })
        {
            if (clip.Parameters.Any(p => p.Name == word)) steps.Do(d => Edits.RemoveParameter(d, name, word));
        }

        if (clip.Parameters.Any(p => p.Name == "loop")) steps.Do(d => Edits.RemoveParameter(d, name, "loop"));
        return steps.Do(d => Edits.SetParameter(d, name, "notes", made.Text));
    }
}
