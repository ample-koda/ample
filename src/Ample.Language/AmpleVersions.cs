using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Ample.Language;

/// <summary>
/// The version of the language and of the built-in blocks ("AMPLE 4"): a whole number that only goes up when a change could alter how an existing song sounds or reads.
/// A file states the one it was written for (<c>ample N</c> in the composition line); a song that says nothing is read as <see cref="Unstated"/>.
/// A song is never upgraded behind its author's back: an older song is carried to the current version in memory, block by block, by its <see cref="UpgradeStep"/>s
/// (<see cref="ForBuild"/>, used by everything that plays or builds), and its text only changes when its author migrates it (<see cref="AmpleMigration"/>, the same steps).
/// </summary>
public static class AmpleVersions
{
    /// <summary>Gets the version this AMPLE writes and builds.</summary>
    public const int Current = 4;

    /// <summary>The words that state the current version in a composition line or a file (<c>ample 3</c>): what every writer of a new song or file puts there.</summary>
    public static string Stated => "ample " + Current.ToString(CultureInfo.InvariantCulture);

    /// <summary>
    /// The version a block with sections is read as at least: no block of 0.1.32 had sections (except trim), so such a block was written for ample 2 or later.
    /// The steps of ample 1 never reach it; the steps from ample 2 on do (a distortion with saturation { model ample } in an ample 2 song).
    /// </summary>
    public const int SectionsSince = 2;

    /// <summary>
    /// The block types that came with a later version, and that version: such a block was never in an older song, so it is read as at least that version in every
    /// song and no step reaches it. The browser twin is TYPE_SINCE in web/lib/drum-grid.mjs.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, int> TypeSince = new Dictionary<string, int>(StringComparer.Ordinal) { ["tracker"] = 4, ["opl"] = 4 };

    /// <summary>
    /// The first version whose songs get only a note (AMP1150), and only where a block reads differently now; an older song gets the warning AMP1133.
    /// </summary>
    public const int NotesOnlyFrom = 2;

    /// <summary>
    /// The first version whose takes are float everywhere (ample 3): every block that has a float path (<c>TakePrecision</c>) keeps its samples as 32-bit float between
    /// blocks, unless the song says <c>takes 16</c>; <c>takes float ample-legacy-v0.2.2</c> keeps the four blocks of ample 2 (mixer, bus, volume, synth with sections).
    /// </summary>
    public const int FloatAllFrom = 3;

    /// <summary>The first version that takes later tempos and meters (<c>tempo 140 at 17</c>, <c>meter 7/8 at 9</c>, <c>timeline { }</c>): ample 4 (AMP7132 before it).</summary>
    public const int TimelineFrom = 4;

    /// <summary>
    /// The first version whose eq, bitcrusher, filter, deesser, width and duck (and the automated stretch and pitch) are float by block type alone (ample 4). In
    /// ample 3 (v0.3.0) they make a float take only when their input is a float take, and a 16-bit input gives a 16-bit take; <c>TakePrecision.MakesFrom</c>
    /// asks this. Ample 3 songs keep their v0.3.0 Build output; the migration to ample 4 writes <c>takes</c> <see cref="FloatInputLegacy"/> into such a block
    /// that keeps the old sound (<see cref="FloatRuleVersion(BlockNode, int)"/>).
    /// </summary>
    public const int FloatByTypeFrom = 4;

    /// <summary>The block word (<c>takes ample-legacy-v0.3.0</c>) that keeps the take rule of v0.3.0 in a block of ample 4 or later: float only after a float input.</summary>
    public const string FloatInputLegacy = "ample-legacy-v0.3.0";

    /// <summary>
    /// The first version where a <c>try</c> in the process of an audio component does not catch a <c>fail</c> (a <c>try</c> in a Notes helper never did): a <c>fail</c> fails
    /// the build (owner, 2026-12-21). Before it the <c>fail</c> is still caught, with the warning AMP6023.
    /// </summary>
    public const int FailUncaughtFrom = 4;

    /// <summary>
    /// The first version where the spellings <c>builtin</c> and <c>kit/tape</c> of the old drum kit give the warning AMP1156 (owner, 2026-12-21);
    /// <c>ample-legacy-v0.1.32</c> never does.
    /// </summary>
    public const int LegacyKitSpellingWarnsFrom = 4;

    /// <summary>
    /// The block types whose take rule changed at <see cref="FloatByTypeFrom"/> (eq, bitcrusher, filter, deesser, width, duck, and the automated stretch and pitch):
    /// the only types that take <c>takes</c> <see cref="FloatInputLegacy"/>.
    /// </summary>
    public static readonly IReadOnlySet<string> FloatInputTypes = new HashSet<string>(StringComparer.Ordinal)
    {
        "eq", "bitcrusher", "filter", "deesser", "width", "duck", "stretch", "pitch",
    };

