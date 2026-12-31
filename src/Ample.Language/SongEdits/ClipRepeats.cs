using System.Globalization;
using System.Text.RegularExpressions;

namespace Ample.Language;

/// <summary>
/// A copy of a clip that sounds (<c>clip.repeat</c>). A second part of a block goes on in its notes (<c>at 1 for 4, 15 for 4</c> plays its bars 15 to 18), and that never changes here.
/// What this edit does is write notes for the second part, so that the bars of the copy play what the first part plays:
/// <list type="bullet">
/// <item>with <c>restart</c>, the word of the language: the notes say <c>placements restart</c> and get a placement there, so every clip follows a change (<see cref="ClipPlaces"/>);</item>
/// <item>else, and where the word would change something else, the notes of a midi-clip that only this line plays are written once more on the bars of the copy: an own copy;</item>
/// <item>a clip that other blocks read too, or one with a pipeline, stays as it is: the line gets a clip of its own that reads it twice, a shared pattern;</item>
/// <item>a block that makes its own sound gets a copy of the block, unless its pattern begins again on that bar anyway.</item>
/// </list>
/// The summary says which of these it became.
/// </summary>
public static partial class ClipRepeats
{
    private static readonly HashSet<string> NoteSettings = new(StringComparer.Ordinal)
    {
        ClipWindow.Parameter,
        "notes", "melody", "chords", "melody-lengths", "loop", LoopCount.Parameter, HelperBars.Parameter, "bars", ClipPlaces.Parameter,
    };

    /// <summary>Plays the bars of a part of a block again on other bars.</summary>
    /// <param name="text">The song.</param>
    /// <param name="context">The language data and the parser.</param>
    /// <param name="block">The block that holds the clip: an instrument, or the midi-clip of one.</param>
    /// <param name="at">The first bar of the copy.</param>
    /// <param name="bars">How many bars, or null for the length of the part; a longer copy plays the part again and again.</param>
    /// <param name="part">Which part is played again, 0 for the first: the pattern.</param>
    /// <param name="shared">True for a copy that reads the notes of the clip, so that a change there changes both; false for notes of its own where that can be.</param>
    /// <param name="into">A part that is there and has no notes: it gets them, and says the bars in place of <paramref name="at"/> and <paramref name="bars"/>. Null for a new clip.</param>
    /// <param name="restart">True to write <c>placements restart</c> in the notes where that can be, so that every clip follows a change of the pattern; the summary says why when it cannot.</param>
    /// <returns>The result; the new clip is chosen (kind <c>clip</c>, its block and its place among the parts).</returns>
    public static SongEditResult Repeat(
        string text, SongEditContext context, string block, int at, int? bars = null, int part = 0, bool shared = false, int? into = null, bool restart = false) =>
        Write(text, context, block, at, bars, part, shared, into, restart, null);

    // a clip that was cut: the bars of the notes it played (from 0, in the block's own time) are written on the bars of the paste
    internal static SongEditResult Again(string text, SongEditContext context, string block, int at, int from, int length, bool restart) =>
        Write(text, context, block, at, length, 0, false, null, restart, from);

    // cut: the bar of the notes that a clip played which is not in the song any more; null for a clip that is there
    private static SongEditResult Write(
        string text, SongEditContext context, string block, int at, int? bars, int part, bool shared, int? into, bool restart, int? cut)
    {
        EditSteps steps = new(text, context);
        if (steps.Doc.Blocks.FirstOrDefault(b => b.Name == block) is not { } node) return ClipEdits.NoBlock(block);
        if (Line.Of(steps, node, out string? problem) is not { } line) return SongEditResult.Refuse(problem!);
        BlockNode placed = line.Blocks.FirstOrDefault(b => b.Parts.Count > 0) ?? node;
        if (into is null && PlacedClips.Of(steps.Doc, line.Players.Count > 0 ? line.Players[^1] : node) is { } spots)
        {
            // the clips of this line have places inside a bar: the copy is one more of them
            if (part < 0 || part >= spots.Clips.Count) return SongEditResult.Refuse(string.Create(CultureInfo.InvariantCulture, $"{block} has no part {part + 1}."));
            if (at < 1 || bars is < 1) return SongEditResult.Refuse($"A clip starts at bar 1 or later and ends by bar {ClipEdits.LastBar}.");
            return Layout(text, context, block, [.. Same(spots), new ClipWish(part, new ClipSpot(at, 0), bars is { } whole ? whole * spots.Bar : spots.Clips[part].Length)]);
        }

        if (into is { } own)
        {
            if (own < 1 || own >= placed.Parts.Count || own == part) return SongEditResult.Refuse($"{block} has no second clip there to give the notes to.");
            Part empty = placed.Parts[own];
            steps.Do(d => Edits.SetParts(d, placed.Name, [.. placed.Parts.Where((_, k) => k != own)]));
            return steps.Error is null ? Repeat(steps.Text, context, placed.Name, empty.At, empty.Length, part > own ? part - 1 : part, shared, restart: restart) : steps.Result();
        }

        List<Part> parts = placed.Parts.Count > 0 ? [.. placed.Parts] : [new Part(1, Length(line), string.Empty)];
        if (part < 0 || part >= parts.Count) return SongEditResult.Refuse(string.Create(CultureInfo.InvariantCulture, $"{block} has no part {part + 1}."));
        int length = bars ?? parts[part].Length;
        if (!ClipEdits.Fits(at, length)) return SongEditResult.Refuse($"A clip starts at bar 1 or later and ends by bar {ClipEdits.LastBar}.");
        // a sound file that begins again in every clip: the copy may lie over a part of the clip beside it, and one flows into the other
        bool flows = restart && placed.Type == "import-audio" && (ClipPlaces.Restarts(placed) || placed.Parts.Count == 1)
            && ClipPlaces.InTurn(parts.Append(new Part(at, length, string.Empty)).Select(p => ((double)p.At, (double)p.At + p.Length)));
        if (!flows && ClipEdits.Overlaps(parts, at, length))
        {
            return placed.Parts.Count > 0
                ? ClipEdits.Taken(placed, at, length)
                : SongEditResult.Refuse(string.Create(CultureInfo.InvariantCulture, $"{block} has no placement, so it plays bars 1 to {parts[0].Length} already."));
        }

        int origin = parts.Min(p => p.At), first = Math.Min(origin, at);
        int last = parts.Max(p => p.At + p.Length) - first;
        Copy copy = new(cut ?? parts[part].At - origin, cut is null ? parts[part].Length : length, at - first, length, origin - first, last, cut is not null);
        if (line.Clip is null) return Sound(steps, node, at, copy, parts, restart);
        if (copy.Before > 0 && line.Blocks.FirstOrDefault(Counts) is { } counts)
        {
            return SongEditResult.Refuse($"{counts.Name} has a curve that counts from its first bar: a clip in front of the first one would move it. Put the copy after the first clip.");
        }

        string why = string.Empty;
        if (restart && Word(steps, line, copy, at, origin, out why))
        {
            foreach (BlockNode step in line.Players) Lengthen(steps, step.Name, at, length, copy);
            SongEditResult again = steps.Result(Chosen(steps, placed.Name, at));
            return !again.Ok ? again : again with { Summary = $"{Bars(at, length)} play {line.Clip.Name} from its first bar: a change in it is heard in every clip." };
        }

        if (steps.Error is not null) return steps.Result();
        string kept = shared ? Shared(steps, line, copy) : Own(steps, line, copy) ? string.Empty : Shared(steps, line, copy);
        if (steps.Error is not null) return steps.Result();
        foreach (BlockNode step in line.Players) Lengthen(steps, step.Name, at, length, copy);
        string notes = kept.Length > 0 ? kept : line.Clip.Name;
        Lengthen(steps, notes, at - origin + Start(line.Clip, origin), length, copy);
        SongEditResult made = steps.Result(Chosen(steps, placed.Name == line.Clip.Name ? notes : placed.Name, at));
        string range = Bars(at, length);
        return !made.Ok ? made : made with
        {
            Summary = kept.Length > 0
                ? $"{range} play {line.Clip.Name} again: a change in {line.Clip.Name} changes both.{(why.Length > 0 ? " " + why : string.Empty)}"
                : $"{range} have notes of their own: a change in the first clip does not change them.{(why.Length > 0 ? " " + why : string.Empty)}",
        };
    }

