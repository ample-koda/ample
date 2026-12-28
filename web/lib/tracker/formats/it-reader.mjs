// The twin of src/Ample.Tracker/Formats/ItReader.cs: the same names, the same order of work, the same bits.
// After OpenMPT soundlib/Load_it.cpp and ITTools.cpp (BSD-3-Clause, see LICENSES/OpenMPT.txt).
import { checkToken, same } from '../base.mjs';
import { effectLettersHas, effectLettersOfIt } from './effect-letters.mjs';
import { itCompressionUnpack } from './it-compression.mjs';
import { ModuleDraft } from './module-draft.mjs';
import { mptmContainerRead } from './mptm-container.mjs';
import { oldOpenMptIsOwnIt, oldOpenMptOfIt, oldOpenMptUpgrade } from './old-open-mpt.mjs';
import { OpenMptChunks, openMptChunksMacros, openMptChunksNamePatterns, openMptChunksRead } from './open-mpt-chunks.mjs';
import { openMptExtensionsChecked, openMptExtensionsRead, openMptExtensionsStrip } from './open-mpt-extensions.mjs';
import { sampleCodingRead, sampleCodingReadAdpcm } from './sample-coding.mjs';
import { SampleFit } from './sample-fit.mjs';
import { CodePage, textCodecField, textCodecMessage, textCodecStop, textCodecUtf8 } from './text-codec.mjs';
import { writerMarkItProfile } from './writer-mark.mjs';
import { numFixed, numText } from '../foundations/num.mjs';
import { TrackerEffect, TrackerNote, VolumeCommand, emptyCell, trackerCell } from '../model/cell.mjs';
import { TrackerFormat, TrackerPlaceK, trackerPlace } from '../model/enums.mjs';
import { hashingOfSamples } from '../model/hashing.mjs';
import { DuplicateCheck, TrackerInstrumentK, envelopePoint, envelopeRange, noteMapEntry, trackerEnvelope, trackerInstrument } from '../model/instrument.mjs';
import { ModelLimits } from '../model/limits.mjs';
import { TrackerSequenceK, trackerPattern } from '../model/pattern.mjs';
import { ExtraPlace, trackerExtra } from '../model/plugin.mjs';
import { MixLaw, PitchLaw } from '../model/profile.mjs';
import { profilesFromBits, profilesOf, profilesWith } from '../model/profiles.mjs';
import { Quirk } from '../model/quirk.mjs';
import { LoopKind, SampleEncoding, SampleStorage, TrackerSampleK, VibratoWave, autoVibrato, sampleSource, trackerSample } from '../model/sample.mjs';

// Reads IT and MPTM files.
export const ItReader = {
  // What Schism Tracker did not do yet, by the days between the end of October 2009 and the version.
  SchismSince: Int32Array.of(1916, Quirk.PeriodsAreHertz, 2386, Quirk.ItRetrigShort, 4201, Quirk.ItDoNotOverrideChannelPan, 4201,
    Quirk.ItPanningReset, 4384, Quirk.ItPitchPan, 4564, Quirk.ItEmptyMap, 4564, Quirk.ItPortamentoSwapResetsPos, 4877,
    Quirk.ItInitialNoteMemory, 5099, Quirk.ItDct, 5101, Quirk.ItSampleAndHoldPanbrello, 5101, Quirk.ItPortaNoNote, 5104,
    Quirk.ItFirstTickHandling, 5104, Quirk.ItMultisampleNumber, 5243, Quirk.ItPanbrelloHold, 5307, Quirk.ItNoSustainOnPorta, 5307,
    Quirk.ItEmptyMapIgnoresCell, 5322, Quirk.ItOffsetWithInstrNumber, 5461, Quirk.ItDoublePortamentoSlides, 5548, Quirk.ItCarryAfterOff,
    6099, Quirk.ItCarryCompatGxx),
};