    /// <summary>Whether a block's <c>takes</c> value is <see cref="FloatInputLegacy"/> (quotes and a comment ignored, case ignored).</summary>
    /// <param name="takes">The value as written, or null.</param>
    public static bool IsFloatInputLegacy(string? takes) =>
        Comments.WithoutTrailing(takes ?? string.Empty).Trim().Trim('"').Trim().Equals(FloatInputLegacy, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The version whose take rule a block follows: <paramref name="songVersion"/>, or ample 3 at most when the block says <c>takes</c> <see cref="FloatInputLegacy"/>.
    /// </summary>
    /// <param name="takes">The block's takes value, or null.</param>
    /// <param name="songVersion">The version the block is read as.</param>
    public static int FloatRuleVersion(string? takes, int songVersion) =>
        IsFloatInputLegacy(takes) ? Math.Min(songVersion, FloatByTypeFrom - 1) : songVersion;

    /// <summary>The version whose take rule a block follows (<see cref="FloatRuleVersion(string, int)"/> with the block's own takes line).</summary>
    /// <param name="block">The block.</param>
    /// <param name="songVersion">The version the block is read as.</param>
    public static int FloatRuleVersion(BlockNode block, int songVersion)
    {
        ArgumentNullException.ThrowIfNull(block);
        return FloatRuleVersion(block.Parameters.LastOrDefault(p => p.Name == "takes")?.Value, songVersion);
    }

    /// <summary>
    /// The first version that plays <c>pack:free/vsco-2-ce/violin-pizzicato</c> (and a copy of it) at the pitch its files hold, one octave above their names
    /// (issue 2576, owner 2026-12-19: one shift for the set; all 11 files measured +12). Ample 3 reads the names as written; <see cref="SetTuning"/> keeps a
    /// version per measured set, and <c>tuning ample-legacy-v0.3.0</c> keeps ample 3's table.
    /// </summary>
    public const int PizzicatoOctaveFrom = 4;

    /// <summary>
    /// The first version that reads a curve call with whitespace before its bracket (<c>gain auto (1:-3, 5:-6)</c>) as the call without it (<c>auto(1:-3, 5:-6)</c>), for
    /// <c>auto</c>, <c>lfo</c>, <c>env</c>, <c>fadein</c> and <c>fadeout</c>. Ample 3 gave no error and played the spaced form as no curve; it keeps
    /// its text, so it sounds as before. <see cref="CurveCalls"/> holds the rule; <c>curve-calls ample-legacy-v0.3.0</c> keeps the reading of ample 3 in a block.
    /// </summary>
    public const int CurveCallSpaceFrom = 4;

    /// <summary>
    /// The first version where the note language counts bars of the song's meter in a helper, a constant or a sum: 3 beats in 3/4 and 6/8, for a length (<c>4bars</c>), a step
    /// and the span of notes. Ample 3 and older counted every such bar as 4 beats, while <c>shift(4bars)</c> written in a clip already used the meter; they keep that, and
    /// <c>helper-bars ample-legacy-v0.3.2</c> keeps it in a clip of ample 4 (<see cref="HelperBars"/>).
    /// </summary>
    public const int HelperBarsMeterFrom = 4;

    /// <summary>
    /// The first version where a lone <c>|</c> in the melody of a midi-clip is a bar line that takes no time, and any other word that is not a note, a rest or a dynamic
    /// marker is the error <c>AMP1158</c>. Ample 3 and older read such a word as a rest of one beat without a message; they keep that sound and get the warning <c>AMP1160</c>.
    /// <see cref="ClipShorthand.WordKind"/> holds the rule.
    /// </summary>
    public const int BarLineFrom = 4;

    /// <summary>The word after takes float that keeps the float takes of ample 2 (four blocks) in an ample 3 song; the last release that had them is v0.2.2.</summary>
    public const string LegacyFloat = "ample-legacy-v0.2.2";

    /// <summary>
    /// From this version a backslash inside quotes takes the next character in every reader (<see cref="Quotes"/>). Before it the readers that
    /// blank comments, read a component file and read an audio graph each had a reading of their own, which an older song keeps.
    /// </summary>
    public const int QuoteRuleFrom = 4;

    /// <summary>The oldest version this AMPLE still reads.</summary>
    public const int Oldest = 1;

    /// <summary>The version a song that does not say <c>ample N</c> is read as (owner, 2026-12-07: such songs were written before version 2, and keep playing as they did).</summary>
    public const int Unstated = 1;

    /// <summary>The block types whose drum grids changed in version 2.</summary>
    private static readonly HashSet<string> GridTypes = new(StringComparer.Ordinal) { "drums", "drum-voice" };
    private static readonly HashSet<string> DrumsType = new(StringComparer.Ordinal) { "drums" };
    private static readonly HashSet<string> StepTypes = new(StringComparer.Ordinal) { "drums", "guitar" };
    private static readonly HashSet<string> ClipType = new(StringComparer.Ordinal) { "midi-clip" };
    private static readonly HashSet<string> TieTypes = new(StringComparer.Ordinal) { "sampler", "piano", "bass", "synth", "gm", "midi-render", "arpeggiator", "strum", "midi-humanize" };
    private static readonly HashSet<string> LegacyTieTypes = new(StringComparer.Ordinal) { "synth", "gm", "midi-render" };
    private static readonly HashSet<string> MasterType = new(StringComparer.Ordinal) { "master" };
    private static readonly HashSet<string> DistortionType = new(StringComparer.Ordinal) { "distortion" };
    private static readonly HashSet<string> SpeechType = new(StringComparer.Ordinal) { "speech" };
    private static readonly HashSet<string> MeterTypes = new(StringComparer.Ordinal) { "midi-humanize", "quantize" };

    /// <summary>
    /// Gets the steps from one version to the next. Each step keeps the sound of the song: where a reading, a default or a name changed, it writes the old one explicitly.
    /// A step only changes the values of parameters or adds parameters; it never moves a line, so a song built in memory keeps the lines of its text.
    /// </summary>
    public static IReadOnlyList<UpgradeStep> Steps { get; } =
    [
        new UpgradeStep(
            1,
            "A digit right after x, X, o or f in a drum grid is the strength of that step: x7 becomes xx7 (the same two steps)",
            GridTypes,
            b => GridTypes.Contains(b.Type) ? WithValues(b, p => p.Name is "pattern" or "patterns" ? DrumGrid.UpgradeGrids(p.Value)
                : DrumHelpers.IsVoiceLine(p.Value) ? DrumGrid.UpgradeVoiceLine(p.Value) : p.Value) : b),
        new UpgradeStep(
            1,
            "A drums block without kit plays ample-circuit; ample 1 played the sound of 0.1.32: the step writes kit " + DrumKitCatalog.Legacy,
            DrumsType,
            KeepOldDrumKit),
        new UpgradeStep(
            1,
            "A fraction after a melody note is a note value (c4:1/8 is half a beat); ample 1 read it as one beat: the step writes melody-lengths " + ClipShorthand.LegacyLengths,
            ClipType,
            KeepOldMelodyLengths),
        new UpgradeStep(
            1,
            "A 1.x compressor, chorus, gate or limiter refuses a value outside its range; ample 1 cut it to the nearest limit: the step writes that limit",
            OldRanges.Types,
            KeepOldRangeCut),
        new UpgradeStep(
            1,
            "A sampler, a piano or a sample-set bass with slides joins the pieces of a note tied over a bar line, a synth (and a tied slide of gm and midi-render) "
            + "also a piece a frame or two away, and an arpeggiator takes a tied note as one held note; ample 1 struck them again and gave every step of a tied piece "
            + "the tie; a strum and a humanize leave a tied piece with its note, ample 1 moved it: the step writes ties restrike (synth, gm, midi-render: "
            + "ties ample-legacy-v0.1.32; arpeggiator: ties join)",
            TieTypes,
            KeepTieRestrike) { Song = KeepTieRestrike },
        new UpgradeStep(
            1,
            "Every template refuses a word that a choice does not take; ample 1 read it as 0.1.32 did: the step writes that choice",
            OldChoices.Types,
            KeepOldChoiceWords),
        new UpgradeStep(
            1,
            "humanize and quantize keep a moved note inside the song's bar; ample 1 kept it inside four beats: the step writes meter ample-legacy-v0.1.32",
            MeterTypes,
            KeepFourBeatMeter) { Song = KeepFourBeatMeter },
        new UpgradeStep(
            1,
            "strum and humanize in a note pipeline leave the piece of a tied note (;tie=) with its note; ample 1 moved it: the step writes ties=restrike into those steps",
            ClipType,
            KeepStepRestrike) { Song = KeepStepRestrike },
        new UpgradeStep(
            1,
            "A drum voice that names itself in choke (crash:crash) cuts its own sound; ample 1 ignored that name in a kit: the step leaves it out",
            DrumsType,
            KeepKitWithoutSelfChoke),
        new UpgradeStep(
            1,
            "The kits ample-circuit, 808 and 909 play their modern crash and ride in ample 2; ample 1 played the classic ones: the step writes the name "
            + "classic after the kit (kit, fallback and the folders of map)",
            GridTypes,
            KeepClassicKitNames),
        new UpgradeStep(
            1,
            "A speech block in words mode gives a note the pitch that reference_hz (or pitch_hz) sets at reference_midi in ample 2: note 69 is 440 Hz; ample 1 had no tuning: the step writes tuning voice",
            SpeechType,
            KeepVoiceTuning),
        new UpgradeStep(
            1,
            "A drums or guitar block without steps has four steps for every beat in ample 2 (12 in 3/4); ample 1 read the template default of 16 in every meter: "
            + "the step writes steps 16 where the song's bar is not four beats",
            StepTypes,
            KeepSixteenSteps) { Song = KeepSixteenSteps },
        new UpgradeStep(
            1,
            "A master block without tail ends the song at its last bar in ample 1; ample 2 lets it run on until it is quiet (tail on): the step writes tail off",
            MasterType,
            KeepNoTail),

        // ---- ample 2 -> 3: one entry per block rule (a block with sections is reached too, SectionsSince) ----
        new UpgradeStep(
            2,
            "A delay-llama keeps its peaks clean in ample 3 (limit clean: the voice is turned down for a moment); ample 2 bent them with a soft knee: "
            + "the step writes limit " + LlamaLimit.Legacy + " into every delay-llama that says nothing",
            LlamaLimit.Types,
            LlamaLimit.KeepKnee),
        new UpgradeStep(
            2,
            "A physical string or wind plays at its note in ample 3 (tuning exact: the delays of the loop are taken off its length); ample 2 played the lengths "
            + "of STK, flat or sharp: the step writes tuning " + PhysicalTuning.Legacy + " into every physical block of a model it changes that says nothing",
            PhysicalTuning.Types,
            PhysicalTuning.KeepLegacy),
        new UpgradeStep(
            2,
            "A distortion shapes at four times the rate in ample 3 (oversample 4x), so the clipping folds no fizz back; ample 2 shaped four points on a line: "
            + "the step writes oversample " + DistortionVersions.LegacyOversample + " (not with a saturation model)",
            DistortionType,
            DistortionVersions.KeepOldShaping),
        new UpgradeStep(
            2,
            "The notes of a midi block and the notes a gm or midi-render plays count in bars of the song's meter in ample 3 (meter song); ample 2 counted bars of "
            + "four quarters in every meter, so in 3/4 the notes of a midi block moved a beat later each bar: the step writes meter " + MidiMeter.Legacy
            + " into every midi, gm and midi-render block that says nothing, in a song whose bar is not four quarters",
            MidiMeter.Types,
            MidiMeter.KeepLegacy) { Song = MidiMeter.KeepLegacy },
        new UpgradeStep(
            2,
            "The gm channels of a sequencer count in bars of the song's meter in ample 3; ample 2 counted bars of four quarters in every channel: the step writes meter "
            + SequencerMeter.Legacy + " into every sequencer that says nothing, in a song whose bar is not four quarters",
            SequencerMeter.Types,
            SequencerMeter.KeepLegacy) { Song = SequencerMeter.KeepLegacy },
        new UpgradeStep(
            2,
            "A bass, piano or guitar plays a sample set whose note names are an octave off the sound (growlybass) at the sound in ample 3 (tuning exact); ample 2 read the names "
            + "as written: the step writes tuning " + SetTuning.Legacy + " into every such block that says nothing",
            SetTuning.Types,
            b => SetTuning.KeepLegacy(b, null)) { Song = SetTuning.KeepLegacy },
        new UpgradeStep(
            2,
            "Humanize moves the built-in beat-A and beat-B of the sound of 0.1.32 in ample 3 (feel all); ample 2 kept them on the step: the step writes feel "
            + DrumFeel.Legacy + " into every drums block of that sound that humanizes and says nothing (#2601)",
            DrumsType,
            DrumFeel.KeepLegacy),
        new UpgradeStep(
            2,
            "An effect with at/for that reads an arranged sound (after a mixer, a bus or the master) plays only its own bars in ample 3 (crop own); ample 2 played over the "
            + "whole input: the step writes crop " + EffectWindow.Legacy + " into every such effect that says nothing",
            EffectWindow.Types,
            EffectWindow.KeepNoWindow) { Song = EffectWindow.KeepNoWindow },
        new UpgradeStep(
            2,
            "A block makes its samples with the engine's own maths in ample 3 (math exact: the same bits on every machine); ample 2 used the platform's C library: the step "
            + "writes math " + MathReading.Legacy + " into every block of those types that says nothing (#2515)",
            MathReading.Types,
            MathReading.KeepLegacy),

        // ---- ample 2 -> 3, takes: the song line carries the change, the blocks keep their text; the migration writes takes 16 or takes float ample-legacy-v0.2.2 ----
        new UpgradeStep(
            2,
            "Takes are 32-bit float between every block that has a float path in ample 3 (takes float is the default); ample 2 kept 16-bit takes, or float in four "
            + "blocks with takes float: the step writes takes 16 into a song that says nothing, and takes float " + LegacyFloat + " into a song that says takes float",
            new HashSet<string>(StringComparer.Ordinal),
            b => b),

        // ---- ample 3 -> 4: each step is a sound choice (Choice): the migration keeps the old sound unless the author takes the new one for a block ----
        new UpgradeStep(
            3,
            "An eq, bitcrusher, filter, deesser, width or duck (and an automated stretch or pitch) makes a float take by its type in ample 4; ample 3 made one only "
            + "after a float input, and a 16-bit input gave a 16-bit take: the step writes takes " + FloatInputLegacy + " into every such block that says no takes",
            FloatInputTypes,
            KeepFloatByInput) { Choice = true, Key = "AmpleVersions.FloatByTypeFrom" },
        new UpgradeStep(
            3,
            "A bass, piano or guitar plays pack:free/vsco-2-ce/violin-pizzicato (and a copy of it) at the pitch of its files in ample 4, one octave above the names; "
            + "ample 3 read the names as written: the step writes tuning " + SetTuning.Legacy030 + " into every block that may play it and says no tuning",
            SetTuning.Types,
            b => SetTuning.KeepLegacy030(b, null)) { Song = SetTuning.KeepLegacy030, Choice = true, Key = "AmpleVersions.PizzicatoOctaveFrom" },
        new UpgradeStep(
            3,
            "A delay or reverb on a float take follows a curve on its time, feedback, size or decay in ample 4, and a distortion a curve on its mix; ample 3 played "
            + "the block's default value there (a distortion at 100 %) "
            + "(the 16-bit path followed it): the step writes curves " + RoomCurves.Legacy + " into every such block with a curve that says no curves",
            RoomCurves.Types,
            RoomCurves.KeepLegacy) { Choice = true, Key = "RoomCurves.FollowsFrom" },
        new UpgradeStep(
            3,
            "The notes, bends and formula rows of a sequencer count in bars of the song's meter in ample 4 (meter song); ample 3 squeezed four quarters into every "
            + "bar of a tone, sample or llama channel, so in 3/4 they came too early: the step writes meter " + SequencerMeter.Legacy030
            + " into every sequencer that says nothing, in a song whose bar is not four quarters",
            SequencerMeter.Types,
            SequencerMeter.KeepLegacy030) { Song = SequencerMeter.KeepLegacy030, Choice = true, Key = "SequencerMeter.SongFrom" },
        new UpgradeStep(
            3,
            "A curve call with a space before its bracket (gain auto (1:-3, 5:-6); also lfo, env, fadein, fadeout) is read as the call without the space in ample 4; "
            + "ample 3 played it as no curve: the step writes curve-calls " + CurveCalls.Legacy + " into every such block",
            new HashSet<string>(),
            CurveCalls.KeepLegacy) { AppliesToEveryType = true, Choice = true, Key = "AmpleVersions.CurveCallSpaceFrom", NewSoundBlock = CurveCalls.Canonical },
        new UpgradeStep(
            3,
            "A VST3 plugin is hosted right in ample 4: it is the instrument or the effect it says it is, it sounds and its knobs work; ample 3 had them the wrong way "
            + "round: the step writes " + Vst3Host.Parameter + " " + Vst3Host.Legacy + " into every block with a VST3 plugin that says nothing",
            Vst3Host.Types,
            Vst3Host.KeepLegacy) { Choice = true, Key = "Vst3Host.FixedFrom" },
        new UpgradeStep(
            3,
            "A midi-clip with a pipeline and loop N plays its notes N times in ample 4; a build of ample 3 looped them twice, so they played N times N when the clip was long enough: "
            + "the step writes " + LoopCount.Parameter + " " + LoopCount.Legacy + " into every such clip that says nothing",
            LoopCount.Types,
            LoopCount.KeepLegacy) { Choice = true, Key = "LoopCount.ExactFrom", InText = LoopCount.MayBeIn },
        new UpgradeStep(
            3,
            "The offset of an import-audio block waits before the sound for every file in ample 4, and the file begins at the first written placement; for a WAV of 24 bits or more ample 3 "
            + "counted both the other way, so offset 1 s cut a second off the file: the step writes " + FileStart.Parameter + " " + FileStart.Legacy + " into every such block that says nothing",
            FileStart.Types,
            FileStart.KeepLegacy) { Choice = true, Key = "FileStart.ExactFrom", InText = FileStart.MayBeIn },
        new UpgradeStep(
            3,
            "A delay, reverb, convolution or galactic without a placement rings out after the sound that feeds it ends in ample 4; the build of ample 3 cut it off at the last bar of "
            + "that sound: the step writes " + EchoRing.Parameter + " " + EchoRing.Legacy + " into every such block that says nothing",
            EchoRing.Types,
            EchoRing.KeepLegacy) { Song = EchoRing.KeepLegacy, Choice = true, Key = "EchoRing.RingsFrom", InText = EchoRing.MayBeIn },
        new UpgradeStep(
            3,
            "The bend of a note over a bar line (tied pieces with the same ;bend=) is one glide over the whole note in ample 4; ample 3 began it again at the bar line. The bend "
            + "of a note of a midi-clip lies on its note in every meter in ample 4; ample 3 counted four quarters in every bar for it: the step writes " + TiedBends.Parameter + " "
            + TiedBends.Legacy + " into every midi-clip and sequencer that may hold a tied note with a bend, and outside 4/4 into every midi-clip that may hold a bend, and says nothing",
            TiedBends.Types,
            TiedBends.KeepLegacy)
        {
            Song = TiedBends.KeepLegacy,
            Choice = true,
            Key = "TiedBends.JoinsFrom",
            Question = (block, song) => TiedBends.Meaning(block, song).Text,
            InText = TiedBends.MayBeIn,
        },
        new UpgradeStep(
            3,
            "A volume or expression with decimals in a midi-clip (volume -3.5) counts in ample 4 for every instrument; in ample 3 a gm and a midi-render skipped it "
            + "and played 0 dB: the step writes 0 where that is what sounded, or " + ClipLevels.Parameter + " " + ClipLevels.Legacy + " where another block follows the level",
            ClipLevels.Types,
            ClipLevels.KeepLegacy) { Song = ClipLevels.KeepLegacy, Choice = true, Key = "ClipLevels.ExactFrom", Question = ClipLevels.Question, InText = ClipLevels.MayHaveDecimals },
        new UpgradeStep(
            3,
            "A random(...) or walk(...) as the volume, expression or pan of a midi-clip moves every instrument in ample 4; in ample 3 only a gm and a midi-render followed it and "
            + "the others played 0 dB, or in the centre: the step writes 0 where that is what sounded, or " + ClipLevels.DrawnParameter + " " + ClipLevels.DrawnLegacy
            + " where a block did follow it. A call that is no curve did nothing, in any controller of the clip, and is an error in ample 4: the step takes it out",
            ClipLevels.Types,
            ClipLevels.KeepDrawnLegacy)
        {
            Song = ClipLevels.KeepDrawnLegacy,
            Choice = true,
            Key = "ClipLevels.DrawnFrom",
            Question = ClipLevels.DrawnQuestion,
            InText = ClipLevels.MayHaveDrawn,
            NewSoundSong = ClipLevels.WithoutUnusable,
        },
        new UpgradeStep(
            3,
            "The notes of a midi-clip that a helper, a constant or a sum works out (shift(2 * 4bars), a helper with bars(2..=2)) are counted in bars of the song's meter in ample 4; "
            + "ample 3 counted four beats a bar there in every meter: outside 4/4 the step writes " + HelperBars.Parameter + " " + HelperBars.Legacy + " into every such clip that says nothing",
            HelperBars.Types,
            HelperBars.KeepLegacy) { Song = HelperBars.KeepLegacy, Choice = true, Key = "AmpleVersions.HelperBarsMeterFrom", InText = HelperBars.MayBeIn },
        new UpgradeStep(
            3,
            "A chord symbol of a midi-clip builds its whole chord in ample 4 (Cmaj9, Gm11, D7sus4, C13, Ab5); ample 3 knew the qualities up to 9 and played any other "
            + "as a triad, and a quality that starts with m as minor (Cmaj9 played C Eb G): the step writes " + ClipChords.Parameter + " " + ClipChords.Legacy
            + " into every midi-clip whose chords the two readings play differently",
            ClipChords.Types,
            ClipChords.KeepLegacy)
        {
            Song = ClipChords.KeepLegacy,
            Choice = true,
            Key = "ClipChords.FullFrom",
            Question = ClipChords.Question,
            InText = ClipChords.MayBeIn,
        },
        new UpgradeStep(
            3,
            "A lone | in a melody is a bar line that takes no time in ample 4; ample 3 read it as a rest of one beat: the step writes r for it",
            ClipType,
            KeepBarLineRest) { Choice = true, Key = "AmpleVersions.BarLineFrom", InText = MayHaveBarLine },
        new UpgradeStep(
            3,
            "A delay with sections keeps a long time in ample 4; ample 3 worked a time above 486.95 ms out wrongly and echoed after another time: "
            + "the step writes " + DelayTime.Parameter + " " + DelayTime.Legacy + " into every such block that says nothing",
            DelayTime.Word.Types,
            DelayTime.Word.KeepLegacy) { Song = DelayTime.Word.KeepLegacy, Choice = true, Key = "DelayTime.ExactFrom", InText = DelayTime.Word.MayBeIn },
        new UpgradeStep(
            3,
            "A block without a placement and without bars lasts as long as what it holds in ample 4 when that is more than 8 bars; ample 3 cut it at 8 bars: "
            + "the step writes " + OpenLength.Parameter + " " + OpenLength.Legacy + " into every such block that says nothing",
            OpenLength.Word.Types,
            OpenLength.Word.KeepLegacy) { Song = OpenLength.Word.KeepLegacy, Choice = true, Key = "OpenLength.FollowsFrom", InText = OpenLength.Word.MayBeIn },
        new UpgradeStep(
            3,
            "The note steps repeat, shift and bars keep to the bar lines of a song that changes its meter in ample 4, and every pass of a repeat strikes its tied notes again; "
            + "ample 3 took every bar as long as the first: the step writes " + NoteSteps.Parameter + " " + NoteSteps.Legacy + " into every clip where that is heard",
            NoteSteps.Word.Types,
            NoteSteps.Word.KeepLegacy) { Song = NoteSteps.Word.KeepLegacy, Choice = true, Key = "NoteSteps.ExactFrom", InText = NoteSteps.Word.MayBeIn },
        new UpgradeStep(
            3,
            "A gate and a limiter without sections listen to the sound on their key in ample 4; ample 3 left it out: "
            + "the step writes " + KeyInput.Parameter + " " + KeyInput.Legacy + " into every such block with a key",
            KeyInput.Word.Types,
            KeyInput.Word.KeepLegacy) { Song = KeyInput.Word.KeepLegacy, Choice = true, Key = "KeyInput.UsedFrom", InText = KeyInput.Word.MayBeIn },
        new UpgradeStep(
            3,
            "The steps of a chop lie on the beats of the song in ample 4, also where the tempo or the meter changes; in ample 3 all steps were as long as the first: "
            + "the step writes " + StepGrid.Parameter + " " + StepGrid.Legacy + " into every chop where that is heard",
            StepGrid.Word.Types,
            StepGrid.Word.KeepLegacy) { Song = StepGrid.Word.KeepLegacy, Choice = true, Key = "StepGrid.BeatFrom", InText = StepGrid.Word.MayBeIn },
        new UpgradeStep(
            3,
            "A width with an expression over a control follows it in ample 4; ample 3 played the first number of the text: "
            + "the step writes " + WidthControl.Parameter + " " + WidthControl.Legacy + " into every such block",
            WidthControl.Word.Types,
            WidthControl.Word.KeepLegacy) { Song = WidthControl.Word.KeepLegacy, Choice = true, Key = "WidthControl.FollowsFrom", InText = WidthControl.Word.MayBeIn },
        new UpgradeStep(
            3,
            "A note of a melody that is longer than what is left of its bar sounds as long as it says in ample 4; ample 3 stopped it at the bar line: "
            + "the step writes " + LongNotes.Parameter + " " + LongNotes.Legacy + " into every clip with such a note",
            LongNotes.Word.Types,
            LongNotes.Word.KeepLegacy) { Song = LongNotes.Word.KeepLegacy, Choice = true, Key = "LongNotes.FullFrom", InText = LongNotes.Word.MayBeIn },
        new UpgradeStep(
            3,
            "Every note of a modal block dies out in ample 4; in ample 3 a few high notes with a few geometries kept a tone near 10 kHz: "
            + "the step writes " + BowLoop.Parameter + " " + BowLoop.Legacy + " into every block of the modal model that says nothing",
            BowLoop.Word.Types,
            BowLoop.Word.KeepLegacy) { Song = BowLoop.Word.KeepLegacy, Choice = true, Key = "BowLoop.SteadyFrom", InText = BowLoop.Word.MayBeIn },
        new UpgradeStep(
            3,
            "The flute presets velvet and velvet-pure hold their notes above g5 in ample 4; in ample 3 a held note there lost its tone: "
            + "the step writes " + HighNotes.Parameter + " " + HighNotes.Legacy + " into every such block that says nothing",
            HighNotes.Word.Types,
            HighNotes.Word.KeepLegacy) { Song = HighNotes.Word.KeepLegacy, Choice = true, Key = "HighNotes.HeldFrom", InText = HighNotes.Word.MayBeIn },
        new UpgradeStep(
            3,
            "The built-in tones of a sequencer are 6 dB softer in ample 4, so a loud note stays below full scale: "
            + "the step writes " + ToneLevel.Parameter + " " + ToneLevel.Legacy + " into every sequencer that may have such a channel",
            ToneLevel.Word.Types,
            ToneLevel.Word.KeepLegacy) { Song = ToneLevel.Word.KeepLegacy, Choice = true, Key = "ToneLevel.HeadroomFrom", InText = ToneLevel.Word.MayBeIn },
        new UpgradeStep(
            3,
            "An instrument that plays to the last bar of a song with tail on sounds on with its release in ample 4; ample 3 stopped it at the bar line: "
            + "the step writes " + LastNotes.Parameter + " " + LastNotes.Legacy + " into the master",
            LastNotes.Word.Types,
            LastNotes.Word.KeepLegacy) { Song = LastNotes.Word.KeepLegacy, Choice = true, Key = "LastNotes.RingsFrom", InText = LastNotes.Word.MayBeIn },
        new UpgradeStep(
            3,
            "The free LFOs, oscillators and operators of a synth and a sampler count from bar 1 of the song in ample 4; ample 3 counted from the first bar of the block: "
            + "the step writes " + FreePhase.Parameter + " " + FreePhase.Legacy + " into every such block that does not begin in bar 1",
            FreePhase.Word.Types,
            FreePhase.Word.KeepLegacy) { Song = FreePhase.Word.KeepLegacy, Choice = true, Key = "FreePhase.SongFrom", InText = FreePhase.Word.MayBeIn },
        new UpgradeStep(
            3,
            "A build of ample 4 tells a CLAP plugin that it renders, and the plugin may take the time for a better sound; ample 3 told it nothing: "
            + "the step writes " + ClapRender.Parameter + " " + ClapRender.Legacy + " into every block with a CLAP plugin",
            ClapRender.Word.Types,
            ClapRender.Word.KeepLegacy) { Song = ClapRender.Word.KeepLegacy, Choice = true, Key = "ClapRender.OfflineFrom", InText = ClapRender.Word.MayBeIn },
        new UpgradeStep(
            3,
            "The note_offset and octave_offset in the <control> of an SFZ file move its keys in ample 4; ample 3 left the keys where they are written: "
            + "the step writes " + SfzKeys.Parameter + " " + SfzKeys.Legacy + " into every block that plays a file with such an offset",
            SfzKeys.Word.Types,
            SfzKeys.Word.KeepLegacy) { Song = SfzKeys.Word.KeepLegacy, Choice = true, Key = "SfzKeys.ControlFrom", InText = SfzKeys.MayBeIn },
        new UpgradeStep(
            3,
            "A pulse of a synth that is not 50 % wide lies around zero in ample 4; in ample 3 its offset gave every note a low thump at its start and end: "
            + "the step writes " + PulseOffset.Parameter + " " + PulseOffset.Legacy + " into every such block",
            PulseOffset.Word.Types,
            PulseOffset.Word.KeepLegacy) { Song = PulseOffset.Word.KeepLegacy, Choice = true, Key = "PulseOffset.NoneFrom", InText = PulseOffset.Word.MayBeIn },
        new UpgradeStep(
            3,
            "A stereo sound file stays stereo at every sample rate and in every format in ample 4; ample 3 mixed most files that are not 16 bit at 44.1 kHz to mono: "
            + "the step writes " + FileRead.Parameter + " " + FileRead.Legacy + " into every import-audio and ambience",
            FileRead.Word.Types,
            FileRead.Word.KeepLegacy) { Song = FileRead.Word.KeepLegacy, Choice = true, Key = "FileRead.ExactFrom", InText = FileRead.Word.MayBeIn },
        new UpgradeStep(
            3,
            "A piece of a tied note goes on only with a piece of the same pitch in ample 4; in ample 3 the number of the tie was enough, so clips that were merged could lose a note "
            + "for a choke input or a plugin, and a gm channel of a sequencer struck one again: the step writes " + TiedNotes.Parameter + " " + TiedNotes.Legacy
            + " into every block where that can be heard",
            TiedNotes.Word.Types,
            TiedNotes.Word.KeepLegacy) { Song = TiedNotes.Word.KeepLegacy, Choice = true, Key = "TiedNotes.SamePitchFrom", InText = TiedNotes.Word.MayBeIn },
        new UpgradeStep(
            3,
            "A limiter with true-peak on finds the peaks between the samples with a longer filter in ample 4; the short one of ample 3 let the peaks of a bright sound over its ceiling: "
            + "the step writes " + TruePeakFilter.Parameter + " " + TruePeakFilter.Legacy + " into every such block",
            TruePeakFilter.Word.Types,
            TruePeakFilter.Word.KeepLegacy) { Song = TruePeakFilter.Word.KeepLegacy, Choice = true, Key = "TruePeakFilter.LongFrom", InText = TruePeakFilter.Word.MayBeIn },
        new UpgradeStep(
            3,
            "A loud drum voice keeps its peaks up to the output of its block in ample 4; ample 3 cut every voice at full scale first: "
            + "the step writes " + VoicePeaks.Parameter + " " + VoicePeaks.Legacy + " into every block that plays such voices",
            VoicePeaks.Word.Types,
            VoicePeaks.Word.KeepLegacy) { Song = VoicePeaks.Word.KeepLegacy, Choice = true, Key = "VoicePeaks.KeepsFrom", InText = VoicePeaks.Word.MayBeIn },
        new UpgradeStep(
            3,
            "The kit 909 without a name plays 909 balanced in ample 4; ample 2 and 3 played 909 modern: the step writes the name modern after the kit "
            + "(kit, fallback, the folders of map and the source of a voice section)",
            KitDefaults.Types,
            KitDefaults.Keep) { Choice = true, Key = "KitDefaults.BalancedFrom", InText = KitDefaults.MayBeIn },
        new UpgradeStep(
            3,
            "An instrument begins no note in a bar in which it has no clip in ample 4; in ample 3 a synth, a sampler and most others played the notes between two clips: "
            + "the step writes " + GapNotes.Parameter + " " + GapNotes.Legacy + " into every such block with a gap between its clips",
            GapNotes.Word.Types,
            GapNotes.Word.KeepLegacy) { Song = GapNotes.Word.KeepLegacy, Choice = true, Key = "GapNotes.SilentFrom", InText = GapNotes.Word.MayBeIn },
        new UpgradeStep(
            3,
            "A send, a crossfade or a vocoder without a placement plays every sound at its own bar in ample 4, and a key is heard at its own bars; ample 3 laid them on the first bar of the block: "
            + "the step writes " + InputPlaces.Parameter + " " + InputPlaces.Legacy + " into every send, crossfade and vocoder and every block with a key that gets such a sound from another bar",
            InputPlaces.Word.Types,
            InputPlaces.Word.KeepLegacy) { Song = InputPlaces.Word.KeepLegacy, Choice = true, Key = "InputPlaces.SongFrom", InText = InputPlaces.Word.MayBeIn },
    ];

    // a melody line with a | that is not the pipe of a note pipeline (|>)
    private static bool MayHaveBarLine(IReadOnlyList<string> lines) =>
        lines.Any(l => l.Contains("melody", StringComparison.Ordinal) && l.Replace("|>", string.Empty, StringComparison.Ordinal).Contains('|', StringComparison.Ordinal));

    // ample 3 -> 4: a | in a melody sounded as a rest of one beat; it is a bar line now, so the old song gets the rest it played
    private static BlockNode KeepBarLineRest(BlockNode b) =>
        b.Type != "midi-clip" ? b : WithValues(b, p => p.Name == "melody" && ClipShorthand.MelodyWords(p.Value).Contains("|") ? ClipShorthand.BarLinesAsRests(p.Value) : p.Value);

    // ample 3 -> 4: a block of FloatInputTypes without sections and without its own takes keeps the v0.3.0 rule (a sectioned block was float by type already)
    private static BlockNode KeepFloatByInput(BlockNode b) =>
        !FloatInputTypes.Contains(b.Type) || b.Sections.Count > 0 || b.Parameters.Any(p => p.Name == "takes")
            ? b
            : WithParameters(b, [.. b.Parameters, new Parameter("takes", FloatInputLegacy, b.Line)]);

    // spec/templates drums.json, guitar.json: steps defaulted to 16 whatever the meter in ample 1; ample 2 uses four per beat (12 in 3/4, as the docs say)
    private static BlockNode KeepSixteenSteps(BlockNode b, SongFacts song) => song.FourBeats ? b : KeepSixteenSteps(b);

    private static BlockNode KeepSixteenSteps(BlockNode b) =>
        b.Parameters.Any(p => p.Name == "steps") ? b : WithParameters(b, [.. b.Parameters, new Parameter("steps", "16", b.Line)]);

    // ample 2: a master without tail runs on after the last bar (spec/templates/master.json); a master of ample 1 ended at the last bar
    private static BlockNode KeepNoTail(BlockNode b) =>
        b.Type != "master" || b.Parameters.Any(p => p.Name == "tail")
            ? b
            : WithParameters(b, [.. b.Parameters, new Parameter("tail", "off", b.Line)]);

    // words mode of ample 1 mapped reference_midi to reference_hz or pitch_hz (the voice range); ample 2 tunes note 69 to 440 Hz
    private static BlockNode KeepVoiceTuning(BlockNode b) =>
        b.Type != "speech" || b.Parameters.Any(p => p.Name == "tuning") || b.Parameters.LastOrDefault(p => p.Name == "mode")?.Value.Trim().Trim('"') != "words"
            ? b
            : WithParameters(b, [.. b.Parameters, new Parameter("tuning", "voice", b.Line)]);

    // spec/drum-kits.json: a kit line without a name plays the name of the song's ample N; a block of an ample 1 song writes the name (and version) it played,
    // wherever it names a table kit: kit (drums and drum-voice), fallback and the folders of map (drums; a drum-voice map is a note map)
    private static BlockNode KeepClassicKitNames(BlockNode b)
    {
        if (!GridTypes.Contains(b.Type)) return b;
        return WithValues(b, p => p.Name switch
        {
            "kit" => DrumKitCatalog.Explicit(p.Value, 1, asWritten: true),
            "fallback" when b.Type == "drums" => DrumKitCatalog.Explicit(p.Value, 1, asWritten: true),
            "map" when b.Type == "drums" => DrumKitCatalog.ExplicitMap(p.Value, 1, asWritten: true),
            _ => p.Value,
        });
    }

    // 0.1.32 moved the piece of a tied note like any other note in the strum and humanize steps of a note pipeline (ample 2 leaves it with its note); with the
    // song known, only where a pipeline can read such a piece (SongFacts.HadTiedPieces)
    // a helper of the song with the name of a step is the helper's call: the step leaves it as it is
    private static BlockNode KeepStepRestrike(BlockNode b, SongFacts song) => song.HadTiedPieces ? KeepStepRestrike(b, song.Helpers) : b;

    private static BlockNode KeepStepRestrike(BlockNode b) => KeepStepRestrike(b, new HashSet<string>());

    private static BlockNode KeepStepRestrike(BlockNode b, IReadOnlySet<string> helpers) => b.Type != "midi-clip" ? b : WithValues(b, p =>
    {
        if (p.Name != "notes" || !NotePipeline.IsExpression(p.Value)) return p.Value;
        string value = p.Value.Trim();
        bool quoted = value.Length > 1 && value[0] == '"' && value[^1] == '"';
        string written = NotePipeline.WithStepArgument(quoted ? p.Value.Trim()[1..^1] : p.Value, [.. StepTieTypes.Where(s => !helpers.Contains(s))], "ties", "restrike");
        return quoted ? "\"" + written + "\"" : written;
    });

    private static readonly HashSet<string> StepTieTypes = new(StringComparer.Ordinal) { "strum", "humanize" };


    // a kit (a folder, a set, a kit of voices) skipped a voice that names itself in choke before ample 2; the built-in sound of 0.1.32 always cut it,
    // so a block that plays that sound keeps the name (this step runs after KeepOldDrumKit, which names the old sound where nothing else is written)
    private static BlockNode KeepKitWithoutSelfChoke(BlockNode b)
    {
        if (b.Type != "drums") return b;
        string kit = b.Parameters.LastOrDefault(p => p.Name == "kit")?.Value.Trim().Trim('"').Trim() ?? string.Empty;
        bool set = b.Parameters.Any(p => p.Name == "set");
        bool oldSound = !set && (kit.Length == 0 || kit == DrumKitCatalog.Legacy || DrumKitCatalog.LegacySpellings.Contains(kit, StringComparer.Ordinal));
        return oldSound ? b : WithValues(b, p => p.Name == "choke" ? DrumChoke.WithoutSelf(p.Value) : p.Value);
    }

    // 0.1.32 held a humanized or quantized start below 4 beats whatever the meter (MidiEffects.LastBeat); the step keeps that for an ample 1 song
    // with the song known, only where the song's bar is not four beats (in 4/4 both readings are the same, and the renderer reads ample 1 from the song)
    private static BlockNode KeepFourBeatMeter(BlockNode b, SongFacts song) => song.FourBeats ? b : KeepFourBeatMeter(b);

    private static BlockNode KeepFourBeatMeter(BlockNode b) =>
        b.Parameters.Any(p => p.Name == "meter") ? b : WithParameters(b, [.. b.Parameters, new Parameter("meter", "ample-legacy-v0.1.32", b.Line)]);

    // 0.1.32 had no strict choices: an unknown word was read as one of the choices (spec/old-choices.json); ample 2 refuses it (AMP2104)
    // A comment at the end of the line is not part of the word and stays as written (shape linear  # c becomes shape lin  # c).
    private static BlockNode KeepOldChoiceWords(BlockNode b) => WithValues(b, p =>
    {
        string code = Comments.WithoutTrailing(p.Value);
        string word = code.Trim().Trim('"');
        if (word.Length == 0 || word.Contains('(', StringComparison.Ordinal) || word.StartsWith("ctl:", StringComparison.Ordinal)) return p.Value;
        bool quoted = code.TrimStart().StartsWith('"');
        return OldChoices.ReadAs(b.Type, p.Name, word, b, quoted) is { } read && read != word ? read + p.Value[code.Length..] : p.Value;
    });

    // 0.1.32 struck every piece of a tied note again in a sampler and a piano (ample 2 joins them, default ties join), and a synth joined a piece only on the
    // exact frame (ample 2 allows TieJoin.Frames, so a tie whose first piece starts off the grid sustains); a block that says nothing keeps the old reading.
    // With the song known, only a block that a note tied over a bar line can reach (without ties both readings are the same); for the exact-frame word only
    // a tie whose first piece starts after beat 1 of its bar (one that starts on beat 1 ends exactly on the bar line at any tempo and sample rate)
    private static BlockNode KeepTieRestrike(BlockNode b, SongFacts song) =>
        (LegacyTieTypes.Contains(b.Type) ? song.MayTieOffBeat(b) : song.MayTie(b)) ? KeepTieRestrike(b) : b;

    private static BlockNode KeepTieRestrike(BlockNode b) =>
        !TieTypes.Contains(b.Type) || b.Parameters.Any(p => p.Name == "ties")
            ? b
            : WithParameters(b, [.. b.Parameters, new Parameter("ties", TieWord(b.Type), b.Line)]);

    // the word that keeps 0.1.32: the exact frame for a synth, gm or midi-render, the tie mark on every step for an arpeggiator, else a strike per piece
    private static string TieWord(string type) => LegacyTieTypes.Contains(type) ? LegacyTies : type == "arpeggiator" ? "join" : "restrike";

    /// <summary>The ties word of a synth that joins tied pieces only on the exact frame, as 0.1.32 (Ample.Audio TieJoin.Legacy).</summary>
    public const string LegacyTies = "ample-legacy-v0.1.32";

    // 0.1.32 cut a value of a 1.x dynamics block to its range (3f2c80f40, 199dc54c9, 77663b2ce made it the error AMP5351); the step writes the limit it played
    private static BlockNode KeepOldRangeCut(BlockNode b)
    {
        if (!OldRanges.Apply(b)) return b;
        IReadOnlyList<(string Name, double Min, double Max)> ranges = OldRanges.Of(b.Type);
        return WithValues(b, p => ranges.FirstOrDefault(x => x.Name == p.Name) is { Name: not null } range ? OldRanges.Cut(p.Value, range.Min, range.Max) ?? p.Value : p.Value);
    }

    // a melody of a midi-clip with a fraction length (c4:1/8) read one beat in ample 1 (427ef966e); a fraction that is one beat either way (1/4) changes nothing
    private static BlockNode KeepOldMelodyLengths(BlockNode b) =>
        b.Type != "midi-clip"
        || b.Parameters.Any(p => p.Name == "melody-lengths")
        || !ClipShorthand.HasFractionLengths(b.Parameters.FirstOrDefault(p => p.Name == "melody")?.Value)
            ? b
            : WithParameters(b, [.. b.Parameters, new Parameter("melody-lengths", ClipShorthand.LegacyLengths, b.Line)]);

    // a drums block that names no kit and no sample set played the built-in sound of 0.1.32 in ample 1 (ample 2: ample-circuit, AMP1127)
    private static BlockNode KeepOldDrumKit(BlockNode b) =>
        b.Type != "drums" || b.Parameters.Any(p => p.Name is "kit" or "set")
            ? b
            : WithParameters(b, [.. b.Parameters, new Parameter("kit", DrumKitCatalog.Legacy, b.Line)]);

    /// <summary>
    /// The first version where plugins are on unless the song says otherwise (owner, 2026-12-15: off by default before the float takes; 2026-12-16 the float
    /// takes moved into ample 3).
    /// </summary>
    public const int PluginsOnByDefaultFrom = 3;

    /// <summary>Whether a song has plugins switched on: <c>features { plugins on|off }</c>, else by its version.</summary>
    /// <param name="doc">The song.</param>
    public static bool PluginsOn(AmpleDocument doc)
    {
        ArgumentNullException.ThrowIfNull(doc);
        return doc.Features.TryGetValue("plugins", out bool on) ? on : (doc.Project?.Ample ?? Unstated) >= PluginsOnByDefaultFrom;
    }

    /// <summary>Whether <paramref name="version"/> is one this AMPLE knows.</summary>
    public static bool IsKnown(int version) => version >= Oldest && version <= Current;

    /// <summary>
    /// The version the blocks of <paramref name="doc"/> are in: the stated one (<see cref="Unstated"/> when the song says nothing),
    /// or <see cref="Current"/> after <see cref="ForBuild"/>.
    /// </summary>
    public static int Of(AmpleDocument doc)
    {
        ArgumentNullException.ThrowIfNull(doc);
        return doc.BlocksVersion ?? doc.Project?.Ample ?? Unstated;
    }

    /// <summary>
    /// The version the composition line of a song text states, as the parser reads it (<see cref="Unstated"/> when it states none or the text has no composition line):
    /// also with a comment behind the line, and with a block comment, an import or a block above it. The web twin is songVersionOf (web/lib/statements.mjs).
    /// </summary>
    /// <param name="songText">The text of the song.</param>
    public static int OfText(string songText)
    {
        ArgumentNullException.ThrowIfNull(songText);
        return ReadByParser(songText.Split('\n'));
    }

    private static int ReadByParser(IEnumerable<string> lines) =>
        CompositionOf(lines)?.Ample is { } stated && int.TryParse(stated, NumberStyles.None, CultureInfo.InvariantCulture, out int n) ? n : Unstated;

    /// <summary>What the composition line of a song says, found and read as the parser does (see <see cref="OfText"/>).</summary>
    /// <param name="lines">The lines of the song.</param>
    /// <returns>The settings, or null without a line the parser takes.</returns>
    internal static CompositionLine.Parts? CompositionOf(IEnumerable<string> lines)
    {
        bool comment = false;
        foreach (string raw in lines)
        {
            ReadOnlySpan<char> line = raw.AsSpan().Trim();
            while (comment || line.StartsWith("/*", StringComparison.Ordinal))
            {
                int end = line.IndexOf("*/", StringComparison.Ordinal);
                comment = end < 0;
                if (comment) break;
                line = line[(end + 2)..].TrimStart();
            }

            if (comment || !(line.StartsWith("composition", StringComparison.Ordinal) || line.StartsWith("project", StringComparison.Ordinal))) continue;
            string text = line.ToString();
            Match named = SongName.Match(text);
            if (!named.Success) continue;
            string settings = CommentBehind.Replace(text[named.Length..], string.Empty);   // behind the name there is no text any more, so a sign is a comment
            string code = (named.Value + settings).TrimEnd();
            // the parser reads a line without its tempo or master-seed (AMP1001) with the values of its fix, so the song keeps its version
            if (CompositionLine.Read(code) is null && CompositionLine.Missing(code) is { Count: > 0 } missing && code[^1] == '}')
            {
                code = code[..^1] + string.Concat(missing.Select(key => $"  {key} {CompositionLine.StartValue(key)}")) + " }";
            }

            if (CompositionLine.Read(code) is { } parts) return parts;
        }

        return null;
    }

    // the reading before ample 4: the first line that is no comment, and only when it ends at its brace. A component of a song has this number in its content hash, so a
    // song of ample 1 to 3 keeps it
    private static int ReadBeforeFour(IEnumerable<string> lines)
    {
        string first = lines.Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0 && l[0] != '#') ?? string.Empty;
        return CompositionLine.Read(first)?.Ample is { } stated && int.TryParse(stated, NumberStyles.None, CultureInfo.InvariantCulture, out int n) ? n : Unstated;
    }

