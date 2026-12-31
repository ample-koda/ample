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
        new("FileStart.ExactFrom", 4, SoundChangeKind.Choice,
            "offset in an import-audio block waits before the sound for every file, and the file begins at the first written placement. In ample 3 a WAV of 24 bits or more had both the other "
            + "way round: offset 1 s cut the first second off the file.",
            "Such a file is read at its full depth on a path of its own, and that path counted the other way. A 16-bit file and a loop were right.")
        {
            Find = FileStartHits,
            Headline = "offset waits before every sound file",
        },
        new("FileStart.Legacy", 4, SoundChangeKind.Kept,
            "file-start ample-legacy-v0.3.2 keeps the place where ample 3 began the file of one block.",
            "The word the migration writes for a block that keeps its old sound."),
        new("EchoRing.RingsFrom", 4, SoundChangeKind.Choice,
            "A delay, reverb, convolution or galactic without a placement rings out after a short sound. In ample 3 the build cut it off at the last bar of the sound that feeds it.",
            "Such a block was as long as its input. Live play let the echo ring, so a song sounded other than its build.")
        {
            Find = EchoRingHits,
            Headline = "an echo rings out after a short clip",
        },
        new("EchoRing.Legacy", 4, SoundChangeKind.Kept,
            "ring-out ample-legacy-v0.3.2 keeps the cut of ample 3 for one block.",
            "The word the migration writes for a block that keeps its old sound."),
        new("DelayTime.ExactFrom", 4, SoundChangeKind.Choice,
            "A delay with sections echoes after the time that is written, however long. In ample 3 a time above 486.95 ms came out wrong and the echo sounded with "
            + "the sound itself.",
            "The time was worked out in a whole number that a longer one did not fit in.")
        {
            Find = doc => WordHits(doc, DelayTime.Word, true, "Ample 3 worked its long time out wrongly; ample 4 echoes after the time that is written."),
            Headline = "a long echo comes at its time",
        },
        new("DelayTime.Legacy", 4, SoundChangeKind.Kept,
            "long-time ample-legacy-v0.3.2 keeps the echo time of ample 3 for one delay.",
            "The word the migration writes for a block that keeps its old sound."),
        new("OpenLength.FollowsFrom", 4, SoundChangeKind.Choice,
            "A clip, a drums block and a send without a length last as long as what they hold when that is more than 8 bars. In ample 3 they stopped after bar 8.",
            "A block without a length counted as 8 bars, whatever its notes or its inputs were.")
        {
            Find = doc => WordHits(doc, OpenLength.Word, false, "It says no length: ample 3 stopped it after 8 bars, ample 4 plays all it holds."),
            Headline = "a block without a length plays all it holds",
        },
        new("OpenLength.Legacy", 4, SoundChangeKind.Kept,
            "open-length ample-legacy-v0.3.2 keeps the 8 bars of ample 3 for one block.",
            "The word the migration writes for a block that keeps its old sound."),
        new("NoteSteps.ExactFrom", 4, SoundChangeKind.Choice,
            "repeat, shift and bars in a note pipeline keep to the bar lines of a song that changes its meter, and every pass of a repeat strikes its tied notes "
            + "again.",
            "Ample 3 took every bar as long as the first and kept the tie numbers of the first pass.")
        {
            Find = doc => WordHits(doc, NoteSteps.Word, false, "A step of its pipeline counts bars or repeats notes: ample 4 keeps to the bar lines and strikes every pass."),
            Headline = "repeat, shift and bars keep to the bar lines",
        },
        new("NoteSteps.Legacy", 4, SoundChangeKind.Kept,
            "note-steps ample-legacy-v0.3.2 keeps the steps of ample 3 for one clip.",
            "The word the migration writes for a block that keeps its old sound."),
        new("KeyInput.UsedFrom", 4, SoundChangeKind.Choice,
            "A gate and a limiter without sections listen to the sound on their key. In ample 3 they listened to their own sound.",
            "The connection was taken, but only the blocks with sections used it.")
        {
            Find = doc => WordHits(doc, KeyInput.Word, true, "It has a key: ample 3 left it out, ample 4 listens to it."),
            Headline = "a gate or limiter listens to its key",
        },
        new("KeyInput.Legacy", 4, SoundChangeKind.Kept,
            "key-input ample-legacy-v0.3.2 keeps a gate or limiter on its own sound, as in ample 3.",
            "The word the migration writes for a block that keeps its old sound."),
        new("StepGrid.BeatFrom", 4, SoundChangeKind.Choice,
            "Every step of a chop starts on its place on the beat. In ample 3 the steps were as long as the first and drifted off the beat.",
            "A step was rounded to a whole sample and that length was used for all of them.")
        {
            Find = doc => WordHits(doc, StepGrid.Word, false, "Its steps lie on the beat in ample 4; in ample 3 they drifted by a few samples."),
            Headline = "the steps of a chop stay on the beat",
        },
        new("StepGrid.Legacy", 4, SoundChangeKind.Kept,
            "step-grid ample-legacy-v0.3.2 keeps the steps of ample 3 for one chop.",
            "The word the migration writes for a block that keeps its old sound."),
        new("WidthControl.FollowsFrom", 4, SoundChangeKind.Choice,
            "A width with an expression over a control follows that control. In ample 3 it kept the first number of the text.",
            "The value was read before the control was worked out.")
        {
            Find = doc => WordHits(doc, WidthControl.Word, true, "Its width reads a control: ample 3 played the first number, ample 4 follows it."),
            Headline = "a width follows its control",
        },
        new("WidthControl.Legacy", 4, SoundChangeKind.Kept,
            "width-control ample-legacy-v0.3.2 keeps the first number for one width, as in ample 3.",
            "The word the migration writes for a block that keeps its old sound."),
        new("LongNotes.FullFrom", 4, SoundChangeKind.Choice,
            "A note of a melody that is longer than what is left of its bar sounds as long as it says. In ample 3 it stopped at the bar line.",
            "A melody was written bar by bar and a note was cut to its bar without a word.")
        {
            Find = doc => WordHits(doc, LongNotes.Word, true, "A note of its melody goes over the bar line: ample 3 stopped it there, ample 4 plays it in full."),
            Headline = "a long melody note sounds over the bar line",
        },
        new("LongNotes.Legacy", 4, SoundChangeKind.Kept,
            "long-notes ample-legacy-v0.3.2 keeps the stop at the bar line for one clip, as in ample 3.",
            "The word the migration writes for a block that keeps its old sound."),
        new("BowLoop.SteadyFrom", 4, SoundChangeKind.Choice,
            "Every note of the modal model dies out. In ample 3 a few high notes with a few geometries kept a tone near 10 kHz that never stopped.",
            "The bowed part feeds itself back over a few whole samples, and for some pitches that loop had a gain above 1.")
        {
            Find = doc => WordHits(doc, BowLoop.Word, false, "Its highest partials go round with less in ample 4, so every note dies out."),
            Headline = "no modal note keeps sounding",
        },
        new("BowLoop.Legacy", 4, SoundChangeKind.Kept,
            "bow-loop ample-legacy-v0.3.2 keeps the bowed loop of ample 3 for one block.",
            "The word the migration writes for a block that keeps its old sound."),
        new("HighNotes.HeldFrom", 4, SoundChangeKind.Choice,
            "The flute presets velvet and velvet-pure hold their notes above g5. In ample 3 a held note above b5 lost its tone and left only breath.",
            "Their breath and jet were set for the low notes.")
        {
            Find = doc => WordHits(doc, HighNotes.Word, false, "Its notes above g5 get more breath in ample 4."),
            Headline = "the velvet flutes hold their high notes",
        },
        new("HighNotes.Legacy", 4, SoundChangeKind.Kept,
            "high-notes ample-legacy-v0.3.2 keeps the high notes of ample 3 for one block.",
            "The word the migration writes for a block that keeps its old sound."),
        new("ToneLevel.HeadroomFrom", 4, SoundChangeKind.Choice,
            "The built-in tones of a sequencer (square, saw, triangle) are 6 dB softer, so a loud note stays below full scale.",
            "In ample 3 one note above velocity 91 was louder than full scale and was clipped at the output.")
        {
            Find = doc => WordHits(doc, ToneLevel.Word, false, "Its built-in tones are 6 dB softer in ample 4."),
            Headline = "the tones of a sequencer have headroom",
        },
        new("ToneLevel.Legacy", 4, SoundChangeKind.Kept,
            "tone-level ample-legacy-v0.3.2 keeps the level of ample 3 for one sequencer.",
            "The word the migration writes for a block that keeps its old sound."),
        new("LastNotes.RingsFrom", 4, SoundChangeKind.Choice,
            "With tail on, an instrument that plays to the last bar of the song sounds on with its release. In ample 3 it stopped at the bar line.",
            "An instrument made no sound after the last bar of its notes, so the tail had nothing to play.")
        {
            Find = doc => WordHits(doc, LastNotes.Word, false, "An instrument that plays to the last bar stops there in ample 3; in ample 4 its release sounds on."),
            Headline = "the last notes sound on into the tail",
        },
        new("LastNotes.Legacy", 4, SoundChangeKind.Kept,
            "last-notes ample-legacy-v0.3.2 keeps the stop at the last bar line, as in ample 3.",
            "The word the migration writes for a block that keeps its old sound."),
        new("FreePhase.SongFrom", 4, SoundChangeKind.Choice,
            "A free LFO, oscillator or operator of a synth or a sampler (retrigger free, phase-mode free) runs on the clock of the song, so a clip that begins in bar 4 meets it a few bars on. "
            + "In ample 3 it counted from the first bar of the block, and a clip in bar 4 sounded as one in bar 1.",
            "The take was made from its own bar 1 and its place in the song was not handed on.")
        {
            Find = doc => WordHits(doc, FreePhase.Word, false, "It has a free phase and begins after bar 1: ample 3 counted from its first bar, ample 4 counts from bar 1 of the song."),
            Headline = "free LFOs and oscillators run on the clock of the song",
        },
        new("FreePhase.Legacy", 4, SoundChangeKind.Kept,
            "free-phase ample-legacy-v0.3.2 keeps the count from the first bar of the block, as in ample 3.",
            "The word the migration writes for a block that keeps its old sound."),
        new("PulseOffset.NoneFrom", 4, SoundChangeKind.Choice,
            "A pulse of a synth (wave pulse) that is not 50 % wide lies around zero, so its notes begin and end without a low thump. Its peaks are up to 6 dB "
            + "higher at the same loudness (4 dB at 22 %), so a limiter, a compressor or a distortion after it can do more. "
            + "In ample 3 the wave had an offset that grew as the pulse got narrower or wider.",
            "The offset was never taken off; a dc-block in the voice only made the thump shorter.")
        {
            Find = doc => WordHits(doc, PulseOffset.Word, false, "It has a pulse that is not 50 % wide: ample 4 takes its offset off, and with it the low thump of every note. Its peaks get higher."),
            Headline = "a pulse has no low thump at the start and end of a note",
        },
        new("PulseOffset.Legacy", 4, SoundChangeKind.Kept,
            "pulse-offset ample-legacy-v0.3.2 keeps the offset of ample 3 for one synth.",
            "The word the migration writes for a block that keeps its old sound."),
        new("FileRead.ExactFrom", 4, SoundChangeKind.Choice,
            "A stereo sound file in an import-audio or ambience block stays stereo at every sample rate and in every format, in a build and in a preview build. "
            + "A file that is not at 44.1 kHz also keeps its "
            + "highest tones clean, and a long one stays in time to its end. In ample 3 such a file was mixed to mono, so a sound on one side was 6 dB softer.",
            "Only a 16-bit file at the rate of the song, and a deeper one that plays once, kept its two channels; the others went through the reader of the samplers, which gives one.")
        {
            Find = doc => WordHits(doc, FileRead.Word, false,
                "It plays a sound file: a stereo file that is not at 44.1 kHz, or of 24 bits and more in a loop, was mono in ample 3 and is stereo in ample 4. "
                + "A 16-bit file at 44.1 kHz builds the same."),
            Headline = "a stereo sound file stays stereo",
        },
        new("FileRead.Legacy", 4, SoundChangeKind.Kept,
            "file-read ample-legacy-v0.3.2 reads the sound file of one block as ample 3 did.",
            "The word the migration writes for a block that keeps its old sound."),
        new("TiedNotes.SamePitchFrom", 4, SoundChangeKind.Choice,
            "A piece of a tied note goes on only with a piece of the same number, pitch and channel that ends where it starts. In ample 3 the number was enough, so where two clips with "
            + "ties were merged, a choke input missed a cut and a plugin missed the pressure of a note, and in a gm channel of a sequencer the second of two notes with one number was struck "
            + "again at the bar line.",
            "Every clip counts its ties from the same number, and the notes of a merge kept them.")
        {
            Find = doc => TiedNoteHits(doc, null),
            Headline = "a merged tied note is not taken for a piece of another one",
        },
        new("TiedNotes.Legacy", 4, SoundChangeKind.Kept,
            "tied-notes ample-legacy-v0.3.2 keeps the ties by number for one clip, as in ample 3.",
            "The word the migration writes for a block that keeps its old sound."),
        new("TruePeakFilter.LongFrom", 4, SoundChangeKind.Choice,
            "A limiter with true-peak on holds the peaks between the samples of a bright sound under its ceiling, so it turns such a peak down up to about 1 dB more. "
            + "In ample 3 it read them too low.",
            "The filter that finds them was 16 samples long, too short for a sound with much above 15 kHz; it is 32 long now.")
        {
            Find = doc => WordHits(doc, TruePeakFilter.Word, false, "It counts the peaks between the samples: ample 4 finds more of them, so it turns a bright peak down a little more."),
            Headline = "a limiter with true-peak on holds bright peaks under its ceiling",
        },
        new("TruePeakFilter.Legacy", 4, SoundChangeKind.Kept,
            "true-peak-filter ample-legacy-v0.3.2 keeps the short filter of ample 3 for one limiter.",
            "The word the migration writes for a block that keeps its old sound."),
        new("VoicePeaks.KeepsFrom", 4, SoundChangeKind.Choice,
            "A loud drum voice (drum-voice, and a drums block with a kit of voices) keeps its peaks up to the output of the block, so a higher level or gain is louder and no more distorted. "
            + "In ample 3 every voice was cut at full scale first: the kick, the snare and the clap of the 909 lie there.",
            "The voices were kept as 16-bit samples, which cannot be louder than full scale.")
        {
            Find = doc => WordHits(doc, VoicePeaks.Word, false, "It plays synthesized drum voices: one that is louder than full scale keeps its peaks in ample 4, ample 3 cut them."),
            Headline = "a loud drum voice keeps its peaks",
        },
        new("VoicePeaks.Legacy", 4, SoundChangeKind.Kept,
            "voice-peaks ample-legacy-v0.3.2 cuts every drum voice of one block at full scale, as in ample 3.",
            "The word the migration writes for a block that keeps its old sound."),
        new("KitDefaults.BalancedFrom", 4, SoundChangeKind.Choice,
            "kit 909 without a name plays 909 balanced: the snare and the clap 6 dB and the hats 10 dB under the kick, so it makes a beat without a mixer. In ample 2 and 3 it played "
            + "909 modern, with the kick far above the rest. kit 909 modern gives the kit of ample 2 and 3.",
            "The voices of the 909 were set by their peak and not by how loud they are.")
        {
            Find = doc => [.. doc.Blocks.Where(b => !b.Skipped && AmpleVersions.OfBlock(b, AmpleVersions.Of(doc)) < KitDefaults.BalancedFrom && !ReferenceEquals(KitDefaults.Keep(b), b))
                .Select(b => new SoundChangeHit(b.Name, b.Line + 1, true, "It plays the kit 909 without a name: in ample 4 that is 909 balanced, in ample 2 and 3 it was 909 modern."))],
            Headline = "the kit 909 is in balance",
        },
        new("GapNotes.SilentFrom", 4, SoundChangeKind.Choice,
            "An instrument begins no note in a bar in which it has no clip, so a clip that you delete from the middle is silent, "
            + "also when it is the clip that gives the notes; what sounded before it rings out. "
            + "In ample 3 a synth, a sampler and most others played the notes between two clips.",
            "Those instruments got all the notes and never asked in which bars they play. A piano, a bass, a guitar and a gm did ask; a glide behind the gap still held "
            + "their note through it, and the last strum of a guitar rang until the next one.")
        {
            Find = doc => WordHits(doc, GapNotes.Word, false, "It, or the clip that gives its notes, has a gap between the clips: ample 3 played or gave the notes that lie there, "
                + "or held a note or a strum over it; ample 4 does not."),
            Headline = "a bar without a clip is silent",
        },
        new("GapNotes.Legacy", 4, SoundChangeKind.Kept,
            "gap-notes ample-legacy-v0.3.2 keeps the notes between two clips of one instrument, as in ample 3.",
            "The word the migration writes for a block that keeps its old sound."),
        new("InputPlaces.SongFrom", 4, SoundChangeKind.Choice,
            "A sound that begins later is heard at its own bar behind a send, a crossfade or a vocoder without a placement, and so is everything behind it."
            + " A key works at its own bars too: a kick that begins "
            + "at bar 5 ducks from bar 5. In ample 3 an instrument at bar 5 was heard from bar 1 behind the send, and that kick ducked from bar 1.",
            "The build laid every sound that went into the send, the crossfade or the vocoder, and every key, on the first frame of the block. "
            + "A mixer, a bus and a send with a placement did put them on their bars.")
        {
            Find = doc => WordHits(doc, InputPlaces.Word, false, "It gets a sound or a key from another bar than its own first one: "
                + "ample 3 played it from its first bar, ample 4 at the bar of the song where it lies."),
            Headline = "a late sound stays late behind a send and as a key",
        },
        new("InputPlaces.Legacy", 4, SoundChangeKind.Kept,
            "input-place ample-legacy-v0.3.2 lays the sounds of one send, crossfade or vocoder, or the key of one block, on its first bar, as in ample 3.",
            "The word the migration writes for a block that keeps its old sound."),
        new("ClapRender.OfflineFrom", 4, SoundChangeKind.Choice,
            "A build tells a CLAP plugin that it renders. A plugin that knows this may take the time for a better sound, so it can sound a little different from ample 3 and from live play.",
            "The host of ample 3 told a CLAP plugin nothing, so it worked as if it played live.")
        {
            Find = doc => WordHits(doc, ClapRender.Word, false, "It plays a CLAP plugin: a build of ample 4 tells it that it renders. Whether it sounds different depends on the plugin."),
            Headline = "a CLAP plugin knows that a build renders",
        },
        new("ClapRender.Legacy", 4, SoundChangeKind.Kept,
            "clap-render ample-legacy-v0.3.2 keeps the build of ample 3 for one block with a CLAP plugin.",
            "The word the migration writes for a block that keeps its old sound."),
        new("SfzKeys.ControlFrom", 4, SoundChangeKind.Choice,
            "The note_offset and octave_offset in the <control> of an SFZ file move its keys, as in other players. In ample 3 every region kept the keys that are written in it.",
            "The reader did not know the two opcodes; it said so in a warning.")
        {
            Find = doc => SfzKeyHits(doc, null),
            Headline = "an SFZ file with a note_offset plays on other keys",
        },
        new("SfzKeys.Legacy", 4, SoundChangeKind.Kept,
            "sfz-keys ample-legacy-v0.3.2 keeps the keys of an SFZ file as they are written, as in ample 3.",
            "The word the migration writes for a block that keeps its old sound."),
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
        new("ClipChords.FullFrom", 4, SoundChangeKind.Choice,
            "A chord symbol of a midi-clip builds its whole chord from ample 4 (Cmaj9, Gm11, D7sus4, C13, Ab5). Ample 3 played a quality after 9 as a triad without "
            + "a message, and one that starts with m as minor: Cmaj9 played C Eb G.",
            "The clip knew the qualities up to 9 only; the chords(...) helper refused the others.")
        {
            Find = ClipChordHits,
            Headline = "Chord symbols play the whole chord",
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
        new("ClipChords.Legacy", 4, SoundChangeKind.Kept,
            "chord-symbols ample-legacy-v0.3.1 keeps the reading of ample 3 in one midi-clip (a quality the old table did not know plays a triad).",
            KeptWhy),
        new("SetTuning.Legacy030", 4, SoundChangeKind.Kept,
            "tuning ample-legacy-v0.3.0 keeps the set tuning of ample 3 (vsco-2-ce/violin-pizzicato as named).",
            "A word for a song that wants the old pitch of the set."),
        new("ModuleSections.KeptFrom", 4, SoundChangeKind.None,
            "The sections of a block in a module go along when the module says ample 4.",
            "The version of the module file decides, so a song that migrates sounds the same; AMP2294 names what an older module leaves out."),
        new("ModuleNames.OwnFrom", 4, SoundChangeKind.None,
            "A formula in a module (notes riff.notes, cutoff 600 Hz + 3000 * sweep.level, kit synth:snap) names a block of the module when the module says ample 4.",
            "The version of the module file decides, so a song that migrates sounds the same; AMP2300 names the block an older module takes from the song."),
        new("AmpleVersions.HelperBarsMeterFrom", 4, SoundChangeKind.Choice,
            "The notes of a midi-clip that a helper, a constant or a sum works out are counted in bars of the song's meter: 3 beats a bar in 3/4 and 6/8. That is so for a length (4bars), for "
            + "the steps in a helper and for written or baked notes there. Ample 3 counted 4 beats a bar there in every meter.",
            "The same steps written alone in the clip already used the meter, so a helper put its notes in another place.")
        {
            Find = HelperBarsHits,
            Headline = "A bar in a helper is a bar of the song",
        },
        new("HelperBars.Legacy", 4, SoundChangeKind.Kept,
            "helper-bars ample-legacy-v0.3.2 keeps the four beats a bar of ample 3 in one midi-clip.",
            "The word the migration writes for a clip that keeps its old sound."),
        new("AmpleVersions.FailUncaughtFrom", 4, SoundChangeKind.None,
            "A fail in an audio process is caught by no try; a require is. The migration writes require where a catch must stay.",
            "A check: a song that builds sounds as before."),
        new("AmpleVersions.LegacyKitSpellingWarnsFrom", 4, SoundChangeKind.None,
            "kit builtin and kit kit/tape give the warning AMP1156; they play the same kit as kit ample-circuit.",
            "Messages only."),
        new("AmpleVersions.BarLineFrom", 4, SoundChangeKind.Choice,
            "A lone | in a melody is a bar line that takes no time; ample 3 played it as a rest of one beat (warning AMP1160). "
            + "Any other word that is not a note, a rest or a dynamic marker is the error AMP1158.",
            "The migration writes r for the |, so an old song sounds as before; the new sound keeps the | as a bar line.")
        {
            Find = BarLineHits,
            Headline = "A | in a melody is a bar line",
        },
        new("AmpleVersions.TimelineFrom", 4, SoundChangeKind.None,
            "A song can change its tempo and its meter later on (tempo 140 at 17, meter 7/8 at 9). An older song that says so is refused (AMP7132).",
            "New syntax: an older song that builds has one tempo and one meter, and both read as before."),
        new("OverBarNotes.From", 4, SoundChangeKind.None,
            "A note of a midi-clip may end after its bar (1:3:2:60:100); it plays as its tied pieces do. In an older song that is an error (AMP2012), as it was.",
            "New syntax: an older song that builds has no such note, so it reads as before."),
        new("AmpleVersions.QuoteRuleFrom", 4, SoundChangeKind.None,
            "Inside quotes a backslash takes the next character along in every reader. An older song keeps the reading it had, where a comment after an "
            + "escaped quote could stay in the text or a comment sign in the text could be taken out.",
            "A migrated song sounds the same: the migration writes a comment that the old reading took out of a text as spaces, and refuses a song with "
            + "another text that would read otherwise; it names the block and both readings."),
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
    /// <param name="sfzOffsets">What it says about the SFZ files of a block (<see cref="SfzOffsets.Resolver"/>), or null.</param>
    /// <returns>One row per rule and block, in the order of the rules and the song.</returns>
    public static IReadOnlyList<(SoundChange Change, SoundChangeHit Hit)> Rows(AmpleDocument doc, int to, SequenceAnswers? sequenceBends = null,
        Func<BlockNode, bool?>? sfzOffsets = null)
    {
        ArgumentNullException.ThrowIfNull(doc);
        List<(SoundChange, SoundChangeHit)> rows = [];
        foreach (SoundChange change in Between(AmpleVersions.Of(doc), to).Where(c => c.Kind is SoundChangeKind.Changes or SoundChangeKind.Choice && c.Find is not null))
        {
            IReadOnlyList<SoundChangeHit> hits = change.Key switch
            {
                "TiedBends.JoinsFrom" => TiedBendHits(doc, sequenceBends),
                "TiedNotes.SamePitchFrom" => TiedNoteHits(doc, sequenceBends),
                "SfzKeys.ControlFrom" => SfzKeyHits(doc, sfzOffsets),
                _ => change.Find!(doc),
            };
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

    // ample 4 (HelperBarsMeterFrom): a clip of a song that is not in 4/4 whose notes the language works out. Whether the bars move a note is known after the notes
    // are made only, so it may change
    private static List<SoundChangeHit> HelperBarsHits(AmpleDocument doc)
    {
        SongFacts song = SongFacts.Of(doc);
        int version = AmpleVersions.Of(doc);
        return
        [
            .. doc.Blocks.Where(b => !b.Skipped && !HelperBars.InMeter(b, version) && HelperBars.MayChange(b, song))
                .Select(b => new SoundChangeHit(b.Name, b.Line + 1, false, "Its notes are worked out with a helper, a constant or a sum: where they count bars, they move or last another time.")),
        ];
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

    // ample 4 (FileStart.ExactFrom): an import-audio with an offset, or with its placements out of order. Only a file of 24 bits or more is heard differently, and the song does not say what
    // the file is, so it may change
    private static List<SoundChangeHit> FileStartHits(AmpleDocument doc)
    {
        int version = AmpleVersions.Of(doc);
        List<SoundChangeHit> hits = [];
        foreach (BlockNode block in doc.Blocks.Where(b => !b.Skipped && FileStart.Types.Contains(b.Type)))
        {
            if (!FileStart.Matters(block) || FileStart.IsExact(block, version)) continue;
            string text = block.Parameters.FirstOrDefault(p => p.Name == "offset")?.Value.Trim() is { Length: > 0 } offset
                ? $"It has offset {offset}: with a WAV of 24 bits or more ample 3 counted it the other way, ample 4 waits that long before the sound."
                : "Its first written placement is not its earliest: with a WAV of 24 bits or more ample 3 began further on in the file, ample 4 begins the file at that placement.";
            hits.Add(new SoundChangeHit(block.Name, block.Line + 1, false, text));
        }

        return hits;
    }

    // ample 4 (EchoRing.RingsFrom): an echo without a placement whose readers take a longer sound. How loud it still is at the cut is not in the text, so it may change
    private static List<SoundChangeHit> EchoRingHits(AmpleDocument doc)
    {
        int version = AmpleVersions.Of(doc);
        return
        [
            .. doc.Blocks.Where(b => !b.Skipped && EchoRing.Types.Contains(b.Type) && !EchoRing.SaysOn(b, version) && EchoRing.Applies(b, doc.Blocks))
                .Select(b => new SoundChangeHit(b.Name, b.Line + 1, false, $"Ample 3 cut the {b.Type} off where its input ends; ample 4 lets it ring out.")),
        ];
    }

    // ample 4 (SfzKeys.ControlFrom): a block that names an SFZ file. A host that reads it knows whether a <control> of it moves the keys; without one, or when it cannot be read, it may
    private static List<SoundChangeHit> SfzKeyHits(AmpleDocument doc, Func<BlockNode, bool?>? sfzOffsets)
    {
        int version = AmpleVersions.Of(doc);
        List<SoundChangeHit> hits = [];
        foreach (BlockNode block in doc.Blocks.Where(b => !b.Skipped && SfzKeys.Word.Types.Contains(b.Type) && !SfzKeys.Word.IsNew(b, version) && SfzKeys.NamesSfz(b)))
        {
            bool? moves = sfzOffsets?.Invoke(block);
            if (moves == false) continue;
            hits.Add(new SoundChangeHit(block.Name, block.Line + 1, moves == true, moves == true
                ? "Its SFZ file has a note_offset or octave_offset: ample 3 left the keys where they are written, ample 4 moves them, so other samples or pitches play."
                : "It plays an SFZ file that is not read here: with a note_offset or octave_offset in its <control> the keys move in ample 4."));
        }

        return hits;
    }

    // ample 4: the blocks a SoundWord sounds different in (its own rule, the one the migration writes the word with)
    private static List<SoundChangeHit> WordHits(AmpleDocument doc, SoundWord word, bool certain, string text)
    {
        int version = AmpleVersions.Of(doc);
        SongFacts? song = null;
        List<SoundChangeHit> hits = [];
        foreach (BlockNode block in doc.Blocks.Where(b => !b.Skipped && word.Types.Contains(b.Type) && !word.IsNew(b, version)))
        {
            if (word.Sounds(block, song ??= SongFacts.Of(doc) with { WritesText = true })) hits.Add(new SoundChangeHit(block.Name, block.Line + 1, certain, text));
        }

        return hits;
    }

    // ample 4 (TiedNotes.SamePitchFrom): a clip of which a changed tie can be heard, or a sequencer with two notes of one number over a bar line in a gm channel
    private static List<SoundChangeHit> TiedNoteHits(AmpleDocument doc, SequenceAnswers? sequences)
    {
        int version = AmpleVersions.Of(doc);
        SongFacts song = SongFacts.Of(doc) with { WritesText = true, SequenceBends = sequences };
        return [.. doc.Blocks.Where(b => !b.Skipped && !TiedNotes.Word.IsNew(b, version) && !ReferenceEquals(TiedNotes.Word.KeepLegacy(b, song), b)).Select(b =>
            new SoundChangeHit(b.Name, b.Line + 1, false, b.Type == "sequencer"
                ? "Two notes of a gm channel can have the same tie number: ample 3 struck the second again at the bar line, ample 4 lets it sound on."
                : "Two of its notes can have the same tie number: ample 3 took the second for a piece of the first, ample 4 strikes it."))];
    }

    // ample 4 (TiedBends.JoinsFrom): a clip or sequencer with a tied bend in its text, or a clip with any bend outside 4/4 (will change), or whose notes the song text does not
    // show (may change)
    private static List<SoundChangeHit> TiedBendHits(AmpleDocument doc, SequenceAnswers? sequenceBends)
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

    // ample 4 (AmpleVersions.BarLineFrom): a midi-clip read as ample 3 whose melody has a lone |; the old reading gave it a rest of one beat
    private static List<SoundChangeHit> BarLineHits(AmpleDocument doc)
    {
        int version = AmpleVersions.Of(doc);
        return [.. doc.Blocks.Where(b => !b.Skipped && b.Type == "midi-clip" && ClipShorthand.IsLegacyBarLine(b, version)
                && b.Parameters.Any(p => p.Name == "melody" && ClipShorthand.MelodyWords(p.Value).Contains("|")))
            .Select(b => new SoundChangeHit(b.Name, b.Line + 1, true,
                "Its melody has a |: ample 3 played a rest of one beat there, ample 4 reads a bar line that takes no time, so the notes after it come earlier."))];
    }

    // ample 4 (ClipChords.FullFrom): a midi-clip read as ample 3 whose chords the full reading plays differently; the detail names the notes of both
    private static List<SoundChangeHit> ClipChordHits(AmpleDocument doc)
    {
        int version = AmpleVersions.Of(doc);
        SongFacts song = SongFacts.Of(doc) with { WritesText = true };
        List<SoundChangeHit> hits = [];
        foreach (BlockNode clip in doc.Blocks.Where(b => !b.Skipped && ClipChords.Types.Contains(b.Type)))
        {
            bool legacy = AmpleVersions.OfBlock(clip, version) < ClipChords.FullFrom
                ? !string.Equals(clip.Parameters.LastOrDefault(p => p.Name == ClipChords.Parameter)?.Value.Trim().Trim('"'), ClipChords.Full, StringComparison.Ordinal)
                : ClipChords.IsLegacy(clip);
            if (!legacy || ClipChords.Differing(clip).Count == 0) continue;
            hits.Add(new SoundChangeHit(clip.Name, clip.Line + 1, true, ClipChords.Question(clip, song)));
        }

        return hits;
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
