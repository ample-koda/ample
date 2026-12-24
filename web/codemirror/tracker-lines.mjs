// The colours of a module text, line by line: a source { } of a tracker block, or a whole .ampletracker file. An editor has the text a line at a
// time, so this reads one line and keeps what is open behind it. The tracker itself says what a word means (web/lib/tracker/text/text-tokens.mjs);
// this gives the same kinds for every text that reads, and tools/tracker-colours.test.mjs compares the two.
// src/Ample.Language/Highlighting/TrackerLines.cs is its twin (AMPLE Studio, Visual Studio, the language server): change both.
import { TextWords } from '../lib/tracker/text/text-words.mjs';

const STATEMENTS = new Set([...TextWords.Statements, ...TextWords.SongKeys]);
// statements that end one in front of them that was never closed, when they stand at the margin
const ENDERS = new Set(['pattern', 'instrument', 'sequence', 'sample', 'channel', 'message', 'macros', 'chunk', 'history', 'tracker']);
const DATA = new Set(['chunk', 'midi-map']);
const HEX_PLACES = new Set(['sample', 'plugin', 'macros', 'origin']);
const OPTIONS = new Set([
  ...TextWords.All.map((w) => w.name), ...TextWords.Flags, ...TextWords.Flags.map((f) => `no-${f}`),
  ...['Formats', 'Pitches', 'Tempos', 'Mixes', 'Resamplings', 'Ramps', 'NewNotes', 'Checks', 'Actions', 'Velocities', 'PluginVolumes', 'Waves', 'Storages',
    'Places', 'Tunings', 'Globals', 'Routings'].flatMap((list) => TextWords[list]),
]);
const NOTE = /^(?:[A-Ga-g][-#][0-9]|===|\^\^\^|~~~|\.\.\.|PCs?)$/;
const NUMBER = /^[+-]?[0-9]/;
const HEX = /^[0-9A-Fa-f]+$/;

/** What is open before the first line of a module. */
export const trackerLineState = () => ({ depth: 0, section: '', data: false });

const isSpace = (c) => c === ' ' || c === '\t' || c === '\r' || c === '\uFEFF';
const hexPairAt = (line, at) => /^[0-9A-Fa-f]{2}(?:[\s|]|$)/.test(line.slice(at));

/** Behind the closing quote, or the end of the line. */
function quoteEnd(line, start) {
  for (let i = start + 1; i < line.length; i++) {
    if (line[i] === '\\') i++;
    else if (line[i] === '"') return i + 1;
  }
  return line.length;
}

function kindOf(place, word) {
  if (place === 'profile') return /^[+-]?[a-z]/i.test(word) ? 'option' : 'number';
  if (OPTIONS.has(word)) return 'option';
  if (word[0] === '#') return 'number';
  if (NOTE.test(word.split('..')[0] || word)) return 'note';
  if (NUMBER.test(word) || word === '+' || word === '-') return 'number';
  return HEX_PLACES.has(place) && HEX.test(word) ? 'number' : null;
}

/**
 * Reads one line. It gives the words as { from, to, kind } and changes the state to what is open behind the line.
 * @param {string} line the line without its line feed
 * @param {{ depth: number, section: string, data: boolean }} state what is open before it
 * @param {number} margin how far the text of the module stands from the left: 0 in a file
 */
export function trackerLine(line, state, margin = 0) {
  const words = [];
  const add = (from, to, kind) => { if (to > from && kind) words.push({ from, to, kind }); };
  let p = 0;
  while (p < line.length && isSpace(line[p])) p++;
  if (p === line.length) return words;
  const name = /^[A-Za-z0-9-]*/.exec(line.slice(p))[0];
  if (state.depth > 0 && p <= margin && ENDERS.has(name)) { state.depth = 0; state.data = false; }
  if (state.depth > 0 && line[p] === '|') { add(p, line.length, 'text'); return words; }
  let first = false;
  if (state.depth === 0 && line[p] !== '#') { state.section = name; state.data = false; first = true; }
  let before = '';
  while (p < line.length) {
    if (state.depth > 0 && state.section === 'pattern') return rowOf(line, p, state, add, words);
    const start = p, c = line[p];
    if (c === '#' && !/^#[0-9A-Fa-f]{6}(?:\s|$)/.test(line.slice(p))) { add(p, line.length, 'comment'); return words; }
    if (c === '"') { p = quoteEnd(line, p); add(start, p, 'text'); before = ''; }
    else if ('{}|='.includes(c)) {
      p++;
      add(start, p, 'punctuation');
      if (c === '{') { state.depth++; state.data = DATA.has(state.section) || (state.section === 'plugin' && before === 'data'); }
      if (c === '}') { state.depth = Math.max(0, state.depth - 1); state.data = false; }
      before = c;
    } else {
      while (p < line.length && !isSpace(line[p]) && !'{}|="'.includes(line[p])) p++;
      const word = line.slice(start, p);
      if (first) add(start, p, STATEMENTS.has(word) ? 'keyword' : null);
      else if (state.data) add(start, p, 'text');
      else add(start, p, before === '=' && word.length === 64 ? 'number' : kindOf(state.section, word));
      before = word;
    }
    first = false;
    while (p < line.length && isSpace(line[p])) p++;
  }
  return words;
}

/** The rest of a line inside a pattern: a row number, then cells of a channel, a note, an instrument, a volume and an effect between bars. */
function rowOf(line, from, state, add, words) {
  const KINDS = ['number', 'note', 'instrument', 'volume', 'effect'];
  let p = from, column = -1;
  while (p < line.length) {
    const start = p, c = line[p];
    if (c === '}') { state.depth--; add(p, p + 1, 'punctuation'); p++; column = -1; if (state.depth <= 0) { state.depth = 0; break; } }
    else if (c === '|') { p++; column = 0; add(start, p, 'punctuation'); }
    else if (c === '#' && !(column === 4 && hexPairAt(line, p + 1))) { add(p, line.length, 'comment'); return words; }
    else {
      while (p < line.length && !isSpace(line[p]) && line[p] !== '|' && line[p] !== '}') p++;
      add(start, p, column < 0 ? 'number' : line.slice(start, p) === '*' ? 'punctuation' : KINDS[column] ?? null);
      column++;
    }
    while (p < line.length && isSpace(line[p])) p++;
  }
  const rest = line.indexOf('#', p);
  if (state.depth === 0 && rest >= 0) add(rest, line.length, 'comment');
  return words;
}

/** Whether a line is the first one of a module file: tracker and the version of the text, with no block behind it. */
export const isTrackerFirstLine = (line) => /^\uFEFF?\s*tracker\s+[0-9]+\s*(?:#[^\n]*)?$/.test(line);

/** The kinds of a module text as kinds of a song (spec/highlighting.json): a note stands out as a type does, an effect as an operator. */
const KIND_OF = {
  keyword: 'keyword', option: 'parameter', number: 'number', text: 'text', comment: 'comment', punctuation: 'punctuation',
  note: 'type', instrument: 'name', volume: 'port', effect: 'operator',
};

/**
 * What a line starts in when a song holds the text of a module, or a file is one: whether a line that says something was read, whether the whole file is a module,
 * the indents (and one more) of the open tracker block and its source, and what is open in the module.
 */
export const trackerState = () => ({ started: false, file: false, block: 0, source: 0, ...trackerLineState() });

/**
 * Takes a line when it belongs to a module: a whole file that starts with tracker 1, or the lines behind source { in a tracker block. It gives the pieces of the
 * line as [start, length, kind], or null for a line of the song, and changes the state to what the next line starts in.
 */
export function takeTrackerLine(line, state) {
  const text = line.trim();
  if (!text) return state.file || state.source > 0 ? [] : null;
  const own = line.length - line.trimStart().length;
  const words = (margin) => trackerLine(line, state, margin).map((w) => [w.from, w.to - w.from, KIND_OF[w.kind]]);
  if (state.source > 0) {
    const indent = state.source - 1;
    if (own > indent || (own === indent && text !== '}')) return words(indent + 2);
    Object.assign(state, { source: 0, ...trackerLineState() });
  }
  if (!state.started && text[0] !== '#') { state.started = true; state.file = isTrackerFirstLine(line); }
  if (state.file) return words(0);
  if (state.block === 0) { if (text.startsWith('tracker ') && text.endsWith('{')) state.block = own + 1; }
  else if (text === '}' && own < state.block) state.block = 0;
  else if (text === 'source {') state.source = own + 1;
  return null;
}
