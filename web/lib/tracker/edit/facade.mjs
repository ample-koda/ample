// The public calls of the edits: the twin of src/Ample.Tracker/Editing/TrackerEdit.cs and TrackerEditCommand.Json.cs, written by hand.
import { trackerCellText, trackerSelection } from '../text/edit-contract.mjs';
import { trackerSampleSourceOf } from '../text/options.mjs';
import { findFields, operations, replaceFields } from './commands.mjs';
import { repairEditsFix } from './repair-edits.mjs';
import { editRunBegin, editRunFinish, editRunOpen } from './run.mjs';
import { PatchList } from './section-lines.mjs';

const Columns = ['note', 'instrument', 'volume', 'effect', 'param'];
const selectionFields = {
  pattern: 'int', row1: 'int', channel1: 'int', column1: 'column', row2: 'int', channel2: 'int', column2: 'column',
};
const cellFields = { pattern: 'int', row: 'int', channel: 'int', text: 'text' };

function wrong(what) { throw new SyntaxError(what); }

const isWhole = (v, low, high) => Number.isInteger(v) && v >= low && v <= high;

function list(value, name, one) {
  if (!Array.isArray(value) && !ArrayBuffer.isView(value)) wrong(`${name} is a list.`);
  return Array.from(value, (v, i) => one(v, `${name}[${i}]`));
}

const kinds = {
  int: (v, name) => (isWhole(v, -2147483648, 2147483647) ? v : wrong(`${name} is a whole number.`)),
  uint: (v, name) => (isWhole(v, 0, 4294967295) ? v : wrong(`${name} is a whole number from 0.`)),
  number: (v, name) => (typeof v === 'number' && Number.isFinite(v) ? v : wrong(`${name} is a number.`)),
  flag: (v, name) => (typeof v === 'boolean' ? v : wrong(`${name} is true or false.`)),
  text: (v, name) => (typeof v === 'string' ? v : wrong(`${name} is a text.`)),
  column: (v, name) => (Columns.includes(v) ? v : wrong(`${name} is one of: ${Columns.join(', ')}.`)),
  ints: (v, name) => list(v, name, kinds.int),
  numbers: (v, name) => list(v, name, kinds.number),
  cells: (v, name) => list(v, name, (cell, at) => complete(cell, cellFields, at)),
  selection: (v, name) => complete(v, selectionFields, name),
  find: (v, name) => complete(v, findFields, name),
  replace: (v, name) => complete(v, replaceFields, name),
};

const defaults = { null: null, '[]': [], true: true, false: false };
const defaultOf = (word) => {
  if (word in defaults) return Array.isArray(defaults[word]) ? [] : defaults[word];
  return word[0] === "'" ? word.slice(1, -1) : Number(word);
};

// A field that is left out gets its default, one that has none has to be there, and one that nobody knows is a mistake.
function complete(value, fields, name) {
  if (value === null || typeof value !== 'object' || Array.isArray(value)) wrong(`${name} is an object.`);
  for (const key of Object.keys(value)) if (key !== 'op' && !Object.hasOwn(fields, key)) wrong(`${name} has no field ${key}.`);
  const made = {};
  for (const [key, how] of Object.entries(fields)) {
    const [kind, word] = how.split(' = '), given = value[key];
    if (given === undefined) made[key] = word === undefined ? wrong(`${name} needs the field ${key}.`) : defaultOf(word);
    else if (given === null) made[key] = kind.endsWith('?') ? null : wrong(`${name}: ${key} cannot be null.`);
    else made[key] = kinds[kind.replace('?', '')](given, `${name}: ${key}`);
  }
  return made;
}

/** A command with every field in it, checked. Throws a SyntaxError for what is no command. */
function checked(command) {
  if (command === null || typeof command !== 'object' || typeof command.op !== 'string') wrong('A command is an object with its op.');
  if (!Object.hasOwn(operations, command.op)) wrong(`There is no operation ${command.op}.`);
  return { op: command.op, ...complete(command, operations[command.op].fields, command.op) };
}

const inner = (s) => (s === null ? null : trackerSelection(
  s.pattern, s.row1, s.channel1, Columns.indexOf(s.column1), s.row2, s.channel2, Columns.indexOf(s.column2)));

// What the edits work with: columns as numbers, cells as records.
function prepared(command) {
  const made = { ...command };
  if (made.sel) made.sel = inner(made.sel);
  if (made.cells) made.cells = made.cells.map((c) => trackerCellText(c.pattern, c.row, c.channel, c.text));
  return made;
}

function apply(text, command, samples = () => null) {
  if (typeof text !== 'string') throw new TypeError('The text of a tracker module is a string.');
  const c = prepared(checked(command)), files = trackerSampleSourceOf(samples);
  let state, patches = [];
  if (c.op === 'fix') {
    state = editRunOpen(text, files);
    repairEditsFix(state, patches, files, c.code, c.line);
  } else {
    state = editRunBegin(text, files);
    if (!state.refused) operations[c.op].run(state, c);
    if (!state.refused) patches = editRunFinish(state);
  }
  if (state.refused) return { patches: [], files: [], issues: [...state.issues], selection: null };
  return { patches, files: state.files.map((f) => ({ path: f.path, bytes: f.bytes })), issues: [...state.issues], selection: state.selection };
}

export const trackerEdit = Object.freeze({
  // The names of the operations, and the fields that each has: { set: { pattern: 'int', … } }.
  operations: Object.freeze(Object.fromEntries(Object.entries(operations).map(([name, o]) => [name, Object.freeze({ ...o.fields })]))),
  // { patches: [{ start, length, replacement }], files: [{ path, bytes }], issues, selection }. samples(path) gives the WAV file of a path,
  // as a Uint8Array or as { wav, sha256 }, or null.
  apply,
  patched: (text, patches) => PatchList.patched(text, patches),
  // A command as JSON, without the fields that are null.
  commandToJson: (command) => JSON.stringify(Object.fromEntries(Object.entries(checked(command)).filter(([, v]) => v !== null))),
  // A command from JSON, with every field in it.
  commandFromJson: (json) => checked(JSON.parse(json)),
});
