// The twin of src/Ample.Tracker/Formats/XmReader.cs: the same names, the same order of work, the same bits.
// After OpenMPT soundlib/Load_xm.cpp and XMTools.cpp (BSD-3-Clause, see LICENSES/OpenMPT.txt).
import { exp2 } from '../../deterministic-math.mjs';
import { checkToken } from '../base.mjs';
import { effectLettersOfXm } from './effect-letters.mjs';
import { ModuleDraft } from './module-draft.mjs';
import { oldOpenMptParse, oldOpenMptUpgrade } from './old-open-mpt.mjs';
import { openMptChunksRead, openMptChunksSlotOf } from './open-mpt-chunks.mjs';
import { openMptExtensionsRead } from './open-mpt-extensions.mjs';
import { DecodedSample, sampleCodingRead, sampleCodingReadAdpcm } from './sample-coding.mjs';
import { CodePage, textCodecField } from './text-codec.mjs';
import { numToHex } from '../foundations/num.mjs';
import { TrackerEffect, TrackerNote, VolumeCommand, emptyCell, trackerCell } from '../model/cell.mjs';
import { TrackerPlaceK, trackerPlace } from '../model/enums.mjs';
import { hashingOfSamples } from '../model/hashing.mjs';
import { TrackerInstrumentK, envelopePoint, envelopeRange, noteMapEntry, trackerEnvelope, trackerInstrument } from '../model/instrument.mjs';
import { ModelLimits } from '../model/limits.mjs';
import { TrackerSequenceK, trackerPattern } from '../model/pattern.mjs';
import { MixLaw, PitchLaw, RampLaw } from '../model/profile.mjs';
import { profilesFromBits, profilesOf, profilesWith } from '../model/profiles.mjs';
import { Quirk } from '../model/quirk.mjs';
import { LoopKind, SampleEncoding, SampleStorage, VibratoWave, autoVibrato, sampleSource, trackerSample } from '../model/sample.mjs';

// Where the data of a sample is and how it is stored, for the old XM files that put all data at the end.
export class XmSampleHead {
  // The place of its header.
  at = 0;

  // Makes it.
  constructor(at) {
    this.at = at;
  }
}

// What the instruments of an XM tell about the program that wrote it.
export class XmTraits {
  // The size of the first instrument header.
  first = 0;
  // The type byte of the first instrument, -1 before it.
  type = -1;
  // True when the type byte changes: FastTracker 2 writes the same one everywhere.
  differs = false;
  // True when an empty instrument has the size that ModPlug gives it.
  modPlugEmpty = false;
  // True when an empty instrument has a size that FastTracker 2 never writes.
  otherEmpty = false;
  // True when an instrument has values for MIDI, which ModPlug did not write.
  midi = false;
  // The reserved bytes of all samples together: FastTracker 2 leaves the length of the name there.
  reserved = 0;
  // True when such a byte is no length of its name.
  oddName = false;
  // True when such a byte is neither 0 nor the mark of packed data.
  lengths = false;
  // True when a sample has both marks for its loop, which the first versions of ModPlug wrote.
  bothLoops = false;
  // True when an instrument has loop points as PlayerPRO writes them for no loop.
  playerPro = false;

  // Looks at an instrument.
  add(b, at, size, samples) {
    let type = b.u8(at + 26);
    if (this.type < 0) {
      this.type = type;
      this.first = size;
    }

    if (type !== this.type) this.differs = true;
    if (samples > 0) {
      if (size >= 248 && (!b.all(at + 241, 4, 0) || b.u8(at + 247) !== 0)) this.midi = true;
      if (size === 263 && type === 0 && (XmTraits.noLoop(b, at + 228, at + 233) || XmTraits.noLoop(b, at + 231,
        at + 234))) this.playerPro = true;
      return;
    }

    if (size === 263 && b.u32(at + 29) === 0) this.modPlugEmpty = true;
    else if (size !== 33) this.otherEmpty = true;
  }

  static noLoop(b, points, flags) { return (b.u8(flags) & 4) === 0 && b.u8(points) === 255 && b.u8(points + 1) === 255; }

  // Looks at the header of a sample.
  addSample(b, at) {
    let reserved = b.u8(at + 17);
    this.reserved |= reserved;
    if ((b.u8(at + 14) & 3) === 3) this.bothLoops = true;
    if (reserved !== 0 && reserved !== 0xAD) this.lengths = true;
    if (reserved > 22 || !b.all(at + 18 + reserved, 22 - reserved, 32)) this.oddName = true;
  }
}

