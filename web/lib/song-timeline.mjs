// The later tempos and meters of a song: `tempo 140 at 17`, `tempo 90 at 33 over 4`, `meter 7/8 at 9`, on the composition line or one per line in a
// `timeline { }` block. The twin of src/Ample.Language/SongTimeline.cs and of the reading part of CompositionLine.cs; the shared cases are
// spec-tests/song-clock/cases.json. An entry is { kind: 'tempo' | 'meter', bar, beat: { numerator, denominator }, tempo: ten thousandths, over, top, bottom,
// line, column, length } with line and column from 0.
import { escapes } from './quotes.mjs';
import { rational } from './tracker/model/rational.mjs';

export const LAST_BAR = 65536;
export const MOST_ON_LINE = 8;
export const TEMPO_RANGE = [20, 300];
const PLACE = '(?:[ \\t]+at[ \\t]+[0-9.:/+-]+(?:[ \\t]+over[ \\t]+[0-9.]+)?)?';
const SHAPE = /^(?:project|composition)\s+("(?:[^"\\]|\\.)*")\s*\{(.*)\}\s*$/;
const LATER = new RegExp(`(^|[\\s;])(tempo|meter)\\s+([0-9./]+${PLACE})(?=[\\s;]|$)`, 'g');
const ENTRY = new RegExp(`^(tempo|meter)\\s+([0-9./]+${PLACE})\\s*;?\\s*$`);
const VALUE = /^([0-9./]+)[ \t]+at[ \t]+([0-9]+)(?::([0-9]+(?:\.[0-9]+)?|[0-9]+\/[0-9]+))?(?:[ \t]+over[ \t]+([0-9]+))?$/;
const ONE = Object.freeze({ numerator: 1, denominator: 1 });
const HOW = 'Write for example tempo 140 at 17, tempo 90 at 33 over 4, tempo 100 at 5:3 or meter 7/8 at 9.';

/** A decimal number as text, times 10 to the power `digits`, rounded half up on its own digits (no double in between). */
export function scaled(text, digits) {
  const [whole, part = ''] = String(text).split('.');
  const kept = Number(whole + part.slice(0, digits).padEnd(digits, '0'));
  return kept + (part.length > digits && part[digits] >= '5' ? 1 : 0);
}

const trimZeros = (text) => (text.includes('.') ? text.replace(/0+$/, '').replace(/\.$/, '') : text);
/** Ten thousandths as the song writes them: 1337000 is 133.7. */
export const tempoText = (tenThousandths) => trimZeros((tenThousandths / 10000).toFixed(4));

function beatText(beat) {
  if (1000 % beat.denominator === 0) return trimZeros((beat.numerator / beat.denominator).toFixed(3));
  return `${beat.numerator}/${beat.denominator}`;
}

/** What follows the word in the text: `140 at 17:3 over 4` or `7/8 at 9`. */
export function entryValue(e) {
  if (e.kind === 'meter') return `${e.top}/${e.bottom} at ${e.bar}`;
  const beat = e.beat.numerator === e.beat.denominator ? '' : `:${beatText(e.beat)}`;
  return `${tempoText(e.tempo)} at ${e.bar}${beat}${e.over ? ` over ${e.over}` : ''}`;
}

export const entryText = (e) => `${e.kind} ${entryValue(e)}`;

/** A tempo from a place on; tempo in beats per minute. */
export const tempoAt = (bar, tempo, { beat = ONE, over = 0 } = {}) =>
  ({ kind: 'tempo', bar, beat, tempo: Math.floor(tempo * 10000 + 0.5), over, top: 0, bottom: 0, line: -1, column: -1, length: 0 });
/** A meter from a bar on. */
export const meterAt = (bar, top, bottom) => ({ kind: 'meter', bar, beat: ONE, tempo: 0, over: 0, top, bottom, line: -1, column: -1, length: 0 });

const beatValue = (e) => e.beat.numerator / e.beat.denominator;
/** The entries in the order of the song: by bar, then beat, a meter before a tempo. */
export const inOrder = (entries) => entries.map((e, i) => [e, i]).sort(([a, i], [b, j]) =>
  a.bar - b.bar || beatValue(a) - beatValue(b) || (a.kind === 'meter' ? 0 : 1) - (b.kind === 'meter' ? 0 : 1) || i - j).map(([e]) => e);

/** The quarter notes from the start of the song to the start of a bar. meters: the later meters in the order of the song. */
export function quartersBefore(bar, project, meters) {
  let sum = 0, beats = project.beatsPerBar, from = 1;
  for (const m of meters) {
    if (m.bar >= bar) break;
    sum += (m.bar - from) * beats;
    from = m.bar;
    beats = (4 * m.top) / m.bottom;
  }
  return sum + (bar - from) * beats;
}

