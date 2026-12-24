// The twin of src/Ample.Tracker/Formats/FormatConversion.cs: the same names, the same order of work, the same bits.
import { checkToken } from '../base.mjs';
import { instrumentEditsInCells, instrumentEditsWholeMap } from '../edit/instrument-edits.mjs';
import { sampleEditsTuned } from '../edit/sample-edits.mjs';
import { statementsIsAway } from '../edit/statements.mjs';
import { CellConverter } from './cell-converter.mjs';
import { EffectMemory } from './effect-memory.mjs';
import { FormatRules } from './format-rules.mjs';
import { rulesInUseOf } from './rules-in-use.mjs';
import { xmReaderRateOf } from './xm-reader.mjs';
import { logsLog2, logsPow } from '../foundations/logs.mjs';
import { TrackerEffect, TrackerNote, VolumeCommand, emptyCell, trackerNoteIsNote, trackerNoteIsParameter } from '../model/cell.mjs';
import { TrackerFormat, TrackerPlaceK, trackerPlace } from '../model/enums.mjs';
import { DuplicateCheck, NewNoteAction, TrackerInstrumentK, noteMapEntry, trackerInstrument } from '../model/instrument.mjs';
import { PitchLaw } from '../model/profile.mjs';
import { profilesFormatOf, profilesOf } from '../model/profiles.mjs';
import { quirkNames } from '../model/quirk.mjs';
import { VibratoWave, autoVibrato } from '../model/sample.mjs';

// What a channel does at the place that the conversion has reached.
export class ChannelTrace {
  // The number that the cells of the source gave last: a sample, or an instrument.
  instrument = 0;
  // The note as the source writes it.
  note = TrackerNote.Middle;
  // The sample of the target that plays.
  sample = 0;
  // The rate at which it plays.
  rate = 8363;
  // The pan that effects have set, 0 to 256; -1 when it moves or is surround.
  pan = 0;

  // A channel at the start of the song.
  constructor(pan) {
    this.pan = pan;
  }
}

// Makes a module one of another format: the letters and the units of its effects, the tuning of its samples, its instruments and its
// profile. What the file of a format can hold is for TargetFit.
export class FormatConversion {
  module = null;
  to = 0;
  profileName = null;
  losses = null;
  token = null;
  byInstrument = false;
  bySample = false;
  samples = [];
  shifts = [];
  converter = null;
  memory = null;
  channels = [];
  name = null;

  constructor(module, profileName, losses, token) {
    this.module = module;
    this.profileName = profileName;
    this.losses = losses;
    this.token = token;
    this.to = profilesFormatOf(profileName);
    this.name = FormatRules.of(this.to).name;
    this.byInstrument = instrumentEditsInCells(module);
    this.bySample = this.to === TrackerFormat.Mod || this.to === TrackerFormat.S3m;
    this.converter = new CellConverter(module.profile, this.to, losses);
    this.memory = new EffectMemory(module.profile, module.channels.length);
    for (const c of module.channels) this.channels.push(new ChannelTrace(c.surround ? -1 : c.pan));
  }

  // The module as one of the format of a profile. A module that has that format already comes back as it is.
  static convert(module, profileName, losses, token) { return module.profile.format === profilesFormatOf(profileName)
    ? module : new FormatConversion(module, profileName, losses, token).run(); }

  run() {
    for (let i = 0; i < this.module.samples.length; i++) this.samples.push(this.sample(this.module.samples[i], i + 1));
    let instruments = [];
    if (!this.bySample) {
      if (this.byInstrument || this.to !== TrackerFormat.Xm) instruments.push(...this.module.instruments);
      else instruments.push(...FormatConversion.instrumentsOf(this.module));
      if (this.to === TrackerFormat.Xm) this.keepKeys(instruments);
    } else if (this.byInstrument) {
      this.sayInstruments();
    }

    let patterns = this.patterns();
    this.tellRules();
    this.tellSettings();
    let strips = [];
    for (let c = 0; c < this.module.channels.length; c++) strips.push(this.strip(this.module.channels[c], c));
    return ({ ...this.module, profile: this.profile(), channels: [...strips], samples: [...this.samples], instruments: [...instruments],
      patterns: [...patterns], rawPeriods: [], extras: [] });
  }

