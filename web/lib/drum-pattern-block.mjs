// The expanded drum pattern of a drums block (ample 2): pattern { ... } with one voice per line, the steps in groups and the options as words.
// Twin of src/Ample.Language/DrumPatternBlock.cs; the shared table spec-tests/drum-pattern-block/cases.json runs both. Pure: no DOM, no store.
import { parseGridLenient } from './drum-grid.mjs';
import { escapesFrom4 } from './quotes.mjs';

export const DOUBLE_BAR = 'AMP1145';
export const UNREADABLE = 'AMP1146';
export const NEEDS_AMPLE_2 = 'AMP1148';

/** The options of a voice: the word of the expanded form, the letter of the compact form, the unit (null: none). */
export const OPTIONS = [
  { word: 'level', letter: 'l', unit: 'dB' },
  { word: 'pan', letter: 'p', unit: null },
  { word: 'swing', letter: 's', unit: '%' },
  { word: 'tune', letter: 't', unit: 'st' },
  { word: 'muted', letter: 'm', unit: null },
];

const STEP_CHARS = 'xXo0123456789.fr<>?_%+-';
const isOption = (word) => OPTIONS.some((o) => o.word === word);
const stepGroup = (word) => word.length > 0 && [...word].every((c) => STEP_CHARS.includes(c));
const voiceName = (word) => /^[A-Za-z][A-Za-z0-9_-]*$/.test(word) && !isOption(word);
const isNumber = (s) => /^[+-]?\d+(\.\d+)?$/.test(s);
const wordChar = (c) => /[\p{L}\p{N}]/u.test(c);

/** The text without a trailing comment: a # outside quotes that does not follow a letter or a digit (Comments.WithoutTrailing). */
export function withoutComment(text) {
  let quoted = false;
  for (let k = 0; k < text.length; k++) {
    if (escapesFrom4(text, k, quoted)) { k++; continue; }
    if (text[k] === '"') quoted = !quoted;
    else if (!quoted && text[k] === '#' && !(k > 0 && wordChar(text[k - 1]))) return text.slice(0, k).trimEnd();
  }
  return text;
}

/** Whether a line carries a comment to keep: any but the beat ruler (DrumPatternBlock.HasComment). */
export const hasComment = (line) => {
  const text = String(line ?? '');
  return withoutComment(text) !== text && !/^\s*#[\d ]*$/.test(text);   // the beat ruler (# 1 2 3 4) is written again by expandPattern
};

/** The compact text of a whole expanded pattern, opener and closing brace included; null when it does not read or a line has a comment. */
export const collapseBlock = (block) => block.length < 2 || block.some(hasComment) ? null : collapsePattern(block.slice(1, -1));

/** Whether a line opens an expanded pattern (pattern {, a comment after it allowed). */
export const isOpener = (line) => withoutComment(String(line ?? '').trim()) === 'pattern {';

function tokens(text, from, to) {
  const list = [];
  let k = from;
  while (k < to) {
    if (/\s/.test(text[k])) { k++; continue; }
    const s = k;
    if (text[k] === '|') k++;
    else while (k < to && !/\s/.test(text[k]) && text[k] !== '|') k++;
    list.push({ text: text.slice(s, k), start: s, end: k });
  }
  return list;
}

// each ;-separated piece of the code part of a line: [from, to)
function pieces(text) {
  const out = [];
  let start = 0;
  for (let k = 0; k <= text.length; k++) {
    if (k < text.length && text[k] !== ';') continue;
    out.push([start, k]);
    start = k + 1;
  }
  return out;
}

