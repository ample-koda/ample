// The twin of src/Ample.Tracker/Contract/TrackerNotes.cs: the same names, the same order of work, the same bits.

// How a module becomes notes.
export function trackerNoteOptions(init = {}) {
  return {
    // Steps per quarter note of the text.
    ppq: 96,
    // The tempo of the song that takes the notes; 0 is the module's first tempo.
    tempoTenThousandths: 0,
    // Quarter notes in a bar of that song.
    beatsPerBar: 4,
    // One track per channel and instrument, or one per channel.
    splitByInstrument: true,
    // Semitones that a bend may reach; more is listed as a loss.
    bendRange: 12,
    ...init,
  };
}

// One track of notes; ClipText is the text of `midi-clip { ppq N notes "..." }`.
export function trackerNoteTrack(channel, instrument, name, clipText, ppq) {
  return { channel, instrument, name, clipText, ppq };
}

// A module as notes: its tracks, its tempo changes and what notes cannot hold.
export function trackerProjection(tracks, tempo, losses) {
  return { tracks, tempo, losses };
}

// One note with exact frames. Pitch is a MIDI number (60 is the middle C), Velocity 1 to 127, Pan -100 to 100. Tied: it goes on from the
// note before.
export function trackerNoteEvent(frame, frames, channel, instrument, pitch, cents, velocity, pan, tied) {
  return { frame, frames, channel, instrument, pitch, cents, velocity, pan, tied };
}

// The values that a module can give to AMPLE as a control.
export const TrackerControlKind = Object.freeze({
  // The volume of channel A.
  Volume: 0,
  // The pan of channel A; 500 is the middle.
  Pan: 1,
  // 0 at a pattern's first row, 1000 at its last.
  Row: 2,
  // 1000 at a beat, falling to 0 at the next.
  Beat: 3,
  // The global volume.
  Global: 4,
  // Parameter B of the plugin in slot A.
  Plugin: 5,
  // The last macro value of channel A.
  Macro: 6,
});

// Which control: a kind and its numbers.
export function trackerControlSource(kind, a = 0, b = 0) {
  return { kind, a, b };
}

// The help of one effect: its letters as written, name, what it does, the range of its parameter and what 00 repeats.
export function trackerEffectInfo(letter, name, help, range, memory, effect, subCommand) {
  return { letter, name, help, range, memory, effect, subCommand };
}
