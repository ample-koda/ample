// The twin of src/Ample.Tracker/Formats/InstrumentFit.cs: the same names, the same order of work, the same bits.
import { same } from '../base.mjs';
import { fitTextField, fitTextPageOf } from './fit-text.mjs';
import { FormatRules } from './format-rules.mjs';
import { TrackerFormat, TrackerPlaceK, trackerPlace } from '../model/enums.mjs';
import { DuplicateCheck, FilterMode, NewNoteAction, PluginVelocity, PluginVolume, TrackerInstrumentK, envelopeRange, noteMapEntry, trackerEnvelope, trackerInstrument } from '../model/instrument.mjs';
import { ResamplingChoice } from '../model/profile.mjs';

// Makes the instruments of a module into ones that a format holds, and for XM the list of samples too: there a sample belongs to one
// instrument, and the file has them in that order.
export class InstrumentFit {
  rules = null;
  d = null;
  losses = null;
  name = null;
  place = TrackerPlaceK.None;

  constructor(rules, d, losses) {
    this.rules = rules;
    this.d = d;
    this.losses = losses;
    this.name = FormatRules.of(rules.format).name;
  }

  get isXm() { return this.rules.format === TrackerFormat.Xm; }

  lose(what, sound) { this.losses.add(what, this.place, sound); }

  run() {
    for (let i = 0; i < this.d.instruments.length; i++) {
      this.place = trackerPlace(undefined, undefined, undefined, undefined, undefined, undefined, undefined, undefined, undefined,
        undefined, `instrument ${i + 1}`);
      this.d.instruments[i] = this.isXm ? this.forXm(this.d.instruments[i]) : this.forIt(this.d.instruments[i]);
    }

    if (this.isXm) this.owners();
  }

  // ---- Every format ----

  named(i) {
    let page = fitTextPageOf(this.rules, this.d.profile);
    let made = ({ ...i, name: fitTextField(i.name, this.isXm ? 22 : 26, page, this.losses, this.place) });
    if (!this.isXm) {
      return ({ ...made, fileName: fitTextField(i.fileName, 12, page, this.losses, this.place) });
    }
    if (i.fileName.length > 0) {
      this.lose(`The file names of samples and instruments: ${this.name} does not have them.`, false);
    }
    return ({ ...made, fileName: '' });
  }

  // The map with its own note for every key that does not name one. The old programs have a byte for the sample.
  fullMap(i) {
    let map = new Array(TrackerInstrumentK.Keys).fill(null);
    for (let k = 0; k < map.length; k++) {
      let e = k < i.map.length ? i.map[k] : noteMapEntry(0, 0);
      let sample = e.sample > 255 && !this.rules.extended && !this.isXm ? 0 : e.sample;
      map[k] = noteMapEntry(e.note === 0 ? ((k + 1) & 255) : e.note, (sample & 65535));
    }

    return map;
  }

  // What only OpenMPT's own file, or only its extra parts, have about an instrument.
  common(i) {
    let made = this.named(i);
    if (this.rules.format !== TrackerFormat.Mptm && i.tuning !== null) {
      this.lose(`The tuning of instruments: ${this.name} does not have it, so they play in twelve equal steps.`, true);
      made = ({ ...made, tuning: null });
    }

    if (!this.rules.extended && i.plugin !== 0) {
      this.lose(`Instruments that play a plugin: ${this.name} (${this.rules.flavour}) does not have them.`, true);
      made = ({ ...made, plugin: 0 });
    }

    if (!this.rules.extended && (i.volumeRamp !== 0 || i.resampling !== ResamplingChoice.Default)) {
      this.lose(`The ramp and the resampling of instruments: ${this.name} (${this.rules.flavour}) does not have them.`, true);
      made = ({ ...made, volumeRamp: 0, resampling: ResamplingChoice.Default });
    }

    if (!this.rules.extended && (i.velocityStyle !== PluginVelocity.ChannelVolume || i.volumeStyle !== PluginVolume.MidiVolume)) {
      if (i.plugin !== 0) {
        this.lose(`How the volume goes to the plugin of an instrument: ${this.name} (${this.rules.flavour}) does not say it.`, true);
      }
      made = ({ ...made, velocityStyle: PluginVelocity.ChannelVolume, volumeStyle: PluginVolume.MidiVolume });
    }

    let most = !this.rules.extended || this.isXm;
    if (most && (i.randomCutoff !== 0 || i.randomResonance !== 0 || i.filter !== FilterMode.Unchanged || i.lockTempo !== 0)) {
      this.lose(`The chance of the filter, the filter mode and the tempo lock of instruments: ${this.name} (${this.rules.flavour}) does not have them.`,
        true);
      made = ({ ...made, randomCutoff: 0, randomResonance: 0, filter: FilterMode.Unchanged, lockTempo: 0 });
    }

    return made;
  }