    // the block whose parts Repeat counts for a clip of this one: the first of its line that has parts, the instrument before the notes
    internal static BlockNode Counted(EditSteps steps, BlockNode node) => Line.Of(steps, node, out _)?.Blocks.FirstOrDefault(b => b.Parts.Count > 0) ?? node;

    // the notes a block plays: the midi-clip at the start of its line, or null for a block that makes its own
    internal static BlockNode? NotesOf(EditSteps steps, BlockNode node) => Line.Of(steps, node, out _)?.Clip;

    // the bars of the block's own time (from 0): where the pattern is and how long, where the copy comes and how long, how far everything moves for a copy in front of the first part, and where the
    // last clip that is there ends
    private sealed record Copy(int From, int Length, int To, int Bars, int Before, int Last, bool Cut)
    {
        // the bar of the pattern that a bar of the copy plays
        public int Of(int bar) => From + ((bar - To) % Length);

        public bool Holds(int bar) => bar >= To && bar < To + Bars;

        public int End => To + Bars;

        // how long the notes are: a copy in front of the first clip moves the clips that are there back
        public int Needs => Before > 0 ? Math.Max(End, Last) : End;
    }

    // a line from the notes to the sound: the clip (null for a block that makes its own notes), and the blocks that play it, the instrument last
    private sealed record Line(BlockNode? Clip, IReadOnlyList<BlockNode> Players)
    {
        // the instrument first: its parts are the clips of the line
        public IEnumerable<BlockNode> Blocks => Players.Reverse().Concat(Clip is null ? [] : [Clip]);

        public static Line? Of(EditSteps steps, BlockNode node, out string? problem)
        {
            problem = null;
            if (node.Type == "midi-clip") return Down(steps, node, out problem);
            List<BlockNode> players = [node];
            HashSet<string> seen = new(StringComparer.Ordinal) { node.Name };
            for (BlockNode now = node; Notes(steps, now) is { } from;)
            {
                if (steps.Doc.Blocks.FirstOrDefault(b => b.Name == from.Block) is not { } before || !seen.Add(before.Name)) break;
                if (before.Type == "midi-clip") return new Line(before, players);
                players.Insert(0, before);
                now = before;
            }

            return new Line(null, [node]);
        }

        // from a clip to the one instrument that plays it
        private static Line? Down(EditSteps steps, BlockNode clip, out string? problem)
        {
            problem = null;
            List<BlockNode> players = [];
            HashSet<string> seen = new(StringComparer.Ordinal) { clip.Name };
            for (BlockNode now = clip; ;)
            {
                BlockNode[] readers = [.. steps.Doc.Blocks.Where(b => b.Froms.Any(f => !f.Disabled && f.Block == now.Name))];
                if (readers.Length == 0) return new Line(clip, players);
                if (readers.Length > 1)
                {
                    problem = $"{string.Join(" and ", readers.Select(b => b.Name))} play {now.Name}: repeat the clip of one of them.";
                    return null;
                }

                now = readers[0];
                if (!seen.Add(now.Name)) return new Line(clip, players);
                players.Add(now);
                if (BlockTemplates.Of(steps.Doc, now, steps.Spec)?.Outputs.Any(p => p.Type == "audio") != false) return new Line(clip, players);
            }
        }