  // An instrument for each sample, for a module that had none.
  static instrumentsOf(m) {
    let made = [];
    for (let i = 0; i < m.samples.length; i++) {
      let one = trackerInstrument({ name: m.samples[i].name });
      made.push(m.samples[i].frames === 0 && m.samples[i].opl === null && !statementsIsAway(m.samples[i]) ? one : ({ ...one,
        map: [...instrumentEditsWholeMap(i + 1)] }));
    }

    return made;
  }

  static get song() { return TrackerPlaceK.None; }

  // The rate at which MOD samples of a profile play their middle C.
  static modRate(profile) { return profile === 'mod-pc' ? 8363 : 8287; }

  // The rate of a sample with the finetune of MOD in it; every other format has that in the rate already.
  rateOf(s) { return this.module.profile.format === TrackerFormat.Mod && s.finetune !== 0 ? (Math.floor(s.c5Rate * logsPow(2,
    s.finetune / 96.0) + 0.5) | 0) : s.c5Rate; }

  sample(s, number) {
    let rate = this.rateOf(s), shift = 0;
    let made = ({ ...s, c5Rate: rate, relativeNote: 0, finetune: 0 });
    if (this.to === TrackerFormat.Xm) {
      made = sampleEditsTuned(this.to, made, rate);
    } else if (this.to === TrackerFormat.Mod && s.opl === null) {
      let eighths = (Math.floor(logsLog2(rate / FormatConversion.modRate(this.profileName)) * 96 + 0.5) | 0);
      shift = eighths >= -8 && eighths <= 7 ? 0 : (Math.floor((eighths + 4) / 8.0) | 0);
      made = ({ ...made, c5Rate: FormatConversion.modRate(this.profileName), finetune: ((eighths - shift * 8) << 24 >> 24) });
    }

    this.shifts.push(shift);
    if (s.frames === 0 && s.opl === null && s.externalPath === null) return made;
    if ((this.to === TrackerFormat.Mod || this.to === TrackerFormat.S3m || this.to === TrackerFormat.Xm) && s.globalVolume !== 64) {
      this.losses.add(`The global volume of samples: ${this.name} does not have it, so it goes into their volume.`,
        FormatConversion.song, true);
      made = ({ ...made, globalVolume: 64, volume: Math.trunc((s.volume * s.globalVolume + 32) / 64) });
    }

    made = ({ ...made, vibrato: this.vibrato(s, number) });
    if (this.to === TrackerFormat.Xm && s.pan === null) made = ({ ...made, pan: 128 });
    return made;
  }

  // IT counts how much the depth grows in each tick, FT2 how many ticks it takes.
  vibrato(s, number) {
    let v = s.vibrato;
    let fromXm = this.module.profile.format === TrackerFormat.Xm,
      letters = this.module.profile.format === TrackerFormat.It || this.module.profile.format === TrackerFormat.Mptm;
    if (v.depth === 0 || v.speed === 0 || (letters && v.sweep === 0)) return autoVibrato();
    if (this.to === TrackerFormat.Mod || this.to === TrackerFormat.S3m) {
      this.losses.add(`The vibrato of samples: ${this.name} does not have it.`, trackerPlace(undefined, undefined, undefined, undefined,
        undefined, undefined, undefined, undefined, undefined, undefined, `sample ${number}`), true);
      return autoVibrato();
    }

    if (fromXm && this.to !== TrackerFormat.Xm) {
      let wave = v.wave === VibratoWave.RampUp ? VibratoWave.RampDown : v.wave;
      if (wave !== v.wave) {
        this.losses.add(`The rising saw of a sample's vibrato is written as a falling one: ${this.name} has no other.`,
          trackerPlace(undefined, undefined, undefined, undefined, undefined, undefined, undefined, undefined, undefined, undefined,
          `sample ${number}`), true);
      }
      let grow = v.sweep === 0 ? 255 : Math.min(255, Math.max(1, Math.trunc((v.depth * 256 + Math.trunc(v.sweep / 2)) / v.sweep)));
      return autoVibrato(v.speed, v.depth, (grow & 255), wave);
    }

    if (this.to !== TrackerFormat.Xm || !letters) return v;
    let ticks = Math.min(255, Math.trunc((v.depth * 256 + Math.trunc(v.sweep / 2)) / v.sweep));
    return autoVibrato(v.speed, v.depth, (ticks & 255), v.wave);
  }