// The module, or null with the reason in the issues.
export function itReaderRead(r) {
  let b = r.file;
  let mptm = r.sniff.format === TrackerFormat.Mptm;
  let orders = b.u16(0x20), instruments = b.u16(0x22), samples = b.u16(0x24), patterns = b.u16(0x26), made = b.u16(0x28),
    needs = b.u16(0x2A), flags = b.u16(0x2C);
  let special = b.u16(0x2E);
  let version = r.sniff.dialect === 'AMPLE' ? 0 : oldOpenMptOfIt(b);

  // Impulse Tracker leaves the length of a sample that was taken out; others forget the bit that says there is one
  let strict = !oldOpenMptIsOwnIt(b, version) && made >= 0x0100 && made <= 0x0217 && (made < 0x0207 || !b.all(0x3C, 4, 0));
  let tables = 0xC0 + orders, end = tables + (instruments + samples + patterns) * 4;
  if (b.length < end) {
    return r.refuse('AMP7041', 'The head of this file is cut off: it names more parts than there are bytes.');
  }
  let sampleBytes = 0, sampleTable = tables + instruments * 4, patternTable = sampleTable + samples * 4;
  for (let i = 0; i < samples; i++) {
    let at = b.u32(sampleTable + i * 4);
    let form = b.u8(at + 0x12), unit = ((form & 2) !== 0 ? 2 : 1) * ((form & 4) !== 0 ? 2 : 1);
    if ((form & 1) === 0 && strict) continue;
    let claim = b.u32(at + 0x30) * unit, there = b.left(b.u32(at + 0x48), Number.MAX_SAFE_INTEGER) * ((form & 8) !== 0 ? 8 * unit : 1);
    sampleBytes += Math.min(claim, there) * 2;
  }

  if (!r.within(patterns, orders, 1, samples, instruments, 0, sampleBytes)) return null;
  let page = mptm || version !== 0 || writerMarkItProfile(b) === 'it-openmpt' ? CodePage.Windows : CodePage.Dos;

  // before 1.17.03.02 the rows of a beat were written but never set
  let beats = (special & 4) !== 0 && (version === 0 || version >= 0x01170302 || made === 0x0217);
  let profile = ({ ...profilesOf(r.sniff.profile), pitch: (flags & 8) !== 0 ? PitchLaw.ItLinear : PitchLaw.ItPeriods,
    stereo: (flags & 1) !== 0, instrumentMode: (flags & 4) !== 0, oldEffects: (flags & 16) !== 0, compatibleGxx: (flags & 32) !== 0,
    extendedFilterRange: (flags & 0x1000) !== 0, globalVolume: Math.min(b.u8(0x30), 128) * 2, samplePreAmp: Math.min(b.u8(0x31), 128),
    panSeparation: Math.min(b.u8(0x34), 128), pitchWheelDepth: b.u8(0x35), rowsPerBeat: beats ? b.u8(0x1E) : 4,
    rowsPerMeasure: beats ? b.u8(0x1F) : 16 });
  let speed = b.u8(0x32), tempo = b.u8(0x33);
  if (b.is(0x3C, 'CHBI')) {
    profile = ({ ...profilesWith(profile, Quirk.ItRetrigShort, false), samplePreAmp: Math.trunc(profile.samplePreAmp / 2) });
  }
  if (r.sniff.dialect === 'Schism Tracker') profile = itReaderSchism(profile, made === 0x1FFF ? b.s32(0x3C) : made - 0x1050);
  let d = Object.assign(new ModuleDraft(profile), { title: r.sniff.title, madeWith: r.madeWith, version, speed: speed === 0 ? 6 : speed,
    tempo: Math.max(tempo, 31) * 10000 });
  for (let i = 0; i < orders; i++) {
    let order = b.u8(0xC0 + i);
    d.orders.push(order === 254 ? TrackerSequenceK.Skip : order === 255 ? TrackerSequenceK.End : (order & 65535));
  }

  while (d.orders.length > 0 && d.orders[d.orders.length - 1] === TrackerSequenceK.End) d.orders.splice(d.orders.length - 1, 1);
  if (!r.fitOrders(d.orders, d.extras, 0xC0, 1)) return null;
  // what stands there for the version of the program is no data of the song
  let number = made >> 12 === 1 || made >> 12 === 5 || b.is(0x3C, 'CHBI');
  if (!b.all(0x3C, 4, 0) && !number && writerMarkItProfile(b).length === 0) d.extras.push(trackerExtra('IT reserved',
    ExtraPlace.Reserved, 0, b.take(0x3C, 4)));
  r.reach(end);
  itReaderHead(r, d, flags, special, tables, instruments + samples + patterns);
  let chunks = r.end;
  openMptChunksRead(r, d, page);
  if (b.is(r.end, 'MODU')) d.version = 0;
  else if (made === 0x0217 && version !== 0 && (r.end > chunks
    || (orders > 0 && b.u8(tables - 1) === 255) || itReaderHasUnusedPan(b))) d.version = 0x01160000;
  if ((special & 1) !== 0 && b.u16(0x36) > 0) {
    d.message = textCodecMessage(b.take(b.u32(0x38), b.u16(0x36)), page);
    r.reach(b.u32(0x38) + b.u16(0x36));
  }

  for (let i = 0; i < instruments; i++) {
    d.instruments.push(needs >= 0x200 ? itReaderInstrument(r, d, i, b.u32(tables + i * 4), page) : itReaderOldInstrument(b, r,
      b.u32(tables + i * 4), page));
  }
  if (!itReaderPatterns(r, d, patterns, patternTable, mptm, mptm
    || version !== 0 || writerMarkItProfile(b) === 'it-openmpt' ? 127 : 63)) return null;
  if (made < 0x0200 || (made >= 0x1000 && made <= 0x1050)) itReaderOldCommands(d, made < 0x0200);
  for (let i = 0; i < samples; i++) {
    checkToken(r.token);
    d.samples.push(itReaderSample(r, i + 1, b.u32(sampleTable + i * 4), strict, made >= 0x0214, page));
    if (r.packedBytes > r.packedLimit) {
      return r.refuse('AMP7047', `The packed samples read the same data again and again: more than ${r.packedLimit} bytes.`);
    }
  }

  // The settings of channels that no pattern uses are all alike in most files: only the ones before them count as channels.
  let strips = 64;
  while (strips > 1 && b.u8(0x40 + strips - 1) === b.u8(0x40 + 63) && b.u8(0x80 + strips - 1) === b.u8(0x80 + 63)) strips--;
  if (strips > 1) d.needChannels(strips);
  d.needChannels(1);
  for (let i = 0; i < 64 && i < d.channels.length; i++) d.channels[i] = openMptExtensionsStrip(d.channels[i], b.u8(0x40 + i),
    b.u8(0x80 + i));
  let before = d.channels.length;
  openMptChunksNamePatterns(d, page);
  if (oldOpenMptIsOwnIt(b, d.version)) d.profile = ({ ...d.profile, mix: MixLaw.Original, quirks: profilesFromBits([]) });
  openMptExtensionsRead(r, d);
  for (let i = 0; i < d.instruments.length; i++) d.instruments[i] = openMptExtensionsChecked(d.instruments[i]);
  for (let i = before; i < 64 && i < d.channels.length; i++) d.channels[i] = openMptExtensionsStrip(d.channels[i], b.u8(0x40 + i),
    b.u8(0x80 + i));
  if (!d.fits(r)) return null;   // the extensions can ask for more channels than the patterns have, and every pattern gets them
  if (mptm) mptmContainerRead(r, d);
  if (r.issues.errors > 0) return null;
  oldOpenMptUpgrade(r, d);
  r.checkOrders(d.orders, d.patterns.length, 'it plays as 64 empty rows');
  if (!r.sniff.certain) {
    r.issues.note('AMP7049', `It is not certain which program wrote this file; it is played as ${r.dialect}.`, TrackerPlaceK.None);
  }
  // before version 2.14 Impulse Tracker had no filters, and neither had the first versions of ModPlug
  if ((made < 0x0214 && needs < 0x0214) || (d.version !== 0 && d.version <= 0x010000A6)) d.macros = ModuleDraft.quiet(d.macros,
    d.patterns);
  return d.buildWithin(r);
}