  // ---- IT and MPTM ----

  forIt(i) {
    let made = ({ ...this.common(i), xmTypeByte: 0, map: [...this.fullMap(i)] });
    made = ({ ...made, volumeEnvelope: this.itEnvelope(i.volumeEnvelope, false), panEnvelope: this.itEnvelope(i.panEnvelope, false),
      pitchEnvelope: this.itEnvelope(i.pitchEnvelope, true) });
    if (this.rules.extended) return made;
    let fade = Math.min(Math.trunc((i.fadeout + 16) / 32) * 32, Math.trunc(65535 / 32) * 32);
    if (fade !== i.fadeout) {
      this.lose(`The fadeout of instruments is rounded to steps of 32: ${this.name} has no finer ones.`, true);
    }
    made = ({ ...made, fadeout: fade });
    if (i.pan !== null) {
      let pan = Math.trunc((i.pan + 2) / 4) * 4;
      if (pan !== i.pan) this.lose(`The pan of instruments is rounded to the 65 places of ${this.name}.`, true);
      made = ({ ...made, pan });
    }

    if (i.midiChannel !== 0 && i.pitchWheelDepth !== this.d.profile.pitchWheelDepth) {
      this.lose(`The pitch wheel depth of instruments: ${this.name} has one for the whole song.`, true);
    }
    return ({ ...made, pitchWheelDepth: this.d.profile.pitchWheelDepth });
  }

  itEnvelope(e, pitch) {
    let made = this.fewer(e);
    if (e.releaseNode !== null && !this.rules.extended) {
      this.lose(`The release point of envelopes: ${this.name} (${this.rules.flavour}) does not have it.`, true);
      made = ({ ...made, releaseNode: null });
    }

    return !pitch && e.isFilter ? ({ ...made, isFilter: false }) : made;
  }

  // ---- XM ----

  forXm(i) {
    let made = this.common(i);
    if (i.nna !== NewNoteAction.Cut || i.dct !== DuplicateCheck.None) {
      this.lose(`Notes that sound on behind the next one (NNA): ${this.name} has one voice for each channel.`, true);
    }

    if (i.cutoff !== null || i.resonance !== null) this.lose(`The filters of instruments: ${this.name} has none.`, true);
    if (i.pitchEnvelope.on) {
      this.lose(`The pitch and filter envelopes of instruments: ${this.name} does not have them.`, true);
    }
    if (i.globalVolume !== 128) this.lose(`The global volume of instruments: ${this.name} does not have it.`, true);
    if (i.pan !== null) this.lose(`The pan of instruments: ${this.name} has it for samples only.`, true);
    if (i.pitchPanSeparation !== 0) this.lose(`The pan by pitch of instruments: ${this.name} does not have it.`, true);
    if (i.randomVolume !== 0 || i.randomPan !== 0) {
      this.lose(`The chance in the volume and pan of instruments: ${this.name} does not have it.`, true);
    }
    let map = this.fullMap(i);
    let other = false;
    for (let k = 0; k < map.length; k++) {
      let inside = k >= 12 && k < 108;
      other |= inside && map[k].sample !== 0 && map[k].note !== k + 1;
      map[k] = noteMapEntry(((k + 1) & 255), inside && map[k].sample <= this.d.samples.length ? map[k].sample : (0 & 65535));
    }

    if (other) {
      this.lose(`Keys that play another note than their own: ${this.name} has only the transpose of a sample.`, true);
    }
    if (i.fadeout > 65535) this.lose('The fadeout of instruments: XM holds at most 65535.', true);
    let fade = Math.min(65535, Math.max(0, i.fadeout)), wheel = i.midiChannel === 0 ? 2 : i.pitchWheelDepth;
    let midi = this.midi(made);
    return trackerInstrument({ name: made.name, map: [...map], volumeEnvelope: this.xmEnvelope(i.volumeEnvelope),
      panEnvelope: this.xmEnvelope(i.panEnvelope), fadeout: fade, midiChannel: midi.midiChannel, midiProgram: midi.midiProgram,
      midiBank: midi.midiBank, pitchWheelDepth: wheel, plugin: made.plugin, volumeRamp: made.volumeRamp, resampling: made.resampling,
      velocityStyle: made.velocityStyle, volumeStyle: made.volumeStyle, xmTypeByte: i.xmTypeByte });
  }