function beatsIn(bar, project, meters) {
  let beats = project.beatsPerBar;
  for (const m of meters) if (m.bar <= bar) beats = (4 * m.top) / m.bottom;
  return beats;
}

function beatOf(text) {
  if (text.includes('/')) {
    const [top, bottom] = text.split('/').map(Number);
    return bottom > 0 && top >= bottom && bottom <= 1_000_000 && top <= 2147483647 ? rational(top, bottom) : null;
  }
  const micros = scaled(text, 6);
  return micros >= 1_000_000 && Number(text) <= 1000 ? rational(micros, 1_000_000) : null;
}

function readOne(written, range, problems) {
  const { key, value, line, column } = written;
  const text = `${key} ${value.split(/[ \t]+/).filter(Boolean).join(' ')}`;
  const wrong = (code, message, hint = HOW) => {
    problems.push({ code, message, hint, line, column, length: value.length });
    return null;
  };
  const m = VALUE.exec(value.trim());
  if (!m) return wrong('AMP7130', `"${text}" has no place that can be read.`);
  const bar = Number(m[2]), meter = key === 'meter';
  if (bar < 1 || bar > LAST_BAR) return wrong('AMP7130', `"${text}" begins at a bar that does not exist: bars go from 1 to ${LAST_BAR}.`);
  let beat = ONE, over = 0;
  if (m[3]) {
    if (meter) return wrong('AMP7130', `"${text}" begins inside a bar: a meter begins at the start of a bar.`, 'Write for example meter 7/8 at 9.');
    beat = beatOf(m[3]);
    if (!beat) return wrong('AMP7130', `"${text}" has a beat that does not exist: beats count from 1.`);
  }
  if (m[4]) {
    if (meter) return wrong('AMP7130', `"${text}": a meter changes at once, over is for a tempo.`, 'Write for example meter 7/8 at 9.');
    over = Number(m[4]);
    if (over < 1 || over > LAST_BAR) return wrong('AMP7130', `"${text}" takes a number of bars that does not exist: over goes from 1.`);
  }
  const base = { bar, beat, over, line, column, length: value.length };
  if (meter) {
    const parts = m[1].split('/'), top = Number(parts[0]), bottom = Number(parts[1]);
    if (parts.length !== 2 || !Number.isInteger(top) || top < 1 || top > 16 || ![2, 4, 8, 16].includes(bottom)) {
      return wrong('AMP1120', `The meter ${m[1]} is not allowed: the top number is 1 to 16 and the bottom number is 2, 4, 8 or 16.`,
        'Write for example meter 7/8 at 9.');
    }
    return { kind: 'meter', ...base, tempo: 0, top, bottom };
  }
  if (!/^[0-9]+(?:\.[0-9]*)?$/.test(m[1]) || Number(m[1]) < range[0] || Number(m[1]) > range[1]) {
    return wrong('AMP1002', `Tempo must be between ${range[0]} and ${range[1]} (found ${m[1]}).`, 'Typical songs sit between 60 and 180.');
  }
  return { kind: 'tempo', ...base, tempo: scaled(m[1], 4), top: 0, bottom: 0 };
}

const problem = (e, message, hint) => ({ code: 'AMP7130', message, hint, line: e.line, column: e.column, length: e.length });
const twice = (e, taken) => problem(e, `"${entryText(e)}" begins where "${taken}" begins already: one ${e.kind} at one place.`,
  'Take one of the two away or give it another bar.');

