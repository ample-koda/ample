using System.Globalization;
using Ample.Audio.Engine;
using Ample.Audio.Live;
using Ample.Language;

namespace Ample.Serendipity.MidiLive;

/// <summary>What a take wrote into a clip, so the same take can be written again with another quantize.</summary>
/// <param name="Target">The target of the part.</param>
/// <param name="Clip">The clip.</param>
/// <param name="Entries">The notes as they were written.</param>
internal sealed record WrittenClip(LiveTarget Target, string Clip, IReadOnlyList<string> Entries)
{
    /// <summary>Gets a value indicating whether it holds the hits on the sound files of the pads (<see cref="KeptPart.Own"/>).</summary>
    public bool Own { get; init; }

    /// <summary>Gets the sound of the part (<see cref="TakenSound.Key"/>), or null: a take that changed its sound has more parts of one target.</summary>
    public string? Sound { get; init; }

    /// <summary>Whether a part of the take wrote it.</summary>
    /// <param name="part">The part.</param>
    /// <returns>True when it did.</returns>
    public bool IsOf(KeptPart part) => Target == part.Target && Own == part.Own && (Sound is null || Sound == part.Sound?.Key);
}

/// <summary>A song with a take in it.</summary>
/// <param name="Text">The new text, or null when nothing was written.</param>
/// <param name="Error">Why not.</param>
/// <param name="Clips">The clips.</param>
/// <param name="Remarks">What could not be stored or is not played.</param>
internal sealed record TakeWritten(string? Text, string? Error, IReadOnlyList<WrittenClip> Clips, IReadOnlyList<string> Remarks)
{
    /// <summary>Gets the blocks that came along: the name in their song, the name here and the type.</summary>
    public IReadOnlyList<(string Block, string Name, string Type)> Brought { get; init; } = [];

    /// <summary>Gets the song each block that came along came from, by its name there; only a block of a sound set has an entry (the others came from the song of the take).</summary>
    public IReadOnlyDictionary<string, string> Origins { get; init; } = new Dictionary<string, string>();

    /// <summary>Gets the curves of the knobs, with what was there before.</summary>
    public IReadOnlyList<WrittenCurve> Curves { get; init; } = [];

    /// <summary>Gets the curves in words: "cutoff of lead (4 points)".</summary>
    public IReadOnlyList<string> Knobs { get; init; } = [];
}

/// <summary>The knobs of a take on their way into the song.</summary>
/// <param name="Lanes">What is kept.</param>
/// <param name="Before">What the same take wrote before, or null.</param>
internal sealed record KeptKnobs(IReadOnlyList<KnobLane> Lanes, IReadOnlyList<WrittenCurve>? Before)
{
    /// <summary>Gets a value indicating whether the song is another one than the knobs were turned in: only the blocks that came along are the same ones there.</summary>
    public bool Elsewhere { get; init; }

    /// <summary>Writes them into the text the notes of the take left.</summary>
    /// <param name="notes">What the notes gave; without a text and without notes the song as it is.</param>
    /// <param name="text">The song before the take.</param>
    /// <param name="context">The language data and the parser.</param>
    /// <param name="sounds">What sounded, or null for the clips only.</param>
    /// <param name="noNotes">Whether there were no notes to write.</param>
    /// <returns>The song with both.</returns>
    public TakeWritten Into(TakeWritten notes, string text, SongEditContext context, TakeSounds? sounds, bool noNotes)
    {
        if (notes.Text is null && !noNotes) return notes;
        (IReadOnlyList<KnobLane> here, List<string> left) = Elsewhere ? Here(notes, context.Parse(notes.Text ?? text), sounds) : (Lanes, []);
        KnobsWritten made = KnobTakeWriter.Into(notes.Text ?? text, context, here, Before);
        if (left.Count > 0) made = made with { Remarks = [.. made.Remarks, .. left] };
        if (noNotes && made.Curves.Count == 0) return new TakeWritten(null, made.Remarks.Count > 0 ? made.Remarks[0] : "Nothing was played in those bars.", [], []);
        return new TakeWritten(made.Text, null, notes.Clips, [.. notes.Remarks, .. made.Remarks]) { Curves = made.Curves, Knobs = made.Kept, Brought = notes.Brought, Origins = notes.Origins };
    }

    // a knob of a block that did not come along stays out: a block with the same name here is another one
    private (IReadOnlyList<KnobLane> Lanes, List<string> Left) Here(TakeWritten notes, AmpleDocument song, TakeSounds? sounds)
    {
        List<KnobLane> here = [];
        List<string> left = [];
        foreach (KnobLane lane in Lanes)
        {
            string? name = notes.Brought.Where(b => b.Block == lane.Block).Select(b => b.Name).FirstOrDefault() ?? sounds?.NameHere(song, lane.Block);
            if (name is null) left.Add($"{lane.Parameter} of {lane.Block} is not kept: that block is in the other song.");
            else here.Add(lane with { Block = name });
        }

        return (here, left);
    }
}

/// <summary>
/// Writes a take into the text of a song: the chosen midi-clip takes the part that fits it, every other part gets a clip of its own. The caller applies the
/// one new text as one change, so a take is one step of Undo. Pure.
/// </summary>
/// <param name="parse">Parses a text of the song.</param>
/// <param name="spec">The language data.</param>
/// <param name="noteOptions">The options of the project for the notes of a pipeline (<see cref="SongEditContext.NoteOptions"/>).</param>
internal sealed class TakeWriter(Func<string, AmpleDocument> parse, SpecData spec, Func<ParseOptions> noteOptions)
{
    /// <summary>Gets what parses a text when the components of files that are copied are known (<see cref="SongEditContext.ParseWith"/>), or null.</summary>
    public Func<string, ComingComponents, AmpleDocument>? ParseWith { get; init; }

