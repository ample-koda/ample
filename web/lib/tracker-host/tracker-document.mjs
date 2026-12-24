// A module as the editors have it: the text of an .ampletracker, the source { } of a block in a song, or a module file that is only looked at. It turns a command into
// changes of the text that is really open, and an issue of the core into a line of it. It never changes: an edit gives a new one.
// The twin of src/Ample.Engine/Tracker/TrackerDocument.cs. Reading and the edits of the core come from the caller, so that the page can run them in a worker.
import { bakeFill, fillStatements, fillsTouching, hasFill, renumberFills } from './fill.mjs';
import { findEmbedded } from './embedded-text.mjs';
import { followNumbers, followPatches } from './block-follow.mjs';
import { folderOf } from './paths.mjs';
import { COLUMN_WORDS } from './grid-model.mjs';

/** What the editor says after a change in a file that the lists of a song cannot follow (elsewhere of an edit). */
export const LOOK_AT_SONGS = 'Songs that play this file keep their own lanes, mute, solo and subsong: check them.';

const refused = (problem) => ({ patches: [], files: [], issues: [], selection: null, problem });
const NEW_NUMBERS = new Set(['pattern-delete', 'pattern-split', 'pattern-join', 'pattern-duplicate', 'pattern-resize', 'patterns-renumber', 'patterns-remove-unused',
  'make-unique', 'clean-up', 'convert-format', 'find-replace', 'instrument-move', 'modulate-to-instruments', 'channel-duplicate']);
const FAR = 2147483647;

// the core never sees a fill line: it gets spaces in its place, so every other place stays the same
function withoutFills(text) {
  const fills = new Set(fillStatements(text).map((f) => f.line));
  return text.split('\n').map((line, i) => (fills.has(i) ? line.replace(/[^\r]/g, ' ') : line)).join('\n');
}

// a command that moves or numbers what a fill line makes needs plain rows
function fillProblem(text, command, module) {
  const bake = 'A fill line makes these notes. Bake it first, then change the notes.';
  const touches = (pattern, rows, channels) => fillsTouching(text, pattern, rows, channels).size > 0;
  if (command.op === 'set' || command.op === 'type-note') {
    return touches(command.pattern, [command.row, command.row], [command.channel, command.channel]) ? bake : null;
  }
  if (command.op === 'set-many') return command.cells.some((c) => touches(c.pattern, [c.row, c.row], [c.channel, c.channel])) ? bake : null;
  if (command.op === 'insert-row' || command.op === 'delete-row') {
    const channels = command.channels.length ? [Math.min(...command.channels), Math.max(...command.channels)] : [1, FAR];
    return touches(command.pattern, [command.row, FAR], channels) ? bake : null;
  }
  if (command.op === 'paste') return touches(command.pattern, [command.row, FAR], [command.channel, module.channels.length]) ? bake : null;
  if (NEW_NUMBERS.has(command.op) || (command.op === 'pattern-add' && command.at !== undefined && command.at !== null)) {
    return 'Bake the fill lines first: this gives patterns other numbers or rows.';
  }
  const s = command.sel;
  return s && touches(s.pattern, [s.row1, s.row2], [s.channel1, s.channel2]) ? bake : null;
}

/** The one change that makes one text of another, on whole lines: what is equal at both ends stays. */
export function textDifference(before, after) {
  const most = Math.min(before.length, after.length);
  let same = 0, tail = 0;
  while (same < most && before[same] === after[same]) same++;
  same = same === 0 ? 0 : before.lastIndexOf('\n', same - 1) + 1;
  while (tail < most - same && before[before.length - tail - 1] === after[after.length - tail - 1]) tail++;
  while (tail > 0 && tail < before.length && before[before.length - tail - 1] !== '\n') tail--;
  return { start: same, length: before.length - same - tail, replacement: after.slice(same, after.length - tail) };
}

// the difference reaches from the first fill line to the last; rows between them are left alone
function fillPatches(text, channel) {
  const change = textDifference(text, renumberFills(text, (p) => p, channel));
  if (change.length === 0 && change.replacement === '') return [];
  const before = text.slice(change.start, change.start + change.length).split('\n'), after = change.replacement.split('\n');
  if (before.length !== after.length) return [change];
  const patches = [];
  let at = change.start;
  before.forEach((line, i) => {
    if (line !== after[i]) patches.push({ start: at, length: line.length, replacement: after[i] });
    at += line.length + 1;
  });
  return patches;
}

