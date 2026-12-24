// The twin of src/Ample.Tracker/Editing/CellEdits.cs: the same names, the same order of work, the same bits.
import { numText } from '../foundations/num.mjs';
import { TrackerEffect, VolumeCommand, trackerCell, trackerNoteIsNote, trackerNoteIsParameter } from '../model/cell.mjs';
import { TrackerPlaceK } from '../model/enums.mjs';
import { cellBlocksRead } from '../text/cell-blocks.mjs';
import { cellTextIsEmpty, cellTextNoteOf, cellTextRead, cellTextWrite } from '../text/cell-text.mjs';
import { trackerSelection } from '../text/edit-contract.mjs';
import { Word, WordKind } from '../text/lexer.mjs';
import { TrackerColumn } from '../text/options.mjs';

// Changes single cells, and blocks that are pasted.
export const CellEdits = {
  // A cell with nothing in it.
  Nothing: trackerCell(0, 0, VolumeCommand.None, 0, TrackerEffect.None, 0),
};

// A place for a sentence.
export function cellEditsAt(pattern, row, channel) { return ({ ...TrackerPlaceK.None, pattern, row, channel }); }

export function cellEditsWords(text) {
  let words = [];
  for (const part of text.split(' ')) {
    if (part.length > 0) words.push(new Word(WordKind.Word, 0, 0, part, false));
  }

  return words;
}

// A cell of its text; null and refused when it is not good.
export function cellEditsRead(state, text, place) {
  let words = cellEditsWords(text);
  let read = cellTextRead(words, 0, words.length, state.format);
  if (read.code.length === 0) return read.cell;
  state.refuse('AMP7093', read.message, place);
  return null;
}

export function cellEditsIsThere(state, pattern, row, channel) {
  let p = state.pattern(pattern);
  return p !== null && state.hasRow(p, row) && state.hasChannel(channel);
}

export function cellEditsColumn(text, now, nothing) { return text === null ? now : text.trim().length === 0 ? nothing : text.trim(); }

// Sets columns of a cell; null leaves one, an empty text clears it.
export function cellEditsSet(state, pattern, row, channel, note, instrument, volume, effect) {
  if (!cellEditsIsThere(state, pattern, row, channel)) return;
  let p = state.now.patterns[pattern];
  let at = row * p.channels + channel - 1;
  let now = p.cells[at];
  let columns = ['...', '..', '...', '...'];
  let words = cellEditsWords(cellTextWrite(now, state.format));
  for (let i = 0; i < words.length; i++) columns[i] = words[i].value;
  let asked = note === null ? now.note : cellTextNoteOf(cellEditsColumn(note, '...', '...'));
  if (note !== null && trackerNoteIsParameter((Math.max(0, asked) & 255)) !== trackerNoteIsParameter(now.note)) {
    // The numbers of a parameter cell mean something else than the columns of a note.
    columns = ['...', '..', '...', '...'];
  }

  let text = `${cellEditsColumn(note, columns[0], '...')} ${cellEditsColumn(instrument, columns[1], '..')} ${cellEditsColumn(volume, columns[2], '...')} ${cellEditsColumn(effect, columns[3], '...')}`;
  let made = cellEditsRead(state, text, cellEditsAt(pattern, row, channel));
  if (made === null) return;
  let cells = [...p.cells];
  cells[at] = made;
  state.setCells(pattern, cells);
}

// Sets whole cells.
export function cellEditsSetMany(state, all) {
  for (let i = 0; i < all.length && !state.refused; i++) {
    if (!cellEditsIsThere(state, all[i].pattern, all[i].row, all[i].channel)) return;
    let made = cellEditsRead(state, all[i].text, cellEditsAt(all[i].pattern, all[i].row, all[i].channel));
    if (made === null) return;
    let p = state.now.patterns[all[i].pattern];
    let cells = [...p.cells];
    cells[all[i].row * p.channels + all[i].channel - 1] = made;
    state.setCells(all[i].pattern, cells);
  }
}

