// The twin of src/Ample.Tracker/Formats/FlavourRules.cs: the same names, the same order of work, the same bits.
// After OpenMPT soundlib/mod_specifications.cpp (BSD-3-Clause, see LICENSES/OpenMPT.txt).
import { same } from '../base.mjs';
import { trackerNoteIsNote } from '../model/cell.mjs';
import { TrackerFormat } from '../model/enums.mjs';
import { FilterMode, PluginVelocity, PluginVolume } from '../model/instrument.mjs';
import { ExtraPlace } from '../model/plugin.mjs';
import { ResamplingChoice, TempoMode } from '../model/profile.mjs';
import { profilesOf } from '../model/profiles.mjs';
import { SampleEncoding, SampleStorage } from '../model/sample.mjs';

// What a flavour of a format can hold. A flavour is the dialect of one program: the old one, that every player knows, or the one that
// OpenMPT writes.
export class FlavourRules {
  static all = [new FlavourRules(TrackerFormat.Mod, 'pt', 'protracker-2.3', 4, 128, 128, 31, 0, 64, 64, 0, 0, false, false, 131070),
    new FlavourRules(TrackerFormat.Mod, 'multi', 'mod-pc', 99, 128, 128, 31, 0, 64, 64, 0, 0, false, false, 131070),
    new FlavourRules(TrackerFormat.S3m, 'st3', 'scream-tracker-3-sb', 32, 100, 255, 99, 0, 64, 64, 0, 0, false, false, 64000),
    new FlavourRules(TrackerFormat.S3m, 'modern', 's3m-openmpt', 32, 100, 255, 255, 0, 64, 64, 0, 0, true, false, 1 << 28),
    new FlavourRules(TrackerFormat.Xm, 'ft2', 'fasttracker-2.09', 32, 256, 255, 2048, 128, 1, 256, 12, 16, false, false, 1 << 28),
    new FlavourRules(TrackerFormat.Xm, 'mpt', 'xm-openmpt', 127, 256, 255, 3999, 255, 1, 1024, 12, 32, true, true, 1 << 28),
    new FlavourRules(TrackerFormat.It, 'it214', 'impulse-tracker-2.14', 64, 200, 256, 99, 99, 32, 200, 25, 0, false, false, 1 << 28),
    new FlavourRules(TrackerFormat.It, 'it215', 'impulse-tracker-2.14', 64, 200, 256, 99, 99, 32, 200, 25, 0, false, false, 1 << 28),
    new FlavourRules(TrackerFormat.It, 'mpt', 'it-openmpt', 127, 240, 256, 3999, 255, 1, 1024, 240, 0, true, true, 1 << 28),
    new FlavourRules(TrackerFormat.Mptm, 'mpt', 'openmpt', 128, 4000, 4000, 3999, 255, 1, 1024, 240, 0, true, true, 1 << 28)];
  format = 0;
  flavour = null;
  // The profile that a module of another format gets.
  profile = null;
  channels = 0;
  patterns = 0;
  orders = 0;
  samples = 0;
  instruments = 0;
  lowRows = 0;
  highRows = 0;
  // The most points of an envelope.
  points = 0;
  // The most samples of one instrument, where a sample belongs to an instrument; 0 elsewhere.
  samplesEach = 0;
  stereo = false;
  // The flavour has the extra parts of OpenMPT.
  extended = false;
  // The most frames of a sample.
  frames = 0;
  // The lowest note of ProTracker, period 856.
  static lowPaula = 49;
  // The highest note of ProTracker, period 113.
  static highPaula = 84;

  constructor(format, flavour, profile, channels, patterns, orders, samples, instruments, lowRows, highRows, points, samplesEach,
    stereo, extended, frames) {
    this.format = format;
    this.flavour = flavour;
    this.profile = profile;
    this.channels = channels;
    this.patterns = patterns;
    this.orders = orders;
    this.samples = samples;
    this.instruments = instruments;
    this.lowRows = lowRows;
    this.highRows = highRows;
    this.points = points;
    this.samplesEach = samplesEach;
    this.stereo = stereo;
    this.extended = extended;
    this.frames = frames;
  }

  // The program of a format that has samples of 16 bits.
  get wide() { return this.format !== TrackerFormat.Mod && this.flavour !== 'st3'; }

  // The rules of a flavour, or null when the format has no such flavour.
  static of(format, flavour) {
    for (const r of FlavourRules.all) {
      if (r.format === format && r.flavour === flavour) return r;
    }

    return null;
  }