    /// <summary>Gets the folder of the project, for a kit that reads its voices from a file; or null.</summary>
    public string? ProjectRoot { get; init; }

    private SongEditContext Context => new(spec, parse, noteOptions) { ParseWith = ParseWith };

    private const int MaxBars = 512;
    private const int DefaultBars = 8;
    private const int MaxTie = 2_000_000;
    private const double LargeError = 10;   // percent of pressure: less is hardly heard

    private sealed record Job(AmpleDocument Doc, string Text, KeptPart Part, bool Replace, double BendRange, IReadOnlyList<string> Earlier, TakeSounds? Sounds)
    {
        // the name here of a block that came along from another song, and whether it plays nothing yet
        public string? PlayedAs { get; init; }

        public bool Fresh { get; init; }
    }

    // how the level of a part (volume, expression) is written: whole dB, hundredths, or the controller itself
    private enum Levels
    {
        Whole,
        Fine,
        Raw,
    }

    /// <summary>
    /// The parts with the pads in two where two sounds were heard: a song without drums that has sound files on some pads plays those from a drums block and every other pad from the
    /// General MIDI kit, and no one block of a song plays both.
    /// </summary>
    /// <param name="doc">The song.</param>
    /// <param name="parts">The parts; one that was split stays as it is.</param>
    /// <param name="sounds">What sounded, or null for the clips only: then nothing is split.</param>
    /// <returns>The parts.</returns>
    public static IReadOnlyList<KeptPart> Split(AmpleDocument doc, IReadOnlyList<KeptPart> parts, TakeSounds? sounds)
    {
        if (sounds is null) return parts;
        List<KeptPart> made = [];
        foreach (KeptPart part in parts)
        {
            string? heard = part.Sound is { } taken ? taken.Block : part.Block;
            BlockNode? block = part is { Target: LiveTarget.Drums, Own: false } ? doc.Blocks.FirstOrDefault(b => b.Name == heard) : null;
            HashSet<int> files = PadSoundEdits.IsOwnOnly(block) ? [.. PadSoundEdits.Of(block).Select(s => s.Pitch)] : [];
            List<KeptNote> own = [.. part.Notes.Where(n => files.Contains(n.Pitch))], rest = [.. part.Notes.Where(n => !files.Contains(n.Pitch))];
            if (files.Count > 0) rest.RemoveAll(n => n.Pitch >= PadSoundEdits.First);   // a pad whose file is not there was silent
            if (own.Count > 0) made.Add(part with { Notes = own, Own = true, Lanes = [] });   // a pattern plays no controllers
            if (rest.Count > 0) made.Add(part with { Notes = rest });
        }

        return made;
    }

    /// <summary>What keeping a part does: the clip it goes into (null for a new one) and how it gets the sound that was heard.</summary>
    /// <param name="doc">The song.</param>
    /// <param name="spec">The language data.</param>
    /// <param name="part">The part.</param>
    /// <param name="chosen">The chosen block, or null.</param>
    /// <param name="before">What the take wrote before, or null.</param>
    /// <param name="sounds">What sounded.</param>
    /// <returns>The clip and the plan.</returns>
    public (string? Clip, TakePlan Plan) PlanOf(
        AmpleDocument doc, KeptPart part, string? chosen, IReadOnlyList<WrittenClip>? before, TakeSounds sounds)
    {
        string? name = PlaceOf(doc, spec, part, chosen, before, sounds);
        if (name is null && sounds.Brings(doc, part) is { } brings)
        {
            BlockPastePlan plan = sounds.OriginOf(part)!.Bring(doc.Text, Context, brings).Plan;
            string words = $"{brings} of {sounds.OriginOf(part)!.Name} > {TakeHome.EndName(doc, spec)}";
            return (null, new TakePlan(TakeWay.Second, words, plan.Ok ? string.Join(" ", TakeOrigin.Lines(plan, brings)) is { Length: > 0 } lines ? lines : null : plan.Error));
        }

        BlockNode? clip = ClipOf(doc, name);
        (string? block, TakeFont font) = sounds.Of(doc, part);
        (int at, bool placed) = PlaceIn(doc, part, clip);
        RollBars bar = RollBars.Of(doc.Project, clip);
        int bars = Math.Max(1, bar.Count(Math.Max(0.001, part.To)) - at + 1);
        return (name, TakeHome.PlanOf(doc, spec, name, new PlayedTake(part.Target == LiveTarget.Drums, block, font, at, bars, placed, part.Lanes.Count > 0)));
    }

    /// <summary>Why a take cannot be kept with its sound: nothing takes the place of a block without a word.</summary>
    /// <param name="doc">The song.</param>
    /// <param name="parts">What is kept.</param>
    /// <param name="chosen">The chosen block, or null.</param>
    /// <param name="before">What the take wrote before, or null.</param>
    /// <param name="sounds">What sounded.</param>
    /// <returns>The reason, or null when it can.</returns>
    public string? StuckOn(AmpleDocument doc, IReadOnlyList<KeptPart> parts, string? chosen, IReadOnlyList<WrittenClip>? before, TakeSounds sounds)
    {
        foreach (KeptPart part in parts)
        {
            if (before?.Any(w => w.IsOf(part) && ClipOf(doc, w.Clip) is not null) == true) continue;
            if (sounds.Missing(doc, part) is { } missing) return missing;
            if (sounds.Brings(doc, part) is { } brings)
            {
                if (sounds.OriginOf(part)!.Bring(doc.Text, Context, brings).Plan is { Ok: false } plan) return plan.Error;
                continue;
            }

            if (part.Sound?.Block is not null && PlanOf(doc, part, chosen, before, sounds).Plan is { Way: TakeWay.Font, Differs: { } differs }) return differs.Split(':')[0] + ": Clip only.";
        }

        return null;
    }