    private static readonly Regex SongName = new("^(?:project|composition)\\s*\"(?:[^\"\\\\]|\\\\.)*\"", RegexOptions.None, TimeSpan.FromSeconds(2));

    private static readonly Regex CommentBehind = new(@"/\*.*?(?:\*/|$)|(?<![\p{L}\p{Nd}])#.*$", RegexOptions.None, TimeSpan.FromSeconds(2));

    /// <summary>
    /// What a writer of new text (the assistant) must know about a song of an older version: which forms read differently there, one line per step, and how to move
    /// the song on first. Null for a song of the current version (review of #2021).
    /// </summary>
    /// <param name="songText">The text of the song.</param>
    public static string? WritingNote(string songText)
    {
        int version = OfText(songText);
        if (version >= Current) return null;
        StringBuilder text = new();
        text.Append(CultureInfo.InvariantCulture, $"The song is ample {version}; the current version is {Current}. These read differently in it:\n");
        foreach (UpgradeStep step in Steps.Where(s => s.From >= version)) text.Append("- ").Append(step.Title).Append('\n');
        foreach (string reading in TextReadings(version)) text.Append("- ").Append(reading).Append('\n');
        text.Append(CultureInfo.InvariantCulture, $"Write new text as ample {version} reads it, or migrate the song first ");
        text.Append(CultureInfo.InvariantCulture, $"(`ample migrate <file> --write`, the quick fix \"Migrate to ample {Current}\") and then write ample {Current}.\n");
        return text.ToString();
    }