export function itReaderHasUnusedPan(b) {
  for (let i = 0; i < 64; i++) {
    if (b.u8(0x40 + i) === 255) return true;
  }

  return false;
}

// Impulse Tracker 1 had no high offset; the first versions of Schism Tracker took a global volume that is too big as the biggest one.
export function itReaderOldCommands(d, offset) {
  for (let n = 0; n < d.patterns.length; n++) {
    let cells = [...d.patterns[n].cells];
    let changed = false;
    for (let i = 0; i < cells.length; i++) {
      let c = cells[i];
      if (offset && c.effect === TrackerEffect.S3mExtended && c.param >> 4 === 10) cells[i] = ({ ...c, effect: TrackerEffect.None,
        param: 0 });
      else if (!offset && c.effect === TrackerEffect.GlobalVolume && c.param > 128) cells[i] = ({ ...c, param: 128 });
      changed |= !same(cells[i], c);
    }

    if (changed) d.patterns[n] = ({ ...d.patterns[n], cells: [...cells] });
  }
}

export function itReaderSchism(p, day) {
  for (let i = 0; i < ItReader.SchismSince.length; i += 2) {
    if (day < ItReader.SchismSince[i]) p = profilesWith(p, ItReader.SchismSince[i + 1], false);
  }

  if (day < 4201 && p.pitch === PitchLaw.ItPeriods) p = profilesWith(p, Quirk.PeriodsAreHertz, false);
  return day < 4384 ? profilesWith(p, Quirk.ImprecisePingPongLoops, true) : p;
}