  // The flavour that fits a module best when nobody chose one: the old dialect when that loses nothing.
  static choose(m, target) {
    let own = m.profile.format === target;
    switch (target) {
      case TrackerFormat.Mod:
        return own ? m.channels.length === 4 && m.profile.name !== 'mod-pc'
          ? 'pt' : 'multi' : m.channels.length <= 4 && FlavourRules.paulaNotes(m) ? 'pt' : 'multi';
      case TrackerFormat.S3m:
        return FlavourRules.plainSamples(m, 99, 64000) ? 'st3' : 'modern';
      case TrackerFormat.Xm:
        return FlavourRules.needsMore(m, FlavourRules.of(target, 'ft2')) ? 'mpt' : 'ft2';
      case TrackerFormat.It:
        if (FlavourRules.needsMore(m, FlavourRules.of(target, 'it214'))) return 'mpt';
        for (const s of m.samples) {
          if (own && s.source.storage === SampleStorage.It215) return 'it215';
        }

        return 'it214';
      default:
        return 'mpt';
    }
  }

  // Whether all notes are in the three octaves of ProTracker.
  static paulaNotes(m) {
    for (const p of m.patterns) {
      for (const c of p.cells) {
        if (trackerNoteIsNote(c.note) && (c.note < FlavourRules.lowPaula || c.note > FlavourRules.highPaula)) return false;
      }
    }

    return true;
  }

  static plainSamples(m, most, frames) {
    if (m.samples.length > most) return false;
    for (const s of m.samples) {
      if (s.channels > 1 || s.encoding === SampleEncoding.Pcm16 || s.frames > frames) return false;
    }

    return true;
  }

  // Whether a module has something that only the extra parts of OpenMPT hold, or more of something than the old program took.
  static needsMore(m, old) {
    let p = m.profile, plain = profilesOf(old.profile);
    if (p.format === old.format) {
      if (p.name === 'xm-openmpt' || p.name === 'it-openmpt' || p.mix !== plain.mix || p.synthPreAmp !== plain.synthPreAmp) return true;
      if (p.resampling !== profilesOf(p.name).resampling || !same(p.quirks, profilesOf(p.name).quirks)) return true;
    }

    let xm = old.format === TrackerFormat.Xm;
    if (p.tempo !== TempoMode.Classic || p.swing.length > 0 || m.artist.length > 0
      || m.plugins.length > 0 || m.midiMappings.length > 0) return true;
    if (m.channels.length > old.channels || m.patterns.length > old.patterns
      || m.samples.length > old.samples || m.instruments.length > old.instruments) return true;
    if (xm && (m.message.length > 0 || p.globalVolume !== 256 || p.samplePreAmp !== 48)) return true;
    for (const c of m.channels) {
      if (c.name.length > 0 || c.color !== null || c.plugin !== 0) return true;
    }

    for (const t of m.patterns) {
      if (t.name.length > 0 || t.rows > old.highRows || (t.rows < old.lowRows && p.format === old.format)) return true;
    }

    let first = m.sequences.length > 0 ? m.sequences[0] : null;
    if (first !== null && (first.tempo % 10000 !== 0 || (!xm && (first.restart !== 0 || first.tempo > 2550000)))) return true;
    for (const s of m.samples) {
      if (s.channels > 1 || s.cues.length > 0 || (!xm && (s.opl !== null || s.externalPath !== null))) return true;
    }

    for (const i of m.instruments) {
      if (FlavourRules.moreThanOld(i, old, p)) return true;
    }

    for (const e of m.extras) {
      if (p.format === old.format && (e.place === ExtraPlace.Instruments || e.place === ExtraPlace.Song)) return true;
    }

    return false;
  }

  static moreThanOld(i, old, p) {
    if (i.plugin !== 0 || i.volumeRamp !== 0 || i.resampling !== ResamplingChoice.Default
      || i.velocityStyle !== PluginVelocity.ChannelVolume) return true;
    if (i.volumeStyle !== PluginVolume.MidiVolume) return true;
    if (old.format === TrackerFormat.Xm) return i.midiBank !== 0;
    if (i.randomCutoff !== 0 || i.randomResonance !== 0 || i.filter !== FilterMode.Unchanged || i.lockTempo !== 0) return true;
    if (p.format === old.format && (i.fadeout % 32 !== 0 || (i.pan !== null
      && i.pan % 4 !== 0) || (i.midiChannel !== 0 && i.pitchWheelDepth !== p.pitchWheelDepth))) return true;
    return FlavourRules.more(i.volumeEnvelope, old.points) || FlavourRules.more(i.panEnvelope,
      old.points) || FlavourRules.more(i.pitchEnvelope, old.points);
  }

  static more(e, points) { return e.points.length > points || e.releaseNode !== null; }
}