    // the readings of the text itself that changed with a version (not block steps: the migration writes them as text, AmpleMigration.Statements)
    private static IEnumerable<string> TextReadings(int version)
    {
        if (version < Statements.BraceEndsFrom)
        {
            yield return "A } that closes a section ends the statement, so text after it on the line is read; ample 1 ignores that text";
            yield return "Quotes around a value only group it and are taken off; ample 1 keeps them in a value a block hands on as written "
                + "(mood-scene direction, plugin blocks)";
            yield return "A free-text value (a text, a file path, a pattern) ends at a ; outside quotes; ample 1 reads the ; as part of the text";
        }

        if (version < DefaultKeyword.From)
        {
            yield return "name default is the template's default value, and default names no block or section; ample 1 reads default as a plain word";
        }

        if (version < TimelineFrom)
        {
            yield return $"tempo 140 at 17, tempo 90 at 33 over 4 and meter 7/8 at 9 change the tempo and the meter later in the song from ample {TimelineFrom} on; "
                + "before it a song has one tempo and one meter";
        }
    }

    /// <summary>The number of an <c>ample N</c> line of a module or component file (the line trimmed), or null when the line is not one.</summary>
    /// <param name="line">The line, trimmed.</param>
    public static int? FileLine(string line)
    {
        ArgumentNullException.ThrowIfNull(line);
        Match m = FileLinePattern.Match(line);
        return m.Success && int.TryParse(m.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int n) ? n : null;
    }

