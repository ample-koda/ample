// The twin of src/Ample.Tracker/Model/TrackerCell.cs: the same names, the same order of work, the same bits.

// The note byte of a cell. 1 is C-0, 61 is C-5 (a sample at its own rate), 120 is B-9; the rest are not notes.
export const TrackerNote = {
  // No note.
  None: 0,
  // C-0.
  Min: 1,
  // C-5: a sample plays at its own rate.
  Middle: 61,
  // B-9.
  Max: 120,
  // The note fades out.
  Fade: 251,
  // A plugin parameter that glides over the row.
  ParameterSmooth: 252,
  // A plugin parameter.
  Parameter: 253,
  // The note stops at once.
  Cut: 254,
  // The key is released.
  Off: 255,
};

// Whether a byte is a real note.
export function trackerNoteIsNote(note) { return note >= TrackerNote.Min && note <= TrackerNote.Max; }

export const emptyCell = Object.freeze(trackerCell(0, 0, 0, 0, 0, 0));

// Whether a cell sets a plugin parameter.
export function trackerNoteIsParameter(note) { return note === TrackerNote.Parameter || note === TrackerNote.ParameterSmooth; }

// The commands of the volume column.
export const VolumeCommand = Object.freeze({
  // Empty.
  None: 0,
  // v: sets the volume, 0 to 64.
  Volume: 1,
  // p: sets the pan, 0 to 64.
  Panning: 2,
  // c: volume up on every tick but the first.
  SlideUp: 3,
  // d: volume down on every tick but the first.
  SlideDown: 4,
  // a: volume up on the first tick.
  FineUp: 5,
  // b: volume down on the first tick.
  FineDown: 6,
  // u: sets the vibrato speed.
  VibratoSpeed: 7,
  // h: vibrato with this depth.
  VibratoDepth: 8,
  // l: pan to the left.
  PanLeft: 9,
  // r: pan to the right.
  PanRight: 10,
  // g: glide to the note.
  TonePortamento: 11,
  // f: pitch up.
  PortamentoUp: 12,
  // e: pitch down.
  PortamentoDown: 13,
  // o: starts at a cue point of the sample.
  Cue: 14,
  // ?: a value that the format does not define; kept.
  Raw: 15,
});

// The effects, by meaning. The letters per format are in TrackerEffects.
export const TrackerEffect = Object.freeze({
  // No effect; a parameter alone fills the memory of an S3M channel.
  None: 0,
  // Three pitches in turn.
  Arpeggio: 1,
  // Pitch up.
  PortamentoUp: 2,
  // Pitch down.
  PortamentoDown: 3,
  // Glide to the note.
  TonePortamento: 4,
  // Pitch swings.
  Vibrato: 5,
  // Glide on, and slide the volume.
  TonePortamentoVolumeSlide: 6,
  // Vibrato on, and slide the volume.
  VibratoVolumeSlide: 7,
  // Volume swings.
  Tremolo: 8,
  // Sets the pan.
  Panning8: 9,
  // Starts further in the sample.
  Offset: 10,
  // Slides the volume.
  VolumeSlide: 11,
  // Goes to an order.
  PositionJump: 12,
  // Sets the volume.
  Volume: 13,
  // Goes to a row of the next order.
  PatternBreak: 14,
  // Strikes the note again.
  Retrigger: 15,
  // Ticks per row.
  Speed: 16,
  // Beats per minute.
  Tempo: 17,
  // On and off in turn.
  Tremor: 18,
  // E and a sub-command (MOD, XM).
  ModExtended: 19,
  // S and a sub-command (S3M, IT, MPTM).
  S3mExtended: 20,
  // Sets the channel volume.
  ChannelVolume: 21,
  // Slides the channel volume.
  ChannelVolumeSlide: 22,
  // Sets the global volume.
  GlobalVolume: 23,
  // Slides the global volume.
  GlobalVolumeSlide: 24,
  // Releases the key at a tick.
  KeyOff: 25,
  // Vibrato of a quarter of the depth.
  FineVibrato: 26,
  // Pan swings.
  Panbrello: 27,
  // X1 and X2 of FT2.
  ExtraFinePortamento: 28,
  // Slides the pan.
  PanningSlide: 29,
  // Sets the place in the envelopes.
  EnvelopePosition: 30,
  // Plays a MIDI macro.
  Macro: 31,
  // Glides a MIDI macro over the row.
  MacroSmooth: 32,
  // Delay and cut in one.
  DelayCut: 33,
  // More digits for the effect above.
  ParameterExtension: 34,
  // Sets the fine tune.
  Finetune: 35,
  // Glides the fine tune over the row.
  FinetuneSmooth: 36,
  // A command that the format does not define; kept.
  Raw: 37,
});

// One cell of a pattern, as written: memory is never filled in. For the two parameter notes Instrument is the plugin slot, Volume the
// parameter (0 to 999) and Param the value (0 to 999).
export function trackerCell(note, instrument, volumeCommand, volume, effect, param) {
  return { note, instrument, volumeCommand, volume, effect, param };
}