        private static FromLine? Notes(EditSteps steps, BlockNode node)
        {
            TemplateSpec? kind = BlockTemplates.Of(steps.Doc, node, steps.Spec);
            return node.Froms.FirstOrDefault(f => !f.Disabled && kind?.Inputs.Any(p => p.Name == f.Input && p.Type is "midi" or "midi-sequence" && p.Name is not ("trigger" or "choke")) == true);
        }
    }

    // the clip says that it begins again at every placement and gets one on the bars of the copy; false, with the reason, when that word would change something else
    private static bool Word(EditSteps steps, Line line, Copy copy, int at, int origin, out string why)
    {
        BlockNode clip = line.Clip!;
        bool on = ClipPlaces.Restarts(clip);
        why = string.Empty;
        int start = Start(clip, origin), first = at - origin + start;
        // a clip that goes on somewhere else than on the bars of the copy
        bool More(BlockNode block, int bar) => block.Parts.Count(p => p.At < bar || p.At >= bar + copy.Bars) > 1;
        if (!on && (copy.From != 0 || More(clip, first) || line.Players.Any(p => More(p, at))))
        {
            why = $"The clips of this line go on in the notes of {clip.Name}, so it cannot begin again at every one of them.";
            return false;
        }

        int own = clip.Parts.Count > 0 ? clip.Parts.MinBy(p => p.At)!.Length : ClipEdits.OwnBars(clip) ?? clip.AutoBars ?? 8;
        List<string> others = Others(steps.Doc, line);
        if (first < 1 || (others.Count > 0 && (copy.Before > 0 || others.Any(name => Hears(steps.Doc, name, first - start, copy.Bars)))))
        {
            why = first < 1 ? $"{clip.Name} starts too early in the song for it." : $"{string.Join(" and ", others)} would play the notes there too.";
            return false;
        }

        List<Part> parts = [];
        foreach (Part part in clip.Parts.Count > 0 ? clip.Parts : [new Part(start, own, string.Empty)])
        {
            // notes behind the clip that nobody plays make room for the copy
            int room = part.At < first && part.At + part.Length > first ? first - part.At : part.Length;
            if (room < part.Length && others.Count > 0)
            {
                why = $"{clip.Name} is longer than this clip, and {string.Join(" and ", others)} play the rest of it.";
                return false;
            }

            parts.Add(part with { Length = room, Auto = part.Auto && room == part.Length });
        }

        int each = Math.Min(copy.Length, own);
        for (int bar = 0; bar < copy.Bars; bar += copy.Length)
        {
            int length = Math.Min(each, copy.Bars - bar);
            if (parts.Any(p => p.At == first + bar && p.Length == length)) continue;   // the notes play there already
            if (ClipEdits.Overlaps(parts, first + bar, length))
            {
                why = $"{clip.Name} plays other bars there.";
                return false;
            }

            parts.Add(new Part(first + bar, length, string.Empty));
        }

        steps.Do(d => Edits.SetParts(d, clip.Name, ClipEdits.Sorted(parts)));
        if (clip.Parts.Count == 0) steps.Do(d => Edits.RemoveParameter(d, clip.Name, "bars"));   // the placements say how long it is
        if (!on) steps.Do(d => Edits.SetParameter(d, clip.Name, ClipPlaces.Parameter, ClipPlaces.Restart));
        return steps.Error is null;
    }

    // whether another reader of a clip sounds in bars of the clip's own time (from 0), or cannot tell
    private static bool Hears(AmpleDocument doc, string reader, int from, int bars)
    {
        if (doc.Blocks.FirstOrDefault(b => b.Name == reader) is not { Parts.Count: > 0 } node || node.Type == "midi-clip") return true;
        int origin = node.Parts.Min(p => p.At);
        return node.Parts.Any(p => p.At - origin < from + bars && p.At - origin + p.Length > from);
    }

    // the notes written once more in the clip itself; false when that cannot be done without changing what somebody else hears or how the clip is written
    private static bool Own(EditSteps steps, Line line, Copy copy)
    {
        BlockNode clip = line.Clip!;
        if (Others(steps.Doc, line).Count > 0 || (clip.Parts.Count > 1 && ClipPlaces.Restarts(clip))) return false;
        int hidden = ClipWindow.Hidden(clip);
        // bars behind the end of the clip were silent and stay so; a longer clip would play its chords there
        int bars = ClipEdits.OwnBars(clip) ?? clip.AutoBars ?? 8;
        if (copy.Cut && Math.Max(copy.From + copy.Length, copy.Last - copy.Before) > bars) return false;
        string? Value(string name) => clip.Parameters.LastOrDefault(p => p.Name == name)?.Value;
        if (Value("loop") is { Length: > 0 } loop && loop.Trim() != "off") return false;
        ClipBars meter = ClipBars.Of(steps.Doc.Project, clip);
        if (clip.Parameters.LastOrDefault(p => p.Name == "notes") is { } notes)
        {
            // notes one to a line come as compact text and are written back one to a line (Edits.SetParameter)
            // the bars that the clip hides are in front of those of the copy, and stay where they are
            Copy there = hidden == 0 ? copy : copy with { From = copy.From + hidden, To = copy.To + hidden };
            bool can = (hidden == 0 || (copy.Before == 0 && meter.Same)) && !NotePipeline.IsExpression(notes.Value);
            return can && Again(notes.Source, there, meter, Value("ppq")) is { } written && steps.Do(d => Edits.SetParameter(d, clip.Name, "notes", written));
        }

        if (hidden > 0) return false;
        if (Value("melody") is { } melody && Bare(melody).Length > 0)
        {
            return meter.Same && Sung(Bare(melody), copy, meter.FirstBeats, ClipShorthand.IsLegacyLengths(Value("melody-lengths"))) is { } sung
                && steps.Do(d => Edits.SetParameter(d, clip.Name, "melody", "\"" + sung + "\""));
        }

        List<string> chords = ClipShorthand.ChordList(Value("chords"));
        if (chords.Count == 0 || Value("loop") is { Length: > 0 }) return false;
        string[] all = Progression(chords, copy);
        return all.Length == 0 || steps.Do(d => Edits.SetParameter(d, clip.Name, "chords", string.Join(' ', all)));
    }