// Reads XM files, versions 1.02 to 1.04.
export const XmReader = {
  InstrumentSize: 263,
};

// The module, or null with the reason in the issues.
export function xmReaderRead(r) {
  let b = r.file;
  let version = b.u16(58), length = b.u16(64), restart = b.u16(66), channels = b.u16(68), patterns = b.u16(70), instruments = b.u16(72);
  let flags = b.u16(74), speed = b.u16(76), tempo = b.u16(78);
  if (b.length < 80 || version < 0x0102 || version > 0x0104) {
    return r.refuse('AMP7041', `The head of this XM file is damaged (version ${numToHex(version, 4)}).`);
  }
  if (channels === 0) return r.refuse('AMP7041', 'This XM file says that it has no channels.');
  let at = 60 + b.u32(60);
  if (at > b.length || at < 80) return r.refuse('AMP7041', 'The head of this XM file is cut off.');
  if (!r.within(patterns, length, channels, 0, instruments, 0, 0)) return null;
  if (channels > 32) {
    r.issues.note('AMP7046', `${channels} channels are more than the 32 of FastTracker 2; OpenMPT writes such files.`,
      TrackerPlaceK.None);
  }
  let profile = ({ ...profilesOf(r.sniff.profile), pitch: (flags & 1) !== 0 ? PitchLaw.Ft2Linear : PitchLaw.Ft2Amiga,
    extendedFilterRange: (flags & 0x1000) !== 0 });
  let d = Object.assign(new ModuleDraft(profile), { title: r.sniff.title, madeWith: r.madeWith, speed: speed === 0 ? 6 : Math.min(speed,
    255), tempo: Math.min(1000, Math.max(32, tempo === 0 ? 125 : tempo)) * 10000, restart: restart < length ? restart : 0 });
  d.needChannels(channels);
  for (let i = 0; i < Math.min(length, 256); i++) d.orders.push((b.u8(80 + i) & 65535));
  if (d.orders.length === 0) d.orders.push(0);
  r.reach(at);
  let heads = [];
  let traits = new XmTraits();
  if (version === 0x0104) {
    if (!xmReaderPatterns(r, d, patterns, channels, version)) return null;
    if (!xmReaderInstruments(r, d, instruments, version, heads, traits)) return null;
  } else {
    if (!xmReaderInstruments(r, d, instruments, version, heads, traits)) return null;
    if (!xmReaderPatterns(r, d, patterns, channels, version)) return null;
    for (let i = 0; i < heads.length; i++) d.samples[i] = xmReaderData(r, d.samples[i], heads[i].at, i + 1);
  }

  if (!r.within(patterns, length, channels, d.samples.length, instruments, 0, xmReaderSizeOf(d))) return null;
  d.profile = xmReaderBehaviours(r, d, version, restart, traits);
  if (r.sniff.dialect === 'FastTracker 2' && d.profile.ramp === RampLaw.Ft2) d.macros = ModuleDraft.quiet(d.macros, d.patterns);
  openMptChunksRead(r, d, CodePage.Windows);
  openMptExtensionsRead(r, d);
  if (d.version !== 0 && d.version < 0x01220202) xmReaderOldOrders(d, patterns);
  r.checkOrders(d.orders, patterns, 'it plays as 64 empty rows');
  oldOpenMptUpgrade(r, d);
  if (!r.sniff.certain) {
    r.issues.note('AMP7049', `It is not certain which program wrote this file; it is played as ${r.dialect}.`, TrackerPlaceK.None);
  }
  return d.buildWithin(r);
}

