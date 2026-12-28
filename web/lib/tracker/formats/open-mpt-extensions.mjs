// The twin of src/Ample.Tracker/Formats/OpenMptExtensions.cs: the same names, the same order of work, the same bits.
// After OpenMPT soundlib/InstrumentExtensions.cpp and Load_it.cpp (BSD-3-Clause, see LICENSES/OpenMPT.txt).
import { CodePage, textCodecDecode } from './text-codec.mjs';
import { WriterMark } from './writer-mark.mjs';
import { checkToken } from '../base.mjs';
import { numInt, numToHex } from '../foundations/num.mjs';
import { TrackerFormat } from '../model/enums.mjs';
import { FilterMode, PluginVelocity, PluginVolume, envelopePoint, envelopeRange } from '../model/instrument.mjs';
import { ModelLimits } from '../model/limits.mjs';
import { ExtraPlace } from '../model/plugin.mjs';
import { MixLaw, ResamplingChoice, TempoMode } from '../model/profile.mjs';
import { profilesFromBits } from '../model/profiles.mjs';
import { Quirk } from '../model/quirk.mjs';

// What OpenMPT adds behind an XM, IT or MPTM file: properties of the instruments and of the song.

// The most parts of one list that are read, known or not: OpenMPT writes about forty names, each once.
// The rest of a longer list stays in the file as one piece.
export const openMptExtensionsMostParts = 1024;

// Reads both lists, when they are there.
export function openMptExtensionsRead(r, d) {
  let b = r.file;
  if (b.is(r.end, 'XTPM')) {
    let at = r.end + 4;
    for (let parts = 0; parts < openMptExtensionsMostParts && b.left(at, 6) === 6 && !b.is(at, 'STPM') && !b.is(at, '228\u0004'); parts++) {
      checkToken(r.token);
      let id = b.ascii(at, 4);
      let size = b.u16(at + 4);
      let total = size * d.instruments.length, from = at + 6;
      if (!openMptExtensionsIsName(id) || b.left(from, total) < total) break;
      let known = true;
      for (let i = 0; i < d.instruments.length && known; i++) {
        let changed = openMptExtensionsInstrument(d.instruments[i], id, b, from + i * size, size);
        if (changed === null) known = false;
        else d.instruments[i] = changed;
      }

      if (!known) d.keep(r, id, ExtraPlace.Instruments, at, b.take(from, total));
      at = from + total;
    }

    r.reach(at);
    for (let i = 0; i < d.instruments.length; i++) d.instruments[i] = openMptExtensionsChecked(d.instruments[i]);
  }

  if (!b.is(r.end, 'STPM')) return;
  let p = r.end + 4;

  // the list of behaviours is not written when none is on
  d.profile = ({ ...d.profile, quirks: profilesFromBits([]) });
  for (let parts = 0; parts < openMptExtensionsMostParts && b.left(p, 6) === 6 && !b.is(p, '228\u0004'); parts++) {
    checkToken(r.token);
    let id = b.ascii(p, 4);
    let size = b.u16(p + 4);
    if (!openMptExtensionsIsName(id) || b.left(p + 6, size) < size) break;
    if (!openMptExtensionsSong(r, d, id, p + 6, size)) d.keep(r, id, ExtraPlace.Song, p, b.take(p + 6, size));
    p += 6 + size;
  }

  r.reach(p);
}

export function openMptExtensionsIsName(id) {
  for (let i = 0; i < id.length; i++) {
    if (id[i] < ' ' || id[i] > '~') return false;
  }

  return true;
}

// A whole number of any length, the low byte first.
export function openMptExtensionsWhole(b, at, size) { return (size === 0
  ? 0 : size === 1 ? b.u8(at) : size === 2 || size === 3 ? b.u16(at) : b.s32(at)); }