    /// <summary>The files that the instruments of a take need and this project does not have, which are written before the song, and the ones it has already.</summary>
    /// <param name="doc">The song.</param>
    /// <param name="parts">What is kept.</param>
    /// <param name="before">What the take wrote before, or null.</param>
    /// <param name="sounds">What sounded.</param>
    /// <returns>The files.</returns>
    public (IReadOnlyList<BlockFileCopy> Copies, IReadOnlyList<BlockFileUse> Uses) FilesOf(
        AmpleDocument doc, IReadOnlyList<KeptPart> parts, IReadOnlyList<WrittenClip>? before, TakeSounds sounds)
    {
        List<BlockPasteResult> brought = [.. Split(doc, parts, sounds).Where(p => before?.Any(w => w.IsOf(p) && ClipOf(doc, w.Clip) is not null) != true)
            .Select(p => sounds.Brings(doc, p) is { } brings ? sounds.OriginOf(p)!.Bring(doc.Text, Context, brings) : null).OfType<BlockPasteResult>()];
        List<BlockFileCopy> copies = [.. brought.SelectMany(b => b.Copies).DistinctBy(c => (c.Destination.ToUpperInvariant(), c.Sha))];
        return (copies, [.. brought.SelectMany(b => b.Uses).DistinctBy(u => (u.Destination.ToUpperInvariant(), u.Sha, string.Join('|', u.Sounds ?? [])))]);
    }

    /// <summary>The clip a part would go into, or null when it gets a new one.</summary>
    /// <param name="doc">The song.</param>
    /// <param name="spec">The language data.</param>
    /// <param name="part">The part.</param>
    /// <param name="chosen">The chosen block, or null.</param>
    /// <param name="before">What the take wrote before, or null.</param>
    /// <param name="sounds">What sounded, or null for the clips only.</param>
    /// <returns>The name of the clip.</returns>
    public static string? PlaceOf(AmpleDocument doc, SpecData spec, KeptPart part, string? chosen, IReadOnlyList<WrittenClip>? before, TakeSounds? sounds) =>
        before?.FirstOrDefault(w => w.IsOf(part) && ClipOf(doc, w.Clip) is not null)?.Clip
        ?? (sounds?.Brings(doc, part) is null ? ClipFor(doc, spec, part, chosen, [], sounds) : null);

    // where a clip stands: its own place, or for a new one the bar of the song the take starts in; the first bar needs none
    private static (int At, bool Placed) PlaceIn(AmpleDocument doc, KeptPart part, BlockNode? clip)
    {
        if (clip is not null) return clip.Parts.Count > 0 ? (clip.Parts.Min(p => p.At), true) : (1, false);
        if (!part.InSong) return (1, false);
        RollBars bar = RollBars.Of(doc.Project, null);
        int at = bar.BarOf(part.From);
        return at > 1 && bar.Count(part.To) <= Edits.LastBar(doc) ? (at, true) : (1, false);
    }

    /// <summary>Writes the parts.</summary>
    /// <param name="text">The song.</param>
    /// <param name="parts">What is kept.</param>
    /// <param name="chosen">The chosen block, or null.</param>
    /// <param name="replace">True takes the notes out that begin inside the bars of the take; false adds to them.</param>
    /// <param name="bendRange">The semitones of the wheel at its end.</param>
    /// <param name="before">What this take wrote before: those notes are taken out first.</param>
    /// <param name="sounds">What sounded, for a clip with its sound; null for the clip only.</param>
    /// <returns>The new text and what happened.</returns>
    public TakeWritten Write(
        string text, IReadOnlyList<KeptPart> parts, string? chosen, bool replace, double bendRange, IReadOnlyList<WrittenClip>? before = null,
        TakeSounds? sounds = null)
    {
        if (parts.Count == 0) return new TakeWritten(null, "Nothing was played in those bars.", [], []);
        if (sounds is not null && StuckOn(parse(text), parts, chosen, before, sounds) is { } stuck) return new TakeWritten(null, stuck, [], []);
        List<WrittenClip> clips = [];
        List<string> remarks = [];
        // a block is its song and its name: harm of two sets are two blocks (the key is the song of the set, then the name there)
        Dictionary<string, (string There, string Here)> brought = new(StringComparer.Ordinal);
        Dictionary<string, string> origins = new(StringComparer.Ordinal);   // the name here, the song of a sound set it came from
        string next = text;
        foreach (KeptPart part in Split(parse(text), parts, sounds))
        {
            AmpleDocument doc = parse(next);
            WrittenClip? earlier = before?.FirstOrDefault(w => w.IsOf(part) && ClipOf(doc, w.Clip) is not null && clips.All(c => c.Clip != w.Clip));
            string? playedAs = null;
            bool fresh = false;
            string? scope = null;
            string? brings = earlier is null ? sounds?.Brings(doc, part) : null;
            if (brings is not null)
            {
                scope = (part.Sound?.SetSong ?? string.Empty) + "\n" + brings;
                if (brought.TryGetValue(scope, out (string There, string Here) already)) playedAs = already.Here;
            }

            if (brings is not null && scope is not null && playedAs is null)
            {
                BlockPastePlan plan = sounds!.OriginOf(part)!.Bring(next, Context, brings).Plan;
                if (plan.Text is null) return new TakeWritten(null, plan.Error, [], []);
                (next, doc, fresh) = (plan.Text, parse(plan.Text), true);
                brought[scope] = (brings, playedAs = plan.Names.First(n => n.From == brings).To);
                if (part.Sound?.SetSong is { } fromSet) origins[playedAs] = fromSet;
                remarks.AddRange(TakeOrigin.Lines(plan, brings));
            }

            string? existing = earlier?.Clip ?? (playedAs is null ? ClipFor(doc, spec, part, chosen, clips, sounds) : null);
            Job job = new(doc, next, part, replace, bendRange, earlier?.Entries ?? [], sounds) { PlayedAs = playedAs, Fresh = fresh };
            (string? Text, string? Error, WrittenClip? Clip) done = AddTo(job, existing, remarks);
            if (done.Text is null && existing is not null)
            {
                remarks.Add($"{existing} could not take the notes ({done.Error?.TrimEnd('.')}); they are in a new clip.");
                done = AddTo(job with { Earlier = [] }, null, remarks);
            }

            if (done.Text is null || done.Clip is null) return new TakeWritten(null, done.Error ?? "The take could not be written.", [], []);
            next = done.Text;
            clips.Add(done.Clip);
        }

        AmpleDocument? made = brought.Count == 0 ? null : parse(next);
        return new TakeWritten(next, null, clips, remarks) { Brought = [.. brought.Values.Select(b => (b.There, b.Here, made!.Blocks.First(n => n.Name == b.Here).Type))], Origins = origins };
    }

