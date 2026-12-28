// The twin of src/Ample.Tracker/Formats/MptmContainer.cs: the same names, the same order of work, the same bits.
// After OpenMPT soundlib/Load_it.cpp, pattern.cpp, ModSequence.cpp, tuning.cpp and common/serialization_utils.cpp
// (BSD-3-Clause, see LICENSES/OpenMPT.txt).
import { checkToken } from '../base.mjs';
import { ModuleDraft } from './module-draft.mjs';
import { openMptExtensionsSwing } from './open-mpt-extensions.mjs';
import { CodePage, textCodecDecode } from './text-codec.mjs';
import { numShortest } from '../foundations/num.mjs';
import { TrackerEffect, TrackerNote, VolumeCommand, trackerCell } from '../model/cell.mjs';
import { TrackerPlaceK, trackerPlace } from '../model/enums.mjs';
import { TuningKind, trackerTuning, tuningName } from '../model/instrument.mjs';
import { ModelLimits } from '../model/limits.mjs';
import { trackerSequence } from '../model/pattern.mjs';
import { ExtraPlace, trackerExtra } from '../model/plugin.mjs';
import { tuningRatiosWithin } from '../playing/tuning-ratios.mjs';

// One part of a container.
export class BoxEntry {
  // Its name, one character per byte.
  id = null;
  // Where its data is in the file.
  at = 0;
  // The bytes of its data.
  size = 0;

  // Makes it.
  constructor(id, at, size) {
    this.id = id;
    this.at = at;
    this.size = size;
  }
}

// The container that OpenMPT calls 228: a name, a version and a map of parts. Containers stand in containers.
export class Box {
  static mostEntries = 16384;
  file = null;
  at = 0;
  // The version that it was written with.
  version = 0;
  // Its parts.
  entries = [];
  // Where it ends, as far as it says.
  end = 0;

  constructor(file, at) {
    this.file = file;
    this.at = at;
  }

  // Opens a container; null when there is none of this name.
  static open(b, start, size, name) {
    let limit = Math.min(start + size, b.length);
    if (!b.is(start, '228') || b.u8(start + 3) !== name.length || !b.is(start + 4, name)) return null;
    let box = new Box(b, start + 4 + name.length);
    let head = b.u8(box.at++), ids = (head & 3) === 3 ? 4 : head & 3, fixedSize = 0;
    let more = box.number32();
    let flags = 0;
    if (more >= 2 && b.u8(box.at) === 0) flags = b.u8(box.at + 1);
    box.at += more;
    if ((head & 16) !== 0) box.version = box.number64();
    if ((flags & 1) !== 0) {
      let form = b.u8(box.at++);
      ids = (form & 1) !== 0 ? -1 : form >> 1;
    }

    if ((flags & 2) !== 0) fixedSize = Math.min(box.number32(), 2147483647);
    let count = box.number64();
    let map = ids !== 0 || (head & (4 | 8 | 128)) !== 0;
    let where = map ? box.number64() : 0;
    if (count > Box.mostEntries || !map || where <= 0 || start + where >= limit) return box;
    let next = box.at;
    box.at = start + where;
    for (let i = 0; i < count && box.at < limit; i++) {
      let length = ids < 0 ? box.number16() : ids;
      let id = b.ascii(box.at, Math.min(length, 64));
      box.at += length;
      let from = (head & 4) !== 0 ? start + box.number64() : next, bytes = (head & 8) !== 0 ? box.number64() : fixedSize;
      if ((head & 128) !== 0) box.at += box.number16();
      next = from + bytes;
      if (from <= start || bytes < 0 || next > limit) continue;
      box.entries.push(new BoxEntry(id, from, bytes));
    }

    box.end = box.at;
    return box;
  }

  // The part with a name; null when it is not there.
  find(id) {
    for (const e of this.entries) {
      if (e.id === id) return e;
    }

    return null;
  }