function voice(text, from, to, line, problems) {
  const t = tokens(text, from, to);
  if (!t.length) return null;
  const head = t[0];
  if (!voiceName(head.text)) { problems.push({ line, start: head.start, end: head.end, code: UNREADABLE, fix: null }); return null; }
  let steps = '', ok = true, groups = 0, k = 1;
  while (k < t.length && !isOption(t[k].text)) {
    if (t[k].text === '|') {
      let run = k;
      while (run + 1 < t.length && t[run + 1].text === '|') run++;
      const between = groups > 0 && run + 1 < t.length && !isOption(t[run + 1].text);
      if (run > k) problems.push({ line, start: t[k].start, end: t[run].end, code: DOUBLE_BAR, fix: '|' });
      else if (!between) { problems.push({ line, start: t[k].start, end: t[k].end, code: UNREADABLE, fix: null }); ok = false; }
      k = run + 1;
      continue;
    }
    if (!stepGroup(t[k].text)) { problems.push({ line, start: t[k].start, end: t[k].end, code: UNREADABLE, fix: null }); ok = false; }
    else { steps += t[k].text; groups++; }
    k++;
  }
  if (groups === 0 && ok) { problems.push({ line, start: head.start, end: head.end, code: UNREADABLE, fix: null }); ok = false; }
  const options = [], seen = new Set();
  while (k < t.length) {
    const w = t[k++], option = OPTIONS.find((o) => o.word === w.text);
    if (!option) { problems.push({ line, start: w.start, end: w.end, code: UNREADABLE, fix: null }); ok = false; continue; }
    if (seen.has(w.text)) { problems.push({ line, start: w.start, end: w.end, code: UNREADABLE, fix: null }); ok = false; }
    seen.add(w.text);
    if (option.letter === 'm') { options.push('m'); continue; }
    if (k >= t.length || isOption(t[k].text) || t[k].text === '|') { problems.push({ line, start: w.start, end: w.end, code: UNREADABLE, fix: null }); ok = false; continue; }
    const value = t[k++];
    let number = value.text, end = value.end;
    if (option.unit && number.length > option.unit.length && number.endsWith(option.unit)) number = number.slice(0, -option.unit.length);
    else if (option.unit && k < t.length && t[k].text === option.unit) end = t[k++].end;
    if (!isNumber(number)) { problems.push({ line, start: value.start, end, code: UNREADABLE, fix: null }); ok = false; continue; }
    options.push(option.letter + number);
  }
  return ok ? `${head.text}:${steps}${options.length ? '@' + options.join(',') : ''}` : null;
}

/** Reads the lines between pattern { and } into the compact text: { compact, problems } ({ line, start, end, code, fix }; a voice with a problem is left out). */
export function readPattern(lines) {
  const problems = [], lanes = [];
  (lines ?? []).forEach((raw, n) => {
    const text = withoutComment(String(raw ?? ''));
    for (const [from, to] of pieces(text)) {
      const lane = voice(text, from, to, n, problems);
      if (lane) lanes.push(lane);
    }
  });
  return { compact: lanes.join(' '), problems };
}

/** The compact text of the lines when they read without a problem (collapse), else null. */
export function collapsePattern(lines) {
  if (lines.some(hasComment)) return null;   // one line has no place for a comment: refuse instead of dropping it
  const { compact, problems } = readPattern(lines);
  return problems.length === 0 && compact.length > 0 ? compact : null;
}

// a lane of the compact text: { voice, steps (texts), hits (booleans), options (words) }, or null when the expanded form cannot carry it as written
function lane(text) {
  const colon = text.indexOf(':');
  if (colon <= 0 || !voiceName(text.slice(0, colon))) return null;
  const rest = text.slice(colon + 1), at = rest.indexOf('@'), grid = at < 0 ? rest : rest.slice(0, at);
  if (!stepGroup(grid)) return null;
  const parsed = parseGridLenient(grid), steps = parsed.map((s) => s.text);
  if (steps.join('') !== grid) return null;
  const words = [], seen = new Set();
  for (const option of at < 0 ? [] : rest.slice(at + 1).split(',')) {
    const o = OPTIONS.find((x) => option.length > 0 && x.letter === option[0]);
    if (!o || seen.has(o.letter)) return null;
    seen.add(o.letter);
    if (o.letter === 'm') { if (option.length !== 1) return null; words.push(o.word); continue; }
    const number = option.slice(1);
    if (!isNumber(number)) return null;
    words.push(`${o.word} ${number}${o.unit === null ? '' : o.unit === '%' ? '%' : ' ' + o.unit}`);
  }
  return { voice: text.slice(0, colon), steps, hits: parsed.map((s) => s.base !== '.'), options: words };
}

function lanesOf(compact) {
  const list = String(compact ?? '').trim().replace(/^"+|"+$/g, '').split(/[ |;]+/).filter(Boolean);
  return list.length ? list : null;
}

function chunk(list, size) {
  const out = [];
  for (let i = 0; i < list.length; i += size) out.push(list.slice(i, i + size).join(''));
  return out;
}

function header(width, nameWidth, beatsInBar) {
  let s = '#', column = nameWidth;
  for (let j = 0; j < width.length; j++) {
    if (s.length >= column) return null;
    s = s.padEnd(column) + String((j % beatsInBar) + 1);
    column += width[j] + 1;
  }
  return s;
}

/**
 * The expanded form of a compact pattern text: pattern {, a header with the beats, one voice per line with a group of steps per beat, the options as words, and }.
 * Null when the text is not voices (beat-A) or holds something the expanded form cannot write as it is.
 */
