// The twin of src/Ample.Tracker/Model/TrackerPlugin.cs: the same names, the same order of work, the same bits.

// One plugin slot, as the file has it. Magic and Id are the raw numbers of the file; Data is the plugin's own data, Reserved the 19 spare
// bytes.
export function trackerPlugin(slot, magic, id, init = {}) {
  return {
    slot, magic, id,
    // The name the person gave.
    name: '',
    // The name of the plugin's file.
    library: '',
    // Bits: 1 master, 2 bypass, 4 wet mix, 8 expand, 16 auto-suspend.
    routing: 0,
    // How its sound joins the rest, 0 to 5.
    mixMode: 0,
    // The gain times ten; 0 is one.
    gain: 10,
    // The slot after it; 0 is the master.
    output: 0,
    // The dry part, 0 to 1.
    dryWet: 0,
    // The preset, from 0.
    program: 0,
    // The plugin's data.
    data: new Uint8Array(0),
    // Spare bytes of the slot.
    reserved: new Uint8Array(0),
    ...init,
  };
}

export const TrackerPluginK = {
  Vst2: 0x56737450,
  Dmo: 0x44584D4F,
  OldFlanger: 'Flanger (Legacy)',
};

// The MIDI macros: 9 global, 16 for SFx, 128 for Z80 to ZFF.
export function trackerMidiMacros(global, parametered, fixed) {
  return { global, parametered, fixed };
}

// Where a kept piece of a file belongs.
export const ExtraPlace = Object.freeze({
  // Between the header and the contents.
  Header: 0,
  // Among the instrument properties.
  Instruments: 1,
  // Among the song properties.
  Song: 2,
  // In the 228 container of an MPTM file.
  Container: 3,
  // After the last part.
  End: 4,
  // Orders after the end.
  Orders: 5,
  // Spare bytes of the header.
  Reserved: 6,
});

// A piece of a file that AMPLE keeps and does not play. Order is its place among the others.
export function trackerExtra(id, place, order, data) {
  return { id, place, order, data };
}

// Where a module came from.
export function trackerProvenance(fileName, sha256, length, dialect, edited) {
  return { fileName, sha256, length, dialect, edited };
}

// A period of a MOD that is not in the note table: pattern, row, channel from 1, and its 12 bits.
export function rawPeriod(pattern, row, channel, value) {
  return { pattern, row, channel, value };
}

// The numbers of a module, for a panel.
export function trackerSummary(channels, patterns, sequences, orders, samples, instruments, plugins, tunings, external, opl,
  sampleBytes, cells) {
  return { channels, patterns, sequences, orders, samples, instruments, plugins, tunings, external, opl, sampleBytes, cells };
}