// The profile with the behaviours of the program that really wrote the file: many write the name of FastTracker 2.
export function xmReaderBehaviours(r, d, version, restart, t) {
  let b = r.file;
  let p = d.profile;
  let maker = textCodecField(b, 38, 20, CodePage.Windows), dialect = r.sniff.dialect;
  if (dialect === 'AMPLE' || dialect === 'FastTracker 2 clone') return p;
  if (dialect === 'OpenMPT') {
    d.version = oldOpenMptParse(maker.slice(8));
    return d.version < 0x01220719 ? ({ ...p, mix: MixLaw.Compatible }) : p;
  }

  if (dialect === 'MilkyTracker') return maker.length > 12 ? p : ({ ...p, mix: MixLaw.Compatible });
  let plain = ({ ...profilesWith(p, Quirk.Ft2Ramping, false), mix: MixLaw.Compatible, ramp: RampLaw.Standard });
  let modPlug = ({ ...plain, mix: MixLaw.Original, quirks: profilesFromBits([]) });
  if (dialect === 'MadTracker 2') {
    return profilesWith(profilesWith(plain, Quirk.Ft2PortaNoNote, false), Quirk.Ft2Arpeggio, false);
  }
  if (dialect === 'Skale Tracker') {
    return profilesWith(profilesWith(plain, Quirk.Ft2St3OffsetOutOfRange, false), Quirk.Ft2Arpeggio, false);
  }
  if (maker === 'FastTracker v 2.00') {
    d.version = t.first === 245 ? 0x010000A5 : t.first === 263 ? 0x010000B3 : 0;
    return d.version !== 0 ? modPlug : plain;
  }

  if (dialect !== 'FastTracker 2' || b.u32(60) !== 276) return plain;
  if (version < 0x0104) return ({ ...profilesWith(p, Quirk.Ft2Ramping, false), ramp: RampLaw.Standard });
  let end = 0;
  while (end < 20 && b.u8(17 + end) !== 0) end++;
  let cut = end < 20, player = cut && end < 19 && restart === 0 && b.all(18 + end, 19 - end, 32);
  if (player || t.otherEmpty) return plain;
  let wide = p.extendedFilterRange, own = !cut && !t.differs && !t.oddName && !wide;
  if (t.playerPro && restart === 0 && !wide && !t.modPlugEmpty && !t.midi) return own ? p : plain;
  let sure = t.modPlugEmpty || t.oddName || wide || xmReaderHasParts(b, r.end) || (cut && t.reserved === 0);
  if (!sure || t.midi || t.lengths) return own ? p : plain;
  d.version = t.bothLoops ? 0x01110000 : 0x01160000;

  // a song that both programs had: the pan and the ramp of FastTracker 2, and none of its other rules
  return own ? profilesWith(({ ...p, quirks: profilesFromBits([]) }), Quirk.Ft2Ramping, true) : modPlug;
}

// The parts behind the instruments that ModPlug adds, and FastTracker 2 does not know.
export function xmReaderHasParts(b, at) { return b.is(at, 'text') || b.is(at, 'MIDI') || b.is(at, 'PNAM') || b.is(at,
  'CNAM') || b.is(at, 'CHFX') || openMptChunksSlotOf(b, at) > 0; }

// Before 1.22.02.02 an order list could have marks for "skip" and "end", with the numbers 254 and 255.
export function xmReaderOldOrders(d, patterns) {
  let orders = [];
  for (const order of d.orders) {
    if (order === 254 && patterns <= 254) continue;
    orders.push(order === 255 && patterns <= 255 ? TrackerSequenceK.End : order);
  }

  d.orders.length = 0;
  d.orders.push(...orders);
  if (d.orders.length === 0) d.orders.push(0);
  if (d.restart >= d.orders.length) d.restart = 0;
}

// The bytes that the samples of a draft take.
export function xmReaderSizeOf(d) {
  let total = 0;
  for (const s of d.samples) total += s.frames * s.channels * 2;
  return total;
}