    private static BlockNode? ClipOf(AmpleDocument doc, string? name) => doc.Blocks.FirstOrDefault(b => b.Name == name && b.Type == "midi-clip");

    private static List<BlockNode> PlayersOf(AmpleDocument doc, string clip) => [.. doc.Blocks.Where(b => b.Froms.Any(f => !f.Disabled && f.Block == clip))];

    // the chosen clip takes the drums when it plays a drums block, the melody when it does not
    private static string? ClipFor(AmpleDocument doc, SpecData spec, KeptPart part, string? chosen, List<WrittenClip> taken, TakeSounds? sounds)
    {
        if (part.Own) return null;   // its hits are the pattern of a block of their own
        BlockNode? clip = ClipOf(doc, chosen);
        // a chosen clip that another instrument plays would give the take another sound than it was heard with
        if (clip is not null && sounds is not null && LiveSounds.PlayerOf(doc, clip.Name) is { } plays && plays.Name != sounds.Of(doc, part).Block) clip = null;
        if (clip is null) return sounds is null ? null : ClipUnder(doc, spec, part, taken, sounds);
        if (taken.Any(t => t.Clip == clip.Name)) return null;
        bool drums = PlayersOf(doc, clip.Name).Any(b => IsDrums(doc, b));
        return drums == (part.Target == LiveTarget.Drums) && Writable(doc, clip) && OffsetOf(clip, part, doc.Project) is not null ? clip.Name : null;
    }

    // the one clip of plain notes that the block that sounded plays: the notes go into it when nothing else plays it and nothing of it comes twice (the rule of Nectar)
    private static string? ClipUnder(AmpleDocument doc, SpecData spec, KeptPart part, List<WrittenClip> taken, TakeSounds sounds)
    {
        if (part.Lanes.Count > 0 || doc.Blocks.FirstOrDefault(b => b.Name == sounds.Of(doc, part).Block) is not { Type: not "drums" } block || block.Parts.Count > 0) return null;
        string? input = (doc.Spec ?? spec).Templates.TryGetValue(block.Type, out TemplateSpec? template) ? template.Inputs.FirstOrDefault(i => i.Type == "midi")?.Name : null;
        if (ClipOf(doc, block.Froms.FirstOrDefault(f => !f.Disabled && f.Input == input)?.Block) is not { Parts.Count: <= 1 } clip) return null;
        bool alone = !clip.Skipped && PlayersOf(doc, clip.Name).Count == 1 && !taken.Any(t => t.Clip == clip.Name) && Value(clip, "loop") is "" or "off";
        return alone && Writable(doc, clip) && OffsetOf(clip, part, doc.Project) is not null ? clip.Name : null;
    }

    private static bool IsDrums(AmpleDocument doc, BlockNode player) => player.Type is "drums" or "drum-voice" || GmVoice.For(doc, player.Name) is { Drum: true };

    // a synth or a sampler with sections plays the pressure of a note only through a route (mod { from pressure ... })
    private static bool PlaysPressure(BlockNode player) => player.Type is "synth" or "sampler" && player.Sections.Any(Routes);

    private static bool Routes(SectionNode section) =>
        section.Parameters.Any(p => p.Name == "from" && p.Value.Split(' ', StringSplitOptions.RemoveEmptyEntries).Contains("pressure")) || section.Sections.Any(Routes);

    // a clip with notes in ticks, notes from a formula, or a melody or chords (which notes would silence) is left alone
    private static bool Writable(AmpleDocument doc, BlockNode clip)
    {
        string notes = Value(clip, "notes");
        // where the meter changes, the bars before the clip are not as long as those it plays: a place of the song is then no place in its notes
        if (ClipWindow.Hidden(clip) > 0 && !ClipBars.Of(doc.Project, clip).Same) return false;
        if (clip.Flags.Contains("lock")) return false;
        if (Value(clip, "ppq") is { Length: > 0 } ppq && ppq != "1000000") return false;
        if (notes.Length == 0) return Value(clip, "melody").Length == 0 && Value(clip, "chords").Length == 0;
        return !IsFormula(notes);
    }

    private static bool IsFormula(string notes) =>
        notes.Contains("|>", StringComparison.Ordinal) || NotePipeline.IsExpression(notes) || NotePipeline.IsPropertyExpression(notes);

    private static string Value(BlockNode block, string name) => block.Parameters.LastOrDefault(p => p.Name == name)?.Value.Trim().Trim('"') ?? string.Empty;

    // the beat of the song a clip starts at for a take in the song; null when the clip does not play there
    private static double? OffsetOf(BlockNode clip, KeptPart part, ProjectInfo? project)
    {
        if (!part.InSong || clip.Parts.Count == 0) return 0;
        bool plays = clip.Parts.Any(p => part.From >= SongPlaces.QuartersAt(project, p.At) - 1e-9 && part.From < SongPlaces.QuartersAt(project, p.At + p.Length));
        return plays ? SongPlaces.QuartersAt(project, clip.Parts.Min(p => p.At)) : null;   // the time of a block starts at its first part, also for the later ones
    }