  // A whole number in a part; the other value when it is not there.
  whole(id, otherwise) {
    let e = this.find(id);
    if (e === null || e.size === 0) return otherwise;
    return e.size === 1 ? this.file.u8(e.at) : e.size < 4 ? this.file.u16(e.at) : this.file.u32(e.at);
  }

  // Numbers that take as many bytes as they need.
  number16() {
    let low = this.file.u8(this.at++);
    if ((low & 1) === 0) return low >> 1;
    return (low | (this.file.u8(this.at++) << 8)) >> 1;
  }

  number32() {
    let low = this.file.u8(this.at++);
    let v = low >> 2, unit = 64;
    for (let i = 0; i < (low & 3); i++) {
      v += this.file.u8(this.at++) * unit;
      unit *= 256;
    }

    return v;
  }

  number64() {
    let low = this.file.u8(this.at++), bytes = 1 << (low & 3);
    let v = low >> 2, unit = 64;
    for (let i = 1; i < bytes; i++) {
      let b = this.file.u8(this.at++);
      if (i < 7) v += b * unit;
      else if (b !== 0) v = 1 * 2 ** 52;
      unit *= 256;
    }

    return v;
  }

  // A text with its length in front, as a part holds it.
  text(id, page) {
    let e = this.find(id);
    if (e === null) return '';
    this.at = e.at;
    let length = this.number64();
    return textCodecDecode(this.at + length === e.at + e.size ? this.file.take(this.at, length) : this.file.take(e.at, e.size), page);
  }
}

// What an MPTM file holds in its container: tunings, sequences, cells that IT does not have.
export const MptmContainer = {
  Known: ['UTF8Tuning', '0', '1', '2', 'mptPc', 'mptSeqC'],
};

// Reads the container that the last four bytes of the file point at.
export function mptmContainerRead(r, d) {
  let b = r.file;
  let at = b.u32(b.length - 4);
  let box = at > 0 && at < b.length - 4 ? Box.open(b, at, b.length - 4 - at, 'mptm') : null;
  if (box === null) {
    r.issues.warn('AMP7044', 'The part of this file that only OpenMPT writes is damaged: sequences and tunings may be missing.',
      trackerPlace(undefined, undefined, undefined, at, '228'));
    return;
  }

  let page = box.whole('UTF8Tuning', 0) !== 0 ? CodePage.Utf8 : CodePage.Windows;
  let tunings = box.find('0'), map = box.find('1'), order = box.find('2'), cells = box.find('mptPc'), sequences = box.find('mptSeqC');
  if (tunings !== null) mptmContainerTunings(r, d, tunings, page);
  if (map !== null) mptmContainerTuningMap(r, d, map, page);
  if (order !== null) {
    let count = b.u16(order.at);
    d.orders.length = 0;
    for (let i = 0; i < count && i * 2 + 4 <= order.size; i++) d.orders.push((b.u16(order.at + 2 + i * 2) & 65535));
    r.fitOrders(d.orders, d.extras, order.at + 2, 2);
  }

  if (cells !== null) mptmContainerPatterns(r, d, cells);
  if (sequences !== null) mptmContainerSequences(r, d, sequences);
  for (const e of box.entries) {
    if (MptmContainer.Known.indexOf(e.id) < 0) d.keep(r, e.id, ExtraPlace.Container, e.at, b.take(e.at, e.size));
  }

  r.reach(b.length);
}

export function mptmContainerTunings(r, d, part, page) {
  let b = r.file;
  let box = Box.open(b, part.at, part.size, 'TC');
  if (box === null) {
    d.keep(r, '0', ExtraPlace.Container, part.at, b.take(part.at, part.size));
    return;
  }

  if (box.whole('UTF8', 0) !== 0) page = CodePage.Utf8;
  for (const e of box.entries) {
    if (e.id !== '2' || d.tunings.length >= ModelLimits.Tunings) continue;
    let tuning = Box.open(b, e.at, e.size, 'CTB244RTI');
    if (tuning !== null) d.tunings.push(mptmContainerTuning(r, tuning, page));
  }
}