  // XM has no note of its own for each key: a sample that sounds higher than its key gets that in its transpose, and a copy when
  // it needs more than one.
  keepKeys(instruments) {
    let made = new Map();
    let first = [];
    for (let i = 0; i < this.samples.length; i++) first.push(-2147483648);
    let own = this.samples.length;
    for (let i = 0; i < instruments.length; i++) {
      let ins = instruments[i];
      if (ins.map.length === 0) continue;
      let map = new Array(TrackerInstrumentK.Keys).fill(null);
      for (let k = 0; k < map.length; k++) {
        let e = ins.map[k];
        map[k] = noteMapEntry(((k + 1) & 255), e.sample);
        if (e.sample === 0 || e.sample > own || k < 12 || k >= 108) continue;
        let apart = e.note - (k + 1), at = e.sample - 1;
        if (first[at] === -2147483648) {
          first[at] = apart;
          if (apart !== 0) this.samples[at] = this.higher(this.samples[at], apart, e.sample);
        }

        if (first[at] === apart) continue;
        let key = e.sample * 1000 + apart;
        if (!made.has(key)) {
          this.samples.push(this.higher(this.samples[at], apart - first[at], e.sample));
          this.shifts.push(0);
          made.set(key, this.samples.length);
        }

        map[k] = noteMapEntry(((k + 1) & 255), (made.get(key) & 65535));
      }

      instruments[i] = ({ ...ins, map: [...map] });
    }
  }

  higher(s, notes, number) {
    let relative = s.relativeNote + notes, kept = Math.min(127, Math.max(-128, relative));
    if (kept !== relative) {
      this.losses.add('A key of an instrument sounds too far from its sample for the transpose of XM.', trackerPlace(undefined,
        undefined, undefined, undefined, undefined, undefined, undefined, undefined, undefined, undefined, `sample ${number}`), true);
    }
    return ({ ...s, relativeNote: (kept << 24 >> 24), c5Rate: xmReaderRateOf(kept, s.finetune) });
  }

  sayInstruments() {
    for (let i = 0; i < this.module.instruments.length; i++) {
      let ins = this.module.instruments[i];
      let place = trackerPlace(undefined, undefined, undefined, undefined, undefined, undefined, undefined, undefined, undefined,
        undefined, `instrument ${i + 1}`);
      let shaped = ins.volumeEnvelope.on || ins.panEnvelope.on || ins.pitchEnvelope.on;
      if (shaped) {
        this.losses.add(`The envelopes of instruments: ${this.name} has samples only.`, place, true);
      }
      if (ins.nna !== NewNoteAction.Cut || ins.dct !== DuplicateCheck.None) {
        this.losses.add(`Notes that sound on behind the next one: ${this.name} has one voice for each channel.`, place, true);
      }
      if (ins.cutoff !== null || ins.resonance !== null) this.losses.add(`The filters of instruments: ${this.name} has none.`, place,
        true);
      if (ins.globalVolume !== 128 || ins.randomVolume !== 0
        || ins.randomPan !== 0 || ins.randomCutoff !== 0 || ins.randomResonance !== 0) {
        this.losses.add(`The volume and the chance of instruments: ${this.name} has samples only.`, place, true);
      }
      if (ins.plugin !== 0 || ins.midiChannel !== 0) {
        this.losses.add(`Instruments that play a plugin or MIDI: ${this.name} has samples only.`, place, true);
      }
      if (ins.tuning !== null || ins.lockTempo !== 0) {
        this.losses.add(`The tuning and the tempo lock of instruments: ${this.name} does not have them.`, place, true);
      }
    }
  }

