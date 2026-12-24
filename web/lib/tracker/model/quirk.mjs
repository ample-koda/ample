// The twin of src/Ample.Tracker/Model/Quirk.cs: the same names, the same order of work, the same bits.
// After OpenMPT soundlib/Snd_defs.h (BSD-3-Clause, see LICENSES/OpenMPT.txt).

// Numbers 0 to 137 are the behaviour bits of OpenMPT files (the MSF. chunk) in their order; the rest are AMPLE's own and only in the text.
// After OpenMPT soundlib/Snd_defs.h (BSD-3-Clause, see LICENSES/OpenMPT.txt).

// The behaviours of old programs, by number. The names are those of the tracker text.
export const Quirk = {
  // Not a behaviour: marks a set that was stored.
  Reserved: 0,
  // The random swing of older OpenMPT.
  MptOldSwingBehaviour: 1,
  // A written volume goes to a plugin as a controller with its number and value the wrong way round, and glides strike again.
  MidiCcBugEmulation: 2,
  // Plugins are bent a little less than the note moves.
  OldMidiPitchBends: 3,
  // Volumes glide in 5 ms as in FT2.
  Ft2Ramping: 4,
  // Tempo effects are speeds: the module was timed by the screen.
  ModVblank: 5,
  // Slides move at speed 1 as well.
  SlidesAtSpeed1: 6,
  // Pitch is in Hz.
  PeriodsAreHertz: 7,
  // The tempo stays within 32 to 255.
  TempoClamp: 8,
  // The global volume slide remembers per channel.
  PerChannelGlobalVolSlide: 9,
  // Setting the pan does not end surround.
  PanOverride: 10,
  // An instrument number alone after a cut does nothing.
  ItInstrWithoutNoteCut: 11,
  // The volume column's pitch slides are four times as big.
  ItVolColFinePortamento: 12,
  // The arpeggio multiplies the pitch.
  ItArpeggio: 13,
  // A delay beyond the row keeps its note out.
  ItOutOfRangeDelay: 14,
  // Vibrato and glide memories are shared as in IT.
  ItPortaMemoryShare: 15,
  // A finished pattern loop moves its start to the next row.
  ItLoopTarget: 16,
  // Jumps around pattern loops as in IT and FT2.
  ItFt2PatternLoop: 17,
  // A new note keeps the direction of a ping-pong loop.
  ItPingpongKeep: 18,
  // Envelopes start again when IT starts them.
  ItEnvelopeReset: 19,
  // A cut forgets the last note.
  ItClearOldNoteAfterCut: 20,
  // IT's wave tables and vibrato.
  ItWaves: 21,
  // IT's tremor counters.
  ItTremor: 22,
  // IT's retrigger counter.
  ItRetrigger: 23,
  // The rate of a sample is taken again at every note.
  ItMultisample: 24,
  // A glide that arrived forgets its target.
  ItPortaTargetReached: 25,
  // A break ends a pattern loop.
  ItPatternLoopBreak: 26,
  // An offset beyond the sample is ignored, or goes to the end with old effects.
  ItOffset: 27,
  // The random swing of IT.
  ItSwing: 28,
  // The action of the last note comes back at every note.
  ItNnaReset: 29,
  // A cut stops the sample and not only the volume.
  ItCutStops: 30,
  // Envelopes advance before they are read.
  ItEnvelopePosition: 31,
  // An instrument next to a glide as in IT.
  ItPortaInstrument: 32,
  // A ping-pong loop plays its last frame once.
  ItPingpongMode: 33,
  // The note of the pattern is remembered, not that of the map.
  ItRealNote: 34,
  // SAx works without a note.
  ItHighOffsetNoRetrig: 35,
  // The filter as in IT.
  ItFilter: 36,
  // The pan envelope is off in surround.
  ItNoSurroundPan: 37,
  // A retrigger does not start a sample that ended.
  ItRetrigShort: 38,
  // A glide without a sounding note plays it.
  ItPortaNoNote: 39,
  // A glide does not press the key again.
  KeepOffOnPorta: 40,
  // The volume column has a memory of its own.
  ItVolColMemory: 41,
  // A sample that changes in a glide starts at its beginning.
  ItPortamentoSwapResetsPos: 42,
  // A key without a sample does nothing.
  ItEmptyMap: 43,
  // The first tick of a delayed row as in IT.
  ItFirstTickHandling: 44,
  // The random panbrello holds its value.
  ItSampleAndHoldPanbrello: 45,
  // A new note ends a glide.
  ItClearPortaTarget: 46,
  // The pan keeps the last panbrello value.
  ItPanbrelloHold: 47,
  // The pan is set at a note and not at an instrument.
  ItPanningReset: 48,
  // Pattern loops with jumps as in older OpenMPT.
  ItPatternLoopWithJumpsOld: 49,
  // An instrument number next to a key off.
  ItInstrWithOff: 50,
  // FT2's arpeggio order and clamps.
  Ft2Arpeggio: 51,
  // FT2's retrigger.
  Ft2Retrigger: 52,
  // The volume column's vibrato skips the first tick.
  Ft2VolColVibrato: 53,
  // A glide without a sounding note stays silent.
  Ft2PortaNoNote: 54,
  // A key off without a volume envelope sets the volume to 0.
  Ft2KeyOff: 55,
  // FT2's pan slide in the volume column.
  Ft2PanSlide: 56,
  // An offset beyond the sample stops the note.
  Ft2St3OffsetOutOfRange: 57,
  // Only X1 and X2 exist.
  Ft2RestrictXCommand: 58,
  // A retrigger next to a delay is ignored.
  Ft2RetrigWithNoteDelay: 59,
  // Lxx moves the pan envelope only when the volume envelope has a sustain point.
  Ft2SetPanPosition: 60,
  // A glide takes the volume of the new instrument and keeps the old sound.
  Ft2PortaIgnoreInstr: 61,
  // FT2's volume column has no memory.
  Ft2VolColMemory: 62,
  // The next pattern starts at the row of the last E60.
  Ft2E60Restart: 63,
  // Voices at volume 0 run on.
  Ft2ProcessSilent: 64,
  // An instrument number alone takes the volume of the sounding sample.
  Ft2ReloadSampleSettings: 65,
  // A glide next to a delay is ignored.
  Ft2PortaDelay: 66,
  // A note out of range is ignored.
  Ft2Transpose: 67,
  // Pattern loops with jumps as in FT2.
  Ft2PatternLoopWithJumps: 68,
  // A new note keeps the target of a glide.
  Ft2KeepPortaTarget: 69,
  // An envelope past its loop end goes on.
  Ft2EnvelopeEscape: 70,
  // FT2's tremor counter.
  Ft2Tremor: 71,
  // A delay beyond the row keeps its instrument for later.
  Ft2OutOfRangeDelay: 72,
  // Pitch in FT2's periods with their overflow.
  Ft2Periods: 73,
  // A pan next to a delayed key off is ignored.
  Ft2PanWithDelayedNoteOff: 74,
  // FT2's volume column next to a delay.
  Ft2VolColDelay: 75,
  // The fine tune has steps of 1/16 semitone in tables.
  Ft2FinetunePrecision: 76,
  // Muted channels do no global effects.
  St3NoMutedChannels: 77,
  // Most effects share one memory.
  St3EffectMemory: 78,
  // A sample next to a glide changes only the volume (Gravis).
  St3PortaSample: 79,
  // The two vibratos share a memory and a unit.
  St3VibratoMemory: 80,
  // Pitch out of range stops the note.
  St3LimitPeriod: 81,
  // Slides after an arpeggio go on from its pitch.
  St3PortaAfterArpeggio: 82,
  // A loop at the start plays the whole sample once first.
  ModOneShotLoops: 83,
  // Pan effects are ignored.
  ModIgnorePanning: 84,
  // A sample number alone changes the sample at the loop's end.
  ModSampleSwap: 85,
  // A key off next to an instrument as in FT2.
  Ft2NoteOffFlags: 86,
  // An instrument number alone changes only the volume when its map has other samples.
  ItMultisampleNumber: 87,
  // A repeated row strikes a delayed note again.
  RowDelayWithNoteDelay: 88,
  // The falling tremolo follows the vibrato position.
  Ft2ModTremoloRampWaveform: 89,
  // Up, down and the fine slides remember apart.
  Ft2PortaMemory: 90,
  // A delay beyond the row plays on the next row.
  ModOutOfRangeNoteDelay: 91,
  // A tempo takes hold on the second tick.
  ModTempoSecondTick: 92,
  // The pan envelope goes on at a release only with its volume envelope.
  Ft2PanSustainRelease: 93,
  // The release node of older OpenMPT.
  LegacyReleaseNode: 94,
  // The FM chip's two waves drift as they should.
  OplBeatingOscillators: 95,
  // A note without an instrument takes the last offset.
  St3OffsetNoInstr: 96,
  // The release node of OpenMPT before 1.28.
  ReleaseNodePastSustainBug: 97,
  // A delay without a note strikes the last one again.
  Ft2NoteDelayWithoutInstr: 98,
  // An FM note can be released and still move.
  OplFlexibleNoteOff: 99,
  // An instrument next to a key off, with old effects.
  ItOffInstrOldFx: 100,
  // For a plugin, a key off counts as a note for the volume that is sent.
  MidiVolumeOnNoteOffBug: 101,
  // The pan of a sample does not stay on the channel.
  ItDoNotOverrideChannelPan: 102,
  // Pattern loops with jumps as in IT.
  ItPatternLoopWithJumps: 103,
  // The duplicate check looks at the note of the pattern.
  ItDct: 104,
  // FM notes follow the new note action.
  OplNna: 105,
  // A retrigger after a cut is silent.
  St3RetrigAfterNoteCut: 106,
  // A sample number alone changes the sample (Sound Blaster).
  St3SampleSwap: 107,
  // A retrigger strikes an FM note.
  OplRealRetrig: 108,
  // An FM voice stays set when its volume is 0.
  OplNoResetAtEnvelopeEnd: 109,
  // A pitch of 0 stops an FM note.
  OplStop0hz: 110,
  // A new FM note releases the old one first.
  OplOffOnNote: 111,
  // A glide keeps its direction for a tick when the target moves.
  Ft2PortaDirection: 112,
  // The lowest pitch is limited.
  ApplyUpperPeriodLimit: 113,
  // An offset works without a note.
  ApplyOffsetWithoutNote: 114,
  // The pan that follows the key as in IT.
  ItPitchPan: 115,
  // Ping-pong loops of older OpenMPT.
  ImprecisePingPongLoops: 116,
  // A note that is glided to is struck again in a plugin.
  PluginIgnoreTonePortamento: 117,
  // A glide with an FM note starts a tick later.
  St3TonePortaWithAdlibNote: 118,
  // A sample next to a glide sets the filter again.
  ItFilterResetPorta: 119,
  // An instrument alone at the start plays C-0.
  ItInitialNoteMemory: 120,
  // A plugin is taken to stand at program 1 and bank 1, so that these are not sent at the start.
  PluginDefaultProgramAndBank1: 121,
  // A glide does not go back into the sustain loop.
  ItNoSustainOnPorta: 122,
  // A key without a sample makes the whole cell void.
  ItEmptyMapIgnoresCell: 123,
  // An offset next to an instrument number alone works.
  ItOffsetWithInstrNumber: 124,
  // A note without an instrument goes on in the sample.
  ContinueSampleWithoutInstr: 125,
  // The channel's plugin gets the notes of instruments without one.
  MidiNotesFromChannelPlugin: 126,
  // Glide in both columns moves twice.
  ItDoublePortamentoSlides: 127,
  // A fine slide in a combined effect does nothing.
  S3mIgnoreCombinedFineSlides: 128,
  // The sample's vibrato stops growing at a key off.
  Ft2AutovibratoAbort: 129,
  // The song position for plugins as in older OpenMPT; AMPLE gives plugins no position, so it changes nothing.
  LegacyPpqPos: 130,
  // Notes that a plugin goes on with (NNA continue) end with the next key off of their channel.
  LegacyPluginNnaBehaviour: 131,
  // A carried envelope starts again after a key off.
  ItCarryAfterOff: 132,
  // The memory of an offset needs a note.
  Ft2OffsetMemoryRequiresNote: 133,
  // A cut next to a glide works.
  ItNoteCutWithPorta: 134,
  // The volume column's slides stay in its own memory.
  ItVolColNoSlidePropagation: 135,
  // A filter envelope that ended at its start holds.
  ItStoppedFilterEnvAtStart: 136,
  // A carried envelope next to a compatible glide.
  ItCarryCompatGxx: 137,
  // ProTracker adds an offset twice.
  PtOffset: 138,
  // ProTracker's arpeggio wraps above B-3.
  PtArpeggioWrap: 139,
  // Vibrato and tremolo do nothing on the first tick.
  PtNoTick0Vibrato: 140,
  // The first two bytes of a sample are silent.
  PtClearFirstWord: 141,
  // A jump cancels a break to its left.
  ModBreakCancel: 142,
  // A break in a repeated row skips one more row.
  ModRowDelayBreak: 143,
  // One pattern loop for all channels.
  St3OneLoopState: 144,
  // SC0 is ignored.
  St3Cut0: 145,
  // An offset beyond a loop wraps in it.
  GusLoopWrap: 146,
  // A vibrato of S3M is twice as deep, as in ScreamTracker 2.
  St2Vibrato: 147,
  // S3M goes up to period 1, as in Impulse Tracker and Schism Tracker; else 64 is the end.
  S3mLowPeriods: 148,
  // A plugin that is an instrument lets the samples through beside its own sound, whatever its slot says.
  PluginInstrumentMix: 149,
  // How many of them a file can store.
  Stored: 138,
  // How many there are.
  Count: 150,
  Words: ['reserved', 'mpt-old-swing-behaviour', 'midi-cc-bug-emulation', 'old-midi-pitch-bends', 'ft2-ramping', 'mod-vblank',
    'slides-at-speed1', 'periods-are-hertz', 'tempo-clamp', 'per-channel-global-vol-slide', 'pan-override', 'it-instr-without-note-cut',
    'it-vol-col-fine-portamento', 'it-arpeggio', 'it-out-of-range-delay', 'it-porta-memory-share', 'it-loop-target',
    'it-ft2-pattern-loop', 'it-pingpong-keep', 'it-envelope-reset', 'it-clear-old-note-after-cut', 'it-waves', 'it-tremor',
    'it-retrigger', 'it-multisample', 'it-porta-target-reached', 'it-pattern-loop-break', 'it-offset', 'it-swing', 'it-nna-reset',
    'it-cut-stops', 'it-envelope-position', 'it-porta-instrument', 'it-pingpong-mode', 'it-real-note', 'it-high-offset-no-retrig',
    'it-filter', 'it-no-surround-pan', 'it-retrig-short', 'it-porta-no-note', 'keep-off-on-porta', 'it-vol-col-memory',
    'it-portamento-swap-resets-pos', 'it-empty-map', 'it-first-tick-handling', 'it-sample-and-hold-panbrello', 'it-clear-porta-target',
    'it-panbrello-hold', 'it-panning-reset', 'it-pattern-loop-with-jumps-old', 'it-instr-with-off', 'ft2-arpeggio', 'ft2-retrigger',
    'ft2-vol-col-vibrato', 'ft2-porta-no-note', 'ft2-key-off', 'ft2-pan-slide', 'ft2-st3-offset-out-of-range', 'ft2-restrict-x-command',
    'ft2-retrig-with-note-delay', 'ft2-set-pan-position', 'ft2-porta-ignore-instr', 'ft2-vol-col-memory', 'ft2-e60-restart',
    'ft2-process-silent', 'ft2-reload-sample-settings', 'ft2-porta-delay', 'ft2-transpose', 'ft2-pattern-loop-with-jumps',
    'ft2-keep-porta-target', 'ft2-envelope-escape', 'ft2-tremor', 'ft2-out-of-range-delay', 'ft2-periods',
    'ft2-pan-with-delayed-note-off', 'ft2-vol-col-delay', 'ft2-finetune-precision', 'st3-no-muted-channels', 'st3-effect-memory',
    'st3-porta-sample', 'st3-vibrato-memory', 'st3-limit-period', 'st3-porta-after-arpeggio', 'mod-one-shot-loops',
    'mod-ignore-panning', 'mod-sample-swap', 'ft2-note-off-flags', 'it-multisample-number', 'row-delay-with-note-delay',
    'ft2-mod-tremolo-ramp-waveform', 'ft2-porta-memory', 'mod-out-of-range-note-delay', 'mod-tempo-second-tick',
    'ft2-pan-sustain-release', 'legacy-release-node', 'opl-beating-oscillators', 'st3-offset-no-instr', 'release-node-past-sustain-bug',
    'ft2-note-delay-without-instr', 'opl-flexible-note-off', 'it-off-instr-old-fx', 'midi-volume-on-note-off-bug',
    'it-do-not-override-channel-pan', 'it-pattern-loop-with-jumps', 'it-dct', 'opl-nna', 'st3-retrig-after-note-cut', 'st3-sample-swap',
    'opl-real-retrig', 'opl-no-reset-at-envelope-end', 'opl-stop-0hz', 'opl-off-on-note', 'ft2-porta-direction',
    'apply-upper-period-limit', 'apply-offset-without-note', 'it-pitch-pan', 'imprecise-ping-pong-loops',
    'plugin-ignore-tone-portamento', 'st3-tone-porta-with-adlib-note', 'it-filter-reset-porta', 'it-initial-note-memory',
    'plugin-default-program-and-bank1', 'it-no-sustain-on-porta', 'it-empty-map-ignores-cell', 'it-offset-with-instr-number',
    'continue-sample-without-instr', 'midi-notes-from-channel-plugin', 'it-double-portamento-slides', 's3m-ignore-combined-fine-slides',
    'ft2-autovibrato-abort', 'legacy-ppq-pos', 'legacy-plugin-nna-behaviour', 'it-carry-after-off', 'ft2-offset-memory-requires-note',
    'it-note-cut-with-porta', 'it-vol-col-no-slide-propagation', 'it-stopped-filter-env-at-start', 'it-carry-compat-gxx', 'pt-offset',
    'pt-arpeggio-wrap', 'pt-no-tick0-vibrato', 'pt-clear-first-word', 'mod-break-cancel', 'mod-row-delay-break', 'st3-one-loop-state',
    'st3-cut-0', 'gus-loop-wrap', 'st2-vibrato', 's3m-low-periods', 'plugin-instrument-mix'],
};

// The names, by number.
export function quirkNames() { return Quirk.Words; }

// The number of a name, or -1.
export function quirkOf(name) { return Quirk.Words.indexOf(name); }