export function openMptExtensionsInstrument(i, id, b, at, size) {
  let v = openMptExtensionsWhole(b, at, size);
  if (id === '..OF') return ({ ...i, fadeout: Math.min(65535, Math.max(0, v)) });
  if (id === '...P') return i.pan === null ? i : ({ ...i, pan: Math.min(256, Math.max(0, v)) });
  if (id === '..VR' || id === '..RV') return ({ ...i, volumeRamp: (v & 65535) });
  if (id === '.PiM') return ({ ...i, plugin: Math.min(ModelLimits.Plugins, Math.max(0, v)) });
  if (id === '..CM') return ({ ...i, midiChannel: (Math.min(17, Math.max(0, v)) & 255) });
  if (id === '..PM') return ({ ...i, midiProgram: (Math.min(128, Math.max(0, v)) & 255) });
  if (id === '..BM') return ({ ...i, midiBank: (v & 65535) });
  if (id === 'HEVP') {
    return ({ ...i, velocityStyle: v === 1 ? PluginVelocity.NoteVolume : PluginVelocity.ChannelVolume });
  }
  if (id === 'HOVP') return ({ ...i, volumeStyle: openMptExtensionsVolumeStyleOf(v) });
  if (id === '...R') return ({ ...i, resampling: openMptExtensionsResamplingOf(v & 255) });
  if (id === '..SC') return ({ ...i, randomCutoff: Math.min(64, Math.max(0, v)) });
  if (id === '..SR') return ({ ...i, randomResonance: Math.min(64, Math.max(0, v)) });
  if (id === '..MF') {
    return ({ ...i, filter: (v & 255) === 0 ? FilterMode.LowPass : (v & 255) === 1 ? FilterMode.HighPass : FilterMode.Unchanged });
  }
  if (id === 'DWPM') {
    return ({ ...i, pitchWheelDepth: size === 1 ? b.s8(at) : Math.min(127, Math.max(-128, v)) });
  }
  if (id === 'LTTP') return ({ ...i, lockTempo: (v & 0xFFFF) * 10000 + i.lockTempo % 10000 });
  if (id === 'PTTF') {
    return ({ ...i, lockTempo: Math.trunc(i.lockTempo / 10000) * 10000 + Math.min(9999, Math.max(0, v & 0xFFFF)) });
  }
  if (id === 'NREV') {
    return ({ ...i, volumeEnvelope: ({ ...i.volumeEnvelope, releaseNode: openMptExtensionsNode(v) }) });
  }
  if (id === 'NREA') {
    return ({ ...i, panEnvelope: ({ ...i.panEnvelope, releaseNode: openMptExtensionsNode(v) }) });
  }
  if (id === 'NREP') {
    return ({ ...i, pitchEnvelope: ({ ...i.pitchEnvelope, releaseNode: openMptExtensionsNode(v) }) });
  }
  if (id === '..EV' || id === '.[PV' || id === '.[EV') {
    return ({ ...i, volumeEnvelope: openMptExtensionsReshape(i.volumeEnvelope, id, b, at, size, 0) });
  }
  if (id === '..EP' || id === '.[PP' || id === '.[EP') {
    return ({ ...i, panEnvelope: openMptExtensionsReshape(i.panEnvelope, id, b, at, size, 32) });
  }
  if (id === '.EiP' || id === '[PiP' || id === '[EiP') {
    return ({ ...i, pitchEnvelope: openMptExtensionsReshape(i.pitchEnvelope, id, b, at, size, 32) });
  }
  return null;
}

export function openMptExtensionsNode(v) { return (v & 255) < ModelLimits.Points ? v & 255 : null; }

// The number of points can come after the release node: only at the end it is known whether there is such a point.
export function openMptExtensionsChecked(i) { return ({ ...i, volumeEnvelope: openMptExtensionsMarked(i.volumeEnvelope),
  panEnvelope: openMptExtensionsMarked(i.panEnvelope), pitchEnvelope: openMptExtensionsMarked(i.pitchEnvelope) }); }

export function openMptExtensionsMarked(e) { return ({ ...e, loop: openMptExtensionsInside(e.loop, e.points.length),
  sustain: openMptExtensionsInside(e.sustain, e.points.length),
  releaseNode: e.releaseNode !== null && e.releaseNode < e.points.length ? e.releaseNode : null }); }

export function openMptExtensionsInside(r, count) { return r === null || count === 0 ? null : envelopeRange(Math.min(r.start,
  count - 1), Math.min(r.end, count - 1)); }

export function openMptExtensionsVolumeStyleOf(v) { return (v === 1
  ? PluginVolume.DryWet : v === 2 ? PluginVolume.Ignore : v === 3 ? PluginVolume.Custom : PluginVolume.MidiVolume); }

// The interpolation of a number in a file.
export function openMptExtensionsResamplingOf(v) { return (v === 0
  ? ResamplingChoice.Nearest : v === 1 ? ResamplingChoice.Linear
  : v === 2 ? ResamplingChoice.Cubic : v === 3 ? ResamplingChoice.Sinc8LowPass
  : v === 4 ? ResamplingChoice.Sinc8 : v === 255 ? ResamplingChoice.Amiga : ResamplingChoice.Default); }