  // The patterns in the order in which the song first plays them, so that what a channel remembers is what it remembers then.
  patternsInOrder() {
    let order = [];
    let seen = new Array(this.module.patterns.length).fill(false);
    for (const s of this.module.sequences) {
      for (const o of s.orders) {
        if (o >= seen.length || seen[o]) continue;
        seen[o] = true;
        order.push(o);
      }
    }

    for (let p = 0; p < seen.length; p++) {
      if (!seen[p]) order.push(p);
    }

    return order;
  }

  patterns() {
    let made = [...this.module.patterns];
    for (const p of this.patternsInOrder()) {
      checkToken(this.token);
      let old = this.module.patterns[p];
      let cells = new Array(old.cells.length).fill(emptyCell);
      for (let i = 0; i < cells.length; i++) {
        if (old.cells[i].note === 0 && old.cells[i].instrument === 0
          && old.cells[i].volumeCommand === VolumeCommand.None && old.cells[i].effect === TrackerEffect.None) continue;
        let c = i % old.channels;
        cells[i] = this.cell(old.cells[i], c, trackerPlace(undefined, undefined, undefined, undefined, undefined, undefined, undefined,
          p, Math.trunc(i / old.channels), c + 1));
      }

      made[p] = ({ ...old, cells: [...cells] });
    }

    return made;
  }

  get keepsMemory() { return (this.module.profile.format === TrackerFormat.It
    || this.module.profile.format === TrackerFormat.Mptm) && (this.to === TrackerFormat.It || this.to === TrackerFormat.Mptm); }

  cell(cell, channel, place) {
    let trace = this.channels[channel];
    let c = cell;
    if (!this.keepsMemory && c.effect !== TrackerEffect.None) c = ({ ...c, param: (this.memory.fill(channel, c.effect,
      c.param) & 65535) });
    c = this.played(c, trace, place);
    let cues = Int32Array.from(trace.sample > 0 && trace.sample <= this.samples.length ? [...this.samples[trace.sample - 1].cues] : []);
    let made = this.converter.convert(c, place, trace.rate, cues);
    this.follow(cell, trace);
    return this.panned(made, trace, place);
  }

  // The sample and the note that an instrument gives, where the target has no instruments, and the steps that a sample moves.
  played(cell, trace, place) {
    let c = cell;
    if (trackerNoteIsParameter(c.note)) return c;
    let isNote = trackerNoteIsNote(c.note);
    if (c.instrument !== 0) trace.instrument = c.instrument;
    if (isNote) trace.note = c.note;
    let sample = trace.instrument, note = trace.note;
    if (this.byInstrument) {
      sample = 0;
      if (trace.instrument > 0 && trace.instrument <= this.module.instruments.length) {
        let ins = this.module.instruments[trace.instrument - 1];
        if (ins.map.length > 0) {
          sample = ins.map[note - 1].sample;
          note = ins.map[note - 1].note;
        }
      }
    }

    let there = sample > 0 && sample <= this.module.samples.length;
    let shift = there ? this.shifts[sample - 1] : 0, before = trace.sample;
    if (isNote || c.instrument !== 0) trace.sample = there ? sample : 0;
    if (isNote) {
      trace.rate = there ? this.rateOf(this.module.samples[sample - 1]) * logsPow(2, (note - TrackerNote.Middle) / 12.0) : 8363;
    }
    if (!this.bySample) return c;
    if (this.byInstrument && (c.instrument !== 0 || (isNote && sample !== before))) {
      if (sample === 0 && isNote) {
        this.losses.add('A key of an instrument without a sample plays nothing: it is written as a cut.', place, false);
        return ({ ...c, note: TrackerNote.Cut, instrument: 0 });
      }

      if (sample > 255) {
        this.losses.refuse(`Sample ${sample} has a number over 255, which a cell of ${this.name} cannot hold.`, place);
        sample = 0;
      }

      c = ({ ...c, instrument: (sample & 255) });
    }

    if (!isNote) return c;
    let written = note + shift;
    if (written === c.note) return c;
    if (written >= TrackerNote.Min && written <= TrackerNote.Max) return ({ ...c, note: (written & 255) });
    this.losses.add('Notes that a transposed sample or key takes outside the ten octaves are left out.', place, true);
    return ({ ...c, note: TrackerNote.None, instrument: 0 });
  }