    private (string? Text, string? Error, WrittenClip? Clip) AddTo(Job job, string? existing, List<string> remarks)
    {
        BlockNode? clip = ClipOf(job.Doc, existing);
        (int at, bool placed) = PlaceIn(job.Doc, job.Part, clip);
        // the bars of the clip, from where it starts: a later meter gives them other lengths
        RollBars bar = RollBars.Of(job.Doc.Project, clip ?? (placed ? new BlockNode { Parts = { new Part(at, 1, string.Empty) } } : null));
        double begins = clip is not null ? OffsetOf(clip, job.Part, job.Doc.Project) ?? 0 : placed ? SongPlaces.QuartersAt(job.Doc.Project, at) : 0;
        // the bars that the clip hides at its start are in front of the place where it begins (ClipWindow), and are not in its length
        int hidden = clip is null ? 0 : ClipWindow.Hidden(clip);
        double offset = begins - bar.Start(hidden + 1);
        double from = job.Part.From - offset, to = job.Part.To - offset;
        List<string> said = [];
        bool drums = job.Part.Target == LiveTarget.Drums;
        List<BlockNode> players = clip is null ? [] : PlayersOf(job.Doc, clip.Name);
        (string? Block, TakeFont Font)? sound = job.Sounds?.Of(job.Doc, job.Part);
        if (job.PlayedAs is { } here && sound is { } there) sound = (here, there.Font);
        if (players.Count == 0) players = PlayedOn(job.Doc, sound is { } heard ? heard.Block : job.Part.Block);
        bool all = players.Count == 0 || players.Any(b => ClipControlSyntax.PlaysAll.Contains(b.Type));
        KeptLane? sustain = drums || all ? null : job.Part.Lanes.FirstOrDefault(l => l.Number == 64);
        IReadOnlyList<KeptNote> notes = job.Part.Notes;
        if (sustain is not null)
        {
            notes = Pedalled(notes, sustain, job.Part.To);
            said.Add("The pedal is in the length of the notes.");
        }

        (List<RollNote> had, List<string> unread) = NotesText.Parse(clip is null ? string.Empty : Value(clip, "notes"));
        HashSet<string> earlier = [.. job.Earlier];
        had.RemoveAll(n => earlier.Contains(NotesText.Entry(n)));
        if (job.Replace) had = Outside(had, from, to, bar);
        List<RollNote> added = Pieces(notes, offset, bar, had, unread);
        int needed = added.Max(n => n.Bar);
        if (needed > MaxBars) return (null, $"A clip holds {MaxBars} bars and the take ends in bar {needed}.", null);

        List<(string Name, string Value)> values = [("notes", "\"" + NotesText.Format(had.Concat(added), unread) + "\"")];
        needed -= hidden;
        if (needed > LengthOf(clip)) values.Add(("bars", needed.ToString(CultureInfo.InvariantCulture)));
        bool after = had.Any(n => NotesText.Start(n, bar) >= to);
        List<KeptLane> lanes = [.. job.Part.Lanes.Where(l => l.Number != 64 || (all && !drums))
            .Select(l => l with { Points = [.. l.Points.Select(p => (p.Beat - offset, p.Value))] })];
        // the block that plays the clip decides how fine a level can be written: gm takes the controller as it is, most others hundredths of a dB
        bool raw = players.Count > 0 && players.TrueForAll(b => ClipControlSyntax.PlaysAll.Contains(b.Type));
        bool fine = players.Count > 0 && !all && !players.Exists(b => b.Sections.Count > 0);
        Levels levels = raw ? Levels.Raw : fine ? Levels.Fine : Levels.Whole;
        values.AddRange(Curves(clip, lanes, from, to, after, bar, job.BendRange, levels, said));
        if (!all && lanes.Any(l => l.Number != TakeLane.Bend && !ClipControlSyntax.EveryInstrument.Contains(ClipCurve.ParameterOf(l.Number).Name)))
        {
            said.Add("Only a gm block plays every controller of a clip.");
        }

        if (notes.Any(n => n.Marks.Length > 0) && !players.Any(PlaysPressure))
        {
            said.Add("The pressure is in the notes, but the built sound does not play it: that takes a synth or sampler with a route from pressure.");
        }

        double off = notes.Max(n => n.PressureError);
        if (off >= LargeError) said.Add($"The pressure was simplified: up to {Math.Round(off).ToString(CultureInfo.InvariantCulture)} % off.");
        if (sound is null && drums && players.TrueForAll(b => b.Type == "drums"))
        {
            said.Add("A drums block does not play the notes of a clip: use a drum-voice, gm or sampler block.");
        }

        string name = clip?.Name ?? NewName(job.Doc, job.Part.Own ? "pads-notes" : drums ? "drums-notes" : "played-notes");
        (string? written, string? error) = clip is null ? Added(job, name, values) : Edits.WithParameters(job.Doc, job.Text, name, values, parse, spec);
        if (written is null) return (null, error, null);
        if (clip?.Parts is [var only] && needed > only.Length && only.At + needed - 1 <= Edits.LastBar(job.Doc))
        {
            // the take goes on after the end of the clip: its place gets as long as its notes
            EditResult longer = Edits.SetParts(parse(written), name, [only with { Length = needed, Auto = false }]);
            if (longer.Ok) written = Edits.Apply(written, longer.Edits);
        }

        if (clip is null && placed)
        {
            int last = Math.Max(needed, bar.Count(to));
            EditResult place = Edits.SetParts(parse(written), name, [new Part(at, last, string.Empty)]);
            if (!place.Ok) return (null, place.Error, null);
            written = Edits.Apply(written, place.Edits);
        }

        if (sound is { } played)
        {
            BlockNode made = ClipOf(parse(written), name)!;
            int bars = made.Parts.Count > 0 ? made.Parts.Max(p => p.At + p.Length) - at : LengthOf(made);
            PlayedTake take = new(drums, played.Block, played.Font, at, bars, placed, lanes.Count > 0)
            {
                Hits = HitsOf(job, notes, begins, bar, played.Block),
                KitGain = ClipBlock(job.Doc, played.Block) is { Type: "drums" } kit ? LiveSounds.KitGain(kit, job.Doc) : 0,
            };
            SongEditContext context = new(spec, parse, noteOptions);
            string? differs = job.Fresh ? null : TakeHome.PlanOf(parse(written), spec, name, take).Differs;
            SongEditResult home = job.Fresh ? TakeHome.Feed(written, context, name, played.Block!, take) : TakeHome.Connect(written, context, name, take);
            if (home.Text is null) return (null, home.Error, null);
            written = home.Text;
            if (job.Fresh) differs = home.Summary;
            if (!string.IsNullOrEmpty(differs)) said.Add(differs);
            (written, string? mapped) = WithMap(written, name, played.Block, notes, added);
            if (mapped is not null) said.Add(mapped);
        }

        remarks.AddRange(said.Where(s => !remarks.Contains(s)));
        return (written, null, new WrittenClip(job.Part.Target, name, [.. added.Select(NotesText.Entry)]) { Sound = job.Part.Sound?.Key, Own = job.Part.Own });
    }