    /// <summary>The version a module or component file states on its own <c>ample N</c> line (at the start of a line); a file without one is ample 1 (owner, V3 of #2021).</summary>
    /// <param name="text">The text of the file.</param>
    public static int OfFile(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        foreach (string line in text.Split('\n'))
            if (line.Length > 0 && line[0] == 'a' && FileLine(line.Trim()) is { } n) return n;
        return Unstated;
    }

    /// <summary>The version the lines of a component file or song state: the <c>ample N</c> line of a file, else the composition line of a song, else <see cref="Unstated"/>.</summary>
    /// <param name="lines">The lines of the text.</param>
    public static int OfLines(IReadOnlyList<string> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        foreach (string line in lines)
            if (line.Length > 0 && line[0] == 'a' && FileLine(line.Trim()) is { } n) return n;
        int stated = ReadByParser(lines);
        return stated >= QuoteRuleFrom ? stated : ReadBeforeFour(lines);
    }

    private static readonly Regex FileLinePattern = new(@"^ample[ \t]+([0-9]{1,3})$", RegexOptions.None, TimeSpan.FromSeconds(1));

    /// <summary>The version a song states, or <see cref="Unstated"/>.</summary>
    public static int Of(ProjectInfo? project) => project?.Ample ?? Unstated;

    /// <summary>
    /// Whether the steps of ample 1 apply to a block: in 0.1.32 only trim had sections, so a block with sections (sampler 2.0, synth 2.0, drum voices,
    /// effects with sections) was written after it and already means what ample 2 means. Its renderer reads it as ample 2 too (one rule for the steps,
    /// the renderers and the check).
    /// </summary>
    /// <param name="block">The block.</param>
    public static bool HasOldShape(BlockNode block) => block is not null && (block.Sections.Count == 0 || block.Type == "trim");