  // What the source does with the pan of a channel.
  follow(c, trace) {
    let p = c.param;
    let from = this.module.profile.format;
    if (c.effect === TrackerEffect.Panning8) trace.pan = from === TrackerFormat.S3m ? p <= 0x80 ? p * 2 : -1 : p >= 255 ? 256 : p;
    else if ((c.effect === TrackerEffect.ModExtended || c.effect === TrackerEffect.S3mExtended)
      && (p >> 4) === 8) trace.pan = Math.trunc(((p & 15) * 256 + 8) / 15);
    else if (c.effect === TrackerEffect.PanningSlide || (c.effect === TrackerEffect.S3mExtended && p === 0x91)) trace.pan = -1;
    if (c.volumeCommand === VolumeCommand.Panning) trace.pan = c.volume * 4;
    else if (c.volumeCommand === VolumeCommand.PanLeft || c.volumeCommand === VolumeCommand.PanRight) trace.pan = -1;
  }

  // A sample of an XM always sets the pan, and one of a MOD or S3M never does: the cells say what the source did.
  panned(c, trace, place) {
    if (c.instrument === 0 || trace.sample === 0 || trace.sample > this.module.samples.length) return c;
    if (this.to === TrackerFormat.It || this.to === TrackerFormat.Mptm) return c;
    let own = this.module.samples[trace.sample - 1].pan;
    let given = this.byInstrument && trace.instrument <= this.module.instruments.length
      ? this.module.instruments[trace.instrument - 1].pan : null;
    if (this.to === TrackerFormat.Xm) {
      if (own !== null || trace.pan === 128 || trace.pan < 0) return c;
      if (c.volumeCommand === VolumeCommand.None) {
        return ({ ...c, volumeCommand: VolumeCommand.Panning, volume: (Math.trunc(trace.pan / 4) & 65535) });
      }
      if (c.effect === TrackerEffect.None) {
        return ({ ...c, effect: TrackerEffect.Panning8, param: (Math.min(255, trace.pan) & 65535) });
      }
      if (c.effect === TrackerEffect.Panning8 || c.volumeCommand === VolumeCommand.Panning) return c;
      this.losses.add('The pan of a channel: in XM the sample sets it, and this cell has no place to say another.', place, true);
      return c;
    }

    let pan = own ?? (given ?? -1);
    if (pan < 0 || pan === trace.pan || c.volumeCommand === VolumeCommand.Panning || c.effect === TrackerEffect.Panning8) return c;
    trace.pan = pan;
    if (c.effect === TrackerEffect.None) {
      return ({ ...c, effect: TrackerEffect.Panning8, param: ((this.to === TrackerFormat.S3m ? Math.trunc(pan / 2) : Math.min(255,
        pan)) & 65535) });
    }
    this.losses.add(`The pan of a sample or an instrument: ${this.name} does not have it, and this cell has no place for an effect.`,
      place, true);
    return c;
  }