export function xmReaderPatterns(r, d, count, channels, version) {
  let b = r.file;
  let cells = 0;
  let strange = false;
  for (let p = 0; p < count; p++) {
    checkToken(r.token);
    let at = r.end, head = b.u32(at);
    if (b.left(at, 8) < 8 || head < 8 || head > b.length) {
      r.issues.warn('AMP7042', `The file ends before pattern ${p}: it and the ones after it are empty.`, trackerPlace(undefined,
        undefined, undefined, at, undefined, undefined, undefined, p));
      while (d.patterns.length < count) {
        d.patterns.push(trackerPattern(64, channels, [...new Array(64 * channels).fill(emptyCell)]));
      }
      return true;
    }

    let rows = version === 0x0102 ? b.u8(at + 5) + 1 : b.u16(at + 5), size = version === 0x0102 ? b.u16(at + 6) : b.u16(at + 7);
    if (rows === 0) rows = 64;
    if (rows > ModelLimits.Rows) {
      r.issues.warn('AMP7046', `Pattern ${p} says it has ${rows} rows; ${ModelLimits.Rows} are read.`, trackerPlace(undefined,
        undefined, undefined, at, undefined, undefined, undefined, p));
      rows = ModelLimits.Rows;
    }

    cells += rows * channels;
    if (!r.within(count, 0, channels, 0, 0, cells, 0)) return false;
    let grid = new Array(rows * channels).fill(emptyCell);
    let nitro = b.is(38, 'NitroTracker') && b.u8(50) === 0;
    let q = at + head, end = q + size;
    for (let i = 0; i < grid.length && q < end; i++) {
      let mask = b.u8(q), note = 0, instrument = 0, volume = 0, command = 0, param = 0;
      if (mask >= 128) q++;
      else mask = 31;
      if ((mask & 1) !== 0) note = b.u8(q++);
      if ((mask & 2) !== 0) instrument = b.u8(q++);
      if ((mask & 4) !== 0) volume = b.u8(q++);
      if ((mask & 8) !== 0) command = b.u8(q++);
      if ((mask & 16) !== 0) param = b.u8(q++);

      // NitroTracker plays an instrument only with a note next to it
      if (nitro && (note < 1 || note > 96)) instrument = 0;
      grid[i] = xmReaderCell(note, instrument, volume, command, param);
      strange |= grid[i].effect === TrackerEffect.Raw || grid[i].volumeCommand === VolumeCommand.Raw;
    }

    if (end > b.length) {
      r.issues.warn('AMP7042', `Pattern ${p} is cut off: the rest of it is empty.`, trackerPlace(undefined, undefined, undefined, at,
        undefined, undefined, undefined, p));
    }
    r.reach(Math.min(end, b.length));
    d.patterns.push(trackerPattern(rows, channels, [...grid]));
  }

  if (strange) {
    r.issues.note('AMP7054', 'Some patterns have commands that XM does not define: they are kept and do nothing.', TrackerPlaceK.None);
  }
  return true;
}

// A cell from its bytes in the file.
export function xmReaderCell(note, instrument, volume, command, param) {
  let key = note >= 1 && note <= 96 ? note + 12 : note === 97 ? TrackerNote.Off : 0;
  if (instrument === 255) instrument = 0;
  let volumeCommand = VolumeCommand.None;
  let value = 0;
  if (volume >= 0x10 && volume <= 0x50) {
    volumeCommand = VolumeCommand.Volume;
    value = volume - 0x10;
  } else if (volume >= 0x60) {
    volumeCommand = xmReaderVolumeOf(volume >> 4);
    value = volume & 15;
    if (volumeCommand === VolumeCommand.Panning) value *= 4;
  } else if (volume > 0) {
    volumeCommand = VolumeCommand.Raw;
    value = volume;
  }

  let effect = effectLettersOfXm(command, param);
  if (effect === TrackerEffect.Raw) param |= command << 8;
  return trackerCell((key & 255), (instrument & 255), volumeCommand, (value & 65535), effect, (param & 65535));
}

// The command of the high half of a volume byte, 6 to 15.
export function xmReaderVolumeOf(high) { return (high === 6 ? VolumeCommand.SlideDown
  : high === 7 ? VolumeCommand.SlideUp : high === 8 ? VolumeCommand.FineDown
  : high === 9 ? VolumeCommand.FineUp : high === 10 ? VolumeCommand.VibratoSpeed
  : high === 11 ? VolumeCommand.VibratoDepth : high === 12 ? VolumeCommand.Panning
  : high === 13 ? VolumeCommand.PanLeft : high === 14 ? VolumeCommand.PanRight : VolumeCommand.TonePortamento); }

