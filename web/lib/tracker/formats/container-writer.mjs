// The twin of src/Ample.Tracker/Formats/ContainerWriter.cs: the same names, the same order of work, the same bits.
// After OpenMPT soundlib/pattern.cpp, ModSequence.cpp, tuning.cpp and common/serialization_utils.cpp
// (BSD-3-Clause, see LICENSES/OpenMPT.txt).
import { ByteWriter } from './byte-writer.mjs';
import { extensionWriterSwing } from './extension-writer.mjs';
import { textCodecUtf8Bytes } from './text-codec.mjs';
import { TrackerNote, trackerNoteIsParameter } from '../model/cell.mjs';
import { TuningKind } from '../model/instrument.mjs';
import { TrackerSequenceK } from '../model/pattern.mjs';
import { ExtraPlace } from '../model/plugin.mjs';

// Collects the parts of one container of the kind 228 and puts them in bytes: the head, the parts, and behind them the map that says what
// each is called and where it stands.
export class BoxWriter {
  data = new ByteWriter();
  map = new ByteWriter();
  name = null;
  version = 0;
  length = 0;
  ids = [];
  starts = [];

  // A container.
  constructor(name, version, length) {
    this.name = name;
    this.version = version;
    this.length = length;
  }

  // The bytes of a number that takes what it needs: 1, 2, 4 or 8, and at least 2 to the power of a number.
  static number64(w, v, least) {
    let code = Math.max(least, v < 64 ? 0 : v < 1 << 14 ? 1 : v < 1 << 30 ? 2 : 3);
    let rest = v * 4 + code;
    for (let i = 0; i < 1 << code; i++) {
      w.u8((rest % 256));
      rest = Math.trunc(rest / 256);
    }
  }

  // A number of 1 or 2 bytes.
  static number16(w, v) {
    if (v < 128) w.u8(v * 2);
    else w.u16(v * 2 + 1);
  }

  // Adds a part.
  add(id, bytes) {
    this.ids.push(id);
    this.starts.push(this.data.length);
    this.data.put(bytes);
  }

  // Adds a whole number of 1, 2 or 4 bytes.
  whole(id, value, size) {
    let w = new ByteWriter();
    if (size === 1) w.u8(value);
    else if (size === 2) w.u16(value);
    else w.u32(value);
    this.add(id, w.toArray());
  }

  // Adds a text with its length in front.
  text(id, text) {
    let w = new ByteWriter();
    let bytes = textCodecUtf8Bytes(text);
    BoxWriter.number64(w, bytes.length, 0);
    w.put(bytes);
    this.add(id, w.toArray());
  }

  // The container.
  toArray() {
    let w = new ByteWriter();
    w.ascii('228');
    w.u8(this.name.length);
    w.ascii(this.name);
    w.u8((this.length === 0 ? 3 : this.length) | 4 | 8 | 16);
    w.u8(2 * 4);
    w.u8(0);
    w.u8(this.length === 0 ? 1 : 0);
    BoxWriter.number64(w, this.version, 0);
    if (this.length === 0) w.u8(1);
    BoxWriter.number64(w, this.ids.length, 1);
    let start = w.length + 8;
    for (let i = 0; i < this.ids.length; i++) {
      let end = i + 1 < this.starts.length ? this.starts[i + 1] : this.data.length;
      if (this.length === 0) BoxWriter.number16(this.map, this.ids[i].length);
      this.map.ascii(this.ids[i]);
      BoxWriter.number64(this.map, start + this.starts[i], 0);
      BoxWriter.number64(this.map, end - this.starts[i], 0);
    }

    BoxWriter.number64(w, start + this.data.length, 3);
    w.put(this.data.toArray());
    w.put(this.map.toArray());
    return w.toArray();
  }
}

// Writes the container of an MPTM file, the counterpart of MptmContainer.