    // whether every note that a pipeline takes to another bar comes on a bar as long as its own. From ample 4 on a pipeline follows the bars of the song; before that
    // (NoteSteps) it takes every bar as long as the first one, so there all of them must be
    private static bool Lands(AmpleDocument doc, Line line, Copy copy)
    {
        BlockNode clip = line.Clip!;
        // a clip without a placement counts its bars from bar 1; the instrument plays them from its first clip
        int own = Start(clip, 1), heard = line.Blocks.Where(b => b.Parts.Count > 0).Select(b => b.Parts.Min(p => p.At)).DefaultIfEmpty(1).First();
        ClipBars read = ClipBars.Of(doc.Project, own), written = ClipBars.Of(doc.Project, clip.Parts.Count > 0 ? own - copy.Before : 1);
        ClipBars song = ClipBars.Of(doc.Project, 1);
        if (!NoteSteps.Word.IsNew(clip, AmpleVersions.Of(doc.Project)))
        {
            return Enumerable.Range(1, copy.Needs).All(k => written.Length(k) == written.First);
        }

        // the part is taken to bar 1, played as often as asked and then moved to its bars
        bool copies = Enumerable.Range(0, copy.Bars).All(k =>
        {
            int from = copy.Of(copy.To + k), to = copy.To + k;
            long length = read.Length(from + 1);
            return written.Length(k + 1) == length && written.Length(to + 1) == length && song.Length(heard - copy.Before + to) == length;
        });
        // a copy in front of the first clip moves the clips that are there back
        return copies && (copy.Before == 0 || Enumerable.Range(1, copy.Last - copy.Before).All(k =>
            written.Length(k) == read.Length(k) && written.Length(k + copy.Before) == read.Length(k)));
    }

    // a clip of the line's own that reads the notes of the clip twice, once in their place and once on the bars of the copy; gives its name
    private static string Shared(EditSteps steps, Line line, Copy copy)
    {
        BlockNode clip = line.Clip!;
        if (clip.Parameters.LastOrDefault(p => p.Name == "ppq") is { } ppq && ppq.Value.Trim() != "1000000")
        {
            steps.Do(_ => EditResult.Refuse($"{clip.Name} counts in ticks, so another clip cannot read it. Write its notes in beats first."));
            return clip.Name;
        }

        if (!Lands(steps.Doc, line, copy))
        {
            steps.Do(_ => EditResult.Refuse($"The bars there are not as long as the bars of {clip.Name} that are played again (another meter), so it would not sound the same."));
            return clip.Name;
        }

        string again = $"{Edits.Quote(clip.Name)}.notes |> bars({Number(copy.From + 1)}..={Number(copy.From + Math.Min(copy.Length, copy.Bars))})";
        if (copy.Bars > copy.Length)
        {
            again += $" |> repeat({Number(((copy.Bars - 1) / copy.Length) + 1)})";
            if (copy.Bars % copy.Length > 0) again += $" |> bars(1..={Number(copy.Bars)})";
        }

        if (copy.To > 0) again += $" |> shift({Length(copy.To)})";
        // notes that went on in those bars without a clip to play them
        string gone = $" |> remove(bars({Number(copy.To + 1)}..={Number(copy.End)}))";
        // a clip that reads another one twice already gets one more line, not a clip around it
        bool longer = copy.Before == 0 && copy.From == 0 && ClipWindow.Hidden(clip) == 0 && Others(steps.Doc, line).Count == 0
            && clip.Parameters.LastOrDefault(p => p.Name == "notes") is { } own && own.Line == own.EndLine && Twice().IsMatch(own.Value);
        if (longer)
        {
            string value = clip.Parameters.Last(p => p.Name == "notes").Value.Trim();
            string once = again.Replace(Edits.Quote(clip.Name) + ".notes", Twice().Match(value).Groups[1].Value, StringComparison.Ordinal);
            steps.Do(d => Edits.SetParameter(d, clip.Name, "notes", $"{value}{gone} |> merge({once})"));
            return clip.Name;
        }

        if (line.Players.Count == 0)
        {
            steps.Do(_ => EditResult.Refuse($"No instrument plays {clip.Name}: connect one first."));
            return clip.Name;
        }

        string rest = $"{Edits.Quote(clip.Name)}.notes" + (copy.Before > 0 ? $" |> shift({Length(copy.Before)})" : gone);
        string name = LineEdits.FreshName(steps.Doc, clip.Name + "-again");
        string placement = clip.Parts.Count == 0 ? string.Empty
            : " at " + string.Join(", ", clip.Parts.Select(p => $"{Number(p.At)} for {Number(p.Length)}"));
        List<string> made = [$"midi-clip {Edits.Quote(name)}{placement} {{", $"  notes {rest} |> merge({again})"];
        // the bends and controllers of the clip are not notes: they go along as they are written
        made.AddRange(clip.Parameters.Where(p => !NoteSettings.Contains(p.Name) && p.Line == p.EndLine).Select(p => $"  {p.Name} {p.Value}"));
        if (clip.Parts.Count == 0) made.Add($"  bars {Number(Math.Max(Length(line), copy.Needs))}");
        made.Add("}");
        steps.Do(d => Edits.InsertBlocks(d, string.Join('\n', made)));
        ClipEdits.Reread(steps, line.Players[0].Name, clip.Name, name);
        return name;
    }