// The number of an interpolation in a file.
export function openMptExtensionsNumberOf(choice) { return (choice === ResamplingChoice.Nearest
  ? 0 : choice === ResamplingChoice.Linear ? 1 : choice === ResamplingChoice.Cubic
  ? 2 : choice === ResamplingChoice.Sinc8LowPass ? 3 : choice === ResamplingChoice.Sinc8
  ? 4 : choice === ResamplingChoice.Amiga ? 255 : 5); }

// Envelopes of more than 25 points come in three parts: how many, the ticks, the values.
export function openMptExtensionsReshape(e, id, b, at, size, middle) {
  let ticks = id === '.[PV' || id === '.[PP' || id === '[PiP', values = id === '.[EV' || id === '.[EP' || id === '[EiP';
  let count = ticks || values ? e.points.length : Math.min(ModelLimits.Points, Math.max(0, openMptExtensionsWhole(b, at, size)));
  let points = new Array(count).fill(null);
  for (let i = 0; i < count; i++) {
    let old = i < e.points.length ? e.points[i] : envelopePoint(0, 0);
    let tick = ticks && i * 2 + 1 < size ? Math.min(b.u16(at + i * 2), ModelLimits.EnvelopeTicks) : old.tick;
    let value = values && i < size ? Math.min(b.u8(at + i), 64) - middle : old.value;
    points[i] = envelopePoint(tick, value);
  }

  return ({ ...e, points: [...points] });
}

export function openMptExtensionsSong(r, d, id, at, size) {
  let b = r.file;
  let v = openMptExtensionsWhole(b, at, size);
  let p = d.profile;
  if (id === '..TD') {
    d.tempo = Math.min(1000, Math.max(1, v)) * 10000 + d.tempo % 10000;
  } else if (id === 'DTFR') {
    d.tempo = Math.min(Math.trunc(d.tempo / 10000) * 10000 + Math.min(9999, Math.max(0, v)), ModelLimits.MaxTempo);
  } else if (id === '.BPR') {
    d.profile = ({ ...p, rowsPerBeat: Math.min(ModelLimits.Rows, Math.max(0, v)) });
  } else if (id === '.MPR') {
    d.profile = ({ ...p, rowsPerMeasure: Math.min(ModelLimits.Rows, Math.max(0, v)) });
  } else if (id === '...C') {
    d.needChannels(Math.min(ModelLimits.Channels, Math.max(0, v)));
  } else if (id === '..MT') {
    d.profile = ({ ...p, tempo: v === 1 ? TempoMode.Alternative : v === 2 ? TempoMode.Modern : TempoMode.Classic });
  } else if (id === '.MMP') {
    d.profile = ({ ...p, mix: v >= 0 && v <= 5 ? v : MixLaw.Original });
  } else if (id === '.VWC') {
    d.madeWith = openMptExtensionsVersionOf(v);
  } else if (id === 'VWSL') {
    if (v === WriterMark.Version) return true;
    if (v !== 0) d.savedWith = openMptExtensionsVersionOf(v);

    // up to 1.17.02.45 it could be left at 0
    d.version = v !== 0 ? v : p.format === TrackerFormat.Xm ? Math.max(d.version, 0x01170000) : d.version;
    if (v !== 0 && v < 0x01180000 && p.name === 'openmpt') d.profile = ({ ...p, name: 'openmpt-legacy' });
  } else if (id === '.APS') {
    d.profile = ({ ...p, samplePreAmp: Math.min(2000, Math.max(0, v)) });
  } else if (id === 'VTSV') {
    d.profile = ({ ...p, synthPreAmp: Math.min(2000, Math.max(0, v)) });
  } else if (id === '.VGD') {
    d.profile = ({ ...p, globalVolume: Math.min(256, Math.max(0, v)) });
  } else if (id === '..PR') {
    if (p.format !== TrackerFormat.Xm) d.restart = Math.max(0, v);
  } else if (id === 'RSMP') {
    d.profile = ({ ...p, resampling: openMptExtensionsResamplingOf(v) });
  } else if (id === '.FSM') {
    let bits = b.take(at, size);
    d.profile = ({ ...p, quirks: profilesFromBits(bits) });
    let more = false;
    for (let i = Quirk.Stored; i < bits.length * 8; i++) more |= ((bits[Math.trunc(i / 8)] >> (i % 8)) & 1) !== 0;
    if (more) d.keep(r, id, ExtraPlace.Song, at, bits);
  } else if (id === 'AUTH') {
    d.artist = textCodecDecode(b.take(at, size), CodePage.Utf8);
  } else if (id === 'AMIM') {
    d.midiMappings = b.take(at, size);
  } else if (id === 'SWNG') {
    d.profile = ({ ...p, swing: [...openMptExtensionsSwing(b, at, size, Math.max(1, p.rowsPerBeat))] });
  } else if (id === 'CUES') {
    openMptExtensionsCues(d, b, at, size);
  } else if (id === 'SnhC') {
    d.needChannels(Math.min(64 + Math.trunc(size / 2), ModelLimits.Channels));
    for (let i = 0; i < Math.trunc(size / 2) && 64 + i < d.channels.length; i++) {
      d.channels[64 + i] = openMptExtensionsStrip(d.channels[64 + i], b.u8(at + i * 2), b.u8(at + i * 2 + 1));
    }
  } else if (id === 'CCOL') {
    d.needChannels(Math.min(Math.trunc(size / 4), ModelLimits.Channels));
    for (let i = 0; i < Math.trunc(size / 4) && i < d.channels.length; i++) {
      let c = at + i * 4;
      if (b.u8(c + 3) === 0) {
        d.channels[i] = ({ ...d.channels[i], color: (b.u8(c) << 16) | (b.u8(c + 1) << 8) | b.u8(c + 2) });
      }
    }
  } else {
    return false;
  }

  return true;
}