export function mptmContainerTuning(r, box, page) {
  let b = r.file;
  if (box.whole('UTF8', 0) !== 0) page = CodePage.Utf8;
  let kind = box.whole('2', 0);
  let ratios = [];
  let table = box.find('RTI0'), names = box.find('3'), group = box.find('RTI3');
  if (table !== null) {
    // An adaptive number of up to 8 bytes says how many; the rest is 4 bytes each.
    let head = 1 << (b.u8(table.at) & 3);
    for (let p = table.at + head; p + 4 <= table.at + table.size && ratios.length < 1024; p += 4) ratios.push(mptmContainerFinite(r,
      b.f32(p), 1));
  }

  let words = [];
  if (names !== null) {
    let p = names.at + (1 << (b.u8(names.at) & 3)), end = names.at + names.size;
    while (p + 3 <= end && words.length < 256) {
      let length = b.u8(p + 2);
      words.push(tuningName(b.s16(p), textCodecDecode(b.take(p + 3, Math.min(length, end - p - 3)), page)));
      p += 3 + length;
    }
  }

  let type = kind === 1 ? TuningKind.GroupGeometric : kind === 3 ? TuningKind.Geometric : TuningKind.General;
  let first = box.whole('RTI1', type === TuningKind.General ? 65536 - 64 : 0);
  let tuning = trackerTuning(box.text('0', page), type, first >= 32768 ? first - 65536 : first, [...ratios], box.whole('RTI2',
    type === TuningKind.General ? 0 : ratios.length), group === null ? 0 : mptmContainerFinite(r, b.f32(group.at), 2),
    Math.min(box.whole('4', 0), 1000), [...ModuleDraft.sortNames(words)]);
  return tuningRatiosWithin(tuning, Math.min(box.whole('RTI4', 0), 32767));
}

export function mptmContainerFinite(r, v, otherwise) {
  if (Number.isFinite(v) && v >= 0) return v;
  r.issues.warn('AMP7044', `A ratio of a tuning is no number: ${numShortest(otherwise)} is taken.`, TrackerPlaceK.None);
  return otherwise;
}

// Names with numbers first, then one number per instrument.
export function mptmContainerTuningMap(r, d, part, page) {
  let b = r.file;
  let p = part.at + 2, end = part.at + part.size;
  let count = Math.min(b.u16(part.at), 500);
  let names = [];
  let numbers = [];
  for (let i = 0; i < count && p < end; i++) {
    let length = b.u8(p);
    names.push(textCodecDecode(b.take(p + 1, length), page));
    numbers.push(b.u16(p + 1 + length));
    p += 3 + length;
  }

  for (let i = 0; i < d.instruments.length && p + 2 <= end; i++) {
    let at = numbers.indexOf(b.u16(p));
    p += 2;
    if (at < 0 || names[at] === '->MPT_ORIGINAL_IT<-') continue;
    let found = 0;
    for (let t = 0; t < d.tunings.length; t++) {
      if (d.tunings[t].name === names[at]) found = t + 1;
    }

    if (found > 0) d.instruments[i] = ({ ...d.instruments[i], tuning: found });
    else {
      r.issues.warn('AMP7044',
        `Instrument ${i + 1} asks for the tuning ${names[at]}, which the file does not hold: it plays in twelve equal steps.`,
        TrackerPlaceK.None);
    }
  }
}