// The history of the file and the macros stand right behind the tables.
export function itReaderHead(r, d, flags, special, tables, parts) {
  let b = r.file;
  let first = b.length;
  for (let i = 0; i < parts; i++) {
    let at = b.u32(tables + i * 4);
    if (at > 0) first = Math.min(first, at);
  }

  if ((special & 1) !== 0 && b.u16(0x36) > 0) first = Math.min(first, b.u32(0x38));
  if ((special & 2) !== 0) {
    let at = r.end;
    let count = b.u16(at);
    if (at + 2 + count * 8 <= first) {
      for (let i = 0; i < count; i++) {
        d.editHistory.push(itReaderSession(b.u16(at + 2 + i * 8), b.u16(at + 4 + i * 8), b.u32(at + 6 + i * 8)));
      }
      r.reach(at + 2 + count * 8);
    }
  }

  if (((flags & 0x80) !== 0 || (special & 8) !== 0) && r.end + OpenMptChunks.MacroBytes <= first) {
    d.macros = openMptChunksMacros(b, r.end, OpenMptChunks.MacroBytes);
    r.reach(r.end + OpenMptChunks.MacroBytes);
  }
}

// A session of the history as a line: when it began, and how long it was in seconds.
export function itReaderSession(date, time, run) {
  let day = `${numText(1980 + (date >> 9))}-${itReaderTwo((date >> 5) & 15)}-${itReaderTwo(date & 31)}`;
  return `${day} ${itReaderTwo(time >> 11)}:${itReaderTwo((time >> 5) & 63)}:${itReaderTwo((time & 31) * 2)} ${numFixed(run / 18.2, 2)}`;
}

export function itReaderTwo(n) { return numText(n).padStart(2, '0'); }

