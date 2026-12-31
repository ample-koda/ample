using System.Globalization;

namespace Ample.Language;

/// <summary>A clip as it should become: which clip that is there it plays, and where.</summary>
/// <param name="Clip">The clip that is played, 0 for the first of the block as the Playlist counts them.</param>
/// <param name="At">Where it begins.</param>
/// <param name="Length">How long it is, in millionths of a quarter note.</param>
/// <param name="Skip">How much of the clip that is played is left out at its start: the second half of a cut.</param>
public sealed record ClipWish(int Clip, ClipSpot At, long Length, long Skip = 0);

/// <summary>The clips of a block at places inside a bar (<c>clip.layout</c>).</summary>
public static partial class ClipRepeats
{
    private const int MostClips = 256;

    // what a clip has besides notes counts in whole bars and cannot be moved by a part of one
    private static readonly HashSet<string> ClipCurves = new(StringComparer.Ordinal)
    {
        "bend", "pressure_events", "modwheel", "volume", "expression", "pan", "sustain", "reverb_send", "chorus_send", "cc",
    };

    /// <summary>
    /// Gives a block the clips it should have. When every clip lies on whole bars and begins with the first note, the block gets them as its placements, and the notes
    /// <c>placements restart</c>. When one does not, a midi-clip between the notes and the instrument reads the pattern once for every clip, each at its own place (<see cref="PlacedClips"/>). A
    /// block that makes its own sound gets a shift block. A clip never sounds past its end: a note that hangs over is cut there.
    /// </summary>
    /// <param name="text">The song.</param>
    /// <param name="context">The language data and the parser.</param>
    /// <param name="block">The block that holds the clips.</param>
    /// <param name="wishes">All clips it should have.</param>
    /// <returns>The result.</returns>
    public static SongEditResult Layout(string text, SongEditContext context, string block, IReadOnlyList<ClipWish> wishes)
    {
        ArgumentNullException.ThrowIfNull(wishes);
        EditSteps steps = new(text, context);
        if (steps.Doc.Blocks.FirstOrDefault(b => b.Name == block) is not { } node) return ClipEdits.NoBlock(block);
        if (Line.Of(steps, node, out string? problem) is not { } line) return SongEditResult.Refuse(problem!);
        ClipBars meter = ClipBars.Of(steps.Doc.Project, 1);
        if (!meter.Same) return SongEditResult.Refuse("The meter changes in this song, so a clip stands on a whole bar.");
        long bar = meter.First;
        if (wishes.Count == 0) return SongEditResult.Refuse($"{block} would lose its only clip, and play the whole song then. Remove the line instead.");
        if (wishes.Count > MostClips) return SongEditResult.Refuse($"A line has {MostClips} clips at most.");
        List<ClipWish> sorted = [.. wishes.OrderBy(w => w.At.Time(bar))];
        foreach (ClipWish wish in sorted)
        {
            if (wish.At.Bar < 1 || wish.At.In < 0 || wish.At.In >= bar || wish.Length <= 0 || wish.At.Time(bar) + wish.Length > ClipEdits.LastBar * bar)
            {
                return SongEditResult.Refuse($"A clip starts at bar 1 or later and ends by bar {ClipEdits.LastBar}.");
            }
        }

        for (int i = 1; i < sorted.Count; i++)
        {
            if (sorted[i].At.Time(bar) < sorted[i - 1].At.Time(bar) + sorted[i - 1].Length) return SongEditResult.Refuse($"Two clips of {block} would play at the same time.");
        }

        return line.Clip is null ? Sounds(steps, node, sorted, bar) : Notes(steps, line, sorted, bar);
    }

    private static IEnumerable<ClipWish> Same(PlacedLine line) => line.Clips.Select((c, i) => new ClipWish(i, c.At, c.Length));