// Patterns have parts of their own for parameter cells, colour, beat and swing.
export function mptmContainerPatterns(r, d, part) {
  let b = r.file;
  let box = Box.open(b, part.at, part.size, 'mptPc');
  if (box === null) return;
  let seen = new Set();
  for (const e of box.entries) {
    checkToken(r.token);
    if (e.id === 'num' || e.id.length !== 2) continue;
    let number = e.id[0].charCodeAt(0) + e.id[1].charCodeAt(0) * 256;
    if (number >= d.patterns.length || seen.has(number)) continue;
    seen.add(number);
    let own = Box.open(b, e.at, e.size, 'mptP');
    if (own === null) continue;
    // a channel with nothing but parameters is not in the pattern itself
    let p = d.patterns[number];
    p = ModuleDraft.widen(p, Math.max(p.channels, d.channels.length));
    let data = own.find('data'), swing = own.find('SWNG');
    if (data !== null) p = mptmContainerCells(b, p, data);
    let color = own.whole('COL', 0xFFFFFFFF), beat = own.whole('RPB.', 0), measure = own.whole('RPM.', 0);

    // a beat longer than the measure is no signature, and a swing goes with the beat of the pattern
    if (beat > measure || measure > ModelLimits.Rows) beat = measure = 0;
    if (beat === 0) measure = 0;
    d.patterns[number] = ({ ...p, rowsPerBeat: beat, rowsPerMeasure: measure,
      color: color > 0xFFFFFF ? null : ((color & 255) * 65536 + (color & 0xFF00) + Math.trunc(color / 65536)),
      swing: swing === null ? [] : [...openMptExtensionsSwing(b, swing.at, Math.min(swing.size, 8192), beat)] });
  }
}

export function mptmContainerCells(b, p, data) {
  let cells = [...p.cells];
  let last = new Int32Array(128 * 6);
  let at = data.at, end = data.at + data.size;
  let row = 0;
  while (row < p.rows && at < end) {
    let c = b.u8(at++);
    if (c === 0) {
      row++;
      continue;
    }

    let channel = Math.max((c & 127) - 1, 0);
    if (c >= 128) {
      let mask = b.u8(at++);
      for (let f = 0; f < 6; f++) {
        if ((mask & (1 << f)) !== 0) last[channel * 6 + f] = b.u8(at++);
      }

      if ((mask & 64) !== 0) at += 1 + b.u8(at);
    }

    let note = last[channel * 6];
    if (channel >= p.channels || (note !== 0xFC && note !== 0xFB)) continue;
    let parameter = Math.min(last[channel * 6 + 2] * 256 + last[channel * 6 + 3], 999),
      value = Math.min(last[channel * 6 + 4] * 256 + last[channel * 6 + 5], 999);
    cells[row * p.channels + channel] = trackerCell(note === 0xFC ? TrackerNote.Parameter : TrackerNote.ParameterSmooth,
      (last[channel * 6 + 1] & 255), VolumeCommand.None, (parameter & 65535), TrackerEffect.None, (value & 65535));
  }

  return ({ ...p, cells: [...cells] });
}

export function mptmContainerSequences(r, d, part) {
  let b = r.file;
  let box = Box.open(b, part.at, part.size, 'mptSeqC');
  if (box === null) return;
  let count = Math.min(box.whole('n', 0), ModelLimits.Sequences);
  for (let i = 0; i < count; i++) {
    let e = box.find('' + String.fromCharCode(i));
    let own = e === null ? null : Box.open(b, e.at, e.size, 'mptSeq');
    if (own === null) continue;
    let orders = own.find('a');
    let list = [];
    let length = Math.min(own.whole('l', 0), 65536);
    for (let o = 0; orders !== null && o < length && (o + 1) * 2 <= orders.size; o++) list.push((b.u16(orders.at + o * 2) & 65535));
    if (orders !== null) r.fitOrders(list, d.extras, orders.at, 2);
    let tempo = own.whole('t', d.tempo), speed = own.whole('s', d.speed), restart = own.whole('r', d.restart);
    let page = own.whole('u', 0) !== 0 ? CodePage.Utf8 : CodePage.Windows;
    d.sequences.push(trackerSequence(own.text('n', page), [...list], restart < list.length ? restart : 0,
      tempo < ModelLimits.MinTempo ? d.tempo : Math.min(tempo, ModelLimits.MaxTempo), speed < 1 || speed > 255 ? d.speed : speed));
  }

  if (box.whole('c', 0) !== 0) {
    d.extras.push(trackerExtra('current sequence', ExtraPlace.Container, 0, Uint8Array.of((box.whole('c', 0) & 255))));
  }
}