export function itReaderInstrument(r, d, index, at, page) {
  let b = r.file;
  if (at === 0) return TrackerInstrumentK.Empty;
  if (b.left(at, 554) < 554) {
    r.issues.warn('AMP7041', `Instrument ${index + 1} is cut off.`, trackerPlace(undefined, undefined, undefined, at));
    return TrackerInstrumentK.Empty;
  }

  let more = b.is(at + 550, 'XTPM') || b.is(at + 550, 'MPTX');
  r.reach(at + (more ? 674 : 554));
  let map = new Array(TrackerInstrumentK.Keys).fill(null);
  for (let k = 0; k < map.length; k++) {
    let note = b.u8(at + 0x40 + k * 2), sample = b.u8(at + 0x41 + k * 2) | (more ? b.u8(at + 554 + k) << 8 : 0);
    map[k] = noteMapEntry(((note < 120 ? note + 1 : k + 1) & 255), (sample & 65535));
  }

  let pan = b.u8(at + 0x19), cutoff = b.u8(at + 0x3A), resonance = b.u8(at + 0x3B), midi = b.u8(at + 0x3C), program = b.u8(at + 0x3D),
    version = b.u16(at + 0x1C);
  let low = b.u8(at + 0x3E), high = b.u8(at + 0x3F);
  let stored = program !== 255 && (version === 0x0202 || version === 0x0211 || version === 0x0220 || version === 0x0214);
  let bank = stored ? low | (high << 8) : (low < 128 ? low + 1 : 0) + (high < 128 ? high << 7 : 0);
  if (stored && bank > 128) bank = 0;
  if (stored && program > 128) program = 0;
  return trackerInstrument({ name: textCodecField(b, at + 0x20, 26, page), fileName: textCodecStop(b, at + 4, 12, page), map: [...map],
    nna: (b.u8(at + 0x11) & 3), dct: Math.min(b.u8(at + 0x12), 4), dca: Math.min(b.u8(at + 0x13), 2), fadeout: b.u16(at + 0x14) * 32,
    pitchPanSeparation: Math.min(32, Math.max(-32, b.s8(at + 0x16))), pitchPanCenter: Math.min(b.u8(at + 0x17), 119) + 1,
    globalVolume: Math.min(b.u8(at + 0x18), 128), pan: pan >= 128 ? null : (pan > 64 ? 32 : pan) * 4,
    randomVolume: Math.min(b.u8(at + 0x1A), 100), randomPan: Math.min(b.u8(at + 0x1B), 64),
    cutoff: cutoff >= 128 ? ((cutoff - 128) & 255) : null, resonance: resonance >= 128 ? ((resonance - 128) & 255) : null,
    midiChannel: ((midi >= 128 ? 0 : Math.min(midi, 17)) & 255), plugin: midi >= 128 ? midi - 128 : 0,
    midiProgram: ((stored ? program : program < 128 ? program + 1 : 0) & 255), midiBank: (bank & 65535),
    volumeEnvelope: itReaderEnvelope(b, at + 0x130, 0), panEnvelope: itReaderEnvelope(b, at + 0x182, 32),
    pitchEnvelope: itReaderEnvelope(b, at + 0x1D4, 32), pitchWheelDepth: d.profile.pitchWheelDepth });
}

export function itReaderEnvelope(b, at, middle) {
  let flags = b.u8(at), count = Math.min(b.u8(at + 1), 25), last = 0;
  let points = [];
  for (let i = 0; i < count; i++) {
    let value = middle === 0 ? Math.min(64, Math.max(0, b.u8(at + 6 + i * 3))) : Math.min(32, Math.max(-32, b.s8(at + 6 + i * 3))),
      tick = b.u16(at + 7 + i * 3);
    if (i > 0 && tick < last && tick < 256) {
      tick |= last & 0xFF00;
      if (tick < last) tick += 0x100;
    }

    last = tick;
    points.push(envelopePoint(tick, value));
  }

  return trackerEnvelope({ points: [...points], on: (flags & 1) !== 0, loop: (flags & 2) !== 0 ? itReaderRange(b.u8(at + 2),
    b.u8(at + 3), count) : null, sustain: (flags & 4) !== 0 ? itReaderRange(b.u8(at + 4), b.u8(at + 5), count) : null,
    carry: (flags & 8) !== 0, isFilter: (flags & 0x80) !== 0 });
}

export function itReaderRange(start, end, count) { return start > end || count === 0 ? null : envelopeRange(start, end); }

// In the oldest files a range past the last point is no range.
export function itReaderOldRange(start, end, count) { return Math.max(start, end) >= count ? null : itReaderRange(start, end, count); }

