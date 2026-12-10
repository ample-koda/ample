// Notes one to a line (ample 2): `notes 1:0:1:45:100 1:2:1:45:90` is also written as
//   notes {
//     note A2  at 1:0  len 1  vel 100
//     note A2  at 1:2  len 1  vel 90
//   }
// The routing fields are named ch, bank, prog and tie (in that order), the marks stay name=value (pan=20). A pitch written as a plain number 0..127
// without a leading zero becomes its name; any other pitch text stays a number. The twin of src/Ample.Language/NoteLines.cs; both read
// spec-tests/note-lines/cases.json. Pure: no DOM.

/** The first AMPLE version that reads a one-line note. */
export const NOTE_LINES_FROM = 2;
/** How many notes an editor expands without asking first (the default of the setting). */
export const ASK_ABOVE = 32;

const PITCH_NAMES = ['C', 'C#', 'D', 'D#', 'E', 'F', 'F#', 'G', 'G#', 'A', 'A#', 'B'];
const ROUTING = ['ch', 'bank', 'prog', 'tie'];
// the one reading of an entry (NotePipeline.EntryOf, readEntry in note-pipeline.mjs)
const ENTRY = /^(\d+):(\d+(?:\.\d+)?):(\d+(?:\.\d+)?):(\d+):(\d+)((?::\d+){0,4})((?:;[a-z]+=(?:-?\d+|auto\([-0-9.:,]{1,250}\)))*)$/;

/** The fields of an entry as written, or null. */
export function readEntry(word) {
  const m = ENTRY.exec(word);
  if (!m) return null;
  return { bar: m[1], beat: m[2], length: m[3], pitch: m[4], velocity: m[5], tail: m[6], ext: m[7] };
}

/** The name of a MIDI pitch (45 is A2). */
export const pitchName = (pitch) => PITCH_NAMES[pitch % 12] + String(Math.floor(pitch / 12) - 1);