    /// <summary>
    /// The version a block is read as: the version of the module or component file it was written in (<see cref="BlockNode.AmpleVersion"/>), else the song's;
    /// at least <see cref="SectionsSince"/> for a block with sections (<see cref="HasOldShape"/>), and at least <see cref="TypeSince"/> for a type that came later
    /// or <see cref="VoiceOptions.Since"/> for a synth or sampler with an option that came later.
    /// </summary>
    /// <param name="block">The block.</param>
    /// <param name="songVersion">The song's version.</param>
    public static int OfBlock(BlockNode block, int songVersion)
    {
        ArgumentNullException.ThrowIfNull(block);
        return ReadAs(block, block.AmpleVersion ?? songVersion);
    }

    /// <summary>The version the text of a block is read as, also after the block was carried to the current one: the rule of <see cref="OfBlock"/>.</summary>
    /// <param name="block">The block, with the values it has now.</param>
    /// <param name="songVersion">The version the text of the song is written for (<see cref="Of(ProjectInfo?)"/>).</param>
    /// <returns>The version.</returns>
    public static int OfBlockText(BlockNode block, int songVersion)
    {
        ArgumentNullException.ThrowIfNull(block);
        return ReadAs(block, (block.AsWritten ?? block).AmpleVersion ?? songVersion);
    }

