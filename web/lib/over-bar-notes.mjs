// A note of the compact notes of a midi-clip that ends after its bar (1:3:2:60:100), from ample 4: one note, written here as the tied pieces that say the same.
// The twin of src/Ample.Language/OverBarNotes.cs; both read spec-tests/over-bar-notes/cases.json. A page that has the song from the server gets the pieces; Remix
// reads the text itself and asks this.
import { entryText, parseEntry } from './notes-model.mjs';

/** The first version in which a note may end after its bar. */
export const OVER_BAR_FROM = 4;

const MAX_NOTES = 100_000, MAX_TEXT = 4_000_000, MAX_TIE = 2_000_000, MICRO = 1_000_000;

function ticksOf(text, ppq) {
  if (ppq !== MICRO) return /^\d{1,10}$/.test(text) ? Number(text) : null;
  const m = /^(0|[1-9]\d{0,9})(?:\.(\d{1,6}))?$/.exec(text);
  return m ? Number(m[1]) * ppq + Number((m[2] ?? '').padEnd(6, '0')) : null;
}

const textOf = (ticks, ppq) => entryText({ bar: 1, start: 0, length: ticks, pitch: 0, velocity: 1 }, ppq).split(':')[2];

function lengthsOf(fields, ppq, time, most) {
  const bar = /^\d{1,7}$/.test(fields[0]) ? Number(fields[0]) : 0, start = ticksOf(fields[1] ?? '', ppq);
  let left = ticksOf(fields[2] ?? '', ppq);
  if (bar < 1 || bar > 1_000_000 || start === null || left === null || left < 1) return null;
  const room = Math.round(time.length(bar)) - start, lengths = [];
  if (room < 1 || left <= room) return null;
  while (left > 0) {
    if (lengths.length >= most || bar + lengths.length > 1_000_000) return null;
    const take = Math.min(left, lengths.length ? Math.round(time.length(bar + lengths.length)) : room);
    lengths.push(take);
    left -= take;
  }
  return lengths;
}

function pieceOf(entry, index, lengths, ppq) {
  const marks = entry.indexOf(';'), fields = (marks < 0 ? entry : entry.slice(0, marks)).split(':');
  fields[0] = String(Number(fields[0]) + index);
  if (index) fields[1] = '0';
  fields[2] = textOf(lengths[index], ppq);
  return fields.join(':') + (marks < 0 ? '' : entry.slice(marks));
}

/** The notes with every note inside its bar (time: BarTicks of the clip); null when an entry is not a note, or the pieces are more than a clip can hold. */
export function tiedOverBars(value, ppq, time) {
  const trimmed = String(value).trim(), quote = trimmed.startsWith('"') ? '"' : '', text = trimmed.replace(/^"+|"+$/g, '');
  if (text.length > MAX_TEXT) return null;
  const entries = text.split(/\s+/).filter(Boolean), ties = new Set(), read = [];
  if (entries.length > MAX_NOTES) return null;
  let count = 0;
  for (const entry of entries) {
    let one = parseEntry(entry, ppq, time), lengths = null;
    if (!one) {
      lengths = lengthsOf(entry.split(';')[0].split(':'), ppq, time, MAX_NOTES - count);
      one = lengths && parseEntry(pieceOf(entry, 0, lengths, ppq), ppq, time);
      if (!one) return null;
    }
    if (one.tie !== undefined) ties.add(one.tie);
    count += lengths?.length ?? 1;
    if (count > MAX_NOTES) return null;
    read.push({ entry, lengths, tied: one.tie !== undefined });
  }
  let tie = 0;
  const made = [];
  for (const { entry, lengths, tied } of read) {
    if (!lengths) { made.push(entry); continue; }
    let mark = '';
    if (!tied) {
      while (ties.has(tie)) tie++;
      if (tie > MAX_TIE) return null;
      mark = `;tie=${tie++}`;
    }
    lengths.forEach((_, i) => made.push(pieceOf(entry, i, lengths, ppq) + mark));
  }
  return quote + made.join(' ') + quote;
}