    // clip.unique for a clip with a place inside a bar: a copy of the pattern, of what places it and of the instrument plays this one clip
    private static SongEditResult UniqueSpot(EditSteps steps, SongEditContext context, string block, Line line, PlacedLine spots, int part)
    {
        if (part < 0 || part >= spots.Clips.Count) return SongEditResult.Refuse(string.Create(CultureInfo.InvariantCulture, $"{block} has no part {part + 1}."));
        if (spots.Clips.Count == 1) return SongEditResult.Refuse("This is the only clip of the line, so nothing else changes with it.");
        PlacedClip clip = spots.Clips[part];
        int bars = Last(clip, spots.Bar) - clip.At.Bar + 1;
        if (Double(steps, [line.Clip!, .. line.Players], clip.At.Bar, bars, "-own", out List<string> copies) is { } refused) return refused;
        string notes = LineEdits.FreshName(steps.Doc, spots.Pattern + "-own");
        steps.Do(d => Edits.CopyBlock(d, spots.Pattern, notes));
        if (steps.Error is null) Whole(steps, notes, clip.At.Bar, clip.From + clip.Length, spots.Bar);
        steps.Do(d => Edits.SetParameter(d, copies[0], "notes", PlacedClips.Write(notes, [clip], clip.At.Bar, spots.Bar)));
        if (steps.Error is not null) return steps.Result();
        SongEditResult rest = Layout(steps.Text, context, block, [.. Same(spots).Where(w => w.Clip != part)]);
        return !rest.Ok ? rest : rest with
        {
            Selection = new SongSelection("clip", [copies[^1]], 0),
            Summary = $"{Bars(clip.At.Bar, bars)} play {copies[^1]}, a copy with notes of its own: a change in {spots.Pattern} does not change it.",
        };
    }

    // the clips there are, as the Playlist counts them
    private static List<PlacedClip> Now(BlockNode placed, BlockNode owner, PlacedLine? read, long bar)
    {
        if (read is not null) return [.. read.Clips];
        if (placed.Parts.Count == 0) return [new PlacedClip(new ClipSpot(1, 0), (ClipEdits.OwnBars(owner) ?? owner.AutoBars ?? 8) * bar, 0)];
        int origin = placed.Parts.Min(p => p.At);
        bool again = ClipPlaces.Restarts(owner);
        return [.. placed.Parts.Select(p => new PlacedClip(new ClipSpot(p.At, 0), p.Length * bar, again ? 0 : (p.At - origin) * bar))];
    }

    private static SongEditResult Notes(EditSteps steps, Line line, List<ClipWish> wishes, long bar)
    {
        if (line.Players.Count == 0) return SongEditResult.Refuse($"No instrument plays {line.Clip!.Name}: connect one first.");
        BlockNode placed = line.Blocks.FirstOrDefault(b => b.Parts.Count > 0) ?? line.Players[^1];
        PlacedLine? read = PlacedClips.Of(steps.Doc, line.Players[^1]);
        string pattern = read?.Pattern ?? line.Clip!.Name;
        if (steps.Doc.Blocks.FirstOrDefault(b => b.Name == pattern) is not { } notes) return ClipEdits.NoBlock(pattern);
        List<PlacedClip> now = Now(placed, notes, read, bar);
        if (wishes.Any(w => w.Clip < 0 || w.Clip >= now.Count)) return SongEditResult.Refuse($"{placed.Name} has no such clip any more.");
        List<PlacedClip> clips = [.. wishes.Select(w => new PlacedClip(w.At, w.Length, now[w.Clip].From + w.Skip))];
        int origin = clips.Min(c => c.At.Bar);
        bool alone = Others(steps.Doc, line with { Clip = notes }).All(name => name == read?.Holder);
        bool whole = alone && clips.All(c => c.At.In == 0 && c.Length % bar == 0 && c.From == 0);
        List<string> names = [.. wishes.Select(w => read is null && w.Clip < placed.Parts.Count && w.Skip == 0 ? placed.Parts[w.Clip].Name : string.Empty)];
        List<Part> parts = Covered(clips, names, bar);
        if (whole)
        {
            // every clip on its bar: the header says it all, and the notes begin again at each
            steps.Do(d => Edits.SetParts(d, pattern, [.. parts.Select(p => p with { Name = string.Empty })]));
            if (ClipEdits.OwnBars(notes) is not null) steps.Do(d => Edits.RemoveParameter(d, pattern, "bars"));
            if (parts.Count > 1) steps.Do(d => Edits.SetParameter(d, pattern, ClipPlaces.Parameter, ClipPlaces.Restart));
            if (read is not null)
            {
                ClipEdits.Reread(steps, line.Players[0].Name, read.Holder, pattern);
                steps.Do(d => Edits.RemoveBlock(d, read.Holder));
            }
        }
        else
        {
            BlockNode curved = read is null ? notes : steps.Doc.Blocks.First(b => b.Name == read.Holder);
            if (notes.Parameters.Concat(curved.Parameters).FirstOrDefault(p => ClipCurves.Contains(p.Name)) is { } curve)
            {
                return SongEditResult.Refuse($"{pattern} has a curve ({curve.Name}) that counts in whole bars, so its clips stand on whole bars.");
            }

            if (PlacedClips.Value(notes, "ppq") is { } ppq
                && ppq != "1000000") return SongEditResult.Refuse($"{pattern} counts in ticks, so another clip cannot read it. Write its notes in beats first.");
            string written = PlacedClips.Write(pattern, clips, origin, bar);
            int bars = parts[^1].At + parts[^1].Length - origin;
            if (read is not null)
            {
                steps.Do(d => Edits.SetParameter(d, read.Holder, "notes", written));
                steps.Do(d => Edits.SetParts(d, read.Holder, [new Part(origin, bars, string.Empty)]));
            }
            else
            {
                string holder = LineEdits.FreshName(steps.Doc, pattern + "-clips");
                string made = string.Create(CultureInfo.InvariantCulture, $"midi-clip {Edits.Quote(holder)} at {origin} for {bars} {{\n  notes {written}\n}}");
                steps.Do(d => Edits.InsertBlocks(d, made));
                ClipEdits.Reread(steps, line.Players[0].Name, pattern, holder);
            }

            // the pattern itself is one clip again, long enough for what is played of it
            if (alone) Whole(steps, pattern, origin, clips.Max(c => c.From + c.Length), bar);
        }

        foreach (BlockNode step in line.Players.Where(p => p.Parts.Count > 0)) steps.Do(d => Edits.SetParts(d, step.Name, parts));
        BlockNode? shown = steps.Error is null ? steps.Doc.Blocks.FirstOrDefault(b => b.Name == placed.Name) ?? steps.Doc.Blocks.FirstOrDefault(b => b.Name == line.Players[^1].Name) : null;
        return steps.Result(shown is null ? null : new SongSelection("clip", [shown.Name], 0));
    }