    private static int ReadAs(BlockNode block, int file)
    {
        int written = Math.Max(file, TypeSince.GetValueOrDefault(block.Type));
        if (VoiceOptions.Has(block)) written = Math.Max(VoiceOptions.Since, written);
        return HasOldShape(block) ? written : Math.Max(SectionsSince, written);
    }

    /// <summary>
    /// The song as the build and the players read it: an older song with its blocks carried to the current version (the text, the lines and the diagnostics stay as written).
    /// A song that already is current comes back as it is; so does a document this already carried.
    /// </summary>
    /// <param name="doc">The parsed song.</param>
    /// <param name="steps">The steps to use (the registered ones when null).</param>
    /// <param name="setShift">What a host that knows the project says about a set value (see <see cref="SongFacts.SetShift"/>).</param>
    /// <param name="newSound">The blocks whose author took the new sound of a sound choice (the migration reads the old song as it writes it); null for none: every block keeps its sound.</param>
    /// <param name="sequenceBends">What a host that knows the project says about the notes of a sequencer (see <see cref="SongFacts.SequenceBends"/>).</param>
    /// <param name="sfzOffsets">What a host that knows the project says about the SFZ files of a block (see <see cref="SongFacts.SfzOffsets"/>).</param>
    /// <param name="asWritten">True for the check of a migration: the blocks as its text has them (<see cref="SongFacts.WritesText"/>). A build leaves it false.</param>
    public static AmpleDocument ForBuild(AmpleDocument doc, IReadOnlyList<UpgradeStep>? steps = null, Func<string, int, int>? setShift = null, Func<BlockNode, bool>? newSound = null,
        SequenceAnswers? sequenceBends = null, Func<BlockNode, bool?>? sfzOffsets = null, bool asWritten = false)
    {
        ArgumentNullException.ThrowIfNull(doc);
        if (doc.BlocksVersion is not null) return doc;   // carried already
        int from = Of(doc);
        // a block from a module or component file follows that file's version, not the song's (owner, V3 of #2021)
        if (from >= Current && doc.Blocks.All(b => OfBlock(b, from) >= Current && !(CurveCalls.Reads(b, from) && CurveCalls.HasSpaced(b)))) return doc;
        Dictionary<int, List<UpgradeStep>> runs = [];
        List<UpgradeStep> RunFrom(int version) =>
            runs.TryGetValue(version, out List<UpgradeStep>? run) ? run : runs[version] = [.. (steps ?? Steps).Where(s => s.From >= version).OrderBy(s => s.From)];
        SongFacts facts = SongFacts.Of(doc) with
        {
            SetShift = setShift,
            NewSound = newSound,
            SequenceBends = sequenceBends,
            SfzOffsets = sfzOffsets,
            WritesText = asWritten,
        };
        bool changed = false;
        List<BlockNode> blocks = new(doc.Blocks.Count);
        foreach (BlockNode block in doc.Blocks)
        {
            int version = OfBlock(block, from);
            // from ample 4 a curve call with a space before its bracket is the call (CurveCalls); an older block keeps its text, and so its sound
            BlockNode read = version >= CurveCallSpaceFrom ? CurveCalls.Canonical(block) : block;
            BlockNode upgraded = version >= Current ? read : UpgradeBlock(read, RunFrom(version), facts);
            if (upgraded.AmpleVersion is not null and not Current)
            {
                // carried: the renderers read it as the current version (OfBlock), also in an older song whose blocks a request still reads as that song's
                // version; null would make a module block of ample 2 in an ample 1 song read as ample 1 (review of #2031)
                upgraded = WithParameters(upgraded, upgraded.Parameters);
                upgraded.AmpleVersion = Current;
            }

            if (!ReferenceEquals(upgraded, block)) upgraded.AsWritten = block;

            changed |= !ReferenceEquals(upgraded, block);
            blocks.Add(upgraded);
        }

        return doc.WithBlocks(changed ? blocks : doc.Blocks, Current);
    }

