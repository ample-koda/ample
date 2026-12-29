// The twin of src/Ample.Tracker/Formats/ModuleDraft.cs: the same names, the same order of work, the same bits.
import { TrackerEffect, emptyCell } from '../model/cell.mjs';
import { trackerPlace } from '../model/enums.mjs';
import { ModelLimits } from '../model/limits.mjs';
import { ModuleFacts, trackerModule } from '../model/module.mjs';
import { trackerChannel, trackerSequence } from '../model/pattern.mjs';
import { trackerExtra, trackerMidiMacros } from '../model/plugin.mjs';

// A module while it is being read: everything can still change.
export class ModuleDraft {
  // The profile.
  profile = null;
  // The title.
  title = '';
  // The maker.
  artist = '';
  // The message.
  message = '';
  // The program that made it.
  madeWith = '';
  // The program that saved it last.
  savedWith = '';
  // The version of OpenMPT or ModPlug that saved it, such as 0x01170302; 0 when another program did.
  version = 0;
  // The order list.
  orders = [];
  // Where the song starts again.
  restart = 0;
  // The tempo at the start, in 1/10000 BPM.
  tempo = 1250000;
  // The speed at the start.
  speed = 6;
  // The channels.
  channels = [];
  // The samples.
  samples = [];
  // The instruments.
  instruments = [];
  // The patterns.
  patterns = [];
  // The order lists of an MPTM file; empty when there is only the one above.
  sequences = [];
  // The plugins.
  plugins = [];
  // The tunings.
  tunings = [];
  // The macros.
  macros = ModuleFacts.Macros;
  // The MIDI map.
  midiMappings = Uint8Array.of();
  // The sessions.
  editHistory = [];
  // For a module that will be an XM: how many samples each instrument has there.
  owned = [];
  // What is kept.
  extras = [];
  // How many parts each place has, once one was kept there: a part does not count the ones before it.
  kept = new Map();

  // Makes it.
  constructor(profile) {
    this.profile = profile;
  }

  // The macros of a song from a program that has none: its Zxx do nothing. A song without Zxx keeps what it has.
  static quiet(macros, patterns) {
    let used = false;
    for (const p of patterns) {
      for (const cell of p.cells) {
        used = used || (cell.effect === TrackerEffect.Macro || cell.effect === TrackerEffect.MacroSmooth);
      }
    }

    if (!used) return macros;
    let chosen = new Array(16).fill(null), own = new Array(128).fill(null);
    chosen.fill('');
    own.fill('');
    return trackerMidiMacros(macros.global, [...chosen], [...own]);
  }

  // Keeps a piece that we do not play, and says so.
  keep(r, id, place, at, data) {
    let order = this.kept.get(place) ?? this.extras.filter((e) => e.place === place).length;
    this.kept.set(place, order + 1);
    this.extras.push(trackerExtra(id, place, order, data));
    r.issues.note('AMP7053', `The part ${id} (${data.length} bytes) is not known to AMPLE: it is kept as it is.`,
      trackerPlace(undefined, undefined, undefined, at, id));
  }

  // Makes the list of channels as long as this.
  needChannels(count) {
    while (this.channels.length < Math.min(count, ModelLimits.Channels)) this.channels.push(trackerChannel());
  }

  // Whether all patterns with all the channels stay within the limits: every pattern is made as wide as the song, so what counts is the
  // number of channels at the end, not the one a pattern was read with. Reports it when they do not.
  fits(r) {
    let rows = 0;
    for (const p of this.patterns) {
      this.needChannels(p.channels);
      rows += p.rows;
    }

    return r.within(this.patterns.length, 0, this.channels.length, 0, 0, rows * this.channels.length, 0);
  }

  // The finished module of a reader, or null with the reason in the issues when it is over the limits.
  buildWithin(r) { return this.fits(r) ? this.build() : null; }

  // The finished module. A reader of a file uses buildWithin, which looks at the limits first.
  build() {
    for (const p of this.patterns) this.needChannels(p.channels);
    for (let i = 0; i < this.patterns.length; i++) this.patterns[i] = ModuleDraft.widen(this.patterns[i], this.channels.length);
    if (this.sequences.length === 0) {
      this.sequences.push(trackerSequence('', [...this.orders], this.restart, this.tempo, this.speed));
    }
    return trackerModule({ title: this.title, artist: this.artist, message: this.message, madeWith: this.madeWith,
      savedWith: this.savedWith, profile: this.profile, channels: [...this.channels], samples: [...this.samples],
      instruments: [...this.instruments], patterns: [...this.patterns], sequences: [...this.sequences], plugins: [...this.plugins],
      tunings: [...this.tunings], macros: this.macros, midiMappings: this.midiMappings, editHistory: [...this.editHistory],
      extras: [...this.extras] });
  }

  // A pattern with more channels, or with fewer.
  static widen(p, channels) {
    if (p.channels === channels) return p;
    let cells = new Array(p.rows * channels).fill(emptyCell);
    for (let row = 0; row < p.rows; row++) {
      for (let c = 0; c < channels && c < p.channels; c++) cells[row * channels + c] = p.cells[row * p.channels + c];
    }

    return ({ ...p, channels, cells: [...cells] });
  }

  // The names of a tuning in the order of their notes; of two names for one note the first counts.
  static sortNames(names) {
    let sorted = [];
    for (const n of names) {
      let at = sorted.length;
      while (at > 0 && sorted[at - 1].index > n.index) at--;
      if (at === 0 || sorted[at - 1].index !== n.index) sorted.splice(at, 0, n);
    }

    return sorted;
  }
}