// The instruments of files before 2.00: another layout, volume envelope only.
export function itReaderOldInstrument(b, r, at, page) {
  if (at === 0 || b.left(at, 554) < 554) return TrackerInstrumentK.Empty;
  r.reach(at + 554);
  let map = new Array(TrackerInstrumentK.Keys).fill(null);
  for (let k = 0; k < map.length; k++) {
    let note = b.u8(at + 0x40 + k * 2);
    map[k] = noteMapEntry(((note < 120 ? note + 1 : k + 1) & 255), (b.u8(at + 0x41 + k * 2) & 65535));
  }

  let points = [];
  for (let i = 0; i < 25; i++) {
    let tick = b.u8(at + 0x1F8 + i * 2);
    if (tick === 255) break;
    points.push(envelopePoint(tick, Math.min(b.u8(at + 0x1F9 + i * 2), 64)));
  }

  let flags = b.u8(at + 0x11);
  return trackerInstrument({ name: textCodecField(b, at + 0x20, 26, page), fileName: textCodecStop(b, at + 4, 12, page), map: [...map],
    fadeout: b.u16(at + 0x18) * 64, nna: (b.u8(at + 0x1A) & 3), dct: b.u8(at + 0x1B) !== 0 ? DuplicateCheck.Note : DuplicateCheck.None,
    volumeEnvelope: trackerEnvelope({ points: [...points], on: (flags & 1) !== 0,
    loop: (flags & 2) !== 0 ? itReaderOldRange(b.u8(at + 0x12), b.u8(at + 0x13), points.length) : null,
    sustain: (flags & 4) !== 0 ? itReaderOldRange(b.u8(at + 0x14), b.u8(at + 0x15), points.length) : null }) });
}

export function itReaderPatterns(r, d, count, table, mptm, mask) {
  let b = r.file;
  let channels = 1;
  let rows = 0;
  for (let p = 0; p < count; p++) {
    let at = b.u32(table + p * 4);
    if (at === 0) continue;
    channels = Math.max(channels, itReaderScan(b, at, mask));
    rows += itReaderRows(b, at);
  }

  channels = Math.min(channels, ModelLimits.Channels);
  if (!r.within(count, 0, channels, 0, 0, rows * channels, 0)) return false;
  let strange = false;
  for (let p = 0; p < count; p++) {
    checkToken(r.token);
    let at = b.u32(table + p * 4);
    if (at === 0 || b.left(at, 8) < 8) {
      if (at !== 0) {
        r.issues.warn('AMP7042', `Pattern ${p} lies outside the file: it is empty.`, trackerPlace(undefined, undefined, undefined, at,
          undefined, undefined, undefined, p));
      }
      d.patterns.push(trackerPattern(64, channels, [...new Array(64 * channels).fill(emptyCell)], { exists: false }));
      continue;
    }

    let cells = new Array(itReaderRows(b, at) * channels).fill(emptyCell);
    strange |= itReaderGrid(r, p, at, cells, channels, mptm, mask);
    d.patterns.push(trackerPattern(Math.trunc(cells.length / channels), channels, [...cells]));
  }

  if (strange) {
    r.issues.note('AMP7054', 'Some patterns have commands that this format does not define: they are kept and do nothing.',
      TrackerPlaceK.None);
  }
  return true;
}

export function itReaderRows(b, at) { return Math.min(ModelLimits.Rows, Math.max(1, b.u16(at + 2))); }

// The number of channels that a pattern names.
export function itReaderScan(b, at, mask) {
  let p = at + 8, end = Math.min(p + b.u16(at), b.length);
  let row = 0, rows = itReaderRows(b, at), most = 1;
  let masks = new Int32Array(128);
  while (row < rows && p < end) {
    let what = b.u8(p++);
    if (what === 0) {
      row++;
      continue;
    }

    let c = (what - 1) & mask;
    if (what >= 128) masks[c] = b.u8(p++);
    most = Math.max(most, c + 1);
    let m = masks[c];
    p += (m & 1) + ((m >> 1) & 1) + ((m >> 2) & 1) + ((m >> 3) & 1) * 2;
  }

  return most;
}