  // FastTracker has a channel of 1 to 16 with a program of 0 to 127, and that only when MIDI is on.
  midi(i) {
    // the bytes have no way to say that there is a channel and no program
    if (this.rules.extended) return i.midiChannel !== 0 && i.midiProgram === 0 ? ({ ...i, midiProgram: 1 }) : i;
    let channel = Math.min(i.midiChannel, 16), program = channel === 0 ? 0 : Math.min(128, Math.max(1, i.midiProgram));
    let same = channel === i.midiChannel && i.midiBank === 0 && (program === i.midiProgram || i.midiProgram === 0);
    if (!same) {
      this.lose(`The MIDI bank and channel of instruments: ${this.name} (${this.rules.flavour}) has channels 1 to 16 and programs only.`,
        true);
    }
    return ({ ...i, midiChannel: (channel & 255), midiProgram: (program & 255), midiBank: 0 });
  }

  xmEnvelope(e) {
    let made = this.fewer(e);
    if (e.on && (e.carry || e.releaseNode !== null)) {
      this.lose(`Envelopes that go on in the next note or have a release point: ${this.name} does not have them.`, true);
    }
    let sustain = made.sustain;
    if (sustain !== null && sustain.start !== sustain.end) {
      if (e.on) {
        this.lose(`The sustain loop of envelopes: ${this.name} holds one point, and the last of the loop is taken.`, true);
      }
      sustain = envelopeRange(sustain.end, sustain.end);
    }

    return trackerEnvelope({ points: made.points, on: made.on && made.points.length > 0, loop: made.loop, sustain });
  }

  // ---- Envelopes ----

  // Points over the limit go one by one: always the one that changes the line least, and never one that a loop needs.
  fewer(e) {
    if (e.points.length === 0) {
      return e.loop === null && e.sustain === null && e.releaseNode === null ? e : ({ ...e, loop: null, sustain: null,
        releaseNode: null });
    }
    if (e.points.length <= this.rules.points) return e;
    if (e.on) {
      this.lose(`Envelopes of more than ${this.rules.points} points: the points that change the line least are left out.`, true);
    }
    let points = [...e.points];
    let old = [];
    for (let i = 0; i < points.length; i++) old.push(i);
    while (points.length > this.rules.points) {
      let best = -1;
      let least = Number.MAX_SAFE_INTEGER;
      for (let i = 1; i < points.length - 1; i++) {
        if (InstrumentFit.isNeeded(e, old[i])) continue;
        let a = points[i - 1], b = points[i], c = points[i + 1];
        let change = Math.abs((b.value - a.value) * (c.tick - a.tick) - (c.value - a.value) * (b.tick - a.tick));
        if (change >= least) continue;
        least = change;
        best = i;
      }

      points.splice(best, 1);
      old.splice(best, 1);
    }

    return ({ ...e, points: [...points], loop: InstrumentFit.moved(e.loop, old), sustain: InstrumentFit.moved(e.sustain, old),
      releaseNode: e.releaseNode === null ? null : old.indexOf(e.releaseNode) });
  }

  static isNeeded(e, point) { return (e.loop !== null && (e.loop.start === point
    || e.loop.end === point)) || (e.sustain !== null && (e.sustain.start === point
    || e.sustain.end === point)) || (e.releaseNode !== null && e.releaseNode === point); }

  static moved(r, old) { return r === null ? null : envelopeRange(old.indexOf(r.start), old.indexOf(r.end)); }

  // ---- The samples of XM ----

  // Which instrument a sample that no key plays goes with: the one that has the sample before it.
  keepers() {
    let keeper = new Int32Array(this.d.samples.length);
    keeper.fill(-1);
    for (let i = 0; i < this.d.instruments.length; i++) {
      for (const e of this.d.instruments[i].map) {
        if (e.sample > 0 && keeper[e.sample - 1] < 0) keeper[e.sample - 1] = i;
      }
    }

    let last = 0;
    for (let s = 0; s < keeper.length; s++) {
      if (keeper[s] < 0) keeper[s] = last;
      last = keeper[s];
    }

    return keeper;
  }

