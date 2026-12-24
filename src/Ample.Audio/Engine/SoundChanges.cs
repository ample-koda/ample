using Ample.Core.Abstractions;
using Ample.Language;

namespace Ample.Audio.Engine;

/// <summary>What a migration over one version rule does to the sound of a song.</summary>
public enum SoundChangeKind
{
    /// <summary>The rule changes no sound (a message, a syntax rule).</summary>
    None,

    /// <summary>The rule changes a sound, but the migration step writes the old word, so a migrated song sounds as before.</summary>
    Kept,

    /// <summary>The rule changes the sound of a migrated song where it applies; the migration says where and why.</summary>
    Changes,

    /// <summary>
    /// The rule gives a new sound where it applies, and the person chooses per block (owner, 2026-12-19): the migration keeps the old sound (writes the old word)
    /// unless the new sound is ticked for that block.
    /// </summary>
    Choice,
}

/// <summary>One block of a song whose sound a rule changes.</summary>
/// <param name="Block">The block name.</param>
/// <param name="Line">The 1-based line of the block.</param>
/// <param name="Certain">True when the sound will change; false when it can change (the rule could not see everything it needs).</param>
/// <param name="Detail">Why this block, in one sentence.</param>
public sealed record SoundChangeHit(string Block, int Line, bool Certain, string Detail);

/// <summary>One rule of a version step and what it does to the sound of a migrated song.</summary>
/// <param name="Key">The constant that holds the rule, as <c>Type.Name</c> (<c>AmpleVersions.FloatByTypeFrom</c>, <c>LlamaLimit.Legacy</c>).</param>
/// <param name="Version">The version that brings the rule.</param>
/// <param name="Kind">What a migration over the rule does to the sound.</param>
/// <param name="What">What sounds different, in one sentence.</param>
/// <param name="Why">Why the rule changed.</param>
public sealed record SoundChange(string Key, int Version, SoundChangeKind Kind, string What, string Why)
{
    /// <summary>Gets the blocks of a song the rule changes (read from the song before the migration); required for a <see cref="SoundChangeKind.Changes"/> or <see cref="SoundChangeKind.Choice"/> rule
    /// from <see cref="SoundChanges.ReportedSince"/> on.</summary>
    public Func<AmpleDocument, IReadOnlyList<SoundChangeHit>>? Find { get; init; }

    /// <summary>Gets the change in a few words, the line a row of the migration dialog shows first (<see cref="What"/> when empty).</summary>
    public string Headline { get; init; } = string.Empty;
}

/// <summary>
/// The sound changes of every version step, one entry per rule (owner, 2026-12-19: every version step declares its sound changes). The Studio shows them when a
/// song is migrated to ample 4 or later. <c>SoundChangesTests</c> fails when a version constant (<c>...From = N</c>), a legacy word (<c>ample-legacy-v...</c>) or a
/// version step has no entry here; a rule that changes nothing gets an entry with <see cref="SoundChangeKind.None"/>. A constant that only repeats another (<c>DrumKits.Legacy</c>
/// is <c>DrumKitCatalog.Legacy</c>) is listed in <see cref="Repeats"/>.
/// </summary>
public static class SoundChanges
{
    /// <summary>The first version whose migration shows its sound changes, and whose <see cref="SoundChangeKind.Changes"/> and <see cref="SoundChangeKind.Choice"/> rules
    /// must find their blocks.</summary>
    public const int ReportedSince = 4;

    // the reason of a rule whose migration step writes the old word, so a migrated song keeps its sound
    private const string KeptWhy = "The migration writes the old word, so the song keeps its sound.";