    private static void Whole(EditSteps steps, string pattern, int origin, long needed, long bar)
    {
        BlockNode notes = steps.Doc.Blocks.First(b => b.Name == pattern);
        int bars = (int)((needed + bar - 1) / bar);
        if (notes.Parts.Count > 0)
        {
            int own = notes.Parts.MinBy(p => p.At)!.Length;
            if (notes.Parts.Count > 1 || notes.Parts[0].At != origin || own < bars) steps.Do(d => Edits.SetParts(d, pattern, [new Part(origin, Math.Max(own, bars), string.Empty)]));
        }
        else if (ClipEdits.OwnBars(notes) is { } said && said < bars)
        {
            steps.Do(d => Edits.SetParameter(d, pattern, "bars", Number(bars)));
        }

        if (notes.Parameters.Any(p => p.Name == ClipPlaces.Parameter)) steps.Do(d => WithItsLine(d, Edits.RemoveParameter(d, pattern, ClipPlaces.Parameter)));
    }

    // a removal that empties a whole line takes the line along: an edit leaves no empty line behind in the block
    private static EditResult WithItsLine(AmpleDocument doc, EditResult made)
    {
        if (!made.Ok || made.Edits.Count != 1 || made.Edits[0] is not { StartCol: 1, NewText.Length: 0 } one || one.EndLine != one.StartLine) return made;
        int line = one.StartLine - 1;
        if (line >= doc.Lines.Count - 1 || one.EndCol != doc.Lines[line].Length + 1) return made;
        return EditResult.Of(new TextEdit(one.StartLine, 1, one.StartLine + 1, 1, string.Empty));
    }

    // the whole bars in which the clips sound; two clips that share a bar are one placement
    private static List<Part> Covered(List<PlacedClip> clips, List<string> names, long bar)
    {
        List<Part> parts = [];
        for (int i = 0; i < clips.Count; i++)
        {
            int start = clips[i].At.Bar, end = Last(clips[i], bar);
            if (parts.Count > 0 && start < parts[^1].At + parts[^1].Length) parts[^1] = parts[^1] with { Length = Math.Max(parts[^1].Length, end - parts[^1].At + 1) };
            else parts.Add(new Part(start, end - start + 1, names[i]));
        }

        return parts;
    }

    // the last bar a clip sounds in
    private static int Last(PlacedClip clip, long bar) => (int)((clip.At.Time(bar) + clip.Length + bar - 1) / bar);