/** Checks entries against each other: what is kept, in the order of the song, and what is wrong. project: { tempo, meterNumerator, meterDenominator, beatsPerBar }. */
export function checkEntries(read, project, problems = []) {
  const meters = [];
  for (const e of inOrder(read.filter((x) => x.kind === 'meter'))) {
    if (e.bar === 1 && e.top === project.meterNumerator && e.bottom === project.meterDenominator) continue;   // the composition line says it already
    const before = meters.find((k) => k.bar === e.bar);
    const taken = e.bar === 1 ? `meter ${project.meterNumerator}/${project.meterDenominator}` : before && entryText(before);
    if (taken) problems.push(twice(e, taken));
    else meters.push(e);
  }

  const place = (bar, e) => quartersBefore(bar, project, meters) + beatValue(e) - 1;
  const first = Math.floor(project.tempo * 10000 + 0.5);
  const tempos = [];
  let until = 0, last = -1, before = null;
  const rising = read.filter((x) => x.kind === 'tempo').map((e, i) => [e, i]).sort(([a, i], [b, j]) => place(a.bar, a) - place(b.bar, b) || i - j);
  for (const [e] of rising) {
    const at = place(e.bar, e), beats = beatsIn(e.bar, project, meters);
    if (beatValue(e) - 1 >= beats) {
      problems.push(problem(e, `"${entryText(e)}": bar ${e.bar} has ${Number(beats.toFixed(3))} quarter notes.`, 'Beats count from 1 and a beat is a quarter note.'));
    } else if (at === 0 && !e.over) {
      // a value at bar 1 stands on the composition line; the same value once more says nothing new
      if (e.tempo !== first) problems.push(twice(e, `tempo ${tempoText(first)}`));
    } else if (before && at === last) {
      problems.push(twice(e, entryText(before)));
    } else if (at < until - 1e-9) {
      problems.push(problem(e, `"${entryText(e)}" begins while "${entryText(before)}" is still on its way.`,
        'Let it begin at the bar where the change before it ends, or make that one shorter.'));
    } else {
      tempos.push(e);
      before = e;
      last = at;
      until = e.over ? place(e.bar + e.over, e) : at;
    }
  }
  return { entries: inOrder([...meters, ...tempos]), problems };
}

const withoutComment = (line) => {
  let quoted = false;
  for (let i = 0; i < line.length; i++) {
    if (escapes(line, i, quoted)) i++;
    else if (line[i] === '"') quoted = !quoted;
    else if (line[i] === '#' && !quoted) return line.slice(0, i);
  }
  return line;
};

/**
 * Reads the tempo and the meter of a song text with everything that comes later in it. Returns { project, entries, problems, line, block } where project is
 * { tempo, meterNumerator, meterDenominator, beatsPerBar }, line the line of the composition and block { open, close } of a timeline block or null; null for a text
 * without a composition line.
 */
export function readSongTimeline(text, range = TEMPO_RANGE) {
  const lines = String(text ?? '').split('\n').map((l) => l.replace(/\r$/, ''));
  const line = lines.findIndex((l) => SHAPE.test(withoutComment(l).trim()));
  if (line < 0) return null;
  const raw = withoutComment(lines[line]), shape = SHAPE.exec(raw.trim());
  const from = raw.indexOf('{', raw.indexOf(shape[1]) + shape[1].length) + 1;
  const body = shape[2];
  const project = { tempo: 92, meterNumerator: 4, meterDenominator: 4, beatsPerBar: 4 };
  let onLine = [];
  for (const m of body.matchAll(LATER)) {
    const column = from + m.index + m[0].length - m[3].length;
    if (m[3].includes('a')) {
      onLine.push({ key: m[2], value: m[3], line, column });
    } else if (m[2] === 'tempo') {
      if (Number(m[3]) >= range[0] && Number(m[3]) <= range[1]) project.tempo = Number(m[3]);
    } else {
      const [top, bottom] = m[3].split('/').map(Number);
      if (Number.isInteger(top) && top >= 1 && top <= 16 && [2, 4, 8, 16].includes(bottom)) {
        Object.assign(project, { meterNumerator: top, meterDenominator: bottom, beatsPerBar: (4 * top) / bottom });
      }
    }
  }
  const problems = [];
  let block = null;
  const inBlock = [];
  const open = lines.findIndex((l, i) => i > line && /^timeline\s*\{$/.test(withoutComment(l).trim()));
  for (let i = open + 1; open >= 0 && i < lines.length; i++) {
    const row = withoutComment(lines[i]), bare = row.trim();
    if (bare === '}') { block = { open, close: i }; break; }
    if (!bare) continue;
    const m = ENTRY.exec(bare);
    if (m) inBlock.push({ key: m[1], value: m[2], line: i, column: row.length - row.trimStart().length + bare.indexOf(m[2], m[1].length) });
    else problems.push({ code: 'AMP7130', message: 'This line does not belong in the timeline block.', hint: HOW, line: i, column: 0, length: row.length });
  }
  if (onLine.length && block) {
    problems.push({ code: 'AMP7131', message: 'The composition line has later tempos or meters too.',
      hint: 'Keep them on the composition line or in the timeline block, not in both.', line: open, column: 0, length: lines[open].length });
  }
  if (!onLine.length) onLine = inBlock;
  const read = onLine.map((w) => readOne(w, range, problems)).filter(Boolean);
  const { entries } = checkEntries(read, project, problems);
  return { project, entries, problems, line, block };
}