export function itReaderGrid(r, number, at, cells, channels, mptm, mask) {
  let b = r.file;
  let p = at + 8, end = p + b.u16(at);
  let row = 0, rows = Math.trunc(cells.length / channels);
  let masks = new Int32Array(128), notes = new Int32Array(128), instruments = new Int32Array(128), volumes = new Int32Array(128),
    commands = new Int32Array(128), params_ = new Int32Array(128);
  let strange = false;
  while (row < rows && p < end && p < b.length) {
    let what = b.u8(p++);
    if (what === 0) {
      row++;
      continue;
    }

    let c = (what - 1) & mask;
    if (what >= 128) masks[c] = b.u8(p++);
    let m = masks[c];
    if ((m & 1) !== 0) notes[c] = b.u8(p++);
    if ((m & 2) !== 0) instruments[c] = b.u8(p++);
    if ((m & 4) !== 0) volumes[c] = b.u8(p++);
    if ((m & 8) !== 0) {
      commands[c] = b.u8(p++);
      params_[c] = b.u8(p++);
    }

    if (c >= channels) continue;
    let note = (m & 0x11) !== 0 ? notes[c] : -1, instrument = (m & 0x22) !== 0 ? instruments[c] : 0,
      volume = (m & 0x44) !== 0 ? volumes[c] : 255;
    let command = (m & 0x88) !== 0 ? commands[c] : 0, param = (m & 0x88) !== 0 ? params_[c] : 0;
    let cell = itReaderCell(note, instrument, volume, command, param, mptm);
    strange |= cell.effect === TrackerEffect.Raw || cell.volumeCommand === VolumeCommand.Raw;
    cells[row * channels + c] = cell;
  }

  r.reach(Math.min(end, b.length));
  if (row < rows) {
    r.issues.warn('AMP7042', `Pattern ${number} is cut off in row ${row}: the rest of it is empty.`, trackerPlace(undefined, undefined,
      undefined, at, undefined, undefined, undefined, number, row));
  }
  return strange;
}

// A cell from its bytes in the file: a note of -1 is none.
export function itReaderCell(note, instrument, volume, command, param, mptm) {
  let kind = itReaderVolumeOf(volume, mptm);
  let effect = effectLettersOfIt(command);
  if (!effectLettersHas(mptm ? TrackerFormat.Mptm : TrackerFormat.It, effect)) effect = TrackerEffect.Raw;
  let amount = kind === VolumeCommand.None ? 0 : volume - itReaderBaseOf(kind),
    all = effect === TrackerEffect.Raw ? param | (command << 8) : param;
  return trackerCell(((note < 0 ? 0 : itReaderNoteOf(note, mptm)) & 255), (instrument & 255), kind, (amount & 65535), effect,
    (all & 65535));
}

export function itReaderNoteOf(note, mptm) {
  if (note < 120) return note + 1;
  if (note === 255) return TrackerNote.Off;
  if (note === 254) return TrackerNote.Cut;
  return note === 253 && !mptm ? TrackerNote.None : TrackerNote.Fade;
}

// What a byte of the volume column says; 255 is empty.
export function itReaderVolumeOf(v, mptm) {
  if (v === 255) return VolumeCommand.None;
  if (v <= 64) return VolumeCommand.Volume;
  if (v <= 74) return VolumeCommand.FineUp;
  if (v <= 84) return VolumeCommand.FineDown;
  if (v <= 94) return VolumeCommand.SlideUp;
  if (v <= 104) return VolumeCommand.SlideDown;
  if (v <= 114) return VolumeCommand.PortamentoDown;
  if (v <= 124) return VolumeCommand.PortamentoUp;
  if (v >= 128 && v <= 192) return VolumeCommand.Panning;
  if (v >= 193 && v <= 202) return VolumeCommand.TonePortamento;
  if (v >= 203 && v <= 212) return VolumeCommand.VibratoDepth;
  return v >= 223 && v <= 232 && mptm ? VolumeCommand.Cue : VolumeCommand.Raw;
}

// The first byte of a command of the volume column; -1 when IT does not have it.
export function itReaderBaseOf(command) { return (command === VolumeCommand.Volume
  || command === VolumeCommand.Raw ? 0 : command === VolumeCommand.FineUp
  ? 65 : command === VolumeCommand.FineDown ? 75 : command === VolumeCommand.SlideUp
  ? 85 : command === VolumeCommand.SlideDown ? 95 : command === VolumeCommand.PortamentoDown
  ? 105 : command === VolumeCommand.PortamentoUp ? 115 : command === VolumeCommand.Panning
  ? 128 : command === VolumeCommand.TonePortamento ? 193 : command === VolumeCommand.VibratoDepth
  ? 203 : command === VolumeCommand.Cue ? 223 : -1); }

