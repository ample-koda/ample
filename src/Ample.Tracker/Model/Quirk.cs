namespace Ample.Tracker;

// Numbers 0 to 137 are the behaviour bits of OpenMPT files (the MSF. chunk) in their order; the rest are AMPLE's own and only in the text.
// After OpenMPT soundlib/Snd_defs.h (BSD-3-Clause, see LICENSES/OpenMPT.txt).

/// <summary>The behaviours of old programs, by number. The names are those of the tracker text.</summary>
public static class Quirk
{
    /// <summary>Not a behaviour: marks a set that was stored.</summary>
    public const int Reserved = 0;
    /// <summary>The random swing of older OpenMPT.</summary>
    public const int MptOldSwingBehaviour = 1;
    /// <summary>A written volume goes to a plugin as a controller with its number and value the wrong way round, and glides strike again.</summary>
    public const int MidiCcBugEmulation = 2;
    /// <summary>Plugins are bent a little less than the note moves.</summary>
    public const int OldMidiPitchBends = 3;
    /// <summary>Volumes glide in 5 ms as in FT2.</summary>
    public const int Ft2Ramping = 4;
    /// <summary>Tempo effects are speeds: the module was timed by the screen.</summary>
    public const int ModVblank = 5;
    /// <summary>Slides move at speed 1 as well.</summary>
    public const int SlidesAtSpeed1 = 6;
    /// <summary>Pitch is in Hz.</summary>
    public const int PeriodsAreHertz = 7;
    /// <summary>The tempo stays within 32 to 255.</summary>
    public const int TempoClamp = 8;
    /// <summary>The global volume slide remembers per channel.</summary>
    public const int PerChannelGlobalVolSlide = 9;
    /// <summary>Setting the pan does not end surround.</summary>
    public const int PanOverride = 10;
    /// <summary>An instrument number alone after a cut does nothing.</summary>
    public const int ItInstrWithoutNoteCut = 11;
    /// <summary>The volume column's pitch slides are four times as big.</summary>
    public const int ItVolColFinePortamento = 12;
    /// <summary>The arpeggio multiplies the pitch.</summary>
    public const int ItArpeggio = 13;
    /// <summary>A delay beyond the row keeps its note out.</summary>
    public const int ItOutOfRangeDelay = 14;
    /// <summary>Vibrato and glide memories are shared as in IT.</summary>
    public const int ItPortaMemoryShare = 15;
    /// <summary>A finished pattern loop moves its start to the next row.</summary>
    public const int ItLoopTarget = 16;
    /// <summary>Jumps around pattern loops as in IT and FT2.</summary>
    public const int ItFt2PatternLoop = 17;
    /// <summary>A new note keeps the direction of a ping-pong loop.</summary>
    public const int ItPingpongKeep = 18;
    /// <summary>Envelopes start again when IT starts them.</summary>
    public const int ItEnvelopeReset = 19;
    /// <summary>A cut forgets the last note.</summary>
    public const int ItClearOldNoteAfterCut = 20;
    /// <summary>IT's wave tables and vibrato.</summary>
    public const int ItWaves = 21;
    /// <summary>IT's tremor counters.</summary>
    public const int ItTremor = 22;
    /// <summary>IT's retrigger counter.</summary>
    public const int ItRetrigger = 23;
    /// <summary>The rate of a sample is taken again at every note.</summary>
    public const int ItMultisample = 24;
    /// <summary>A glide that arrived forgets its target.</summary>
    public const int ItPortaTargetReached = 25;
    /// <summary>A break ends a pattern loop.</summary>
    public const int ItPatternLoopBreak = 26;
    /// <summary>An offset beyond the sample is ignored, or goes to the end with old effects.</summary>
    public const int ItOffset = 27;
    /// <summary>The random swing of IT.</summary>
    public const int ItSwing = 28;
    /// <summary>The action of the last note comes back at every note.</summary>
    public const int ItNnaReset = 29;
    /// <summary>A cut stops the sample and not only the volume.</summary>
    public const int ItCutStops = 30;
    /// <summary>Envelopes advance before they are read.</summary>
    public const int ItEnvelopePosition = 31;
    /// <summary>An instrument next to a glide as in IT.</summary>
    public const int ItPortaInstrument = 32;
    /// <summary>A ping-pong loop plays its last frame once.</summary>
    public const int ItPingpongMode = 33;
    /// <summary>The note of the pattern is remembered, not that of the map.</summary>
    public const int ItRealNote = 34;
    /// <summary>SAx works without a note.</summary>
    public const int ItHighOffsetNoRetrig = 35;
    /// <summary>The filter as in IT.</summary>
    public const int ItFilter = 36;
    /// <summary>The pan envelope is off in surround.</summary>
    public const int ItNoSurroundPan = 37;
    /// <summary>A retrigger does not start a sample that ended.</summary>
    public const int ItRetrigShort = 38;
    /// <summary>A glide without a sounding note plays it.</summary>
    public const int ItPortaNoNote = 39;
    /// <summary>A glide does not press the key again.</summary>
    public const int KeepOffOnPorta = 40;
    /// <summary>The volume column has a memory of its own.</summary>
    public const int ItVolColMemory = 41;
    /// <summary>A sample that changes in a glide starts at its beginning.</summary>
    public const int ItPortamentoSwapResetsPos = 42;
    /// <summary>A key without a sample does nothing.</summary>
    public const int ItEmptyMap = 43;
    /// <summary>The first tick of a delayed row as in IT.</summary>
    public const int ItFirstTickHandling = 44;
    /// <summary>The random panbrello holds its value.</summary>
    public const int ItSampleAndHoldPanbrello = 45;
    /// <summary>A new note ends a glide.</summary>
    public const int ItClearPortaTarget = 46;
    /// <summary>The pan keeps the last panbrello value.</summary>
    public const int ItPanbrelloHold = 47;
    /// <summary>The pan is set at a note and not at an instrument.</summary>
    public const int ItPanningReset = 48;
    /// <summary>Pattern loops with jumps as in older OpenMPT.</summary>
    public const int ItPatternLoopWithJumpsOld = 49;
    /// <summary>An instrument number next to a key off.</summary>
    public const int ItInstrWithOff = 50;
    /// <summary>FT2's arpeggio order and clamps.</summary>
    public const int Ft2Arpeggio = 51;
    /// <summary>FT2's retrigger.</summary>
    public const int Ft2Retrigger = 52;
    /// <summary>The volume column's vibrato skips the first tick.</summary>
    public const int Ft2VolColVibrato = 53;
    /// <summary>A glide without a sounding note stays silent.</summary>
    public const int Ft2PortaNoNote = 54;
    /// <summary>A key off without a volume envelope sets the volume to 0.</summary>
    public const int Ft2KeyOff = 55;
    /// <summary>FT2's pan slide in the volume column.</summary>
    public const int Ft2PanSlide = 56;
    /// <summary>An offset beyond the sample stops the note.</summary>
    public const int Ft2St3OffsetOutOfRange = 57;
    /// <summary>Only X1 and X2 exist.</summary>
    public const int Ft2RestrictXCommand = 58;
    /// <summary>A retrigger next to a delay is ignored.</summary>
    public const int Ft2RetrigWithNoteDelay = 59;
    /// <summary>Lxx moves the pan envelope only when the volume envelope has a sustain point.</summary>
    public const int Ft2SetPanPosition = 60;
    /// <summary>A glide takes the volume of the new instrument and keeps the old sound.</summary>
    public const int Ft2PortaIgnoreInstr = 61;
    /// <summary>FT2's volume column has no memory.</summary>
    public const int Ft2VolColMemory = 62;
    /// <summary>The next pattern starts at the row of the last E60.</summary>
    public const int Ft2E60Restart = 63;
    /// <summary>Voices at volume 0 run on.</summary>
    public const int Ft2ProcessSilent = 64;
    /// <summary>An instrument number alone takes the volume of the sounding sample.</summary>
    public const int Ft2ReloadSampleSettings = 65;
    /// <summary>A glide next to a delay is ignored.</summary>
    public const int Ft2PortaDelay = 66;
    /// <summary>A note out of range is ignored.</summary>
    public const int Ft2Transpose = 67;
    /// <summary>Pattern loops with jumps as in FT2.</summary>
    public const int Ft2PatternLoopWithJumps = 68;
    /// <summary>A new note keeps the target of a glide.</summary>
    public const int Ft2KeepPortaTarget = 69;
    /// <summary>An envelope past its loop end goes on.</summary>
    public const int Ft2EnvelopeEscape = 70;
    /// <summary>FT2's tremor counter.</summary>
    public const int Ft2Tremor = 71;
    /// <summary>A delay beyond the row keeps its instrument for later.</summary>
    public const int Ft2OutOfRangeDelay = 72;
    /// <summary>Pitch in FT2's periods with their overflow.</summary>
    public const int Ft2Periods = 73;
    /// <summary>A pan next to a delayed key off is ignored.</summary>
    public const int Ft2PanWithDelayedNoteOff = 74;
    /// <summary>FT2's volume column next to a delay.</summary>
    public const int Ft2VolColDelay = 75;
    /// <summary>The fine tune has steps of 1/16 semitone in tables.</summary>
    public const int Ft2FinetunePrecision = 76;
    /// <summary>Muted channels do no global effects.</summary>
    public const int St3NoMutedChannels = 77;
    /// <summary>Most effects share one memory.</summary>
    public const int St3EffectMemory = 78;
    /// <summary>A sample next to a glide changes only the volume (Gravis).</summary>
    public const int St3PortaSample = 79;
    /// <summary>The two vibratos share a memory and a unit.</summary>
    public const int St3VibratoMemory = 80;
    /// <summary>Pitch out of range stops the note.</summary>
    public const int St3LimitPeriod = 81;
    /// <summary>Slides after an arpeggio go on from its pitch.</summary>
    public const int St3PortaAfterArpeggio = 82;
    /// <summary>A loop at the start plays the whole sample once first.</summary>
    public const int ModOneShotLoops = 83;
    /// <summary>Pan effects are ignored.</summary>
    public const int ModIgnorePanning = 84;
    /// <summary>A sample number alone changes the sample at the loop's end.</summary>
    public const int ModSampleSwap = 85;
    /// <summary>A key off next to an instrument as in FT2.</summary>
    public const int Ft2NoteOffFlags = 86;
    /// <summary>An instrument number alone changes only the volume when its map has other samples.</summary>
    public const int ItMultisampleNumber = 87;
    /// <summary>A repeated row strikes a delayed note again.</summary>
    public const int RowDelayWithNoteDelay = 88;
    /// <summary>The falling tremolo follows the vibrato position.</summary>
    public const int Ft2ModTremoloRampWaveform = 89;
    /// <summary>Up, down and the fine slides remember apart.</summary>
    public const int Ft2PortaMemory = 90;
    /// <summary>A delay beyond the row plays on the next row.</summary>
    public const int ModOutOfRangeNoteDelay = 91;
    /// <summary>A tempo takes hold on the second tick.</summary>
    public const int ModTempoSecondTick = 92;
    /// <summary>The pan envelope goes on at a release only with its volume envelope.</summary>
    public const int Ft2PanSustainRelease = 93;
    /// <summary>The release node of older OpenMPT.</summary>
    public const int LegacyReleaseNode = 94;
    /// <summary>The FM chip's two waves drift as they should.</summary>
    public const int OplBeatingOscillators = 95;
    /// <summary>A note without an instrument takes the last offset.</summary>
    public const int St3OffsetNoInstr = 96;
    /// <summary>The release node of OpenMPT before 1.28.</summary>
    public const int ReleaseNodePastSustainBug = 97;
    /// <summary>A delay without a note strikes the last one again.</summary>
    public const int Ft2NoteDelayWithoutInstr = 98;
    /// <summary>An FM note can be released and still move.</summary>
    public const int OplFlexibleNoteOff = 99;
    /// <summary>An instrument next to a key off, with old effects.</summary>
    public const int ItOffInstrOldFx = 100;
    /// <summary>For a plugin, a key off counts as a note for the volume that is sent.</summary>
    public const int MidiVolumeOnNoteOffBug = 101;
    /// <summary>The pan of a sample does not stay on the channel.</summary>
    public const int ItDoNotOverrideChannelPan = 102;
    /// <summary>Pattern loops with jumps as in IT.</summary>
    public const int ItPatternLoopWithJumps = 103;
    /// <summary>The duplicate check looks at the note of the pattern.</summary>
    public const int ItDct = 104;
    /// <summary>FM notes follow the new note action.</summary>
    public const int OplNna = 105;
    /// <summary>A retrigger after a cut is silent.</summary>
    public const int St3RetrigAfterNoteCut = 106;
    /// <summary>A sample number alone changes the sample (Sound Blaster).</summary>
    public const int St3SampleSwap = 107;
    /// <summary>A retrigger strikes an FM note.</summary>
    public const int OplRealRetrig = 108;
    /// <summary>An FM voice stays set when its volume is 0.</summary>
    public const int OplNoResetAtEnvelopeEnd = 109;
    /// <summary>A pitch of 0 stops an FM note.</summary>
    public const int OplStop0hz = 110;
    /// <summary>A new FM note releases the old one first.</summary>
    public const int OplOffOnNote = 111;
    /// <summary>A glide keeps its direction for a tick when the target moves.</summary>
    public const int Ft2PortaDirection = 112;
    /// <summary>The lowest pitch is limited.</summary>
    public const int ApplyUpperPeriodLimit = 113;
    /// <summary>An offset works without a note.</summary>
    public const int ApplyOffsetWithoutNote = 114;
    /// <summary>The pan that follows the key as in IT.</summary>
    public const int ItPitchPan = 115;
    /// <summary>Ping-pong loops of older OpenMPT.</summary>
    public const int ImprecisePingPongLoops = 116;
    /// <summary>A note that is glided to is struck again in a plugin.</summary>
    public const int PluginIgnoreTonePortamento = 117;
    /// <summary>A glide with an FM note starts a tick later.</summary>
    public const int St3TonePortaWithAdlibNote = 118;
    /// <summary>A sample next to a glide sets the filter again.</summary>
    public const int ItFilterResetPorta = 119;
    /// <summary>An instrument alone at the start plays C-0.</summary>
    public const int ItInitialNoteMemory = 120;
    /// <summary>A plugin is taken to stand at program 1 and bank 1, so that these are not sent at the start.</summary>
    public const int PluginDefaultProgramAndBank1 = 121;
    /// <summary>A glide does not go back into the sustain loop.</summary>
    public const int ItNoSustainOnPorta = 122;
    /// <summary>A key without a sample makes the whole cell void.</summary>
    public const int ItEmptyMapIgnoresCell = 123;
    /// <summary>An offset next to an instrument number alone works.</summary>
    public const int ItOffsetWithInstrNumber = 124;
    /// <summary>A note without an instrument goes on in the sample.</summary>
    public const int ContinueSampleWithoutInstr = 125;
    /// <summary>The channel's plugin gets the notes of instruments without one.</summary>
    public const int MidiNotesFromChannelPlugin = 126;
    /// <summary>Glide in both columns moves twice.</summary>
    public const int ItDoublePortamentoSlides = 127;
    /// <summary>A fine slide in a combined effect does nothing.</summary>
    public const int S3mIgnoreCombinedFineSlides = 128;
    /// <summary>The sample's vibrato stops growing at a key off.</summary>
    public const int Ft2AutovibratoAbort = 129;
    /// <summary>The song position for plugins as in older OpenMPT; AMPLE gives plugins no position, so it changes nothing.</summary>
    public const int LegacyPpqPos = 130;
    /// <summary>Notes that a plugin goes on with (NNA continue) end with the next key off of their channel.</summary>
    public const int LegacyPluginNnaBehaviour = 131;
    /// <summary>A carried envelope starts again after a key off.</summary>
    public const int ItCarryAfterOff = 132;
    /// <summary>The memory of an offset needs a note.</summary>
    public const int Ft2OffsetMemoryRequiresNote = 133;
    /// <summary>A cut next to a glide works.</summary>
    public const int ItNoteCutWithPorta = 134;
    /// <summary>The volume column's slides stay in its own memory.</summary>
    public const int ItVolColNoSlidePropagation = 135;
    /// <summary>A filter envelope that ended at its start holds.</summary>
    public const int ItStoppedFilterEnvAtStart = 136;
    /// <summary>A carried envelope next to a compatible glide.</summary>
    public const int ItCarryCompatGxx = 137;
    /// <summary>ProTracker adds an offset twice.</summary>
    public const int PtOffset = 138;
    /// <summary>ProTracker's arpeggio wraps above B-3.</summary>
    public const int PtArpeggioWrap = 139;
    /// <summary>Vibrato and tremolo do nothing on the first tick.</summary>
    public const int PtNoTick0Vibrato = 140;
    /// <summary>The first two bytes of a sample are silent.</summary>
    public const int PtClearFirstWord = 141;
    /// <summary>A jump cancels a break to its left.</summary>
    public const int ModBreakCancel = 142;
    /// <summary>A break in a repeated row skips one more row.</summary>
    public const int ModRowDelayBreak = 143;
    /// <summary>One pattern loop for all channels.</summary>
    public const int St3OneLoopState = 144;
    /// <summary>SC0 is ignored.</summary>
    public const int St3Cut0 = 145;
    /// <summary>An offset beyond a loop wraps in it.</summary>
    public const int GusLoopWrap = 146;
    /// <summary>A vibrato of S3M is twice as deep, as in ScreamTracker 2.</summary>
    public const int St2Vibrato = 147;
    /// <summary>S3M goes up to period 1, as in Impulse Tracker and Schism Tracker; else 64 is the end.</summary>
    public const int S3mLowPeriods = 148;
    /// <summary>A plugin that is an instrument lets the samples through beside its own sound, whatever its slot says.</summary>
    public const int PluginInstrumentMix = 149;