// Writes a note as a keyboard gives it and moves on.
export function cellEditsType(state, pattern, row, channel, note, instrument, volume, jump) {
  if (!state.within('The instrument', instrument, 0, 255)) return;
  let n = cellTextNoteOf(note.trim());
  if (n < 1 || trackerNoteIsParameter((n & 255))) {
    state.bad(`${note} is no note. Notes are C-0 to B-9, === is key off, ^^^ cut, ~~~ fade.`);
    return;
  }

  let real = trackerNoteIsNote((n & 255));
  cellEditsSet(state, pattern, row, channel, note, real && instrument > 0 ? numText(instrument) : null, volume, null);
  if (state.refused) return;
  let next = Math.min(state.now.patterns[pattern].rows - 1, Math.max(0, row + jump));
  state.selection = trackerSelection(pattern, next, channel, TrackerColumn.Note, next, channel, TrackerColumn.Note);
}

// Whether a pasted column goes in: overwrite always, mix only where nothing is, mix-it where something is pasted.
export function cellEditsGoes(mode, under, over) { return mode === 'mix' ? !under : mode !== 'mix-it' || over; }

// A cell with columns of another one over it.
export function cellEditsOver(under, over, fields, mode) {
  if (trackerNoteIsParameter(under.note) || trackerNoteIsParameter(over.note)) {
    // The columns of a parameter belong together.
    let whole = fields.includes('n') && cellEditsGoes(mode, !cellTextIsEmpty(under), !cellTextIsEmpty(over));
    return whole ? over : under;
  }

  let note = fields.includes('n') && cellEditsGoes(mode, under.note !== 0, over.note !== 0);
  let instrument = fields.includes('i') && cellEditsGoes(mode, under.instrument !== 0, over.instrument !== 0);
  let volume = fields.includes('v') && cellEditsGoes(mode, under.volumeCommand !== VolumeCommand.None,
    over.volumeCommand !== VolumeCommand.None);
  let hasUnder = under.effect !== TrackerEffect.None || under.param !== 0,
    hasOver = over.effect !== TrackerEffect.None || over.param !== 0;
  let effect = fields.includes('e') && cellEditsGoes(mode, hasUnder, hasOver), param = fields.includes('p') && cellEditsGoes(mode,
    hasUnder, hasOver);
  return trackerCell(note ? over.note : under.note, instrument ? over.instrument : under.instrument,
    volume ? over.volumeCommand : under.volumeCommand, volume ? over.volume : under.volume, effect ? over.effect : under.effect,
    param ? over.param : under.param);
}

// Writes a block with its first cell at a place.
export function cellEditsPaste(state, pattern, row, channel, block, mode, fields) {
  if (!cellEditsIsThere(state, pattern, row, channel) || state.choice('How to paste', mode, ['overwrite', 'mix', 'mix-it', 'flood',
    'insert']) < 0) return;
  let b = cellBlocksRead(block, state.format);
  if (b === null) {
    state.bad('This text is no block of cells.');
    return;
  }

  let both = '';
  for (const f of ['n', 'i', 'v', 'e', 'p']) {
    if (fields.includes(f) && b.fields.includes(f)) both += f;
  }

  if (both.length === 0) {
    state.bad('The columns are one or more of n, i, v, e and p, and the block has to have them.');
    return;
  }

  let p = state.now.patterns[pattern];
  let cells = [...p.cells];
  let channels = Math.min(b.channels, p.channels - channel + 1), last = mode === 'flood' ? p.rows - 1 : Math.min(p.rows - 1,
    row + b.rows - 1);
  for (let c = 0; c < channels; c++) {
    let at = channel - 1 + c;
    for (let r = p.rows - 1; r >= row && mode === 'insert'; r--) {
      cells[r * p.channels + at] = r - b.rows >= row ? cells[(r - b.rows) * p.channels + at] : CellEdits.Nothing;
    }
    for (let r = row; r <= last; r++) {
      let over = b.cells[(r - row) % b.rows * b.channels + c];
      cells[r * p.channels + at] = cellEditsOver(cells[r * p.channels + at], over, both, mode);
    }
  }

  state.setCells(pattern, cells);
  state.selection = trackerSelection(pattern, row, channel, TrackerColumn.Note, last, channel + channels - 1, TrackerColumn.Param);
}