export function itReaderSample(r, number, at, strict, stereo, page) {
  let b = r.file;
  if (at === 0) return TrackerSampleK.Empty;
  r.reach(Math.min(at + 80, b.length));
  let form = b.u8(at + 0x12), convert = b.u8(at + 0x2E), pan = b.u8(at + 0x2F), channels = (form & 4) !== 0 && stereo ? 2 : 1,
    wave = b.u8(at + 0x4F) & 7;
  let wide = (form & 2) !== 0;
  let frames = b.u32(at + 0x30), from = b.u32(at + 0x48);
  let shape = wave === 1 ? VibratoWave.RampDown : wave === 2 ? VibratoWave.Square : wave === 3 ? VibratoWave.Random : VibratoWave.Sine;
  let rate = b.u32(at + 0x3C);
  let s = trackerSample({ name: textCodecField(b, at + 0x14, 26, page), fileName: textCodecStop(b, at + 4, 12, page),
    encoding: wide ? SampleEncoding.Pcm16 : SampleEncoding.Pcm8, globalVolume: Math.min(b.u8(at + 0x11), 64),
    volume: Math.min(b.u8(at + 0x13), 64), pan: pan >= 128 ? Math.min(pan - 128, 64) * 4 : null,
    c5Rate: rate === 0 ? 8363 : Math.min(ModelLimits.Rate, Math.max(SampleFit.lowestRate(TrackerFormat.It), rate)),
    vibrato: autoVibrato((b.u8(at + 0x4C) & 255), ((b.u8(at + 0x4D) & 127) & 255), (b.u8(at + 0x4E) & 255), shape) });
  if (convert === 0x40) {
    r.reach(Math.min(from + 12, b.length));
    return ({ ...s, encoding: SampleEncoding.Opl, opl: r.opl(number, from) });
  }

  if (convert === 0x80) {
    let p = from, length = 0;
    for (let i = 0; i < 5; i++) {
      let v = b.u8(p++);
      length = length * 128 + (v & 127);
      if (v < 128) break;
    }

    let path = textCodecUtf8(b.take(p, Math.min(length, 4096)));
    r.reach(Math.min(p + length, b.length));
    r.issues.note('AMP7050', `Sample ${number} is another file: ${path}. It is not opened.`, trackerPlace(undefined, undefined,
      undefined, from, undefined, undefined, undefined, undefined, undefined, undefined, `sample ${number}`));
    return ({ ...s, externalPath: path, missing: true });
  }

  if (((form & 1) === 0 && strict) || frames === 0) return s;
  let packed = (form & 8) !== 0, adpcm = convert === 0xFF && !wide;
  let storage = packed ? (convert & 4) !== 0 ? SampleStorage.It215
    : SampleStorage.It214 : adpcm ? SampleStorage.Adpcm4 : (convert & 4) !== 0 ? SampleStorage.Delta : SampleStorage.Raw;
  let source = sampleSource(storage, !packed && !adpcm && (convert & 1) === 0, !packed && !adpcm && (convert & 2) !== 0);
  let data = packed ? itCompressionUnpack(r, from, frames, channels, wide,
    storage === SampleStorage.It215) : adpcm ? sampleCodingReadAdpcm(b, from, frames, channels) : sampleCodingRead(b, from, frames,
    channels, wide, source, wide && (convert & 8) !== 0);
  if (!packed && !adpcm && wide && (convert & 8) !== 0) source = sampleSource(SampleStorage.Raw);
  r.reach(Math.min(from + data.used, b.length));
  if (data.cut) r.cutSample(number, from);
  return ({ ...s, channels, frames: data.frames, data: data.data, source, loop: (form & 16) !== 0 ? r.loop(number, b.u32(at + 0x34),
    b.u32(at + 0x38), data.frames, (form & 64) !== 0 ? LoopKind.PingPong : LoopKind.Forward) : null,
    sustain: (form & 32) !== 0 ? r.loop(number, b.u32(at + 0x40), b.u32(at + 0x44), data.frames,
    (form & 128) !== 0 ? LoopKind.PingPong : LoopKind.Forward) : null, sha256: hashingOfSamples(data.data) });
}