// The container, and the four bytes at the end of the file that point at it.
export function containerWriterWrite(w, m) {
  let box = new BoxWriter('mptm', 1, 0);
  box.whole('UTF8Tuning', 1, 1);
  if (m.tunings.length > 0) box.add('0', containerWriterTunings(m));
  containerWriterKept(box, m, '0');
  let tuned = false;
  for (const i of m.instruments) tuned |= i.tuning !== null;
  if (tuned) box.add('1', containerWriterTuningMap(m));
  if (containerWriterNeedsOrders(m.sequences[0])) box.add('2', containerWriterOrders(m.sequences[0], true));
  let patterns = new BoxWriter('mptPc', 1, 0);
  let any = false;
  for (let p = 0; p < m.patterns.length; p++) {
    if (!containerWriterHasMore(m.patterns[p])) continue;
    any = true;
    patterns.add('' + String.fromCharCode((p & 255)) + String.fromCharCode((p >> 8)), containerWriterPattern(m.patterns[p]));
  }

  if (any) {
    patterns.whole('num', m.patterns.length, 2);
    box.add('mptPc', patterns.toArray());
  }

  let current = containerWriterCurrent(m);
  if (m.sequences.length > 1 || m.sequences[0].name.length > 0 || current > 0) box.add('mptSeqC', containerWriterSequences(m, current));
  for (const e of m.extras) {
    if (e.place === ExtraPlace.Container && e.id !== '0' && e.id !== 'current sequence') box.add(e.id, e.data.slice());
  }

  let at = w.length;
  w.put(box.toArray());
  w.u32(at);
}

export function containerWriterKept(box, m, id) {
  for (const e of m.extras) {
    if (e.place === ExtraPlace.Container && e.id === id) box.add(id, e.data.slice());
  }
}

export function containerWriterCurrent(m) {
  for (const e of m.extras) {
    if (e.place === ExtraPlace.Container && e.id === 'current sequence' && e.data.length > 0) return e.data[0];
  }

  return 0;
}

  // ---- Orders ----

// The head of the file has 255 orders of one byte, and a reader drops the end marks behind the last one.
export function containerWriterNeedsOrders(s) {
  if (s.orders.length > 255 || (s.orders.length > 0 && s.orders[s.orders.length - 1] === TrackerSequenceK.End)) return true;
  for (const o of s.orders) {
    if (o > 253 && o < TrackerSequenceK.Skip) return true;
  }

  return false;
}

export function containerWriterOrders(s, counted) {
  let w = new ByteWriter();
  if (counted) w.u16(s.orders.length);
  for (const o of s.orders) w.u16(o);
  return w.toArray();
}

export function containerWriterSequences(m, current) {
  let all = new BoxWriter('mptSeqC', 1, 1);
  all.whole('n', m.sequences.length, 1);
  all.whole('c', current, 1);
  for (let i = 0; i < m.sequences.length; i++) {
    let s = m.sequences[i];
    let one = new BoxWriter('mptSeq', 1, 0);
    one.whole('u', 1, 1);
    one.text('n', s.name);
    one.whole('l', s.orders.length, 2);
    one.add('a', containerWriterOrders(s, false));
    one.whole('r', s.restart, 2);
    one.whole('t', s.tempo, 4);
    one.whole('s', s.speed, 4);
    all.add('' + String.fromCharCode(i), one.toArray());
  }

  return all.toArray();
}

  // ---- Patterns ----

export function containerWriterHasParameters(p) {
  for (const c of p.cells) {
    if (trackerNoteIsParameter(c.note)) return true;
  }

  return false;
}

export function containerWriterHasMore(p) { return p.color !== null
  || p.rowsPerBeat !== 0 || p.rowsPerMeasure !== 0 || p.swing.length > 0 || containerWriterHasParameters(p); }

export function containerWriterPattern(p) {
  let box = new BoxWriter('mptP', 1, 0);
  if (containerWriterHasParameters(p)) box.add('data', containerWriterCells(p));
  if (p.rowsPerBeat !== 0) box.whole('RPB.', p.rowsPerBeat, 4);
  if (p.rowsPerMeasure !== 0) box.whole('RPM.', p.rowsPerMeasure, 4);
  if (p.color !== null) {
    let color = p.color;
    box.whole('COL', (color >> 16) | (color & 0xFF00) | ((color & 255) << 16), 4);
  }

  if (p.swing.length > 0) {
    let w = new ByteWriter();
    extensionWriterSwing(w, [...p.swing]);
    box.add('SWNG', w.toArray());
  }

  return box.toArray();
}

