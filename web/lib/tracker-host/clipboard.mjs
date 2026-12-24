// Cells on the clipboard: AMPLE's own rows, which can also be pasted in the source or in a chat, and OpenMPT's form, in both directions.
// The twin of src/Ample.Serendipity/Tracker/TrackerClipboard.cs.
import { TrackerFormat } from '../tracker/model/enums.mjs';
import { trackerCell, trackerNoteIsParameter } from '../tracker/model/cell.mjs';
import { cellCodec } from '../tracker/text/facade.mjs';
import { FORMAT_NAMES, cellAt, cellWords } from './cells.mjs';
import { nextOrder, rangeOf } from './grid-model.mjs';

/** The longest text that is looked at. */
export const MOST_CHARACTERS = 4 * 2 ** 20;
const step = (next, command = null, status = '') => ({ next, command, status, notes: [], refused: command === null && status !== '' });
const count = (n, what) => `${n} ${what}${n === 1 ? '' : 's'}`;
const RECORD_OFF = 'Record is off, so nothing is changed.';

/** The selection (or the column under the cursor) as text. */
export const copyCells = (grid, module) => cellCodec.writeBlock(module, rangeOf(grid, false));

/** The selection as OpenMPT writes it, for its own Paste. An instrument over 99 has no place there and is left out. */
export function copyForOpenMpt(grid, module) {
  const s = rangeOf(grid, false), format = module.profile.format;
  let text = `ModPlug Tracker ${(format === TrackerFormat.Mptm ? 'MPT' : FORMAT_NAMES[format]).padStart(3)}\r\n`;
  for (let row = s.row1; row <= s.row2; row++) {
    for (let channel = s.channel1; channel <= s.channel2; channel++) {
      const cell = cellAt(module, s.pattern, row, channel), words = cellWords(cell, format);
      const from = channel === s.channel1 ? s.column1 : 0, to = channel === s.channel2 ? s.column2 : 4;
      const part = (column, what) => (column < from || column > to ? ' '.repeat(what.length) : what);
      const effect = words[3].length !== 3 || (words[3][0] === '.' && !trackerNoteIsParameter(cell.note)) ? '...' : words[3];
      text += `|${part(0, `${words[0]} `.slice(0, 3))}${part(1, words[1].length === 2 ? words[1] : '..')}${
        part(2, words[2] === '...' || words[2][0] === '?' ? ' ..' : words[2])}${part(3, effect[0])}${part(4, effect.slice(1))}`;
    }
    text += '\r\n';
  }
  return text;
}

/** Reads what is on the clipboard: { block, problem }. */
export function readClipboard(text, format) {
  if (!text || text.trim() === '') return { block: null, problem: 'There is nothing on the clipboard.' };
  if (text.length > MOST_CHARACTERS) return { block: null, problem: 'The text on the clipboard is too long for cells.' };
  const block = cellCodec.readBlock(text, format);
  return block ? { block, problem: null } : { block: null, problem: 'The clipboard has no tracker cells.' };
}

/** Pastes at the cursor. mode: overwrite, mix, mix-it, flood or insert, as the command has them. The selection is then on what was pasted. */
export function pasteCells(grid, module, text, mode = 'overwrite') {
  if (!grid.record) return step(grid, null, RECORD_OFF);
  const { block, problem } = readClipboard(text, module.profile.format);
  if (!block) return step(grid, null, problem);
  const pattern = module.patterns[grid.pattern], to = rangeOf(grid);
  const row = grid.selection ? to.row1 : grid.row, channel = grid.selection ? to.channel1 : grid.channel, flood = mode === 'flood';
  const rows = flood ? pattern.rows - row : Math.min(block.rows, pattern.rows - row), channels = Math.min(block.channels, pattern.channels - channel + 1);
  const lost = [];
  if (!flood && block.rows > rows) lost.push(count(block.rows - rows, 'row'));
  if (block.channels > channels) lost.push(count(block.channels - channels, 'channel'));
  const next = Object.freeze({
    ...grid, row, channel, nibble: 0,
    selection: { pattern: grid.pattern, row1: row, channel1: channel, column1: 0, row2: row + rows - 1, channel2: channel + channels - 1, column2: 4 },
  });
  return step(next, { op: 'paste', pattern: grid.pattern, row, channel, block: text, mode, fields: block.fields },
    lost.length === 0 ? '' : `${lost.join(' and ')} did not fit in the pattern.`);
}

// the columns that were copied over what is there
const merged = (under, over, fields) => trackerCell((fields.includes('n') ? over : under).note, (fields.includes('i') ? over : under).instrument,
  (fields.includes('v') ? over : under).volumeCommand, (fields.includes('v') ? over : under).volume,
  (fields.includes('e') ? over : under).effect, (fields.includes('p') ? over : under).param);

/** Pastes at the cursor and goes on in the patterns of the next orders: one command for all patterns. */
export function pasteOverflow(grid, module, text) {
  if (!grid.record) return step(grid, null, RECORD_OFF);
  const { block, problem } = readClipboard(text, module.profile.format);
  if (!block) return step(grid, null, problem);
  const cells = new Map();
  let { pattern, order, row } = grid, done = 0;
  for (; done < block.rows; done++, row++) {
    if (row >= module.patterns[pattern].rows) {
      order = nextOrder(module, grid.sequence, order, 1);
      if (order < 0) break;
      pattern = module.sequences[grid.sequence].orders[order];
      row = 0;
    }
    for (let c = 0; c < block.channels && grid.channel + c <= module.patterns[pattern].channels; c++) {
      const channel = grid.channel + c, key = `${pattern} ${row} ${channel}`, under = cells.get(key)?.cell ?? cellAt(module, pattern, row, channel);
      cells.set(key, { pattern, row, channel, cell: merged(under, block.cells[done * block.channels + c], block.fields) });
    }
  }
  const list = [...cells.values()].map(({ cell, ...at }) => ({ ...at, text: cellCodec.writeCell(cell, module.profile.format) }));
  return step({ ...grid, nibble: 0 }, { op: 'set-many', cells: list },
    done === block.rows ? '' : `${count(block.rows - done, 'row')} did not fit: the order list ends here.`);
}