    /// <summary>Gets every rule, oldest version first.</summary>
    public static IReadOnlyList<SoundChange> All { get; } =
    [
        new("AmpleVersions.NotesOnlyFrom", 2, SoundChangeKind.None,
            "A song of ample 2 or later gets the note AMP1150 where a block reads differently, an older song the warning AMP1133.",
            "Messages only."),
        new("DefaultKeyword.From", 2, SoundChangeKind.None,
            "default after a setting reads as the template default; from ample 2 it names no block and no section.",
            "Syntax only."),
        new("NoteLines.From", 2, SoundChangeKind.None,
            "A note can be written on a line of its own (note A2 at 1:0 len 1 vel 100).",
            "Syntax only."),
        new("Statements.BraceEndsFrom", 2, SoundChangeKind.None,
            "A } ends a statement and free text is split at ;.",
            "Syntax only."),
        new("AmpleVersions.LegacyTies", 2, SoundChangeKind.Kept,
            "A synth, gm or midi-render joins tied pieces also a frame or two apart; the step writes ties ample-legacy-v0.1.32.",
            KeptWhy),
        new("ClipShorthand.LegacyLengths", 2, SoundChangeKind.Kept,
            "A fraction after a melody note is a note value; the step writes melody-lengths ample-legacy-v0.1.32.",
            KeptWhy),
        new("DrumKitCatalog.Legacy", 2, SoundChangeKind.Kept,
            "A drums block without kit plays ample-circuit; the step writes kit ample-legacy-v0.1.32.",
            KeptWhy),
        new("AmpleVersions.FloatAllFrom", 3, SoundChangeKind.Kept,
            "Takes are float between blocks; the step writes takes 16, or takes float ample-legacy-v0.2.2 for a song that said takes float.",
            KeptWhy),
        new("AmpleVersions.LegacyFloat", 3, SoundChangeKind.Kept,
            "takes float keeps every block float, not only mixer, bus, volume and synth with sections; the step writes the legacy word.",
            KeptWhy),
        new("AmpleVersions.PluginsOnByDefaultFrom", 3, SoundChangeKind.Kept,
            "Plugins are on unless the song says otherwise; the step writes plugins off for a song with plugin blocks.",
            KeptWhy),
        new("DistortionVersions.LegacyOversample", 3, SoundChangeKind.Kept,
            "The distortion shapes at 4x with filters; the step writes the old oversample word.",
            KeptWhy),
        new("DrumFeel.Legacy", 3, SoundChangeKind.Kept,
            "Every bar of a drums block follows swing and humanize; the step writes the old feel word.",
            KeptWhy),
        new("EffectWindow.Legacy", 3, SoundChangeKind.Kept,
            "An effect with a window reads it by default; the step writes the old word (no window).",
            KeptWhy),
        new("LlamaLimit.Legacy", 3, SoundChangeKind.Kept,
            "delay-llama limits cleanly; the step writes the soft knee word.",
            KeptWhy),
        new("MathReading.Legacy", 3, SoundChangeKind.Kept,
            "Expressions use the engine's own functions; the step writes the old math word.",
            KeptWhy),
        new("MidiMeter.Legacy", 3, SoundChangeKind.Kept,
            "MIDI blocks use the bar of the song's meter; the step writes the old meter word (four quarters).",
            KeptWhy),
        new("SequencerMeter.Legacy", 3, SoundChangeKind.Kept,
            "The gm channels of a sequencer use the bar of the song's meter; the step writes the old meter word (four quarters).",
            KeptWhy),
        new("PhysicalTuning.Legacy", 3, SoundChangeKind.Kept,
            "Physical models tune exactly; the step writes the old tuning word.",
            KeptWhy),
        new("SetTuning.Legacy", 3, SoundChangeKind.Kept,
            "Sample sets tune exactly; the step writes the old tuning word.",
            KeptWhy),
        new("AmpleVersions.FloatByTypeFrom", 4, SoundChangeKind.Choice,
            "An eq, bitcrusher, moving filter, deesser, width or duck after a 16-bit input makes a float take, and a stretch with a speed curve or a pitch with"
                + " repsycho or a semitone curve takes its float path; ample 3 keeps 16 bit there.",
            "Ample 4 makes these effects float by type, as every other effect, so they no longer round to 16-bit steps.")
        {
            Find = FloatByTypeHits,
            Headline = "Float take instead of a 16-bit take",
        },
        new("AmpleVersions.PizzicatoOctaveFrom", 4, SoundChangeKind.Choice,
            "A bass, piano or guitar block that plays vsco-2-ce/violin-pizzicato (or a project copy of it) sounds one octave lower: at the written note.",
            "Its 11 files sound one octave above their names (g2.wav holds G3; issue 2576). Ample 3 played the names as written, so the set sounded an octave high."
                + " A sequencer channel with tuning=exact that plays it changes too.")
        {
            Find = ShiftedSetHits,
            Headline = "Pizzicato plays one octave lower",
        },
        new("AmpleVersions.FloatInputLegacy", 4, SoundChangeKind.Kept,
            "takes ample-legacy-v0.3.0 keeps the float rule of ample 3 for one block (16 bit after a 16-bit input).",
            "The word the migration writes for a block that keeps its old sound."),
        new("AmpleMigration.VariantsGoneFrom", 4, SoundChangeKind.None,
            "A variants block is refused (AMP2118); the migration removes it.",
            "A variants block made no sound: it only listed takes to choose from."),
        new("RoomCurves.FollowsFrom", 4, SoundChangeKind.Choice,
            "A delay or reverb with a curve on its time, feedback, size or decay, or a distortion with a curve on its mix, follows the curve on a float take; ample 3 "
            + "played the block's default value there (a distortion at 100 %).",
            "The float path of ample 3 left these curves out; the 16-bit path always followed them.")
        {
            Find = RoomCurveHits,
            Headline = "Delay, reverb or distortion follows its curve",
        },
        new("RoomCurves.Legacy", 4, SoundChangeKind.Kept,
            "curves ample-legacy-v0.3.0 keeps the float reading of ample 3 for one delay, reverb or distortion (a parameter with a curve plays the default value).",
            "The word the migration writes for a block that keeps its old sound."),
        new("SequencerMeter.SongFrom", 4, SoundChangeKind.Choice,
            "The tone, sample and llama notes, the bends and the formula rows of a sequencer in a song that is not in 4/4 fall on the beats of the bar.",
            "Ample 3 squeezed four quarters into every bar of these channels: in 3/4 beat 1 came at three quarters of a beat, and drifted from the gm channels.")
        {
            Find = SequencerMeterHits,
            Headline = "Sequencer notes fall on the beats of the bar",
        },
        new("SequencerMeter.Legacy030", 4, SoundChangeKind.Kept,
            "meter ample-legacy-v0.3.0 keeps the bar of ample 3 for one sequencer (four quarters, whatever the meter).",
            "The word the migration writes for a block that keeps its old sound."),
        new("AmpleVersions.CurveCallSpaceFrom", 4, SoundChangeKind.Choice,
            "A curve call with a space before its bracket (gain auto (1:-3, 5:-6), also lfo, env, fadein and fadeout) is a curve from ample 4; ample 3 gave no error and played it "
            + "as no curve (the default of the parameter, or the number at the start of the text).",
            "The space is only layout: the call is the same with or without it. The renderers of ample 3 looked for the name straight followed by a bracket.")
        {
            Find = CurveCallHits,
            Headline = "A curve written with a space is a curve",
        },
        new("CurveCalls.Legacy", 4, SoundChangeKind.Kept,
            "curve-calls ample-legacy-v0.3.0 keeps the reading of ample 3 in one block (a curve call with a space before its bracket is no curve).",
            "The word the migration writes for a block that keeps its old sound."),
        new("Vst3Host.FixedFrom", 4, SoundChangeKind.Choice,
            "A VST3 plugin is hosted right from ample 4: it is the instrument or the effect it says it is, its sound output is switched on and its knobs reach it. In ample 3 "
            + "an instrument that takes notes was an effect and an effect an instrument, so a block may need the other block type.",
            "The host of ample 3 had the numbers for sound and for notes the wrong way round and did not connect the two halves of a plugin.")
        {
            Find = Vst3HostHits,
            Headline = "A VST3 plugin is hosted right",
        },
        new("Vst3Host.Legacy", 4, SoundChangeKind.Kept,
            "vst3-host ample-legacy-v0.3.1 keeps the VST3 host of ample 3 for one block.",
            "The word the migration writes for a block that keeps its old sound."),
        new("LoopCount.ExactFrom", 4, SoundChangeKind.Choice,
            "loop N in a clip whose notes are a pipeline plays the notes N times. In ample 3 it played them N times N, as far as the clip was long: loop 2 played four times.",
            "The build of ample 3 wrote the notes of the pipeline with the loop in them and then looped them again. A clip with written notes was right.")
        {
            Find = LoopCountHits,
            Headline = "loop N plays N times",
        },
        new("LoopCount.Legacy", 4, SoundChangeKind.Kept,
            "loop-count ample-legacy-v0.3.1 keeps the N times N of ample 3 for one clip.",
            "The word the migration writes for a clip that keeps its old sound."),
        new("TiedBends.JoinsFrom", 4, SoundChangeKind.Choice,
            "The bend of a note lies on its note: over a bar line it is one glide over the whole note, and in a song that is not in 4/4 it starts and ends with the note. In ample 3 it "
            + "began again at the bar line, and in 3/4 it came too early and was too short.",
            "A note over a bar line is written as tied pieces with the same bend, and ample 3 bent every piece by itself; it counted four quarters in every bar for the bends of a clip.")
        {
            Find = doc => TiedBendHits(doc, null),
            Headline = "A bend lies on its note",
        },
        new("TiedBends.Legacy", 4, SoundChangeKind.Kept,
            "bends ample-legacy-v0.3.1 keeps the reading of ample 3 in one midi-clip or sequencer (every tied piece bends from its own pitch, "
            + "and the bends of a clip count four quarters in every bar).",
            "The word the migration writes for a block that keeps its old sound."),
        new("ClipLevels.ExactFrom", 4, SoundChangeKind.Choice,
            "A volume or expression with decimals in a midi-clip (volume -3.5) counts for a gm and a midi-render from ample 4. Ample 3 skipped such a number there without "
            + "a message, so the clip played at 0 dB.",
            "Those blocks read whole numbers only; every other instrument followed the decimals.")
        {
            Find = ClipLevelHits,
            Headline = "A volume with decimals counts",
        },
        new("ClipLevels.DrawnFrom", 4, SoundChangeKind.Choice,
            "A random(...) or walk(...) as the volume, expression or pan of a midi-clip moves every instrument from ample 4. Ample 3 followed it in a gm and a midi-render "
            + "only; the others played 0 dB, or in the centre, without a message. A call that is no curve is an error from ample 4 in every controller of the clip.",
            "The sound of the other instruments was turned down by auto, lfo and env only.")
        {
            Find = DrawnLevelHits,
            Headline = "A random volume or pan moves every instrument",
        },
        new("ClipLevels.DrawnLegacy", 4, SoundChangeKind.Kept,
            "level-curves ample-legacy-v0.3.1 keeps the reading of ample 3 in one midi-clip (only a gm and a midi-render follow a random volume, expression or pan).",
            "The word the migration writes when one block followed the level and another did not; otherwise it writes the 0 that sounded."),
        new("ClipLevels.Legacy", 4, SoundChangeKind.Kept,
            "level-decimals ample-legacy-v0.3.1 keeps the reading of ample 3 in one midi-clip (a gm and a midi-render skip a volume or expression with decimals).",
            "The word the migration writes when another block does follow the level; otherwise it writes the 0 that sounded."),
        new("SetTuning.Legacy030", 4, SoundChangeKind.Kept,
            "tuning ample-legacy-v0.3.0 keeps the set tuning of ample 3 (vsco-2-ce/violin-pizzicato as named).",
            "A word for a song that wants the old pitch of the set."),
        new("AmpleVersions.FailUncaughtFrom", 4, SoundChangeKind.None,
            "A fail in an audio process is caught by no try; a require is. The migration writes require where a catch must stay.",
            "A check: a song that builds sounds as before."),
        new("AmpleVersions.LegacyKitSpellingWarnsFrom", 4, SoundChangeKind.None,
            "kit builtin and kit kit/tape give the warning AMP1156; they play the same kit as kit ample-circuit.",
            "Messages only."),
        new("AmpleVersions.TimelineFrom", 4, SoundChangeKind.None,
            "A song can change its tempo and its meter later on (tempo 140 at 17, meter 7/8 at 9). An older song that says so is refused (AMP7132).",
            "New syntax: an older song that builds has one tempo and one meter, and both read as before."),
    ];