// two lists of changes by place; null when two of them touch the same text
function joined(patches, more) {
  const all = [...patches, ...more].sort((a, b) => a.start - b.start);
  return all.some((p, i) => i > 0 && p.start < all[i - 1].start + all[i - 1].length) ? null : all;
}

/** A text with sorted changes in it. */
export function patched(text, patches) {
  let result = '', at = 0;
  for (const p of patches) { result += text.slice(at, p.start) + p.replacement; at = p.start + p.length; }
  return result + text.slice(at);
}

/** A selection of the core (columns as words or numbers) as the grid keeps it. */
export const gridSelection = (s) => {
  const column = (c) => (typeof c === 'number' ? c : COLUMN_WORDS.indexOf(c));
  return s ? { ...s, column1: column(s.column1), column2: column(s.column2) } : null;
};

class TrackerDocument {
  constructor(host, headerLine, folder, part, text, load, isText) {
    // load: { module, fill, issues, message } as the reader gives it; module is null while the text cannot be read
    Object.assign(this, { host, headerLine, folder, part, text, load, isText });
    Object.freeze(this);
  }

  get module() { return this.load.module; }

  /** The line of the host text (from 0) that an issue of the core is about, or -1. */
  lineOf(issue) {
    const line = issue.place.line - 1;
    if (line < 0) return -1;
    return (this.load.fill?.lines[line]?.line ?? line) + (this.part?.firstLine ?? 0);
  }

  /** Works out what a command changes: { patches, files, issues, selection, problem }. edit is trackerEdit of the core. */
  apply(command, edit, samples) {
    if (!this.isText) return refused('This is the original file. Make it editable first.');
    const { text, module, part } = this, fills = hasFill(text), blocked = fills && module ? fillProblem(text, command, module) : null;
    if (blocked) return refused(blocked);
    const result = edit.apply(fills ? withoutFills(text) : text, command, samples), selection = gridSelection(result.selection);
    if (result.patches.length === 0 && result.files.length === 0) {
      return { patches: [], files: [], issues: result.issues, selection, problem: result.issues.find((i) => i.severity === 2)?.message ?? null };
    }
    const numbers = module ? followNumbers(command, module) : null;
    let patches = result.patches;
    if (fills && numbers) patches = joined(patches, fillPatches(text, numbers.channel));
    if (!patches) return refused('Bake the fill lines first: they stand where this changes the text.');
    if (part) patches = part.toSong(patches);
    if (part && numbers) patches = joined(patches, followPatches(this.host, this.headerLine, numbers));
    if (!patches) return refused('The lists of the block could not follow this change.');
    const files = result.files.map((f) => ({ path: this.folder ? `${this.folder}/${f.path}` : f.path, bytes: f.bytes }));
    return { patches, files, issues: result.issues, selection, problem: null, elsewhere: !part && numbers?.moves === true };
  }

  /** Writes the notes of fill lines out as plain rows; lines is a Set of lines of the tracker text, or null for all. */
  bake(lines, song) {
    if (!this.isText || !hasFill(this.text)) return refused('There is no fill line here.');
    const made = bakeFill(this.text, song, lines), wrong = made.issues.find((i) => i.severity === 'error');
    if (wrong) return refused(wrong.message);
    const patches = [textDifference(this.text, made.text)];
    return { patches: this.part ? this.part.toSong(patches) : patches, files: [], issues: [], selection: null, problem: null };
  }

  /** The host text with changes in it. */
  patched(patches) { return patched(this.host, patches); }
}

/** A tracker file that is open as text. */
export const documentOfFile = (text, path, load) => new TrackerDocument(text, -1, folderOf(path), null, text, load, true);

/** The source of a block in a song; headerLine is the line of the block, from 0. Null when the block has no source. read(text) gives the load. */
export function documentOfBlock(song, headerLine, read) {
  const part = findEmbedded(song, headerLine, 'source');
  return part ? new TrackerDocument(song, headerLine, '', part, part.text, read(part.text), true) : null;
}

/** A module file, to look at and to play. */
export const documentOfModule = (path, load) => new TrackerDocument('', -1, folderOf(path), null, '', load, false);