    // the keys of a drum-voice that the build reads as another voice, or as none, go into its map: what was played is what is built, also when the block gets more voices later
    private (string Text, string? Said) WithMap(string text, string clip, string? sounded, IReadOnlyList<KeptNote> notes, IReadOnlyList<RollNote> written)
    {
        AmpleDocument doc = parse(text);
        if (ClipBlock(doc, sounded) is not { Type: "drum-voice" } || DrumsOf(doc, clip) is not { } player) return (text, null);
        if (DrumKeys.OfBlock(player, ProjectRoot, DrumKitSources.VoiceBlocks(doc.Blocks)) is not { } keys) return (text, null);
        string had = Value(player, "map");
        if (!DrumNoteMap.TryParse(had, out IReadOnlyDictionary<int, string> map, out _)) return (text, null);
        int[] other = [.. notes.Select(n => Math.Clamp(n.Pitch, 0, 127)).Distinct().Order().Where(p => keys.Names[p] is { } voice && voice != DrumNoteMap.VoiceOf(p, map))];
        if (other.Length == 0) return (text, null);
        // an entry that is there stays: it is what the person wrote
        int[] free = [.. other.Where(p => !map.ContainsKey(p))];
        string added = string.Join("; ", free.Select(p => p.ToString(CultureInfo.InvariantCulture) + "=" + keys.Names[p]));
        (string? next, string? error) = added.Length == 0 ? (null, "its map gives them another voice.")
            : Edits.WithParameters(doc, text, player.Name, [("map", "\"" + (map.Count > 0 ? had.TrimEnd(' ', ';', ',') + "; " : string.Empty) + added + "\"")], parse, spec);
        if (next is not null) return (next, $"{player.Name}: map {added}{Woken(doc, player, clip, [.. free], written)}.");
        string silent = string.Join(", ", other.Select(p => p.ToString(CultureInfo.InvariantCulture)));
        return (text, $"{player.Name} does not play the notes {silent} in the song: {error}");
    }

    // The map counts for every note of the block, so notes that were there and were silent are heard from now on: how many. What a formula makes, and what is no list of notes, is not
    // counted here: the number is a least one then, and without a number the line says that there may be some.
    private static string Woken(AmpleDocument doc, BlockNode player, string clip, HashSet<int> pitches, IReadOnlyList<RollNote> take)
    {
        int count = 0;
        bool sure = true;
        HashSet<string> seen = [];
        Queue<string> next = new(player.Froms.Where(f => !f.Disabled).Select(f => f.Block));
        while (next.TryDequeue(out string? name))
        {
            if (!seen.Add(name) || ClipBlock(doc, name) is not { Type: "midi-clip" } from)
            {
                sure = false;   // a clip that is heard twice, or a block that makes notes of its own
                continue;
            }

            if (from.Skipped) continue;
            string notes = Value(from, "notes");
            string[] parts = [.. doc.Blocks.Where(b => b.Type == "midi-clip" && b.Name != name && Joins(from, b.Name)).Select(b => b.Name)];
            if (parts.Length > 0 && OnlyJoins(notes, parts))
            {
                foreach (string part in parts) next.Enqueue(part);
                continue;
            }

            if (notes.Length == 0 ? Value(from, "melody").Length > 0 || Value(from, "chords").Length > 0 : IsFormula(notes))
            {
                sure = false;
                continue;
            }

            (List<RollNote> had, List<string> unread) = NotesText.Parse(notes);
            sure &= unread.Count == 0;
            int hidden = ClipWindow.Hidden(from);   // what the clip hides is not heard, also with the new map
            List<string> own = name == clip ? [.. take.Select(NotesText.Entry)] : [];
            // a tied note is one, however many bars it is written in
            count += had.Where(n => n.Bar > hidden && pitches.Contains(n.Pitch) && !own.Remove(NotesText.Entry(n)))
                .Select((n, i) => TieOf(n) is { } tie ? (n.Pitch, tie) : (n.Pitch, "#" + i)).Distinct().Count();
        }

        if (count == 0) return sure ? string.Empty : "; notes that were silent may now play";
        return (sure ? "; " : "; at least ") + (count == 1 ? "1 note that was silent now plays" : count.ToString(CultureInfo.InvariantCulture) + " notes that were silent now play");
    }

