// The twin of src/Ample.Tracker/Formats/ModWriter.cs: the same names, the same order of work, the same bits.
// After OpenMPT soundlib/Load_mod.cpp (BSD-3-Clause, see LICENSES/OpenMPT.txt).
import { ByteWriter } from './byte-writer.mjs';
import { cellBytesOf } from './cell-bytes.mjs';
import { extensionWriterTail } from './extension-writer.mjs';
import { modRulesMark, modRulesRestart } from './mod-rules.mjs';
import { sampleCodingWrite } from './sample-coding.mjs';
import { CodePage } from './text-codec.mjs';
import { TrackerFormat } from '../model/enums.mjs';
import { Quirk } from '../model/quirk.mjs';
import { SampleStorage, sampleSource } from '../model/sample.mjs';

// Writes a MOD file of a module that was made to fit one.

// The file.
export function modWriterWrite(m) {
  let w = new ByteWriter();
  let channels = m.channels.length;
  let halves = m.profile.name === 'startrekker' && channels === 8 && m.patterns.length <= 64;
  let song = m.sequences[0];
  w.field(m.title, CodePage.Latin1, 20);
  for (const s of m.samples) modWriterHead(w, s);
  w.u8(song.orders.length);
  w.u8(modRulesRestart(song.restart, channels, m.profile.quirks.bits[Quirk.ModOneShotLoops] !== 0));
  let orders = new Int32Array(128);
  let highest = 0;
  for (let i = 0; i < song.orders.length; i++) {
    orders[i] = song.orders[i];
    highest = Math.max(highest, orders[i]);
  }

  // The highest number among all 128 says how many patterns there are.
  if (highest < m.patterns.length - 1) orders[127] = m.patterns.length - 1;
  for (const order of orders) w.u8(halves ? order * 2 : order);
  w.ascii(modRulesMark(m.profile.name, channels, m.patterns.length));
  let raw = new Map();
  for (const r of m.rawPeriods) raw.set(modWriterKey(r.pattern, r.row, r.channel - 1), r.value);
  for (let p = 0; p < m.patterns.length; p++) {
    if (halves) {
      modWriterPattern(w, m.patterns[p], p, 0, 4, raw);
      modWriterPattern(w, m.patterns[p], p, 4, 8, raw);
    } else {
      modWriterPattern(w, m.patterns[p], p, 0, channels, raw);
    }
  }

  for (const s of m.samples) w.put(sampleCodingWrite(s.data, s.frames, 1, false, sampleSource(SampleStorage.Raw)));
  extensionWriterTail(w, m);
  return w.toArray();
}

export function modWriterKey(pattern, row, channel) { return (pattern * 64 + row) * 128 + channel; }

export function modWriterHead(w, s) {
  w.field(s.name, CodePage.Latin1, 22);
  w.u16Be(Math.trunc(s.frames / 2));
  w.u8(s.finetune & 15);
  w.u8(s.volume);
  w.u16Be(s.loop === null ? 0 : Math.trunc(s.loop.start / 2));
  w.u16Be(s.loop === null ? 1 : Math.trunc((s.loop.end - s.loop.start) / 2));
}

export function modWriterPattern(w, p, number, first, end, raw) {
  for (let row = 0; row < p.rows; row++) {
    for (let c = first; c < end; c++) {
      let cell = cellBytesOf(TrackerFormat.Mod, p.cells[row * p.channels + c]);
      let key = modWriterKey(number, row, c), value = raw.has(key) ? raw.get(key) : cell.note;
      w.u8(((value >> 8) & 0xEF) | (cell.instrument & 16));
      w.u8(value & 255);
      w.u8(((cell.instrument & 15) << 4) | cell.command);
      w.u8(cell.param);
    }
  }
}