  strip(c, index) {
    let made = ({ ...c, s3mType: 255 });
    if (this.to === TrackerFormat.S3m) made = ({ ...made, s3mType: ((c.muted ? index % 16 | 128 : index % 16) & 255) });
    return made;
  }

  pitch() {
    let periods = this.module.profile.pitch === PitchLaw.AmigaPeriods
      || this.module.profile.pitch === PitchLaw.St3Periods || this.module.profile.pitch === PitchLaw.Ft2Amiga
      || this.module.profile.pitch === PitchLaw.ItPeriods;
    return (this.to === TrackerFormat.Mod ? PitchLaw.AmigaPeriods
      : this.to === TrackerFormat.S3m ? PitchLaw.St3Periods : this.to === TrackerFormat.Xm
      ? (periods ? PitchLaw.Ft2Amiga : PitchLaw.Ft2Linear) : periods
      ? PitchLaw.ItPeriods : this.module.profile.pitch === PitchLaw.HertzPeriods
      && this.to === TrackerFormat.Mptm ? PitchLaw.HertzPeriods : PitchLaw.ItLinear);
  }

  profile() {
    let old = this.module.profile;
    let it = this.to === TrackerFormat.It || this.to === TrackerFormat.Mptm;
    let wasIt = old.format === TrackerFormat.It || old.format === TrackerFormat.Mptm;
    return ({ ...profilesOf(this.profileName), pitch: this.pitch(), tempo: old.tempo, rowsPerBeat: old.rowsPerBeat,
      rowsPerMeasure: old.rowsPerMeasure, swing: old.swing, globalVolume: old.globalVolume, samplePreAmp: old.samplePreAmp,
      synthPreAmp: old.synthPreAmp, panSeparation: old.panSeparation, pitchWheelDepth: old.pitchWheelDepth, stereo: old.stereo,
      amigaLimits: this.bySample && old.amigaLimits, oldEffects: it && wasIt && old.oldEffects,
      compatibleGxx: it && (!wasIt || old.compatibleGxx), extendedFilterRange: old.extendedFilterRange,
      instrumentMode: !this.bySample && (this.byInstrument || this.to === TrackerFormat.Xm) });
  }

  // What somebody set in this song and the other format plays in its own way. What comes with the old program itself is told as its rules.
  tellSettings() {
    let old = this.module.profile, usual = profilesOf(old.name), next = this.profile();
    this.setting(old.mix !== usual.mix && old.mix !== next.mix, 'mix law');
    this.setting(old.resampling !== usual.resampling && old.resampling !== next.resampling, 'resampling');
    this.setting(old.ramp !== usual.ramp && old.ramp !== next.ramp, 'ramp of the volume');
    this.setting(old.playZeroVolume !== usual.playZeroVolume && old.playZeroVolume !== next.playZeroVolume, 'rule for silent notes');
    this.setting(old.fastVolumeSlides && !next.fastVolumeSlides, 'fast volume slides');
    this.setting(old.oldEffects && !next.oldEffects, 'old effects');
  }

  setting(gone, what) {
    if (gone) this.losses.song(`The ${what} of the song: ${this.name} does not have it.`, true);
  }

  // The rules of the old program that this module leans on and that the other one does not have.
  tellRules() {
    let next = profilesOf(this.profileName);
    let gone = [];
    for (const q of rulesInUseOf(this.module)) {
      if ((this.module.profile.quirks.bits[q] !== 0) !== (next.quirks.bits[q] !== 0)) gone.push(quirkNames()[q]);
    }

    if (gone.length === 0) return;
    let more = gone.length > 8 ? ` and ${gone.length - 8} more` : '', some = gone[0];
    for (let i = 1; i < Math.min(8, gone.length); i++) some += ', ' + gone[i];
    this.losses.song(`The module is played by the rules of ${this.profileName} and no longer by those of ${this.module.profile.name}; it uses ${some}${more}.`,
      true);
  }
}