export function expandPattern(compact, stepsPerBar, beatsPerBar, indent = '  ') {
  const texts = lanesOf(compact);
  if (!texts) return null;
  const lanes = [];
  for (const text of texts) {
    const l = lane(text);
    if (!l || !l.steps.length) return null;
    lanes.push(l);
  }
  const perBeat = stepsPerBar / beatsPerBar, beats = perBeat >= 1 && perBeat === Math.floor(perBeat);
  const size = beats ? perBeat : Math.max(1, stepsPerBar);
  const grouped = lanes.map((l) => chunk(l.steps, size));
  const columns = Math.max(...grouped.map((g) => g.length));
  const width = Array.from({ length: columns }, (_, j) => Math.max(...grouped.filter((g) => g.length > j).map((g) => g[j].length)));
  const nameWidth = Math.max(...lanes.map((l) => l.voice.length)) + 2, inner = indent + '  ';
  const lines = [indent + 'pattern {'];
  const top = beats ? header(width, nameWidth, Math.max(1, Math.trunc(stepsPerBar / size))) : null;
  if (top) lines.push(inner + top);
  lanes.forEach((l, v) => {
    const g = grouped[v];
    let s = inner + l.voice.padEnd(nameWidth);
    g.forEach((group, j) => { s += j < g.length - 1 ? group.padEnd(width[j]) + ' ' : group; });
    for (const option of l.options) s += '  ' + option;
    lines.push(s);
  });
  lines.push(indent + '}');
  return lines;
}

function* gaps(lines) {
  for (let n = 0; n < lines.length; n++) {
    const text = withoutComment(String(lines[n] ?? ''));
    for (const [from, to] of pieces(text)) {
      const t = tokens(text, from, to);
      let last = -1;
      for (let q = 1; q < t.length && !isOption(t[q].text); q++) {
        if (t[q].text === '|') continue;
        if (last >= 0) yield { line: n, start: t[last].end, end: t[q].start };
        last = q;
      }
    }
  }
}

/** Whether a | stands between two step groups of the lines. */
export const usesBars = (lines) => [...gaps(lines)].some((g) => lines[g.line].slice(g.start, g.end).includes('|'));

/** Rewrites what stands between two step groups: a | (bars) or spaces; a line keeps its length, so the header stays over its beats. */
export function withSeparator(lines, bars) {
  const out = [...lines];
  for (const g of [...gaps(lines)].reverse()) {
    const gap = out[g.line].slice(g.start, g.end);
    const made = bars ? (gap.includes('|') ? gap : gap.slice(0, -1) + '|') : gap.replaceAll('|', ' ');
    out[g.line] = out[g.line].slice(0, g.start) + made + out[g.line].slice(g.end);
  }
  return out;
}

/** The hint after a voice of the compact form: "beats 1, 3 · level -2" or "8 hits · pan 20"; null when it is not a voice. */
export function laneHint(text, stepsPerBar, beatsPerBar) {
  const l = lane(String(text ?? ''));
  if (!l) return null;
  const hits = l.hits.flatMap((h, i) => (h ? [i] : []));
  const perBeat = stepsPerBar / beatsPerBar;
  const onBeats = hits.length > 0 && l.steps.length === stepsPerBar && perBeat >= 1 && perBeat === Math.floor(perBeat) && hits.every((i) => i % perBeat === 0);
  const what = !hits.length
    ? 'no hits'
    : onBeats
      ? (hits.length === 1 ? 'beat ' : 'beats ') + hits.map((i) => i / perBeat + 1).join(', ')
      : hits.length === 1 ? '1 hit' : `${hits.length} hits`;
  const options = l.options.map((o) => o.replace(' dB', '').replace(' st', ''));
  return [what, ...options].join(' · ');
}

/** The text of a folded pattern: "pattern 4 voices · 13 hits · 1 bar"; null when the text is not voices. */
export function patternSummary(compact, stepsPerBar) {
  const texts = lanesOf(compact);
  if (!texts) return null;
  let voices = 0, hits = 0, longest = 0;
  for (const text of texts) {
    const l = lane(text);
    if (!l) return null;
    voices++;
    hits += l.hits.filter(Boolean).length;
    longest = Math.max(longest, l.steps.length);
  }
  const per = Math.max(1, stepsPerBar), bars = Math.max(1, Math.ceil(longest / per));
  const count = (n, one) => `${n} ${one}${n === 1 ? '' : 's'}`;
  return `pattern ${count(voices, 'voice')} · ${count(hits, 'hit')} · ${count(bars, 'bar')}`;
}