    /// <summary>Gets the constants that only repeat another one (<c>public const string Legacy = DrumKitCatalog.Legacy</c>), with the key of the one they repeat.</summary>
    public static IReadOnlyDictionary<string, string> Repeats { get; } = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["DrumKits.Legacy"] = "DrumKitCatalog.Legacy",
        ["TieJoin.Legacy"] = "AmpleVersions.LegacyTies",
    };

    /// <summary>The rules of the steps after <paramref name="from"/> up to and including <paramref name="to"/>.</summary>
    /// <param name="from">The version of the song.</param>
    /// <param name="to">The version it is migrated to.</param>
    /// <returns>The rules, oldest first.</returns>
    public static IReadOnlyList<SoundChange> Between(int from, int to) => [.. All.Where(c => c.Version > from && c.Version <= to)];

    /// <summary>The blocks of a song whose sound changes when it is migrated to <paramref name="to"/>.</summary>
    /// <param name="doc">The song before the migration.</param>
    /// <param name="to">The version it is migrated to.</param>
    /// <param name="sequenceBends">What a host that knows the project says about the notes of a sequencer (<see cref="SequencerBends.Resolver"/>), or null.</param>
    /// <returns>One row per rule and block, in the order of the rules and the song.</returns>
    public static IReadOnlyList<(SoundChange Change, SoundChangeHit Hit)> Rows(AmpleDocument doc, int to, Func<BlockNode, SongFacts, bool?>? sequenceBends = null)
    {
        ArgumentNullException.ThrowIfNull(doc);
        List<(SoundChange, SoundChangeHit)> rows = [];
        foreach (SoundChange change in Between(AmpleVersions.Of(doc), to).Where(c => c.Kind is SoundChangeKind.Changes or SoundChangeKind.Choice && c.Find is not null))
        {
            IReadOnlyList<SoundChangeHit> hits = change.Key == "TiedBends.JoinsFrom" ? TiedBendHits(doc, sequenceBends) : change.Find!(doc);
            foreach (SoundChangeHit hit in hits) rows.Add((change, hit));
        }

        return rows;
    }

    // ample 4 (SequencerMeter.SongFrom): a sequencer of a song that is not in 4/4. Whether it has channels with notes is in its file, which is not read here:
    // a sequence in the song that has only drums and loops is left out, one in a file may change
    private static List<SoundChangeHit> SequencerMeterHits(AmpleDocument doc)
    {
        // song-clock-ok: a song of ample 3 or older has one meter (later entries are ample 4)
        double beats = doc.Project?.BeatsPerBar ?? 4.0;
        if (beats == 4.0) return [];
        int version = AmpleVersions.Of(doc);
        List<SoundChangeHit> hits = [];
        foreach (BlockNode block in doc.Blocks.Where(b => !b.Skipped && SequencerMeter.Types.Contains(b.Type)))
        {
            if (SequencerMeter.FollowsSong(block, version) || !SequencerMeter.FollowsSong(block, SequencerMeter.SongFrom)) continue;
            string? embedded = block.Parameters.LastOrDefault(p => p.Name == "sequence")?.Value;
            if (string.IsNullOrWhiteSpace(embedded))
            {
                hits.Add(new SoundChangeHit(block.Name, block.Line + 1, false, "Its sequence is in a file: its notes move when it has channels with notes (not only drums and loops)."));
                continue;
            }

            try
            {
                if (SequenceFile.Parse(embedded).Channels.Any(c => c.Type is "notes" or "bass" or "piano" or "llama" or "gm"))
                {
                    hits.Add(new SoundChangeHit(block.Name, block.Line + 1, true, "Its notes come on the beats of the bar; ample 3 squeezed four quarters into it."));
                }
            }
            catch (AmpleException)
            {
                hits.Add(new SoundChangeHit(block.Name, block.Line + 1, false, "Its sequence cannot be read yet, so what changes is not known."));
            }
        }

        return hits;
    }

    // ample 4 (RoomCurves.FollowsFrom): a delay or reverb without sections, or a distortion, that has a curve on a parameter of RoomCurves.Parameters,
    // makes a float take and reads as ample 3 (not written to follow); its curve is heard from ample 4 on
    private static List<SoundChangeHit> RoomCurveHits(AmpleDocument doc)
    {
        int version = AmpleVersions.Of(doc);
        FloatMode song = TakePrecision.ModeOf(doc.Project?.FloatTakes == true, doc.Project?.FloatAll == true);
        List<SoundChangeHit> hits = [];
        foreach (BlockNode block in doc.Blocks.Where(b => !b.Skipped && RoomCurves.TakesLine(b)))
        {
            int before = AmpleVersions.OfBlock(block, version);
            // a spaced curve is a curve in the new sound, so it counts
            if (RoomCurves.Follows(block, before) || !RoomCurves.Follows(block, RoomCurves.FollowsFrom) || !RoomCurves.HasCurve(CurveCalls.NewView(block))
                || !Makes(block, song)) continue;
            string names = string.Join(" and ", RoomCurves.Parameters(block.Type));
            hits.Add(new SoundChangeHit(block.Name, block.Line + 1, true, $"It has a curve on its {names}: ample 3 played the default value on a float take, ample 4 follows it."));
        }

        return hits;
    }

    // ample 4 (LoopCount.ExactFrom): a clip with a pipeline and loop N. The length of its notes is known after the pipeline is worked out only, so it may change: a clip that is not longer
    // than N bars has no room for a play too many
    private static List<SoundChangeHit> LoopCountHits(AmpleDocument doc)
    {
        int version = AmpleVersions.Of(doc);
        List<SoundChangeHit> hits = [];
        foreach (BlockNode block in doc.Blocks.Where(b => !b.Skipped))
        {
            if (LoopCount.Times(block) is not { } times || LoopCount.IsExact(block, version)) continue;
            hits.Add(new SoundChangeHit(block.Name, block.Line + 1, false,
                $"It has loop {times} and a pipeline: ample 3 played its notes {(long)times * times} times when the clip is long enough, ample 4 plays them {times} times."));
        }

        return hits;
    }

    // ample 4 (TiedBends.JoinsFrom): a clip or sequencer with a tied bend in its text, or a clip with any bend outside 4/4 (will change), or whose notes the song text does not
    // show (may change)
    private static List<SoundChangeHit> TiedBendHits(AmpleDocument doc, Func<BlockNode, SongFacts, bool?>? sequenceBends)
    {
        int version = AmpleVersions.Of(doc);
        SongFacts song = SongFacts.Of(doc) with { SequenceBends = sequenceBends };
        List<SoundChangeHit> hits = [];
        foreach (BlockNode block in doc.Blocks.Where(b => !b.Skipped && TiedBends.Types.Contains(b.Type)))
        {
            // the step tells which blocks it reaches: what it leaves as it is sounds the same
            if (TiedBends.Joins(block, AmpleVersions.OfBlock(block, version)) || ReferenceEquals(TiedBends.KeepLegacy(block, song), block)) continue;
            (string text, bool sure) = TiedBends.Meaning(block, song);
            hits.Add(new SoundChangeHit(block.Name, block.Line + 1, sure, text));
        }

        return hits;
    }

    // ample 4 (Vst3Host.FixedFrom): every block with a VST3 plugin that gets the old host; whether one sounds other depends on the plugin
    private static List<SoundChangeHit> Vst3HostHits(AmpleDocument doc)
    {
        int version = AmpleVersions.Of(doc);
        return [.. doc.Blocks.Where(b => !b.Skipped && Vst3Host.IsLegacy(b, version) && !Vst3Host.IsLegacy(b, Vst3Host.FixedFrom))
            .Select(b => new SoundChangeHit(b.Name, b.Line + 1, true,
                "It plays a VST3 plugin: ample 4 hosts it right. When the plugin is of the other kind there, the block needs the other block type."))];
    }

    // ample 4 (ClipLevels.ExactFrom): a midi-clip read as ample 3 with a number with decimals that a block of the song skips; the detail has both levels in dB
    private static List<SoundChangeHit> ClipLevelHits(AmpleDocument doc)
    {
        int version = AmpleVersions.Of(doc);
        SongFacts song = SongFacts.Of(doc) with { WritesText = true };
        List<SoundChangeHit> hits = [];
        foreach (BlockNode clip in doc.Blocks.Where(b => !b.Skipped && ClipLevels.IsLegacy(b, version)))
        {
            IReadOnlyList<UnheardLevel> skipped = ClipLevels.Skipped(clip, song);
            if (skipped.Count == 0) continue;
            hits.Add(new SoundChangeHit(clip.Name, clip.Line + 1, skipped.Any(u => u.Kind != ClipLevelReader.Unknown), ClipLevels.Question(clip, song)));
        }

        return hits;
    }

    // ample 4 (ClipLevels.DrawnFrom): a midi-clip read as ample 3 with a random level a block of the song does not follow, or with a call that is no curve
    private static List<SoundChangeHit> DrawnLevelHits(AmpleDocument doc)
    {
        int version = AmpleVersions.Of(doc);
        SongFacts song = SongFacts.Of(doc) with { WritesText = true };
        List<SoundChangeHit> hits = [];
        foreach (BlockNode clip in doc.Blocks.Where(b => !b.Skipped && ClipLevels.IsDrawnLegacy(b, version)))
        {
            string question = ClipLevels.DrawnQuestion(clip, song);
            if (question.Length == 0) continue;
            hits.Add(new SoundChangeHit(clip.Name, clip.Line + 1, ClipLevels.Deaf(clip, song).Any(u => u.Kind != ClipLevelReader.Unknown), question));
        }

        return hits;
    }

    // ample 4 (CurveCallSpaceFrom): a block read as ample 3 or older that holds a curve call with a space before its bracket on a parameter or a section option
    private static List<SoundChangeHit> CurveCallHits(AmpleDocument doc)
    {
        int version = AmpleVersions.Of(doc);
        List<SoundChangeHit> hits = [];
        foreach (BlockNode block in doc.Blocks.Where(b => !b.Skipped))
        {
            if (AmpleVersions.OfBlock(block, version) >= AmpleVersions.CurveCallSpaceFrom || CurveCalls.IsLegacy(block) || !CurveCalls.HasSpaced(block)) continue;
            string where = string.Join(", ", CurveCalls.SpacedNames(block));
            hits.Add(new SoundChangeHit(block.Name, block.Line + 1, true, $"Its {where} has a curve with a space before the bracket: ample 3 played it as no curve, ample 4 as a curve."));
        }

        return hits;
    }

    // ample 4 (PizzicatoOctaveFrom): a block of SetTuning.Types whose set is a pack shifted from ample 4 (will change) or a project folder that may be a copy
    // of one (may change); the block's tuning word decides which table it reads before and after, as the build does
    private static List<SoundChangeHit> ShiftedSetHits(AmpleDocument doc)
    {
        int version = AmpleVersions.Of(doc);
        IReadOnlyList<string> packs = SetTuning.PacksShiftedFrom(AmpleVersions.PizzicatoOctaveFrom);
        List<SoundChangeHit> hits = [];
        foreach (BlockNode block in doc.Blocks.Where(b => !b.Skipped && SetTuning.Types.Contains(b.Type)))
        {
            string? set = block.Parameters.LastOrDefault(p => p.Name == "set")?.Value;
            if (set is null) continue;
            string? tuning = block.Parameters.LastOrDefault(p => p.Name == "tuning")?.Value;
            int before = SetTuning.TableVersion(tuning, AmpleVersions.OfBlock(block, version));
            int after = SetTuning.TableVersion(tuning, AmpleVersions.OfBlock(block, AmpleVersions.PizzicatoOctaveFrom));
            if (before >= AmpleVersions.PizzicatoOctaveFrom || after < AmpleVersions.PizzicatoOctaveFrom) continue;   // the block reads the same table
            string name = SetTuning.CleanSet(set).Replace('\\', '/').ToLowerInvariant();
            if (name.StartsWith("pack:", StringComparison.Ordinal))
            {
                if (SetTuning.ShiftOf(set, before) != SetTuning.ShiftOf(set, after))
                {
                    hits.Add(new SoundChangeHit(block.Name, block.Line + 1, true, $"It plays {name[5..]}, one octave lower from ample 4."));
                }
            }
            else if (SetTuning.MayShift(set, after))
            {
                hits.Add(new SoundChangeHit(block.Name, block.Line + 1, false, $"Its folder {name} may be a copy of {string.Join(" or ", packs.Select(p => p[5..]))} (only its files tell)."));
            }
        }

        return hits;
    }

    // ample 4 (FloatByTypeFrom): a block of the six that ample 3 keeps 16 bit after a 16-bit input
    private static List<SoundChangeHit> FloatByTypeHits(AmpleDocument doc)
    {
        int version = AmpleVersions.Of(doc);
        FloatMode song = TakePrecision.ModeOf(doc.Project?.FloatTakes == true, doc.Project?.FloatAll == true);
        Dictionary<string, BlockNode> byName = doc.Blocks.Where(b => !b.Skipped).GroupBy(b => b.Name, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        List<SoundChangeHit> hits = [];
        foreach (BlockNode block in doc.Blocks.Where(b => !b.Skipped))
        {
            bool path = FloatPathByType(block, version);
            if ((!path && !TakePrecision.NeedsFloatInput(block, version)) || !Makes(block, song) || PassesThrough(block)) continue;
            bool? input = InputFloat(block, song, version, byName, 0);
            if (input == true) continue;
            string source = Source(block) ?? "?";
            hits.Add(input == false && path
                ? new SoundChangeHit(block.Name, block.Line + 1, true, $"Its input {source} is 16 bit: ample 3 renders its curve on 16-bit sound, ample 4 on float.")
                : input == false && block.Type == "width"
                ? new SoundChangeHit(block.Name, block.Line + 1, false, $"Its input {source} is 16 bit: if it is stereo, ample 4 makes a float take here (a mono input passes as it is).")
                : input == false
                ? new SoundChangeHit(block.Name, block.Line + 1, true, $"Its input {source} is 16 bit: ample 3 keeps a 16-bit take here, ample 4 a float take.")
                : new SoundChangeHit(block.Name, block.Line + 1, false, $"Its input {source} could not be followed: if it is 16 bit, ample 4 makes this block float."));
        }

        return hits;
    }

    // stretch with a speed curve and pitch with repsycho or a semitone curve take their float path after a 16-bit input from ample 4 (Effects: the special paths)
    private static bool FloatPathByType(BlockNode block, int version)
    {
        if (block.Type is not ("stretch" or "pitch") || AmpleVersions.FloatRuleVersion(block, version) >= AmpleVersions.FloatByTypeFrom) return false;
        string Text(string name) => block.Parameters.LastOrDefault(p => p.Name == name)?.Value.Trim().Trim('"') ?? string.Empty;
        if (Text("enabled") == "off") return false;
        return block.Type == "stretch" ? Automation.Is(Text("speed")) : Text("method") == "repsycho" || Automation.Is(Text("semitones"));
    }

    // eq, bitcrusher, deesser and width with enabled off hand on their input as it is, in ample 3 and 4 alike
    private static bool PassesThrough(BlockNode block) =>
        block.Type is "eq" or "bitcrusher" or "deesser" or "width" && block.Parameters.FirstOrDefault(p => p.Name == "enabled")?.Value.Trim().Trim('"') == "off";

    private static bool Makes(BlockNode block, FloatMode song) =>
        TakePrecision.Makes(block.Type, block.Sections.Count > 0, TakePrecision.BlockMode(song, block.Parameters.FirstOrDefault(p => p.Name == "takes")?.Value));

    // the block on the audio input: the model carries the internal port name (in), a song writes audio
    private static string? Source(BlockNode block) => block.Froms.FirstOrDefault(f => f.Input is "in" or "audio")?.Block;

    // whether the audio input of a block is a float take in the old version; null when it cannot be followed (no input, a block outside the song, a loop)
    private static bool? InputFloat(BlockNode block, FloatMode song, int version, Dictionary<string, BlockNode> byName, int depth)
    {
        if (depth > 64 || Source(block) is not { } name || !byName.TryGetValue(name, out BlockNode? source)) return null;
        if (!Makes(source, song)) return false;
        return TakePrecision.NeedsFloatInput(source, version) ? InputFloat(source, song, version, byName, depth + 1) : true;
    }
}