    // a block that makes its own sound: its pattern begins again on that bar, or it gets a copy of the block on a lane of its own
    private static SongEditResult Sound(EditSteps steps, BlockNode node, int at, Copy copy, List<Part> parts, bool restart)
    {
        // a sequencer, a tracker and a sound file have a timeline of their own, and the word that begins it again
        bool on = ClipPlaces.Restarts(node);
        if (restart && File(steps, node) is { } file)
        {
            // the notes of a MIDI file, or that block itself: the word is in the block of the file, and the instrument plays on the same bars
            bool again = ClipPlaces.Restarts(file);
            if ((again || (node.Parts.Count <= 1 && file.Parts.Count <= 1 && copy.From == 0)) && copy.Before == 0)
            {
                List<Part> played = [.. parts];
                for (int bar = 0; bar < copy.Bars; bar += copy.Length) played.Add(new Part(at + bar, Math.Min(copy.Length, copy.Bars - bar), string.Empty));
                if (!again) steps.Do(d => Edits.SetParameter(d, file.Name, ClipPlaces.Parameter, ClipPlaces.Restart));
                steps.Do(d => Edits.SetParts(d, file.Name, ClipEdits.Sorted([.. played.Select(p => p with { Name = file == node ? p.Name : string.Empty })])));
                if (file != node) steps.Do(d => Edits.SetParts(d, node.Name, ClipEdits.Sorted(played)));
                SongEditResult repeated = steps.Result(Chosen(steps, node.Name, at));
                return repeated.Ok ? repeated with { Summary = $"{Bars(at, copy.Bars)} play {file.Name} from its beginning." } : repeated;
            }
        }

        // a drum song, or a grid of several bars, that does not begin again there by itself
        bool song = node.Type == "drums" && !node.Parameters.Any(Curved) && !Begins(steps.Doc, node, copy);
        if (restart && (song || node.Type is "sequencer" or "tracker" or "import-audio") && node.Parts.Count > 0 && (on || (node.Parts.Count == 1 && copy.From == 0)))
        {
            List<Part> all = [.. parts];
            for (int bar = 0; bar < copy.Bars; bar += copy.Length) all.Add(new Part(at + bar, Math.Min(copy.Length, copy.Bars - bar), string.Empty));
            steps.Do(d => Edits.SetParts(d, node.Name, ClipEdits.Sorted(all)));
            if (!on) Restart(steps, node);
            SongEditResult again = steps.Result(Chosen(steps, node.Name, at));
            return again.Ok ? again with { Summary = $"{Bars(at, copy.Bars)} play {node.Name} from its beginning: a change in it is heard in every clip." } : again;
        }

        if (Begins(steps.Doc, node, copy))
        {
            steps.Do(d => Edits.SetParts(d, node.Name, ClipEdits.Sorted([.. parts, new Part(at, copy.Bars, string.Empty)])));
            SongEditResult part = steps.Result(Chosen(steps, node.Name, at));
            return part.Ok ? part with { Summary = $"{Bars(at, copy.Bars)} play the pattern of {node.Name} again." } : part;
        }

        TemplateSpec? kind = BlockTemplates.Of(steps.Doc, node, steps.Spec);
        if (kind is null || EffectBlocks.AudioOut(kind) is null) return SongEditResult.Refuse($"{node.Name} makes no sound of its own to play again.");
        if (kind.Dynamic) return SongEditResult.Refuse($"{node.Name} makes another sound every time it is made. Import its take as audio and repeat that.");
        if (copy.From != 0) return SongEditResult.Refuse($"Only the first clip of {node.Name} can be played again: a copy of the block starts at its beginning.");
        if (Double(steps, [node], at, copy.Bars, "-again", out List<string> copies) is { } problem) return problem;
        string root = copies[0];
        SongEditResult made = steps.Result(new SongSelection("clip", [root], 0));
        return made.Ok ? made with { Summary = $"{Bars(at, copy.Bars)} play {root}, a copy of {node.Name}: a change in {node.Name} does not change it." } : made;
    }

    // the word that begins again; a sound file of ample 3 whose offset the word would turn round keeps it with the old word (FileStart)
    private static void Restart(EditSteps steps, BlockNode node)
    {
        if (FileStart.Types.Contains(node.Type) && FileStart.MovesWithRestart(node, AmpleVersions.Of(steps.Doc.Project)))
            steps.Do(d => Edits.SetParameter(d, node.Name, FileStart.Parameter, FileStart.Legacy));
        steps.Do(d => Edits.SetParameter(d, node.Name, ClipPlaces.Parameter, ClipPlaces.Restart));
    }

    /// <summary>Lets a sound file begin again at every clip that is there; its first clip sounds as before.</summary>
    /// <param name="text">The song.</param>
    /// <param name="context">The language data and the parser.</param>
    /// <param name="block">The block that plays the file.</param>
    /// <returns>The result.</returns>
    public static SongEditResult RestartFile(string text, SongEditContext context, string block)
    {
        EditSteps steps = new(text, context);
        if (steps.Doc.Blocks.FirstOrDefault(b => b.Name == block) is not { } node) return ClipEdits.NoBlock(block);
        if (!FileStart.Types.Contains(node.Type)) return SongEditResult.Refuse($"{block} plays no sound file.");
        Restart(steps, node);
        return steps.Result();
    }

    // the MIDI file that only this block plays, or the block itself when it is one; null when there is none or another block hears it too
    private static BlockNode? File(EditSteps steps, BlockNode node)
    {
        if (node.Type == "midi") return node;
        if (Edits.NotesOf(steps.Doc, node) is not { Type: "midi" } file || node.Froms.All(f => f.Block != file.Name)) return null;
        return steps.Doc.Blocks.Count(b => b.Froms.Any(f => f.Block == file.Name)) == 1 ? file : null;
    }