    /// <summary>How many of them a file can store.</summary>
    public const int Stored = 138;
    /// <summary>How many there are.</summary>
    public const int Count = 150;

    private static readonly string[] Words =
    [
        "reserved", "mpt-old-swing-behaviour", "midi-cc-bug-emulation", "old-midi-pitch-bends",
        "ft2-ramping", "mod-vblank", "slides-at-speed1", "periods-are-hertz",
        "tempo-clamp", "per-channel-global-vol-slide", "pan-override", "it-instr-without-note-cut",
        "it-vol-col-fine-portamento", "it-arpeggio", "it-out-of-range-delay", "it-porta-memory-share",
        "it-loop-target", "it-ft2-pattern-loop", "it-pingpong-keep", "it-envelope-reset",
        "it-clear-old-note-after-cut", "it-waves", "it-tremor", "it-retrigger",
        "it-multisample", "it-porta-target-reached", "it-pattern-loop-break", "it-offset",
        "it-swing", "it-nna-reset", "it-cut-stops", "it-envelope-position",
        "it-porta-instrument", "it-pingpong-mode", "it-real-note", "it-high-offset-no-retrig",
        "it-filter", "it-no-surround-pan", "it-retrig-short", "it-porta-no-note",
        "keep-off-on-porta", "it-vol-col-memory", "it-portamento-swap-resets-pos", "it-empty-map",
        "it-first-tick-handling", "it-sample-and-hold-panbrello", "it-clear-porta-target", "it-panbrello-hold",
        "it-panning-reset", "it-pattern-loop-with-jumps-old", "it-instr-with-off", "ft2-arpeggio",
        "ft2-retrigger", "ft2-vol-col-vibrato", "ft2-porta-no-note", "ft2-key-off",
        "ft2-pan-slide", "ft2-st3-offset-out-of-range", "ft2-restrict-x-command", "ft2-retrig-with-note-delay",
        "ft2-set-pan-position", "ft2-porta-ignore-instr", "ft2-vol-col-memory", "ft2-e60-restart",
        "ft2-process-silent", "ft2-reload-sample-settings", "ft2-porta-delay", "ft2-transpose",
        "ft2-pattern-loop-with-jumps", "ft2-keep-porta-target", "ft2-envelope-escape", "ft2-tremor",
        "ft2-out-of-range-delay", "ft2-periods", "ft2-pan-with-delayed-note-off", "ft2-vol-col-delay",
        "ft2-finetune-precision", "st3-no-muted-channels", "st3-effect-memory", "st3-porta-sample",
        "st3-vibrato-memory", "st3-limit-period", "st3-porta-after-arpeggio", "mod-one-shot-loops",
        "mod-ignore-panning", "mod-sample-swap", "ft2-note-off-flags", "it-multisample-number",
        "row-delay-with-note-delay", "ft2-mod-tremolo-ramp-waveform", "ft2-porta-memory", "mod-out-of-range-note-delay",
        "mod-tempo-second-tick", "ft2-pan-sustain-release", "legacy-release-node", "opl-beating-oscillators",
        "st3-offset-no-instr", "release-node-past-sustain-bug", "ft2-note-delay-without-instr", "opl-flexible-note-off",
        "it-off-instr-old-fx", "midi-volume-on-note-off-bug", "it-do-not-override-channel-pan", "it-pattern-loop-with-jumps",
        "it-dct", "opl-nna", "st3-retrig-after-note-cut", "st3-sample-swap",
        "opl-real-retrig", "opl-no-reset-at-envelope-end", "opl-stop-0hz", "opl-off-on-note",
        "ft2-porta-direction", "apply-upper-period-limit", "apply-offset-without-note", "it-pitch-pan",
        "imprecise-ping-pong-loops", "plugin-ignore-tone-portamento", "st3-tone-porta-with-adlib-note", "it-filter-reset-porta",
        "it-initial-note-memory", "plugin-default-program-and-bank1", "it-no-sustain-on-porta", "it-empty-map-ignores-cell",
        "it-offset-with-instr-number", "continue-sample-without-instr", "midi-notes-from-channel-plugin", "it-double-portamento-slides",
        "s3m-ignore-combined-fine-slides", "ft2-autovibrato-abort", "legacy-ppq-pos", "legacy-plugin-nna-behaviour",
        "it-carry-after-off", "ft2-offset-memory-requires-note", "it-note-cut-with-porta", "it-vol-col-no-slide-propagation",
        "it-stopped-filter-env-at-start", "it-carry-compat-gxx", "pt-offset", "pt-arpeggio-wrap",
        "pt-no-tick0-vibrato", "pt-clear-first-word", "mod-break-cancel", "mod-row-delay-break",
        "st3-one-loop-state", "st3-cut-0", "gus-loop-wrap", "st2-vibrato",
        "s3m-low-periods", "plugin-instrument-mix",
    ];

    /// <summary>The names, by number.</summary>
    public static IReadOnlyList<string> Names => Words;

    /// <summary>The number of a name, or -1.</summary>
    /// <param name="name">The name.</param>
    /// <returns>The number.</returns>
    public static int Of(string name) => Array.IndexOf(Words, name);
}