export function xmReaderInstruments(r, d, count, version, heads, traits) {
  let b = r.file;
  for (let i = 0; i < count; i++) {
    checkToken(r.token);
    let at = r.end, size = b.u32(at);
    if (b.left(at, 29) < 29) {
      r.issues.warn('AMP7041', `The file ends before instrument ${i + 1}.`, trackerPlace(undefined, undefined, undefined, at));
      while (d.instruments.length < count) d.instruments.push(TrackerInstrumentK.Empty);
      return true;
    }

    if (size < 29 || size > b.length) size = XmReader.InstrumentSize;
    let samples = b.u16(at + 27), first = d.samples.length;
    let made = xmReaderInstrument(b, at, Math.min(size, XmReader.InstrumentSize), samples, first);
    traits.add(b, at, size, samples);
    r.reach(at + size);
    if (samples > 0) {
      if (samples > 32 || !r.within(0, 0, 1, d.samples.length + samples, count, 0, 0)) {
        r.issues.warn('AMP7046', `Instrument ${i + 1} says it has ${samples} samples; at most 32 are read.`, trackerPlace(undefined,
          undefined, undefined, at));
        samples = Math.min(samples, 32);
      }

      let table = r.end;
      r.reach(table + samples * 40);
      for (let s = 0; s < samples; s++) {
        d.samples.push(xmReaderHeader(b, table + s * 40, xmReaderVibrato(b, at, size)));
        traits.addSample(b, table + s * 40);
        heads.push(new XmSampleHead(table + s * 40));
      }

      if (version === 0x0104) {
        for (let s = 0; s < samples; s++) {
          d.samples[first + s] = xmReaderData(r, d.samples[first + s], table + s * 40, first + s + 1);
        }
      }
    }

    d.instruments.push(made);
  }

  return true;
}

export function xmReaderVibrato(b, at, size) {
  if (size < 239) return autoVibrato();
  let wave = b.u8(at + 235);
  let shape = (wave === 1 ? VibratoWave.Square : wave === 2 ? VibratoWave.RampUp
    : wave === 3 ? VibratoWave.RampDown : wave === 4 ? VibratoWave.Random : VibratoWave.Sine);
  return autoVibrato((b.u8(at + 238) & 255), (b.u8(at + 237) & 255), (b.u8(at + 236) & 255), shape);
}

export function xmReaderInstrument(b, at, size, samples, first) {
  let map = new Array(TrackerInstrumentK.Keys).fill(null);
  for (let k = 0; k < map.length; k++) {
    let sample = k >= 12 && k < 108 && 33 + k - 12 < size ? b.u8(at + 33 + k - 12) : 0;

    // a key without a sample of its own plays the first one
    map[k] = noteMapEntry(((k + 1) & 255), ((k < 12 || k >= 108
      || samples === 0 ? 0 : first + 1 + (sample < samples ? sample : 0)) & 65535));
  }

  let made = trackerInstrument({ name: textCodecField(b, at + 4, 22, CodePage.Windows), map: [...map],
    xmTypeByte: (b.u8(at + 26) & 255) });
  if (samples === 0 || size < 241) return made;
  let midi = b.u8(at + 241) === 1 && size >= 247;
  return ({ ...made, volumeEnvelope: xmReaderEnvelope(b, at + 129, b.u8(at + 225), at + 227, b.u8(at + 233), 0),
    panEnvelope: xmReaderEnvelope(b, at + 177, b.u8(at + 226), at + 230, b.u8(at + 234), 32), fadeout: b.u16(at + 239),
    midiChannel: ((midi ? Math.min(b.u8(at + 242), 15) + 1 : 0) & 255), midiProgram: ((midi ? Math.min(b.u16(at + 243),
    127) + 1 : 0) & 255), pitchWheelDepth: midi ? b.s8(at + 245) : 2 });
}

export function xmReaderEnvelope(b, points, count, marks, type, middle) {
  count = Math.min(count, 12);
  let sustain = b.u8(marks), start = b.u8(marks + 1), end = b.u8(marks + 2), last = 0;
  let list = [];
  for (let i = 0; i < count; i++) {
    let tick = b.u16(points + i * 4);
    if (i > 0 && tick < last && tick < 256) {
      tick |= last & 0xFF00;
      if (tick < last) tick += 0x100;
    }

    last = tick;
    list.push(envelopePoint(tick, Math.min(b.u16(points + i * 4 + 2), 64) - middle));
  }

  return trackerEnvelope({ points: [...list], on: (type & 1) !== 0 && count > 0,
    sustain: (type & 2) !== 0 && sustain < count ? envelopeRange(sustain, sustain) : null,
    loop: (type & 4) !== 0 && end < count && end >= start ? envelopeRange(start, end) : null });
}

export function xmReaderHeader(b, at, vibrato) {
  let finetune = b.s8(at + 13), relative = b.s8(at + 16), type = b.u8(at + 14);
  return trackerSample({ name: textCodecField(b, at + 18, 22, CodePage.Windows), volume: Math.min(b.u8(at + 12), 64),
    finetune: (finetune << 24 >> 24), relativeNote: (relative << 24 >> 24), c5Rate: xmReaderRateOf(relative, finetune),
    pan: b.u8(at + 15), vibrato, encoding: (type & 16) !== 0 ? SampleEncoding.Pcm16 : SampleEncoding.Pcm8 });
}