// A channel with the pan byte and volume byte of an IT file.
export function openMptExtensionsStrip(channel, pan, volume) {
  if (pan === 255) return channel;
  let place = pan & 127;
  return ({ ...channel, pan: place <= 64 ? place * 4 : 128, surround: place === 100, muted: pan >= 128, volume: Math.min(volume, 64) });
}

// The weights of the rows of a beat, brought to a mean of one: so many as are there, or as many as rows says.
export function openMptExtensionsSwing(b, at, size, rows = -1) {
  let count = Math.min(b.u16(at), Math.max(0, Math.trunc((size - 2) / 4)));
  let swing = new Uint32Array(Math.min(count, ModelLimits.Rows));
  for (let i = 0; i < swing.length; i++) swing[i] = (b.u32(at + 2 + i * 4) >>> 0);
  swing = openMptExtensionsLevel(swing);
  if (rows < 0 || rows === swing.length || swing.length === 0) return swing;
  let fitted = new Uint32Array(rows);
  for (let i = 0; i < rows; i++) fitted[i] = i < swing.length ? swing[i] : ((1 << 24) >>> 0);
  return openMptExtensionsLevel(fitted);
}

// Each weight between a quarter and four, together as many ones as there are rows; what rounding leaves goes to the first.
export function openMptExtensionsLevel(swing) {
  if (swing.length === 0) return swing;
  let sum = 0;
  for (const weight of swing) sum += Math.min(1 * 2 ** 26, Math.max(1 * 2 ** 22, weight));
  let mean = Math.trunc(sum / swing.length), left = (1 * 2 ** 24) * swing.length;
  let even = new Array(swing.length).fill(null);
  for (let i = 0; i < swing.length; i++) {
    even[i] = Math.trunc((Math.min(1 * 2 ** 26, Math.max(1 * 2 ** 22, swing[i])) * (1 * 2 ** 24) + Math.trunc(mean / 2)) / mean);
    left -= even[i];
  }

  even[0] += left;
  let made = new Uint32Array(swing.length);
  for (let i = 0; i < made.length; i++) made[i] = (even[i] >>> 0);
  return made;
}

export function openMptExtensionsCues(d, b, at, size) {
  let sample = b.u16(at);
  if (sample < 1 || sample > d.samples.length) return;
  let cues = [];
  for (let i = 0; i < 9 && 2 + i * 4 + 4 <= size; i++) cues.push(Math.min(b.u32(at + 2 + i * 4), ModelLimits.Frames));
  d.samples[sample - 1] = ({ ...d.samples[sample - 1], cues: [...cues] });
}

// The name of a version of OpenMPT from its number, 0x01300601 is 1.30.06.01.
export function openMptExtensionsVersionOf(number) {
  let hex = numToHex(number, 8);
  return `OpenMPT ${numInt(hex.slice(0, 2), 0)}.${hex.slice(2, 2 + 2)}.${hex.slice(4, 4 + 2)}.${hex.slice(6, 6 + 2)}`;
}