    /// <summary>
    /// Gives one clip of a line whose notes begin again in every clip (<c>placements restart</c>) notes of its own (<c>clip.unique</c>): the clip leaves the line, and a copy of the notes, the
    /// instrument and its effects plays it on another input of the same mixer, as loud. A change in one does not change the other.
    /// </summary>
    /// <param name="text">The song.</param>
    /// <param name="context">The language data and the parser.</param>
    /// <param name="block">The block that holds the clip: an instrument, or the midi-clip of one.</param>
    /// <param name="part">Which part.</param>
    /// <returns>The result; the clip is chosen on its own line.</returns>
    public static SongEditResult Unique(string text, SongEditContext context, string block, int part)
    {
        EditSteps steps = new(text, context);
        if (steps.Doc.Blocks.FirstOrDefault(b => b.Name == block) is not { } node) return ClipEdits.NoBlock(block);
        if (Line.Of(steps, node, out string? problem) is not { } line) return SongEditResult.Refuse(problem!);
        BlockNode placed = line.Blocks.FirstOrDefault(b => b.Parts.Count > 0) ?? node;
        if (line.Players.Count > 0 && line.Clip is not null && PlacedClips.Of(steps.Doc, line.Players[^1]) is { } spots) return UniqueSpot(steps, context, block, line, spots, part);
        if (part < 0 || part >= placed.Parts.Count) return SongEditResult.Refuse(string.Create(CultureInfo.InvariantCulture, $"{block} has no part {part + 1}."));
        if (placed.Parts.Count == 1) return SongEditResult.Refuse("This is the only clip of the line, so nothing else changes with it.");
        BlockNode owner = line.Clip ?? node;
        if (!ClipPlaces.Restarts(owner)) return SongEditResult.Refuse($"The clips of this line go on in the notes of {owner.Name}, so this one has notes of its own already.");
        Part own = placed.Parts[part];
        int origin = placed.Parts.Min(p => p.At), there = own.At - origin + Start(owner, origin);
        List<BlockNode> head = [.. line.Clip is null ? [node] : (BlockNode[])[line.Clip, .. line.Players]];
        if (line.Players.Count == 0 && line.Clip is not null) return SongEditResult.Refuse($"No instrument plays {owner.Name}: connect one first.");
        if (Double(steps, head, own.At, own.Length, "-own", out List<string> copies) is { } refused) return refused;
        string notes = copies[0], root = copies[^1];
        // the copy has one clip, so there is nothing to begin again in it
        if (steps.Doc.Blocks.FirstOrDefault(b => b.Name == notes) is { } made && made.Type != "tracker") steps.Do(d => WithItsLine(d, Edits.RemoveParameter(d, notes, ClipPlaces.Parameter)));
        foreach (BlockNode step in head.Where(b => b.Parts.Count > 1))
        {
            int bar = step == line.Clip ? there : own.At;
            // the clip of the notes goes when nobody else plays it there
            if (step == line.Clip && Others(steps.Doc, line).Count > 0) continue;
            steps.Do(d => Edits.SetParts(d, step.Name, [.. step.Parts.Where(p => p.At < bar || p.At >= bar + own.Length)]));
        }

        SongEditResult result = steps.Result(new SongSelection("clip", [root], 0));
        return result.Ok ? result with { Summary = $"{Bars(own.At, own.Length)} play {root}, a copy with notes of its own: a change in {owner.Name} does not change it." } : result;
    }

    // copies the blocks of a line, from what makes the notes to the sound, and the effects behind it to a free input of the mixer of the line, where the copy plays one clip; gives why not
    private static SongEditResult? Double(EditSteps steps, List<BlockNode> head, int at, int bars, string ending, out List<string> copies)
    {
        copies = [];
        List<BlockNode> chain = [.. head];
        FromLine? cable = null;
        BlockNode? bus = null;
        while (bus is null)
        {
            BlockNode now = chain[^1];
            (BlockNode Reader, FromLine From)[] readers =
            [
                .. steps.Doc.Blocks.SelectMany(b => b.Froms.Where(f => f.Block == now.Name && !f.Disabled).Select(f => (b, f))),
            ];
            if (readers.Length == 0) return SongEditResult.Refuse($"{now.Name} plays into nothing: connect it to the mixer first.");
            if (readers.Length > 1) return SongEditResult.Refuse($"{now.Name} plays into {string.Join(" and ", readers.Select(r => r.Reader.Name))}: a copy cannot go to both.");
            (BlockNode reader, cable) = readers[0];
            if (reader.Type is "mixer" or "bus") bus = reader;
            else if (EffectBlocks.IsEffect(BlockTemplates.Of(steps.Doc, reader, steps.Spec)) && cable.Input != "key" && !chain.Contains(reader)) chain.Add(reader);
            else return SongEditResult.Refuse($"{now.Name} plays into {reader.Name}, not into a mixer: a copy has no place to go.");
        }

        if (LineEdits.Free(steps, bus) is not { } free) return LineEdits.Taken(bus.Name);
        string? before = null, copied = null;
        foreach (BlockNode step in chain)
        {
            string name = LineEdits.FreshName(steps.Doc, step.Name + ending);
            steps.Do(d => Edits.CopyBlock(d, step.Name, name));
            if (before is null || step.Parts.Count > 0) steps.Do(d => Edits.SetParts(d, name, [new Part(at, bars, string.Empty)]));
            if (before is not null) ClipEdits.Reread(steps, name, before, copied!);
            (before, copied) = (step.Name, name);
            if (copies.Count < head.Count) copies.Add(name);
        }

        LineEdits.Plug(steps, copied!, cable!.Output, bus.Name, free);
        // the copy is as loud as the block, and in the same place
        int lane = PortNames.LaneOf(cable.Input), own = PortNames.LaneOf(free.Name);
        foreach (string list in new[] { "gains", "pan", "mutes" }) steps.Do(d => Like(d, bus.Name, list, lane, own));
        return null;
    }