  owners() {
    if (this.d.instruments.length === 0 && this.d.samples.length > 0) {
      this.d.instruments.push(trackerInstrument({ map: [...this.fullMap(TrackerInstrumentK.Empty)] }));
    }
    let keeper = this.keepers();
    let all = [];
    for (let i = 0; i < this.d.instruments.length; i++) {
      this.place = trackerPlace(undefined, undefined, undefined, undefined, undefined, undefined, undefined, undefined, undefined,
        undefined, `instrument ${i + 1}`);
      let own = [];
      let has = new Array(this.d.samples.length).fill(false);
      for (const e of this.d.instruments[i].map) {
        if (e.sample > 0) has[e.sample - 1] = true;
      }

      for (let s = 0; s < has.length; s++) {
        if (has[s] || keeper[s] === i) own.push(s);
      }

      if (own.length > this.rules.samplesEach) {
        this.losses.refuse(`Instrument ${i + 1} plays ${own.length} samples; ${this.name} (${this.rules.flavour}) holds at most ${this.rules.samplesEach} in one instrument.`,
          this.place);
      }
      if (own.length > 0 && this.d.samples[own[0]].frames > 0 && InstrumentFit.hasSilentKey(this.d.instruments[i])) {
        this.lose(`Keys without a sample: ${this.name} plays the first sample of the instrument on them.`, true);
      }
      this.d.instruments[i] = own.length === 0 ? this.bare(this.d.instruments[i]) : InstrumentFit.renumbered(this.d.instruments[i], own,
        all.length);
      this.d.owned.push(own.length);
      let first = all.length;
      for (const s of own) all.push(this.d.samples[s]);
      this.oneVibrato(all, first);
    }

    this.d.samples.length = 0;
    this.d.samples.push(...all);
    if (this.rules.extended) return;
    // FastTracker 2 writes the same byte in all of them: with another one a reader takes the file for one of another program
    for (let i = 1; i < this.d.instruments.length; i++) {
      this.d.instruments[i] = ({ ...this.d.instruments[i], xmTypeByte: this.d.instruments[0].xmTypeByte });
    }
  }

  static hasSilentKey(i) {
    for (let k = 12; k < 108; k++) {
      if (i.map[k].sample === 0) return true;
    }

    return false;
  }

  // An instrument without samples is a short one in the file: a name, and what OpenMPT adds.
  bare(i) {
    let made = trackerInstrument({ name: i.name, map: i.map, xmTypeByte: i.xmTypeByte });
    if (!this.rules.extended) {
      if (i.midiChannel !== 0) {
        this.lose(`Instruments with MIDI and no sample: ${this.name} (${this.rules.flavour}) keeps only the name of them.`, true);
      }
      return made;
    }

    if (i.midiChannel !== 0 && i.pitchWheelDepth !== 2) {
      this.lose(`The pitch wheel depth of instruments without a sample: ${this.name} has no place for it.`, true);
    }
    if (i.plugin !== 0 && (i.volumeEnvelope.on || i.panEnvelope.on)) {
      this.lose(`The envelopes of instruments without a sample: ${this.name} has no place for them.`, true);
    }
    return ({ ...made, plugin: i.plugin, volumeRamp: i.volumeRamp, resampling: i.resampling, velocityStyle: i.velocityStyle,
      volumeStyle: i.volumeStyle, midiChannel: i.midiChannel, midiProgram: i.midiProgram, midiBank: i.midiBank });
  }

  // a key without a sample plays the first one of the instrument: the file has no way to say that it is silent
  static renumbered(i, own, first) {
    let map = [...i.map];
    for (let k = 0; k < map.length; k++) {
      if (map[k].sample > 0) map[k] = ({ ...map[k], sample: ((first + own.indexOf(map[k].sample - 1) + 1) & 65535) });
      else if (k >= 12 && k < 108) map[k] = ({ ...map[k], sample: ((first + 1) & 65535) });
    }

    return ({ ...i, map: [...map] });
  }

  // The vibrato stands with the instrument and holds for all its samples.
  oneVibrato(all, first) {
    let given = null;
    for (let s = first; s < all.length; s++) {
      if (given === null || (given.depth === 0 && all[s].vibrato.depth !== 0)) given = all[s].vibrato;
    }

    for (let s = first; s < all.length; s++) {
      if (same(all[s].vibrato, given)) continue;
      if (all[s].vibrato.depth !== 0 || all[s].frames > 0) {
        this.lose(`Samples of one instrument with another vibrato: ${this.name} has one for all of them.`, true);
      }
      all[s] = ({ ...all[s], vibrato: given });
    }
  }
}
