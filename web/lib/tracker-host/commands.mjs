// Turns what a person fills in into one command for the text. A value that a field does not take is refused with a reason.
// The twin of src/Ample.Serendipity/Tracker/TrackerCommands.cs. A command is the plain JSON object that TrackerEdit takes.
import { trackerNoteIsParameter } from '../tracker/model/cell.mjs';
import { TrackerSequenceK } from '../tracker/model/pattern.mjs';
import { cellCodec } from '../tracker/text/facade.mjs';
import { isEmptyCell } from './cells.mjs';
import { commandOf, panelOf } from './command-table.mjs';
import { rangeOf, selectionJson } from './grid-model.mjs';
import { panelValues } from './panel-values.mjs';

const shown = (n) => String(Math.round((n ?? 0) * 10000) / 10000);
const inRange = (f, n) => n >= (f.min ?? -2147483648) && n <= (f.max ?? 2147483647);
const numberOf = (text) => (/^[+-]?(\d+\.?\d*|\.\d+)$/.test(text) ? Number(text) : null);
const good = (value) => ({ value, problem: null });
const bad = (problem) => ({ value: null, problem });

/** Reads what stands in a box: { value, problem }; the value is null when an optional field is empty. */
export function readField(field, text = '') {
  const trimmed = text.trim(), title = field.title, range = `from ${shown(field.min)} to ${shown(field.max)}`;
  if (field.optional && trimmed === '') return good(null);
  switch (field.type) {
    case 'int': {
      const n = /^[+-]?\d+$/.test(trimmed) ? Number(trimmed) : NaN;
      return inRange(field, n) ? good(n + 0) : bad(`${title}: a whole number ${range}.`);
    }
    case 'number': {
      const n = numberOf(trimmed);
      return n !== null && inRange(field, n) ? good(n) : bad(`${title}: a number ${range}.`);
    }
    case 'ints': case 'numbers': {
      const whole = field.type === 'ints', list = [];
      for (const part of trimmed.split(/[ ,]/).filter(Boolean)) {
        const n = numberOf(part);
        if (n === null || !inRange(field, n) || (whole && n !== Math.floor(n))) return bad(`${title}: "${part}" is no ${whole ? 'whole number' : 'number'} ${range}.`);
        list.push(n);
      }
      return good(list);
    }
    case 'choice': return field.words.includes(trimmed) ? good(trimmed) : bad(`${title}: ${field.words.join(', ')}.`);
    case 'bool': return trimmed === 'true' || trimmed === 'false' ? good(trimmed === 'true') : bad(`${title}: on or off.`);
    case 'note': {
      const note = cellCodec.noteOf(trimmed);
      return note >= 1 && note <= 120 ? good(trimmed.toUpperCase()) : bad(`${title}: a note from C-0 to B-9, such as C-5 or F#4.`);
    }
    case 'color': return trimmed === '' || /^#[0-9a-fA-F]{6}$/.test(trimmed) ? good(trimmed.toUpperCase()) : bad(`${title}: # and six hex digits, such as #3A8FD0.`);
    case 'path': return trimmed !== '' ? good(trimmed) : bad(`${title}: choose a file.`);
    default: return field.max !== null && text.length > field.max ? bad(`${title}: at most ${field.max} characters.`) : good(field.type === 'lines' ? text : trimmed);
  }
}

function fromContext(name, { grid, sample = 1, slot = 1, tuning = 1, wholeRows = false }) {
  const range = rangeOf(grid);
  if (name === 'sel') return selectionJson(range);
  if (name === 'channels') return wholeRows ? [] : Array.from({ length: range.channel2 - range.channel1 + 1 }, (_, i) => range.channel1 + i);
  return { ...grid, sample, slot, tuning }[name];
}

// what an empty box takes away when it was filled: a number cannot be taken away, so there it leaves the value as it is
const cleared = (field) => ({ text: '', lines: '', color: '', ints: [], numbers: [] }[field.type] ?? null);

/**
 * Makes a command from a menu entry: { command, problem }. values holds the texts of the boxes by field; one that is not there has its start value. before holds what the
 * boxes began with: an optional box that a person emptied takes the text away, one that was empty leaves it as it is.
 */