    // whether a pattern that counts from the first bar of its block begins again where the copy begins
    private static bool Begins(AmpleDocument doc, BlockNode node, Copy copy)
    {
        string? Value(string name) => node.Parameters.LastOrDefault(p => p.Name == name)?.Value;
        if (node.Type == "tracker") return Value("placements")?.Trim() == "restart" && copy.From == 0;
        if (node.Type != "drums" || node.Parameters.Any(Curved)) return false;
        if (Value("song") is { Length: > 0 } || DrumHelpers.LinesOf(node).Count > 0) return false;
        int bar = DrumPatternBlock.StepsPerBar(node, SongPlaces.BeatsOf(doc.Project, node)), period = 1;
        MatchCollection lanes = Lane().Matches(Value("pattern") ?? string.Empty);
        if (lanes.Count == 0 && (Value("pattern")?.Trim().Trim('"') ?? "beat-A") is not ("beat-A" or "beat-B")) return false;   // the two beats with a name are one bar
        foreach (Match lane in lanes)
        {
            int count = Math.Max(1, (DrumGrid.ParseLenient(lane.Groups[1].Value).Count + bar - 1) / bar);
            for (int whole = period; ; whole += period)
            {
                if (whole % count != 0) continue;
                period = whole;
                break;
            }
        }

        bool same = (copy.To - copy.From) % period == 0 && copy.Before % period == 0;
        return same && (copy.Bars <= copy.Length || copy.Length % period == 0);
    }

    // the notes of a list with those of the pattern once more; a note cut at a bar line has one tie number for its pieces, so every copy gets numbers of its own
    private static string? Again(string value, Copy copy, ClipBars meter, string? ppq)
    {
        int ticks = int.TryParse(ppq, NumberStyles.None, CultureInfo.InvariantCulture, out int own) ? own : StructuredMidiNotes.MicrobeatsPerBeat;
        value = OverBarNotes.Tied(value, ticks, meter) ?? value;   // a note over its bar is copied as its tied pieces (only a song that may have one gets here)
        string[] entries = Bare(value).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (entries.Any(e => e.Contains('{', StringComparison.Ordinal) || e[0] == '#')) return null;
        if (!StructuredMidiNotes.TryParse(string.Join(' ', entries), ticks, out IReadOnlyList<StructuredMidiNote> read, meter)) return null;
        int ties = read.Select(n => n.TieId).Append(-1).Max();
        List<string> made = [];
        for (int i = 0; i < entries.Length; i++)
        {
            int bar = read[i].Bar - 1 + copy.Before;
            if (copy.Before > 0 || !copy.Holds(bar)) made.Add(copy.Before == 0 ? entries[i] : Number(bar + 1) + entries[i][entries[i].IndexOf(':', StringComparison.Ordinal)..]);
        }

        for (int to = copy.To; to < copy.End; to += copy.Length)
        {
            Dictionary<int, int> tied = [];
            for (int i = 0; i < entries.Length; i++)
            {
                int inside = read[i].Bar - 1 - copy.From, bar = to + inside;
                if (inside < 0 || inside >= copy.Length || bar >= copy.End) continue;
                if (meter.Length(bar + 1) != meter.Length(read[i].Bar)) return null;   // a bar of another meter: the copy would not say the same
                string entry = Number(bar + 1) + entries[i][entries[i].IndexOf(':', StringComparison.Ordinal)..];
                if (read[i].TieId >= 0)
                {
                    if (!tied.TryGetValue(read[i].TieId, out int number)) tied[read[i].TieId] = number = ++ties;
                    entry = Tied(entry, number);
                }

                made.Add(entry);
            }
        }

        string text = string.Join(' ', made);
        if (made.Count > StructuredMidiNotes.MaximumNotes || ties > 2_000_000 || text.Length > StructuredMidiNotes.MaximumTextLength) return null;
        return value.Trim().StartsWith('"') ? "\"" + text + "\"" : text;
    }

    // a note with another tie number: the ninth field, or the mark ;tie=
    private static string Tied(string entry, int number)
    {
        int marks = entry.IndexOf(';', StringComparison.Ordinal);
        string fields = marks < 0 ? entry : entry[..marks], rest = marks < 0 ? string.Empty : entry[marks..];
        string[] parts = fields.Split(':');
        if (parts.Length != 9) return fields + TieMark().Replace(rest, ";tie=" + Number(number), 1);
        parts[8] = Number(number);
        return string.Join(':', parts) + rest;
    }

    // a melody with itself once more behind rests; null when it says more than notes and rests, or runs out of its pattern
    private static string? Sung(string melody, Copy copy, double beatsPerBar, bool legacy)
    {
        string[] words = melody.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Any(w => ClipShorthand.WordKind(w) is ClipShorthand.MelodyWordKind.BarLine or ClipShorthand.MelodyWordKind.Unknown)) return null;
        if (words.Any(w => w is "<" or ">" || ClipShorthand.DynamicMarkers.ContainsKey(w.ToLowerInvariant()))) return null;
        double beats = ClipShorthand.MelodyBeats(melody, legacy);
        if (copy.From != 0 || beats > copy.Length * beatsPerBar || copy.Bars % copy.Length != 0) return null;
        List<double> starts = [copy.Before * beatsPerBar, .. Enumerable.Range(0, copy.Bars / copy.Length).Select(k => (copy.To + (k * copy.Length)) * beatsPerBar)];
        List<string> made = [];
        double now = 0;
        foreach (double start in starts.Order())
        {
            if (start < now) return null;
            if (start > now) made.Add("r:" + (start - now).ToString("0.######", CultureInfo.InvariantCulture));
            made.AddRange(words);
            now = start + beats;
        }

