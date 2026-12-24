// What a key of the grid does, for every command that needs only the grid and the module. Copy, paste, play and the windows belong to the view.
// The twin of src/Ample.Serendipity/Tracker/TrackerActions.cs.
import { TrackerNote } from '../tracker/model/cell.mjs';
import { click, extend, move, pickInstrument, rangeOf, selectMore, selectionJson, typeKey, writeSign } from './grid-model.mjs';

const clamp = (n, low, high) => Math.min(high, Math.max(low, n));
const step = (next, command = null, status = '') => ({ next, command, status, notes: [], refused: command === null && status !== '' });
const MOVES = {
  left: [-1, 0, 'column'], right: [1, 0, 'column'], up: [0, -1, 'row'], down: [0, 1, 'row'], 'page-up': [0, -1, 'page'], 'page-down': [0, 1, 'page'],
  'row-first': [0, -1, 'edge'], 'row-last': [0, 1, 'edge'], 'channel-next': [1, 0, 'channel'], 'channel-previous': [-1, 0, 'channel'],
  'channel-first': [-1, 0, 'edge'], 'channel-last': [1, 0, 'edge'], 'order-next': [1, 0, 'order'], 'order-previous': [-1, 0, 'order'],
};
const TRANSPOSE = { 'transpose-up': 1, 'transpose-down': -1, 'transpose-octave-up': 12, 'transpose-octave-down': -12 };

// a change of the pattern needs record, as typing does: a key that is pressed by accident changes nothing
const change = (grid, command) => (grid.record ? step({ ...grid, nibble: 0 }, command) : step(grid, null, 'Record is off, so nothing is changed.'));

function rows(grid, module, op, whole) {
  const s = rangeOf(grid), count = s.row2 - s.row1 + 1;
  const channels = whole ? [] : Array.from({ length: s.channel2 - s.channel1 + 1 }, (_, i) => s.channel1 + i);
  const at = click(grid, module, { row: s.row1, channel: grid.channel, column: grid.column });
  return change(at, { op, pattern: grid.pattern, row: s.row1, channels, mode: 'shift', count });
}

function fill(grid, column) {
  const s = rangeOf(grid);
  if (s.row2 - s.row1 < 2) return step(grid, null, 'Select at least three rows: the first and the last give the values.');
  return change(grid, { op: 'interpolate', sel: selectionJson(s), column });
}

function mark(grid, begin) {
  const { pattern, row, channel } = grid;
  const now = grid.selection ?? { pattern, row1: row, channel1: channel, column1: 0, row2: row, channel2: channel, column2: 4 };
  return step({ ...grid, selection: begin ? { ...now, row1: row, channel1: channel, column1: 0 } : { ...now, row2: row, channel2: channel, column2: 4 } });
}

/** Does a command of keys.mjs: { next, command, status, notes, refused }, or null when the view has to do it. */
export function doAction(command, grid, module) {
  if (command.startsWith('select-') && Object.hasOwn(MOVES, command.slice(7))) return step(extend(grid, module, ...MOVES[command.slice(7)]));
  if (Object.hasOwn(MOVES, command)) return step(move(grid, module, ...MOVES[command]));
  if (command.startsWith('octave-')) {
    const word = command.slice(7), octave = word === 'down' ? grid.octave - 1 : word === 'up' ? grid.octave + 1 : Number(word[0]);
    return step({ ...grid, octave: clamp(octave, 0, 9) });
  }
  if (command.startsWith('step-')) {
    const word = command.slice(5), by = word === 'down' ? grid.editStep - 1 : word === 'up' ? grid.editStep + 1 : Number(word[0]);
    return step({ ...grid, editStep: clamp(by, 0, 64) });
  }
  const sel = () => selectionJson(rangeOf(grid));
  if (Object.hasOwn(TRANSPOSE, command)) return change(grid, { op: 'transpose', sel: sel(), steps: TRANSPOSE[command] });
  switch (command) {
    case 'record': return step({ ...grid, record: !grid.record });
    case 'follow': return step({ ...grid, follow: !grid.follow });
    case 'note-off': return writeSign(grid, module, TrackerNote.Off);
    case 'note-cut': return writeSign(grid, module, TrackerNote.Cut);
    case 'note-fade': return writeSign(grid, module, TrackerNote.Fade);
    case 'select-more': return step(selectMore(grid, module));
    case 'mark-begin': return mark(grid, true);
    case 'mark-end': return mark(grid, false);
    case 'pick-instrument': return pickInstrument(grid, module);
    case 'clear': {
      if (grid.selection) return change(grid, { op: 'clear', sel: sel() });
      const typed = typeKey(grid, module, '.');
      return typed.command === null ? { ...typed, next: grid } : typed;
    }
    case 'clear-close': return rows(grid, module, 'delete-row', false);
    case 'insert': return rows(grid, module, 'insert-row', false);
    case 'row-close': return rows(grid, module, 'delete-row', true);
    case 'row-insert': return rows(grid, module, 'insert-row', true);
    case 'interpolate-volume': return fill(grid, 'volume');
    case 'interpolate-effect': return fill(grid, 'effect');
    case 'interpolate-note': return fill(grid, 'note');
    case 'set-instrument':
      return grid.instrument > 0 ? change(grid, { op: 'change-instrument', sel: sel(), to: grid.instrument, delta: 0 })
        : step(grid, null, 'Pick an instrument first.');
    default: return null;
  }
}