/** A pitch name (A2, C#4, Bb3, C-1) as its MIDI number, or -1. */
export function pitchOf(text) {
  const m = /^([A-G])([#b]?)(-?\d)$/.exec(text);
  if (!m) return -1;
  const step = { C: 0, D: 2, E: 4, F: 5, G: 7, A: 9, B: 11 }[m[1]] + (m[2] === '#' ? 1 : m[2] === 'b' ? -1 : 0);
  const octave = Number(m[3]);
  const value = (octave + 1) * 12 + step;
  return octave >= -1 && octave <= 9 && value >= 0 && value <= 127 ? value : -1;
}

const pitchWord = (written) => {
  const p = Number(written);
  return /^\d+$/.test(written) && p <= 127 && String(p) === written ? pitchName(p) : written;
};

/** The hint of a note: `A2 · 1 beat · v100`. */
export function noteHint(e) {
  const beats = e.length === '1' ? '1 beat' : `${e.length} beats`;
  return `${pitchWord(e.pitch)} · ${beats} · v${e.velocity}`;
}

function groups(e) {
  const out = [`note ${pitchWord(e.pitch)}`, `at ${e.bar}:${e.beat}`, `len ${e.length}`, `vel ${e.velocity}`];
  e.tail.split(':').filter(Boolean).forEach((v, k) => out.push(`${ROUTING[k]} ${v}`));
  out.push(...e.ext.split(';').filter(Boolean));
  return out;
}

/** One compact entry as a one-line note (no indent), or null. */
export function toLine(entry) {
  const e = readEntry(entry);
  return e ? groups(e).join('  ') : null;
}

/** Whether a trimmed line is a one-line note (not the head of a `note {` block). */
export const isNoteLine = (trimmed) => trimmed.length > 5 && trimmed.startsWith('note') && (trimmed[4] === ' ' || trimmed[4] === '\t')
  && trimmed.slice(5).trim() !== '{';

/** A one-line note back as its compact entry, or null. */
export function toEntry(line) {
  const t = line.trim();
  if (!isNoteLine(t)) return null;
  const words = t.split(/[ \t]+/).filter(Boolean);
  if (words.length < 2) return null;
  const named = pitchOf(words[1]);
  const pitch = named >= 0 ? String(named) : words[1];
  const fields = {};
  const tail = [null, null, null, null];
  let marks = '';
  for (let k = 2; k < words.length;) {
    const w = words[k];
    if (w.indexOf('=') > 0) { marks += ';' + w; k++; continue; }
    if (marks || k + 1 >= words.length) return null;   // the marks come last, and every name has a value
    const value = words[k + 1];
    const r = ROUTING.indexOf(w);
    if (r >= 0) {
      if (tail[r] !== null || (r > 0 && tail[r - 1] === null) || (r + 1 < tail.length && tail[r + 1] !== null)) return null;
      tail[r] = value;
    } else if ((w === 'at' || w === 'len' || w === 'vel') && !(w in fields)) fields[w] = value;
    else return null;
    k += 2;
  }
  // "at" holds bar:beat, so exactly one colon
  if (!fields.at || !fields.len || !fields.vel || fields.at.split(':').length !== 2) return null;
  let entry = `${fields.at}:${fields.len}:${pitch}:${fields.vel}`;
  for (const f of tail) { if (f === null) break; entry += ':' + f; }
  entry += marks;
  return readEntry(entry) ? entry : null;
}

/** A line that holds the compact notes of a clip and nothing else, or null: { indent, words: [{ text, start, entry }], quoted }. */
export function readCompact(line) {
  const t = line.trimStart();
  const indent = line.slice(0, line.length - t.length);
  if (!t.startsWith('notes') || t.length < 7 || !(t[5] === ' ' || t[5] === '\t')) return null;
  let at = 5;
  while (at < t.length && (t[at] === ' ' || t[at] === '\t')) at++;
  const rest = t.slice(at).trimEnd();
  const quoted = rest.length >= 2 && rest[0] === '"' && rest[rest.length - 1] === '"';
  const from = indent.length + at + (quoted ? 1 : 0);
  const body = quoted ? rest.slice(1, -1) : rest;
  if (!body || body.includes('"') || body.includes('#')) return null;
  const words = [];
  for (const m of body.matchAll(/[^ \t]+/g)) {
    const entry = readEntry(m[0]);
    if (!entry) return null;
    words.push({ text: m[0], start: from + m.index, entry });
  }
  return words.length ? { indent, words, quoted } : null;
}

/** The summary of some note entries, or null: { count, low, high, firstBar, lastBar, text }. */
export function summaryOf(entries) {
  let low = Infinity, high = -Infinity, first = Infinity, last = -Infinity, count = 0;
  for (const e of entries) {
    const p = Number(e.pitch), bar = Number(e.bar);
    if (!/^\d+$/.test(e.pitch) || p > 127 || !/^\d+$/.test(e.bar)) continue;
    count++;
    low = Math.min(low, p); high = Math.max(high, p); first = Math.min(first, bar); last = Math.max(last, bar);
  }
  if (!count) return null;
  const notes = count === 1 ? '1 note' : `${count} notes`;
  const range = low === high ? pitchName(low) : `${pitchName(low)}–${pitchName(high)}`;
  const bars = first === last ? `bar ${first}` : `bars ${first}–${last}`;
  return { count, low, high, firstBar: first, lastBar: last, text: `${notes} · ${range} · ${bars}` };
}

/** The fold text of a notes line, or null. */
export function summary(line) {
  const n = readCompact(line);
  return n ? summaryOf(n.words.map((w) => w.entry)) : null;
}

/** A notes line one note to a line (the first four fields in columns), or null. */
export function expand(line) {
  const n = readCompact(line);
  if (!n) return null;
  const rows = n.words.map((w) => groups(w.entry));
  const width = [0, 1, 2, 3].map((k) => Math.max(...rows.map((r) => r[k].length)));
  const out = [`${n.indent}notes {`];
  for (const row of rows) {
    const parts = row.map((g, k) => (k < 3 && k + 1 < row.length ? g.padEnd(width[k]) : g));
    out.push((`${n.indent}  ` + parts.join('  ')).trimEnd());
  }
  out.push(`${n.indent}}`);
  return out;
}

/** The first and last line (0-based) of the block of one-line notes that holds a line, or null. */
export function blockAt(lines, line) {
  if (line < 0 || line >= lines.length) return null;
  let head = line;
  while (head >= 0 && lines[head].trim() !== 'notes {') {
    const t = lines[head].trim();
    if (head !== line && !isNoteLine(t)) return null;
    if (head === line && !isNoteLine(t) && t !== '}') return null;
    head--;
  }
  if (head < 0) return null;
  let end = head + 1;
  while (end < lines.length && isNoteLine(lines[end].trim())) end++;
  if (end >= lines.length || lines[end].trim() !== '}' || end === head + 1 || line > end) return null;
  return { first: head, last: end };
}

/**
 * The lines of a block of one-line notes after its notes became `value` (compact notes, as a note editor writes them): a note that is still there keeps
 * its line as written, a new or changed note gets a new line in the order of the value. Null when the block holds another line or the value is not
 * plain compact notes. Twin of NoteLines.Rewrite.
 */
export function rewrite(block, value) {
  const next = collapse(block) === null ? null : readCompact(`notes ${value.trim()}`);
  if (!next) return null;
  const indent = block[0].slice(0, block[0].length - block[0].trimStart().length);
  const inner = block[1].slice(0, block[1].length - block[1].trimStart().length);
  const kept = new Map();
  for (const line of block.slice(1, -1)) {
    const entry = toEntry(line);
    if (!kept.has(entry)) kept.set(entry, []);
    kept.get(entry).push(line);
  }
  const out = [`${indent}notes {`];
  for (const word of next.words) {
    const same = kept.get(word.text);
    out.push(same?.length ? same.shift() : inner + toLine(word.text));
  }
  out.push(`${indent}}`);
  return out;
}

/** A block of one-line notes back as one notes line, or null. */
export function collapse(block) {
  if (block.length < 3 || block[0].trim() !== 'notes {' || block[block.length - 1].trim() !== '}') return null;
  const indent = block[0].slice(0, block[0].length - block[0].trimStart().length);
  const entries = [];
  for (const line of block.slice(1, -1)) {
    const e = toEntry(line);
    if (e === null) return null;
    entries.push(e);
  }
  return `${indent}notes ${entries.join(' ')}`;
}