    /// <summary>One block carried from <paramref name="from"/> to the current version.</summary>
    /// <param name="block">The block.</param>
    /// <param name="from">The version the song is written for.</param>
    /// <param name="steps">The steps to use (the registered ones when null).</param>
    /// <param name="song">The facts of the whole song; without them a step that depends on the song writes its word (the old sound in any song).</param>
    public static BlockNode UpgradeBlock(BlockNode block, int from, IReadOnlyList<UpgradeStep>? steps = null, SongFacts? song = null) =>
        UpgradeBlock(block, InOrder(steps ?? Steps, from), song);

    // the steps of a version in their order; the same list when it is that already (a migration asks it for every block of the song)
    private static IReadOnlyList<UpgradeStep> InOrder(IReadOnlyList<UpgradeStep> steps, int from)
    {
        int last = from;
        for (int i = 0; i < steps.Count; i++)
        {
            if (steps[i].From < last) return [.. steps.Where(s => s.From >= from).OrderBy(s => s.From)];
            last = steps[i].From;
        }

        return steps;
    }

    private static BlockNode UpgradeBlock(BlockNode block, IReadOnlyList<UpgradeStep> run, SongFacts? song)
    {
        BlockNode result = block;
        bool oldShape = HasOldShape(block);
        foreach (UpgradeStep step in run)
        {
            // a block with sections was written for ample 2 or later: only the steps from there on reach it
            if (!step.AppliesTo(result.Type) || (!oldShape && step.From < SectionsSince)) continue;
            // a sound choice the author took the new sound of for this block (the migrate dialog, ample migrate --new-sound): no old word
            if (step.Choice && song?.NewSound is { } takesNew && takesNew(block))
            {
                if (step.NewSoundSong is { } inSong) result = inSong(result, song);
                else if (step.NewSoundBlock is { } newSound) result = newSound(result);   // a step that also rewrites the text for the new sound (CurveCalls.Canonical)
                continue;
            }

            result = song is not null && step.Song is { } withSong ? withSong(result, song) : step.Block(result);
        }

        return result;
    }

    /// <summary>The block with the values <paramref name="value"/> gives; the same object when no value changes.</summary>
    public static BlockNode WithValues(BlockNode block, Func<Parameter, string> value)
    {
        ArgumentNullException.ThrowIfNull(block);
        ArgumentNullException.ThrowIfNull(value);
        List<Parameter>? changed = null;
        for (int i = 0; i < block.Parameters.Count; i++)
        {
            Parameter p = block.Parameters[i];
            string next = value(p);
            if (string.Equals(next, p.Value, StringComparison.Ordinal)) continue;
            changed ??= [.. block.Parameters];
            changed[i] = p with { Value = next, Untied = null };   // the notes in one piece are those of the old value
        }

        return changed is null ? block : WithParameters(block, changed);
    }

    /// <summary>A copy of the block with other parameters (every other list and the header as they are): what a step returns when it adds a parameter.</summary>
    public static BlockNode WithParameters(BlockNode block, IEnumerable<Parameter> parameters, List<SectionNode>? sections = null)
    {
        ArgumentNullException.ThrowIfNull(block);
        ArgumentNullException.ThrowIfNull(parameters);
        BlockNode copy = block.CopyHeader(sections ?? block.Sections);
        copy.Parts.AddRange(block.Parts);
        copy.Flags.AddRange(block.Flags);
        copy.Directives.AddRange(block.Directives);
        copy.Froms.AddRange(block.Froms);
        copy.ControlRefs.AddRange(block.ControlRefs);
        copy.Parameters.AddRange(parameters);
        return copy;
    }

    /// <summary>
    /// The block types that changed after a song written for <paramref name="from"/>: the definition says so (<see cref="TemplateSpec.StableSince"/>), a step may add more.
    /// </summary>
    /// <param name="spec">The language data (the definitions of the built-in blocks).</param>
    /// <param name="from">The version the song was written for.</param>
    /// <param name="steps">The steps to look at (the registered ones when null).</param>
    public static IReadOnlySet<string> StaleTypes(SpecData spec, int from, IReadOnlyList<UpgradeStep>? steps = null)
    {
        ArgumentNullException.ThrowIfNull(spec);
        HashSet<string> types = new(TouchedTypes(from, steps), StringComparer.Ordinal);
        types.UnionWith(spec.Templates.Values.Where(t => t.StableSince > from).Select(t => t.Id));
        return types;
    }

    /// <summary>
    /// Whether an upgrade from <paramref name="from"/> to the current version has a step that looks at every block, whatever its type.
    /// </summary>
    /// <param name="from">The version the song was written for.</param>
    /// <param name="steps">The steps to look at (the registered ones when null).</param>
    public static bool TouchesEveryType(int from, IReadOnlyList<UpgradeStep>? steps = null) => (steps ?? Steps).Any(s => s.From >= from && s.AppliesToEveryType);

    /// <summary>The steps whose case the lines of a song may hold (<see cref="UpgradeStep.InText"/>): what a note about one song counts with.</summary>
    /// <param name="lines">The lines of the song.</param>
    public static IReadOnlyList<UpgradeStep> StepsFor(IReadOnlyList<string> lines) => [.. Steps.Where(s => s.InText?.Invoke(lines) != false)];

    /// <summary>
    /// The block types an upgrade from <paramref name="from"/> to the current version touches by name (the steps for every type are told by <see cref="TouchesEveryType"/>).
    /// </summary>
    public static IReadOnlySet<string> TouchedTypes(int from, IReadOnlyList<UpgradeStep>? steps = null)
    {
        // a step for every type (UpgradeStep.AppliesToEveryType) lists none here: ask TouchesEveryType
        HashSet<string> types = new(StringComparer.Ordinal);
        foreach (UpgradeStep step in steps ?? Steps)
        {
            if (step.From >= from) types.UnionWith(step.TouchedTypes);
        }

        return types;
    }
}

/// <summary>One step from version <see cref="From"/> to <see cref="From"/> + 1.</summary>
/// <param name="From">The version the step starts at.</param>
/// <param name="Title">What the step changes, in a sentence (shown before a migration is done).</param>
/// <param name="TouchedTypes">The block types the step changes (only blocks of these types are given to <paramref name="Block"/>).</param>
/// <param name="Block">The change of one block: pure, the same sound before and after. It may change values and add parameters, not remove them;
/// it returns the same object when nothing changes. The migration writes the changed values on their own lines and adds a line per added parameter.</param>
public sealed record UpgradeStep(int From, string Title, IReadOnlySet<string> TouchedTypes, Func<BlockNode, BlockNode> Block)
{
    /// <summary>
    /// The change of one block when the whole song is known (a migration, a build): it writes the old word only where the migrated song would otherwise sound
    /// different (owner, 2026-12-07). Null when the step does not depend on the song.
    /// </summary>
    public Func<BlockNode, SongFacts, BlockNode>? Song { get; init; }

    /// <summary>
    /// Gets a value indicating whether the step is a sound choice (owner, 2026-12-19): it keeps the old sound by default, and the author may take the new one per block
    /// (<see cref="SongFacts.NewSound"/>). Every step from ample 3 on is one; each must be in the registry of sound changes (<c>SoundChanges</c>).
    /// </summary>
    public bool Choice { get; init; }

    /// <summary>
    /// Gets the key of the entry of this step in the registry of sound changes (<c>SoundChange.Key</c>); set on every <see cref="Choice"/> step,
    /// so a dialog finds the text change of the step it shows.
    /// </summary>
    public string? Key { get; init; }

    /// <summary>
    /// Gets the change of a block whose author took the new sound of a <see cref="Choice"/> step: null when the new sound needs no text (the step only adds an old word).
    /// A step whose new sound is a rewrite of the text (the spaced curve call written without its space) gives it here.
    /// </summary>
    public Func<BlockNode, BlockNode>? NewSoundBlock { get; init; }

    /// <summary>Gets the change of a block whose author took the new sound, when it depends on the song (see <see cref="NewSoundBlock"/>).</summary>
    public Func<BlockNode, SongFacts, BlockNode>? NewSoundSong { get; init; }

    /// <summary>
    /// Gets a cheap look at the lines of a song, before anything is migrated: whether they may hold the case of the step (it can say yes too often, never no where a
    /// block has one). Null: every song with a block of <see cref="TouchedTypes"/> may. It saves the second parse of the migration a check offers.
    /// </summary>
    public Func<IReadOnlyList<string>, bool>? InText { get; init; }

    /// <summary>
    /// Gets what a <see cref="Choice"/> step asks about one block, in a sentence with the values of that block (the level now and as written); null when
    /// <see cref="Title"/> says it all. An empty text when the block has nothing to ask.
    /// </summary>
    public Func<BlockNode, SongFacts, string>? Question { get; init; }

    /// <summary>
    /// Gets a value indicating whether the step looks at every block, whatever its type (it reads the text of any parameter): then <see cref="TouchedTypes"/> lists none
    /// and stays a real set; use <see cref="AppliesTo"/> to ask for one block.
    /// </summary>
    public bool AppliesToEveryType { get; init; }

    /// <summary>Whether the step is given a block of this type.</summary>
    /// <param name="type">The block type.</param>
    public bool AppliesTo(string type) => AppliesToEveryType || TouchedTypes.Contains(type);
}