    // whether the notes of a clip are those of other clips, each one time, put together and moved in time: then no pitch and no number of notes is another one
    private static bool OnlyJoins(string notes, IEnumerable<string> parts)
    {
        foreach (string source in parts.Select(p => Edits.Quote(p) + ".notes").OrderByDescending(s => s.Length))
        {
            string[] around = notes.Split(source);
            if (around.Length != 2) return false;
            notes = string.Join(' ', around);
        }

        foreach (string step in notes.Split("|>", StringSplitOptions.TrimEntries).Where(s => s.Length > 0))
        {
            string rest = step.StartsWith("merge(", StringComparison.Ordinal) ? step[6..].Trim() : step;
            if (rest.StartsWith("shift(", StringComparison.Ordinal)) rest = rest[(rest.IndexOf(')', StringComparison.Ordinal) + 1)..];
            if (rest.Trim(' ', ')').Length > 0) return false;
        }

        return true;
    }

    // the drum-voice a clip feeds, by itself or through a clip that joins it with another one
    private static BlockNode? DrumsOf(AmpleDocument doc, string clip)
    {
        HashSet<string> seen = [clip];
        Queue<string> next = new(seen);
        while (next.TryDequeue(out string? from))
        {
            foreach (BlockNode reader in doc.Blocks.Where(b => !b.Skipped && (b.Froms.Any(f => !f.Disabled && f.Block == from) || (b.Type == "midi-clip" && Joins(b, from)))))
            {
                if (reader.Type == "drum-voice") return reader;
                if (reader.Type == "midi-clip" && seen.Add(reader.Name)) next.Enqueue(reader.Name);
            }
        }

        return null;
    }

    // whether the notes of a clip come from another one: "old.notes" is not "very-old.notes"
    private static bool Joins(BlockNode clip, string from)
    {
        string notes = Value(clip, "notes"), source = Edits.Quote(from) + ".notes";
        for (int at = notes.IndexOf(source, StringComparison.Ordinal); at >= 0; at = notes.IndexOf(source, at + 1, StringComparison.Ordinal))
        {
            if (at == 0 || !(char.IsLetterOrDigit(notes[at - 1]) || notes[at - 1] is '-' or '_' or '.')) return true;
        }

        return false;
    }

    // the hits by the voice that sounded, for a kit that plays a pattern
    private static List<TakeHit> HitsOf(Job job, IReadOnlyList<KeptNote> notes, double offset, RollBars bar, string? block)
    {
        List<TakeHit> hits = [];
        if (ClipBlock(job.Doc, block) is not { Type: "drums" } kit) return hits;
        foreach (KeptNote n in notes)
        {
            double start = Math.Max(0, n.Start - offset);
            int at = bar.BarOf(start);
            if (job.Sounds!.Voice(kit, n.Pitch) is { } voice) hits.Add(new TakeHit(at, (start - bar.Start(at)) / bar.Beats(at), voice, n.Velocity));
        }

        return hits;
    }

    private static BlockNode? ClipBlock(AmpleDocument doc, string? name) => doc.Blocks.FirstOrDefault(b => b.Name == name);

    // the bars of a clip; a clip that does not write them has the bars of the template, a new clip none yet
    private static int LengthOf(BlockNode? clip)
    {
        if (clip is null) return 0;
        return int.TryParse(UnitValues.Bare(Value(clip, "bars"), "bars"), NumberStyles.None, CultureInfo.InvariantCulture, out int bars) ? bars : DefaultBars;
    }

    private (string? Text, string? Error) Added(Job job, string name, List<(string Name, string Value)> values)
    {
        EditResult added = Edits.AddBlock(job.Doc, spec, "midi-clip", name);
        if (!added.Ok) return (null, added.Error);
        string text = Edits.Apply(job.Text, added.Edits);
        return Edits.WithParameters(parse(text), text, name, values, parse, spec);
    }

    private static List<BlockNode> PlayedOn(AmpleDocument doc, string? block) => [.. doc.Blocks.Where(b => b.Name == block && b.Type != "midi-clip")];

    private static string NewName(AmpleDocument doc, string wanted)
    {
        HashSet<string> taken = [.. doc.Blocks.Select(b => b.Name)];
        string name = wanted;
        for (int i = 2; taken.Contains(name); i++) name = wanted + "-" + i.ToString(CultureInfo.InvariantCulture);
        return name;
    }

    // the notes that begin outside a range; a tied note goes or stays as a whole
    private static List<RollNote> Outside(List<RollNote> notes, double from, double to, RollBars bar)
    {
        Dictionary<(string Tie, int Pitch), double> starts = [];
        foreach (RollNote n in notes)
        {
            if (TieOf(n) is not { } tie) continue;
            double start = NotesText.Start(n, bar);
            starts[(tie, n.Pitch)] = starts.TryGetValue((tie, n.Pitch), out double first) ? Math.Min(first, start) : start;
        }

        return [.. notes.Where(n =>
        {
            double start = TieOf(n) is { } tie ? starts[(tie, n.Pitch)] : NotesText.Start(n, bar);
            return start < from - 1e-6 || start >= to - 1e-6;
        })];
    }

    // the tie of a note: its mark, or the last of nine fields
    private static string? TieOf(RollNote n) => NoteMarks.Get(n.Marks, "tie") ?? (n.Voice.Count(c => c == ':') == 4 ? n.Voice[(n.Voice.LastIndexOf(':') + 1)..] : null);