// Only the cells that an IT pattern cannot hold; the others stand in the pattern itself.
export function containerWriterCells(p) {
  let w = new ByteWriter();
  for (let row = 0; row < p.rows; row++) {
    for (let c = 0; c < p.channels; c++) {
      let cell = p.cells[row * p.channels + c];
      if (!trackerNoteIsParameter(cell.note)) continue;
      w.u8((c + 1) | 128);
      w.u8(0x3F);
      w.u8(cell.note === TrackerNote.Parameter ? 0xFC : 0xFB);
      w.u8(cell.instrument);
      w.u16Be(cell.volume);
      w.u16Be(cell.param);
    }

    w.u8(0);
  }

  return w.toArray();
}

  // ---- Tunings ----

export function containerWriterTunings(m) {
  let all = new BoxWriter('TC', 3, 0);
  all.whole('UTF8', 1, 1);
  all.text('0', 'Tune specific tunings');
  all.whole('1', 0xFFFF, 2);
  for (const t of m.tunings) all.add('2', containerWriterTuning(t));
  return all.toArray();
}

export function containerWriterTuning(t) {
  let box = new BoxWriter('CTB244RTI', 4 * 16777216 + 4, 0);
  box.whole('UTF8', 1, 1);
  box.text('0', t.name);
  box.whole('1', 0xFFFF, 2);
  box.whole('2', t.kind === TuningKind.GroupGeometric ? 1 : t.kind === TuningKind.Geometric ? 3 : 0, 1);
  if (t.noteNames.length > 0) box.add('3', containerWriterNames(t));
  if (t.fineSteps !== 0) box.whole('4', t.fineSteps, 2);
  if (t.groupRatio !== 0) {
    let group = new ByteWriter();
    group.f32(t.groupRatio);
    box.add('RTI3', group.toArray());
  }

  box.whole('RTI2', t.groupSize, 2);
  let ratios = new ByteWriter();
  BoxWriter.number64(ratios, t.ratios.length, 0);
  for (const r of t.ratios) ratios.f32(r);
  box.add('RTI0', ratios.toArray());
  box.whole('RTI1', t.firstNote & 0xFFFF, 2);

  // OpenMPT refuses a tuning of groups or of equal steps that does not say how many notes it reaches
  if (t.kind !== TuningKind.General) box.whole('RTI4', Math.max(t.ratios.length, 64 - t.firstNote), 2);
  return box.toArray();
}

export function containerWriterNames(t) {
  let w = new ByteWriter();
  BoxWriter.number64(w, t.noteNames.length, 0);
  for (const n of t.noteNames) {
    let text = textCodecUtf8Bytes(n.name);
    w.u16(n.index & 0xFFFF);
    w.u8(text.length);
    w.put(text);
  }

  return w.toArray();
}

// The names of the tunings that instruments ask for, each with a number, and then the number for every instrument.
export function containerWriterTuningMap(m) {
  let w = new ByteWriter();
  let used = new Array(m.tunings.length + 1).fill(false);
  let count = 1;
  for (const i of m.instruments) {
    let number = i.tuning ?? 0;
    if (number === 0 || used[number]) continue;
    used[number] = true;
    count++;
  }

  w.u16(count);
  containerWriterNamed(w, '->MPT_ORIGINAL_IT<-', 0);
  for (let i = 0; i < m.tunings.length; i++) {
    if (used[i + 1]) containerWriterNamed(w, m.tunings[i].name, i + 1);
  }

  for (const i of m.instruments) w.u16(i.tuning ?? 0);
  return w.toArray();
}

export function containerWriterNamed(w, name, number) {
  let text = textCodecUtf8Bytes(name);
  w.u8(text.length);
  w.put(text);
  w.u16(number);
}