// The rate at which a sample of an XM plays its middle C.
export function xmReaderRateOf(relative, finetune) { return (Math.floor(8363 * exp2((relative * 128 + finetune) / 1536.0) + 0.5) | 0); }

export function xmReaderData(r, sample, head, number) {
  let b = r.file;
  let size = b.u32(head), start = b.u32(head + 4), length = b.u32(head + 8), at = r.end;
  let type = b.u8(head + 14), channels = (type & 32) !== 0 ? 2 : 1;
  let wide = (type & 16) !== 0;
  let frames = Math.trunc(Math.trunc(size / channels) / (wide ? 2 : 1));
  let source = sampleSource(SampleStorage.Delta);
  if (size === 0) return ({ ...sample, channels, source });
  let adpcm = b.u8(head + 17) === 0xAD && (type & 48) === 0, packed = !adpcm && size > 8 && b.is(at + 4, 'OggS');

  // one sample too many for the limit is silent, and the rest of the song plays; what the file does not hold is not counted
  let there = Math.max(0, b.length - at), claim = packed ? Math.trunc(b.u32(at) / (wide ? 2 : 1)) * 2
    : adpcm ? Math.min(size, there * 2) * 2 : Math.min(size, there) * (wide ? 1 : 2);
  if (r.sampleBytes + claim > r.limits.maxSampleBytes) {
    r.reach(adpcm ? at + 16 + Math.trunc((size + 1) / 2) : Math.min(at + size, b.length));
    let much = `Sample ${number} has more sound than AMPLE reads: at most ${r.limits.maxSampleBytes} bytes for all samples together. It is silent.`;
    r.issues.warn('AMP7052', much, trackerPlace(undefined, undefined, undefined, at, undefined, undefined, undefined, undefined,
      undefined, undefined, `sample ${number}`));
    let kept = packed ? SampleStorage.Vorbis : adpcm ? SampleStorage.Adpcm4 : SampleStorage.Delta;
    return ({ ...sample, channels, source: sampleSource(kept), missing: true });
  }

  let data = null;
  if (adpcm) {
    source = sampleSource(SampleStorage.Adpcm4);
    data = sampleCodingReadAdpcm(b, at, frames, channels);
  } else if (packed) {
    source = sampleSource(SampleStorage.Vorbis);
    let ogg = r.vorbis(b.take(at + 4, size - 4), Math.trunc(Math.trunc(b.u32(at) / (wide ? 2 : 1)) / channels));
    r.reach(at + size);
    if (ogg === null) {
      let why = `Sample ${number} is packed as Ogg Vorbis, and there is no decoder for that here: it is silent.`;
      r.issues.warn('AMP7052', why, trackerPlace(undefined, undefined, undefined, at, undefined, undefined, undefined, undefined,
        undefined, undefined, `sample ${number}`));
      return ({ ...sample, channels, source, missing: true });
    }

    channels = ogg.channels;
    wide = true;
    data = new DecodedSample(ogg.data, Math.trunc(ogg.data.length / channels), size, false);
  } else {
    data = sampleCodingRead(b, at, frames, channels, wide, source);
  }

  r.reach(source.storage === SampleStorage.Adpcm4 ? at + data.used : Math.min(at + size, b.length));
  if (data.cut) r.cutSample(number, at);
  r.sampleBytes += data.frames * channels * 2;
  let unit = xmReaderSampleUnit(type);
  return ({ ...sample, encoding: wide ? SampleEncoding.Pcm16 : SampleEncoding.Pcm8, channels, frames: data.frames, data: data.data,
    source, loop: (type & 3) !== 0 && Math.trunc(length / unit) > 0 ? r.loop(number, Math.trunc(start / unit),
    Math.trunc((start + length) / unit), data.frames, (type & 2) !== 0 ? LoopKind.PingPong : LoopKind.Forward) : null,
    sha256: hashingOfSamples(data.data) });
}

// The bytes of a frame, that the loop points of a file count in.
export function xmReaderSampleUnit(type) { return ((type & 16) !== 0 ? 2 : 1) * ((type & 32) !== 0 ? 2 : 1); }