export function makeCommand(op, context, values, before = {}) {
  const info = commandOf(op);
  if (!info) return { command: null, problem: `There is no command ${op}.` };
  const command = { op };
  for (const field of info.fields) {
    if (field.kind === 'context') { command[field.name] = fromContext(field.name, context); continue; }
    const { value, problem } = readField(field, Object.hasOwn(values, field.name) ? values[field.name] : field.initial);
    if (problem) return { command: null, problem };
    const given = value === null && String(before?.[field.name] ?? '').trim() !== '' ? cleared(field) : value;
    if (given !== null) command[field.name] = given;
  }
  return { command, problem: null };
}

/** Makes the command that changes one value of a side panel: { command, problem }. */
export function setPanelValue(module, place, number, name, text) {
  const panel = panelOf(place), field = panel.fields.find((f) => f.name === name), { value, problem } = readField(field, text);
  if (problem) return { command: null, problem };
  const command = { op: panel.op, ...(panel.key ? { [panel.key]: number } : {}) };
  if (!panel.byWord) return { command: { ...command, [name]: value ?? '' }, problem: null };
  const trimmed = text.trim();
  let word = value === null || trimmed === 'unchanged' ? '' : field.type === 'bool' ? (trimmed === 'true' ? 'on' : 'off')
    : field.type === 'choice' || field.type === 'note' ? trimmed : String(value), key = name;
  if (name.startsWith('vibrato-')) {
    // the four numbers of a vibrato are one statement of the text
    const now = { ...panelValues(module, place, number), [name]: word };
    word = `speed ${now['vibrato-speed']} depth ${now['vibrato-depth']} sweep ${now['vibrato-sweep']} wave ${now['vibrato-wave']}`;
    key = 'vibrato';
  }
  return { command: { ...command, [panel.key ? 'field' : 'key']: key, value: word }, problem: null };
}

/** The question before rows are taken away that hold something; null when nothing is lost. */
export function resizeQuestion(module, pattern, rows, where = 'end') {
  const p = module.patterns[pattern], gone = p ? p.rows - rows : 0;
  if (gone <= 0) return null;
  const from = (where === 'start' ? 0 : rows) * p.channels;
  let lost = 0;
  for (let i = from; i < from + gone * p.channels; i++) if (!isEmptyCell(p.cells[i])) lost++;
  return lost === 0 ? null : `${lost === 1 ? '1 cell' : `${lost} cells`} in the ${gone} rows that go away will be lost. Change the length?`;
}

/** What nothing in the song uses: patterns from 0, samples and instruments from 1, and how many orders stand behind an end mark. */
export function unusedOf(module) {
  const patterns = new Set(), instruments = new Set(), samples = new Set();
  let after = 0;
  for (const { orders } of module.sequences) {
    const end = Array.prototype.indexOf.call(orders, TrackerSequenceK.End);
    if (end >= 0) after += orders.length - end - 1;
    for (const order of end < 0 ? orders : orders.slice(0, end)) patterns.add(order);
  }
  module.patterns.forEach((p, i) => {
    if (!patterns.has(i)) return;
    for (const cell of p.cells) if (cell.instrument !== 0 && !trackerNoteIsParameter(cell.note)) instruments.add(cell.instrument);
  });
  const own = module.instruments.length > 0;
  for (const i of instruments) {
    if (!own) samples.add(i);
    else for (const key of module.instruments[i - 1]?.map ?? []) samples.add(key.sample);
  }
  const numbers = (list, used, from, there) => list.flatMap((thing, i) => (there(thing) && !used.has(i + from) ? [i + from] : []));
  return {
    patterns: numbers(module.patterns, patterns, 0, (p) => p.exists !== false),
    samples: numbers(module.samples, samples, 1, (s) => s.name !== '' || s.frames > 0 || s.opl !== null),
    instruments: own ? numbers(module.instruments, instruments, 1, (i) => i.name !== '' || i.map.length > 0) : [], orders: after,
  };
}