        return string.Join(' ', made);
    }

    // the chords bar by bar, with those of the pattern on the bars of the copy; none when the progression begins again there anyway. Between the clips it goes on as it did
    private static string[] Progression(List<string> chords, Copy copy)
    {
        int n = chords.Count;
        bool same = copy.Before % n == 0 && Enumerable.Range(copy.To, copy.Bars).All(bar => bar % n == copy.Of(bar) % n);
        if (same) return [];
        string At(int bar) => chords[((bar % n) + n) % n];
        int end = Math.Max(copy.End, copy.Last);
        return [.. Enumerable.Range(0, end).Select(bar => copy.Holds(bar) ? At(copy.Of(bar)) : At(bar - copy.Before))];
    }

    // a block of the line plays on the new bars too: a placement gets them, a length in bars gets long enough
    private static void Lengthen(EditSteps steps, string name, int at, int length, Copy copy) => steps.Do(d =>
    {
        BlockNode node = d.Blocks.First(b => b.Name == name);
        if (node.Parts.Count > 0)
        {
            // a length that followed the notes would now follow the copy as well: it is written as the number it was
            List<Part> parts = [.. node.Parts.Select(p => p with { Auto = false })];
            for (int bar = at; bar < at + length; bar++)
            {
                if (ClipEdits.Overlaps(parts, bar, 1)) continue;
                int end = bar;
                while (end + 1 < at + length && !ClipEdits.Overlaps(parts, end + 1, 1)) end++;
                parts.Add(new Part(bar, end - bar + 1, string.Empty));
                bar = end;
            }

            return Edits.SetParts(d, name, ClipEdits.Sorted(parts));
        }

        int own = ClipEdits.OwnBars(node) ?? node.AutoBars ?? 0;
        bool says = ClipEdits.OwnBars(node) is not null;
        return own >= copy.Needs || (!says && node.Type != "midi-clip") ? EditResult.Of() : Edits.SetParameter(d, name, "bars", Number(copy.Needs));
    });

    // who else reads the notes of the clip: a block outside the line, or a clip that names it in its pipeline
    private static List<string> Others(AmpleDocument doc, Line line)
    {
        string clip = line.Clip!.Name;
        Regex named = new(@"(?<![\w-])""?" + Regex.Escape(clip) + @"""?\.notes\b", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
        return
        [
            .. doc.Blocks.Where(b => b.Name != clip && b.Froms.Any(f => f.Block == clip) && line.Players.All(p => p.Name != b.Name)).Select(b => b.Name),
            .. doc.Uses.Where(u => u.Froms.Any(f => f.Block == clip)).Select(u => u.Instance),
            .. doc.Blocks.Where(b => b.Name != clip && b.Parameters.Any(p => named.IsMatch(p.Value))).Select(b => b.Name),
            // a helper or a constant that names it: who calls that is not looked up
            .. ClipEdits.Outside(doc).Any(line => named.IsMatch(line)) ? ["a helper"] : Array.Empty<string>(),
        ];
    }

    // the item of a list setting of a mixer that a copy takes over from the lane of the block it is a copy of
    private static EditResult Like(AmpleDocument doc, string bus, string list, int from, int to)
    {
        BlockNode node = doc.Blocks.First(b => b.Name == bus);
        if (node.Parameters.All(p => p.Name != list)) return EditResult.Of();
        List<string> items = SendEdits.Items(node, list);
        if (from < 0 || to < 0 || from >= items.Count || items.Any(i => i.Contains('(', StringComparison.Ordinal))) return EditResult.Of();
        string fill = list == "gains" ? "0" : list == "pan" ? "c" : "off";
        while (items.Count <= to) items.Add(fill);
        if (items[to] == items[from]) return EditResult.Of();
        items[to] = items[from];
        return Edits.SetParameter(doc, bus, list, SendEdits.Quoted(items));
    }

    private static SongSelection Chosen(EditSteps steps, string block, int at) =>
        new("clip", [block], steps.Doc.Blocks.FirstOrDefault(b => b.Name == block)?.Parts.FindIndex(p => p.At == at) ?? -1);

    // how long a line without a placement plays
    private static int Length(Line line) =>
        line.Blocks.Select(b => ClipEdits.OwnBars(b) ?? b.AutoBars).FirstOrDefault(n => n is not null) ?? 8;

    private static int Start(BlockNode clip, int origin) => clip.Parts.Count > 0 ? clip.Parts.Min(p => p.At) : origin;

    // whether a setting counts in the bars of its block
    private static bool Curved(Parameter p) => p.Value.Contains("auto(", StringComparison.Ordinal);

    private static bool Counts(BlockNode node) => node.Parameters.Any(Curved);

    private static string Bare(string value) => value.Trim().Trim('"').Trim();

    private static string Number(int n) => n.ToString(CultureInfo.InvariantCulture);

    private static string Length(int bars) => Number(bars) + (bars == 1 ? "bar" : "bars");

    private static string Bars(int at, int length) => length == 1 ? $"Bar {Number(at)}" : $"Bars {Number(at)} to {Number(at + length - 1)}";

    [GeneratedRegex(@"[A-Za-z][\w-]*:([xXo0-9.fr<>?_%+-]+)", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex Lane();

    [GeneratedRegex(@";tie=\d+", RegexOptions.CultureInvariant)]
    private static partial Regex TieMark();

    // what Shared writes: a clip that reads another one, and that one again
    [GeneratedRegex(@"^((?:[\w-]+|""[^""]+"")\.notes) \|> remove\(bars\([^)]*\)\) \|> merge\(", RegexOptions.CultureInvariant)]
    private static partial Regex Twice();
}
