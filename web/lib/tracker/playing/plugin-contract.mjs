// The twin of src/Ample.Tracker/Contract/TrackerPlugins.cs: the same names, the same order of work, the same bits.

// What a module asks of a plugin.
export const TrackerPluginEventKind = Object.freeze({
  // A is the MIDI note, B the velocity.
  NoteOn: 0,
  // A is the MIDI note.
  NoteOff: 1,
  // A is the parameter number, Value its value from 0 to 1.
  Parameter: 2,
  // A is the program, B the bank or -1.
  ProgramChange: 3,
  // A is 0 to 16383; 8192 is the middle.
  Bend: 4,
  // A is the controller, B its value.
  Controller: 5,
  // A holds up to four bytes, B how many; a long message comes in pieces of four, with Value 1 on the last.
  RawMidi: 6,
  // A is 1 for on.
  Bypass: 7,
  // Value is the dry part from 0 to 1.
  DryWet: 8,
});

// One event for a plugin at a frame inside the block. Channel is the MIDI channel from 1.
export function trackerPluginEvent(frame, kind, channel, a, b, value) {
  return { frame, kind, channel, a, b, value };
}

// A sample that lies outside the module: its number from 1, the path text of the file, and a file name that is safe to use.
export function trackerExternalSample(sample, path, safeName) {
  return { sample, path, safeName };
}

// A plugin that the module names. Format is vst2, dmo, builtin or unknown; UniqueId is the number of the plugin.
export function trackerPluginNeed(slot, format, magic, uniqueId, name, library, isInstrument, uses) {
  return { slot, format, magic, uniqueId, name, library, isInstrument, uses };
}