    // the clips of a block that makes its own sound: a shift block can move one, so every other clip is a copy of the block on another input of the mixer
    private static SongEditResult Sounds(EditSteps steps, BlockNode node, List<ClipWish> wishes, long bar)
    {
        PlacedLine? read = PlacedClips.Of(steps.Doc, node);
        List<PlacedClip> now = Now(node, node, read, bar);
        if (wishes.Any(w => w.Clip < 0 || w.Clip >= now.Count)) return SongEditResult.Refuse($"{node.Name} has no such clip any more.");
        if (node.Parts.Count != 1) return SongEditResult.Refuse($"{node.Name} makes its sound for all its clips at once, so they stand on whole bars. "
            + "Make this clip unique first; then it can go anywhere.");
        List<(string Name, ClipWish Wish)> made = [];
        foreach (ClipWish wish in wishes.Skip(1))
        {
            if (Double(steps, [node], wish.At.Bar, node.Parts[0].Length, "-again", out List<string> copies) is { } refused) return refused;
            made.Add((copies[0], wish));
        }

        made.Insert(0, (node.Name, wishes[0]));
        foreach ((string name, ClipWish wish) in made)
        {
            if (Sound(steps, name, wish, now[0].Length, bar) is { } why) return SongEditResult.Refuse(why);
        }

        SongEditResult result = steps.Result(new SongSelection("clip", [made[^1].Name], 0));
        return result.Ok && made.Count > 1 ? result with { Summary = $"{string.Join(" and ", made.Skip(1).Select(m => m.Name))}: a copy of {node.Name}, on a line of its own." } : result;
    }

    // one block of sound on its place; gives why that cannot be
    private static string? Sound(EditSteps steps, string name, ClipWish wish, long was, long bar)
    {
        BlockNode node = steps.Doc.Blocks.First(b => b.Name == name);
        bool cut = wish.Skip != 0 || (wish.Length != was && wish.Length % bar != 0);
        if (cut && Cut(steps, node, wish, was) is { } why) return why;
        // longer again after a cut: the end that the cut wrote goes with it
        if (!cut && wish.Length != was && was % bar != 0) steps.Do(d => Edits.RemoveParameter(d, name, "end"));
        int at = wish.At.Bar, bars = (int)((wish.Length + bar - 1) / bar), sounds = (int)((wish.At.In + wish.Length + bar - 1) / bar);
        steps.Do(d => Edits.SetParts(d, name, [node.Parts[0] with { At = at, Length = bars, Auto = false }]));
        BlockNode? shift = steps.Error is null ? PlacedClips.Shift(steps.Doc, name) : null;
        if (wish.At.In == 0 && wish.Length % bar == 0)
        {
            if (shift is not null) steps.Take((t, spec) => (Edits.BypassEffect(t, spec, shift.Name, out string? error), error));
            return steps.Error;
        }

        string beats = PlacedClips.Beats(wish.At.In), block = shift?.Name ?? LineEdits.FreshName(steps.Doc, name + "-shift");
        if (shift is null)
        {
            steps.Take((t, spec) => (Edits.InsertEffectAfter(t, spec, name, "shift", block, [("beats", beats), (PlacedClips.Mark, PlacedClips.Clip)], out string? error), error));
        }
        else
        {
            steps.Do(d => Edits.SetParameter(d, block, "beats", beats));
        }

        // the shift is as long as the sound it moves needs, or the end of it would be cut off
        steps.Do(d => Edits.SetParts(d, block, [new Part(at, sounds, string.Empty)]));
        return steps.Error;
    }

    // a sound file that is cut inside a bar: the seconds of the file that are played
    private static string? Cut(EditSteps steps, BlockNode node, ClipWish wish, long was)
    {
        if (node.Type != "import-audio") return $"{node.Name} makes its sound in whole bars: only a clip of a sound file can be cut inside a bar.";
        if (SongPlaces.Changes(steps.Doc.Project)) return "The tempo changes in this song, so a sound is cut on whole bars.";
        if (PlacedClips.Value(node, "loop") is "on") return $"{node.Name} repeats its sound: switch loop off to cut it inside a bar.";
        if (PlacedClips.Value(node, "offset") is { Length: > 0 }) return $"{node.Name} has an offset, so it is not cut inside a bar.";
        // song-clock-ok: a song whose tempo changes was refused above
        double second = (steps.Doc.Project?.Tempo ?? 120) / 60 * NotePipeline.Beat, start = PlacedClips.Seconds(node, "start") ?? 0, from = start + (wish.Skip / second);
        double end = from + (wish.Length / second);
        // an end that a person wrote stays when it comes first
        if (PlacedClips.Seconds(node, "end") is { } own && own < end && wish.Skip + wish.Length <= was) end = own;
        string Written(double seconds) => seconds.ToString("0.######", CultureInfo.InvariantCulture);
        if (wish.Skip != 0) steps.Do(d => Edits.SetParameter(d, node.Name, "start", Written(from)));
        steps.Do(d => Edits.SetParameter(d, node.Name, "end", Written(end)));
        return steps.Error;
    }
}