    // the language wants a note inside its bar: a longer one is written as tied pieces
    private static List<RollNote> Pieces(IReadOnlyList<KeptNote> notes, double offset, RollBars bar, List<RollNote> had, List<string> unread)
    {
        IEnumerable<string> marked = unread.Where(u => u.Contains(';', StringComparison.Ordinal)).Select(u => u[u.IndexOf(';', StringComparison.Ordinal)..]);
        IEnumerable<string?> ties = had.Select(TieOf).Concat(marked.Select(m => NoteMarks.Get(m, "tie")));
        int tie = ties.Select(t => int.TryParse(t, NumberStyles.None, CultureInfo.InvariantCulture, out int n) ? n : 0).DefaultIfEmpty(0).Max();
        List<RollNote> made = [];
        foreach (KeptNote n in notes)
        {
            double start = Math.Max(0, Math.Round(n.Start - offset, 6)), end = start + Math.Max(0.001, n.Length);
            int pitch = Math.Clamp(n.Pitch, 0, 127), velocity = Math.Clamp(n.Velocity, 1, 127);
            int first = bar.BarOf(start), last = bar.Count(end);
            if (last <= first || tie >= MaxTie)
            {
                double at = Math.Max(0, start - bar.Start(first));
                made.Add(new RollNote(first, at, Math.Round(Math.Min(end - start, bar.Beats(first) - at), 6), pitch, velocity, n.Marks));
                continue;
            }

            string mark = (++tie).ToString(CultureInfo.InvariantCulture);
            for (int b = first; b <= last; b++)
            {
                double from = Math.Max(start, bar.Start(b)), length = Math.Round(Math.Min(end, bar.Start(b + 1)) - from, 6);
                string marks = NoteMarks.With(b == first ? n.Marks : string.Empty, "tie", mark);   // the curves of a tied note are the ones of its first piece
                if (length > 0) made.Add(new RollNote(b, from - bar.Start(b), length, pitch, velocity, marks));
            }
        }

        return made;
    }

    // the notes as long as the pedal held them, for an instrument that does not follow the pedal
    private static List<KeptNote> Pedalled(IReadOnlyList<KeptNote> notes, KeptLane sustain, double to)
    {
        List<KeptNote> made = [];
        foreach (KeptNote n in notes)
        {
            double end = n.Start + n.Length, up = to;
            bool down = sustain.Initial >= 64;
            foreach ((double beat, int value) in sustain.Points)
            {
                if (beat <= end)
                {
                    down = value >= 64;
                    continue;
                }

                if (value >= 64) continue;
                up = beat;
                break;
            }

            if (down)
            {
                double again = notes.Where(x => x.Pitch == n.Pitch && x.Start > n.Start + 1e-6).Select(x => x.Start).DefaultIfEmpty(double.PositiveInfinity).Min();
                end = Math.Max(end, Math.Min(up, again));
            }

            made.Add(n with { Length = Math.Round(end - n.Start, 3) });
        }

        return made;
    }

    private static List<(string Name, string Value)> Curves(
        BlockNode? clip, IReadOnlyList<KeptLane> lanes, double from, double to, bool after, RollBars bar, double bendRange, Levels levels, List<string> said)
    {
        List<(string Name, string Value)> values = [];
        List<(int Number, string Value)>? raw = ClipControlSyntax.ParseCc(clip is null ? string.Empty : Value(clip, "cc"))?.ToList();
        bool rawMoved = false;
        foreach (KeptLane lane in lanes)
        {
            (string name, string unit) = ClipCurve.ParameterOf(lane.Number);
            if (unit == "db" && levels == Levels.Raw && (clip is null || Value(clip, name).Length == 0)) (name, unit) = ("cc", "raw");
            if (unit == "db" && levels == Levels.Fine) unit = ClipCurve.FineLevel;
            int steps = ClipCurve.StepsOf(unit);
            string written = name == "cc"
                ? raw?.FirstOrDefault(e => e.Number == lane.Number).Value ?? string.Empty
                : clip is null ? string.Empty : Value(clip, name);
            if ((name == "cc" && raw is null) || !ClipCurve.TryRead(written, bar, out List<CurvePoint> had, steps))
            {
                said.Add($"The {name} of the clip stays as it is written.");
                continue;
            }

            KeptLane own = lane;
            if (name == "bend") (had, own) = SameRange(clip, had, lane, bendRange, values);
            string text = ClipCurve.Write(ClipCurve.With(had, own, unit, from, to, after), bar, steps);
            if (name != "cc")
            {
                values.Add((name, text));
                continue;
            }

            raw!.RemoveAll(e => e.Number == lane.Number);
            raw.Add((lane.Number, text));
            rawMoved = true;
        }

        if (rawMoved)
        {
            values.Add(("cc", "\"" + string.Join(' ', raw!.Select(e => e.Number.ToString(CultureInfo.InvariantCulture) + "=" + e.Value)) + "\""));
        }

        return values;
    }

    // one bend range for the clip: the larger of its own and the wheel's, and both curves in it
    private static (List<CurvePoint> Had, KeptLane Lane) SameRange(
        BlockNode? clip, List<CurvePoint> had, KeptLane lane, double wheel, List<(string Name, string Value)> values)
    {
        int own = Math.Clamp((int)Math.Round(double.IsFinite(wheel) ? wheel : 2), 1, 48);
        bool set = int.TryParse(clip is null ? string.Empty : Value(clip, "bend_range"), NumberStyles.None, CultureInfo.InvariantCulture, out int given);
        int range = set ? Math.Clamp(given, 1, 48) : 2;
        int used = had.Count == 0 ? own : Math.Max(own, range);
        if (used != range)
        {
            values.Add(("bend_range", used.ToString(CultureInfo.InvariantCulture)));
            had = [.. had.Select(p => p with { Value = (int)Math.Round((double)p.Value * range / used, MidpointRounding.AwayFromZero) })];
        }

        return (had, Rescaled(lane, own, used));
    }

    // the same bend in another range
    private static KeptLane Rescaled(KeptLane lane, int from, int to)
    {
        if (from == to) return lane;
        int Scaled(int value) => Math.Clamp(8192 + (int)Math.Round((value - 8192.0) * from / to, MidpointRounding.AwayFromZero), 0, 16383);
        return lane with { Initial = Scaled(lane.Initial), Points = [.. lane.Points.Select(p => (p.Beat, Scaled(p.Value)))] };
    }
}
