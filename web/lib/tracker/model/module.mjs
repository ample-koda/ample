// The twin of src/Ample.Tracker/Model/TrackerModule.cs,
// src/Ample.Tracker/Model/ModuleFacts.cs: the same names, the same order of work, the same bits.
import { numToHex } from '../foundations/num.mjs';
import { hashingOfText } from './hashing.mjs';
import { trackerMidiMacros, trackerSummary } from './plugin.mjs';
import { trackerProfile } from './profile.mjs';
import { SampleEncoding } from './sample.mjs';
import { formatterFormat } from '../text/formatter.mjs';
import { trackerTextOptions } from '../text/options.mjs';

export function trackerModule(init = {}) {
  return {
    // The title.
    title: '',
    // The maker.
    artist: '',
    // The song message, its lines joined with a line feed.
    message: '',
    // The program that made it.
    madeWith: '',
    // The program that saved it last.
    savedWith: '',
    // How it plays.
    profile: trackerProfile(),
    // The channels; the first is number 1.
    channels: [],
    // The samples; the first is number 1.
    samples: [],
    // The instruments; the first is number 1.
    instruments: [],
    // The patterns, from 0.
    patterns: [],
    // The order lists; the first is the song.
    sequences: [],
    // The plugin slots in use, by slot.
    plugins: [],
    // The tunings; the first is number 1.
    tunings: [],
    // The MIDI macros.
    macros: ModuleFacts.Macros,
    // Periods of a MOD that are not in the note table, by place.
    rawPeriods: [],
    // The MIDI map of an MPTM file, kept as it is.
    midiMappings: new Uint8Array(0),
    // One line per session: start as `yyyy-mm-dd hh:mm:ss`, a space, seconds.
    editHistory: [],
    // Pieces of the file that are kept and not played.
    extras: [],
    // Where it came from.
    provenance: null,
    // The file; empty for a module that never was one.
    original: new Uint8Array(0),
    ...init,
  };
}

// What is worked out from a module as a whole.
export const ModuleFacts = {
};
// The macros that a module has when it brings none: Z00 to Z7F set the filter, Z80 to Z8F its resonance.
ModuleFacts.Macros = moduleFactsMakeMacros();

export function moduleFactsMakeMacros() {
  let fixedOnes = new Array(128).fill(null);
  for (let i = 0; i < 128; i++) fixedOnes[i] = i < 16 ? `F0F001${numToHex(i * 8, 2)}` : '';
  let parametered = new Array(16).fill(null);
  for (let i = 0; i < 16; i++) parametered[i] = i === 0 ? 'F0F000z' : '';
  return trackerMidiMacros(['FF', 'FC', '', '9c n v', '9c n 0', '', '', '', 'Cc p'], [...parametered], [...fixedOnes]);
}

const hashes = new WeakMap();

// The fingerprint of everything that is played or kept: of the text with the hash of each sample.
export function moduleFactsContentHash(module) {
  let hash = hashes.get(module);
  if (hash === undefined) hashes.set(module, hash = hashingOfText(formatterFormat(module, trackerTextOptions({ withHashes: true,
    samplePath: () => '' }))));
  return hash;
}

// Counts of a module.
export function moduleFactsSummary(m) {
  let orders = 0, external = 0, opl = 0;
  let bytes = 0, cells = 0;
  for (const s of m.sequences) orders += s.orders.length;
  for (const s of m.samples) {
    if (s.externalPath !== null) external++;
    if (s.opl !== null) opl++;
    bytes += s.frames * s.channels * (s.encoding === SampleEncoding.Pcm16 ? 2 : 1);
  }

  for (const p of m.patterns) cells += p.cells.length;
  return trackerSummary(m.channels.length, m.patterns.length, m.sequences.length, orders, m.samples.length, m.instruments.length,
    m.plugins.length, m.tunings.length, external, opl, bytes, cells);
}
