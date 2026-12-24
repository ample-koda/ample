// The twin of src/Ample.Tracker/Editing/BlockEdits.cs: the same names, the same order of work, the same bits.
import { CellEdits, cellEditsAt, cellEditsOver } from './cell-edits.mjs';
import { effectLettersHas, effectLettersHasVolume, effectLettersVolumeMax } from '../formats/effect-letters.mjs';
import { TrackerEffect, TrackerNote, VolumeCommand, trackerNoteIsNote, trackerNoteIsParameter } from '../model/cell.mjs';
import { ModelLimits } from '../model/limits.mjs';
import { cellBlocksTakes } from '../text/cell-blocks.mjs';
import { cellTextIsEmpty, cellTextNoteName } from '../text/cell-text.mjs';

// Changes the cells of a selection.

// The columns of a channel that a selection takes, as letters.
export function blockEditsFields(s, channel) {
  let fields = '';
  for (let i = 0; i < 5; i++) {
    if (cellBlocksTakes(s, channel, i)) fields += 'nivep'.slice(i, i + 1);
  }

  return fields;
}

export function blockEditsSelect(state, s, row2) { state.selection = ({ ...s, row2: Math.min(row2,
  state.now.patterns[s.pattern].rows - 1) }); }

// Empties the selected columns. An effect goes with its number.
export function blockEditsClear(state, sel) {
  let s = state.inside(sel);
  if (s === null) return;
  let p = state.now.patterns[s.pattern];
  let cells = [...p.cells];
  for (let c = s.channel1; c <= s.channel2; c++) {
    let fields = blockEditsFields(s, c);
    if (fields.includes('e') && !fields.includes('p')) fields += 'p';
    for (let r = s.row1; r <= s.row2; r++) {
      let at = r * p.channels + c - 1;
      cells[at] = cellEditsOver(cells[at], CellEdits.Nothing, fields, 'overwrite');
    }
  }

  state.setCells(s.pattern, cells);
}

// The note that is a number of steps away; 0 and refused when there is none.
export function blockEditsUp(state, note, steps, place) {
  let up = note + steps;
  if (up >= TrackerNote.Min && up <= TrackerNote.Max) return up;
  state.refuse('AMP7093',
    `${cellTextNoteName(note)} in pattern ${place.pattern}, row ${place.row}, channel ${place.channel} cannot move by ${steps}: notes are C-0 to B-9.`,
    place);
  return 0;
}

// Moves the notes. In a tuning of its own a number of a note is a step of that tuning.
export function blockEditsTranspose(state, sel, steps) {
  let s = state.inside(sel);
  if (s === null) return;
  let p = state.now.patterns[s.pattern];
  let cells = [...p.cells];
  for (let r = s.row1; r <= s.row2; r++) {
    for (let c = s.channel1; c <= s.channel2; c++) {
      let cell = cells[r * p.channels + c - 1];
      if (!trackerNoteIsNote(cell.note)) continue;
      let note = blockEditsUp(state, cell.note, steps, cellEditsAt(s.pattern, r, c));
      if (note === 0) return;
      cells[r * p.channels + c - 1] = ({ ...cell, note: (note & 255) });
    }
  }

  state.setCells(s.pattern, cells);
}

// Sets the instrument of the cells that have one, or adds to it.
export function blockEditsInstrument(state, sel, to, delta) {
  let s = state.inside(sel);
  if (s === null || (to !== null && !state.within('The instrument', to, 1, 255))) return;
  let p = state.now.patterns[s.pattern];
  let cells = [...p.cells];
  for (let r = s.row1; r <= s.row2; r++) {
    for (let c = s.channel1; c <= s.channel2; c++) {
      let cell = cells[r * p.channels + c - 1];
      if (cell.instrument === 0 || trackerNoteIsParameter(cell.note)) continue;
      let number = to !== null ? to : cell.instrument + delta;
      if (number < 1 || number > 255) {
        state.refuse('AMP7093', `Instrument ${cell.instrument} in row ${r}, channel ${c} cannot become ${number}: they are 1 to 255.`,
          cellEditsAt(s.pattern, r, c));
        return;
      }

      cells[r * p.channels + c - 1] = ({ ...cell, instrument: (number & 255) });
    }
  }

  state.setCells(s.pattern, cells);
}

// The value between two values, the half rounded up.
export function blockEditsBetween(from, to, at, all) { return (Math.floor(from + (to - from) * at / all + 0.5) | 0); }

// Fills a column in even steps between the first and the last selected row.
export function blockEditsInterpolate(state, sel, column) {
  let s = state.inside(sel);
  if (s === null || state.choice('The column', column, ['note', 'volume', 'effect']) < 0) return;
  let p = state.now.patterns[s.pattern];
  let cells = [...p.cells];
  let rows = s.row2 - s.row1, done = 0;
  for (let c = s.channel1; c <= s.channel2 && rows > 0; c++) {
    let first = cells[s.row1 * p.channels + c - 1], last = cells[s.row2 * p.channels + c - 1];
    let parameter = trackerNoteIsParameter(first.note);
    let good = (column === 'note' ? trackerNoteIsNote(first.note)
      && trackerNoteIsNote(last.note) : column === 'volume' ? !parameter
      && !trackerNoteIsParameter(last.note) && first.volumeCommand !== VolumeCommand.None
      && first.volumeCommand === last.volumeCommand : parameter
      ? first.note === last.note && first.instrument === last.instrument
      && first.volume === last.volume : !trackerNoteIsParameter(last.note)
      && first.effect !== TrackerEffect.None && first.effect === last.effect);
    if (!good) continue;
    done++;
    for (let i = 1; i < rows; i++) {
      let at = (s.row1 + i) * p.channels + c - 1;
      let cell = cells[at];
      let mine = trackerNoteIsParameter(cell.note);
      if (column === 'note' && (cell.note === 0 || trackerNoteIsNote(cell.note))) {
        cells[at] = ({ ...cell, note: (blockEditsBetween(first.note, last.note, i, rows) & 255),
          instrument: cell.instrument === 0 ? first.instrument : cell.instrument });
      } else if (column === 'volume' && !mine && (cell.volumeCommand === VolumeCommand.None
        || cell.volumeCommand === first.volumeCommand)) {
        cells[at] = ({ ...cell, volumeCommand: first.volumeCommand, volume: (blockEditsBetween(first.volume, last.volume, i,
          rows) & 65535) });
      } else if (column === 'effect' && parameter) {
        let same = mine && cell.instrument === first.instrument && cell.volume === first.volume;
        if (cellTextIsEmpty(cell) || same) {
          cells[at] = ({ ...first, param: (blockEditsBetween(first.param, last.param, i, rows) & 65535) });
        }
      } else if (column === 'effect' && !mine && (cell.effect === first.effect
        || (cell.effect === TrackerEffect.None && cell.param === 0))) {
        cells[at] = ({ ...cell, effect: first.effect, param: (blockEditsBetween(first.param, last.param, i, rows) & 65535) });
      }
    }
  }

  if (done === 0) {
    state.bad(`The first and the last selected row need the same kind of ${column} in a channel; there is nothing to fill between.`);
  } else state.setCells(s.pattern, cells);
}

// The volume that a note has without one in its cell.
export function blockEditsUsual(state, cell) {
  let sample = cell.instrument;
  let m = state.now;
  if (m.profile.instrumentMode && m.instruments.length > 0 && sample > 0) {
    if (sample > m.instruments.length) return 64;
    let i = m.instruments[sample - 1];
    sample = i.map.length > 0 ? i.map[cell.note - 1].sample : 0;
  }

  return sample > 0 && sample <= m.samples.length ? m.samples[sample - 1].volume : 64;
}

// Scales the volumes, evenly or from the first row to the last. In a format without a volume column the effect that sets the volume is
// used.
export function blockEditsAmplify(state, sel, percent, fadeIn, fadeOut, shape, keep) {
  let s = state.inside(sel);
  let first = fadeIn ?? 100, last = fadeOut ?? 100;
  if (s === null || state.choice('The shape', shape, ['linear', 'exponential']) < 0 || !state.within('The percentage', percent, 0,
    10000)) return;
  if (!state.within('The percentage at the first row', first, 0, 10000) || !state.within('The percentage at the last row', last, 0,
    10000)) return;
  let p = state.now.patterns[s.pattern];
  let cells = [...p.cells];
  let column = effectLettersHasVolume(state.format, VolumeCommand.Volume);
  for (let r = s.row1; r <= s.row2; r++) {
    let t = s.row2 === s.row1 ? 0 : (r - s.row1) / (s.row2 - s.row1);
    // The bent shape is a square: slow near silence, as an ear wants it, and it reaches zero.
    let bent = shape === 'linear' ? t : last >= first ? t * t : 1 - (1 - t) * (1 - t);
    let factor = percent * (first + (last - first) * bent) / 10000;
    for (let c = s.channel1; c <= s.channel2; c++) {
      let cell = cells[r * p.channels + c - 1];
      if (trackerNoteIsParameter(cell.note)) continue;
      let inColumn = cell.volumeCommand === VolumeCommand.Volume, inEffect = cell.effect === TrackerEffect.Volume,
        bare = !keep && trackerNoteIsNote(cell.note) && !inColumn && !inEffect;
      let volume = inColumn ? cell.volume : inEffect ? Math.min(cell.param, (64 & 65535)) : blockEditsUsual(state, cell);
      let made = (Math.min(64, Math.max(0, Math.floor(volume * factor + 0.5))) | 0);
      if (inColumn || (bare && column && cell.volumeCommand === VolumeCommand.None)) cell = ({ ...cell,
        volumeCommand: VolumeCommand.Volume, volume: (made & 65535) });
      else if (inEffect || (bare && effectLettersHas(state.format,
        TrackerEffect.Volume) && cell.effect === TrackerEffect.None && cell.param === 0)) {
        cell = ({ ...cell, effect: TrackerEffect.Volume, param: (made & 65535) });
      }

      cells[r * p.channels + c - 1] = cell;
    }
  }

  state.setCells(s.pattern, cells);
}

// Adds a random number to a column. The numbers are those of a row of 31 bits that the seed starts.
export function blockEditsRandomize(state, sel, column, amount, seed) {
  let s = state.inside(sel);
  if (s === null || state.choice('The column', column, ['note', 'instrument', 'volume', 'effect']) < 0 || !state.within('The amount',
    amount, 0, 1000)) return;
  let p = state.now.patterns[s.pattern];
  let cells = [...p.cells];
  let random = new EditRandom(seed);
  for (let r = s.row1; r <= s.row2; r++) {
    for (let c = s.channel1; c <= s.channel2; c++) {
      // Every cell takes one number, so that a cell that is filled later changes no other one.
      let by = random.below(2 * amount + 1) - amount;
      let cell = cells[r * p.channels + c - 1];
      if (trackerNoteIsParameter(cell.note)) {
        if (column === 'effect') cell = ({ ...cell, param: (Math.min(999, Math.max(0, cell.param + by)) & 65535) });
      } else if (column === 'note' && trackerNoteIsNote(cell.note)) cell = ({ ...cell, note: (Math.min(120, Math.max(1,
        cell.note + by)) & 255) });
      else if (column === 'instrument' && cell.instrument > 0) {
        cell = ({ ...cell, instrument: (Math.min(255, Math.max(1, cell.instrument + by)) & 255) });
      } else if (column === 'volume' && cell.volumeCommand !== VolumeCommand.None) {
        cell = ({ ...cell, volume: (Math.min(effectLettersVolumeMax(state.format, cell.volumeCommand), Math.max(0,
          cell.volume + by)) & 65535) });
      } else if (column === 'effect' && cell.effect !== TrackerEffect.None && cell.effect !== TrackerEffect.Raw) cell = ({ ...cell,
        param: (Math.min(255, Math.max(0, cell.param + by)) & 65535) });
      cells[r * p.channels + c - 1] = cell;
    }
  }

  state.setCells(s.pattern, cells);
}

// Every row of the selection gets the selected columns of another row, or nothing; from says which row.
export function blockEditsTake(state, s, from, row2) {
  let p = state.now.patterns[s.pattern];
  let cells = [...p.cells];
  for (let c = s.channel1; c <= s.channel2; c++) {
    let fields = blockEditsFields(s, c);
    for (let i = 0; i < from.length && s.row1 + i < p.rows; i++) {
      let at = (s.row1 + i) * p.channels + c - 1;
      cells[at] = cellEditsOver(cells[at], from[i] < 0 ? CellEdits.Nothing : p.cells[(s.row1 + from[i]) * p.channels + c - 1], fields,
        'overwrite');
    }
  }

  state.setCells(s.pattern, cells);
  blockEditsSelect(state, s, row2);
}

// Turns the rows around.
export function blockEditsReverse(state, sel) {
  let s = state.inside(sel);
  if (s === null) return;
  let from = new Int32Array(s.row2 - s.row1 + 1);
  for (let i = 0; i < from.length; i++) from[i] = from.length - 1 - i;
  blockEditsTake(state, s, from, s.row2);
}

// Turns the rows down; what leaves the end comes in at the start.
export function blockEditsRotate(state, sel, rows) {
  let s = state.inside(sel);
  if (s === null) return;
  let from = new Int32Array(s.row2 - s.row1 + 1);
  let by = rows % from.length;
  for (let i = 0; i < from.length; i++) from[(i + by + from.length) % from.length] = i;
  blockEditsTake(state, s, from, s.row2);
}

// Puts empty rows behind every row: factor - 1 of them. What passes the end of the pattern is lost.
export function blockEditsSpread(state, sel, factor) {
  let s = state.inside(sel);
  if (s === null || !state.within('The factor', factor, 2, ModelLimits.Rows)) return;
  let rows = s.row2 - s.row1 + 1;
  let from = new Int32Array(Math.min(rows * factor, state.now.patterns[s.pattern].rows - s.row1));
  for (let i = 0; i < from.length; i++) from[i] = i % factor === 0 ? Math.trunc(i / factor) : -1;
  blockEditsTake(state, s, from, s.row1 + rows * factor - 1);
}

// Keeps every second row; the rows behind them become empty.
export function blockEditsShrink(state, sel) {
  let s = state.inside(sel);
  if (s === null) return;
  let from = new Int32Array(s.row2 - s.row1 + 1);
  for (let i = 0; i < from.length; i++) from[i] = i * 2 < from.length ? i * 2 : -1;
  blockEditsTake(state, s, from, s.row1 + Math.trunc((from.length + 1) / 2) - 1);
}

// Swaps two channels in the selected rows.
export function blockEditsSwap(state, sel, a, b) {
  let s = state.inside(sel);
  if (s === null || !state.hasChannel(a) || !state.hasChannel(b)) return;
  let p = state.now.patterns[s.pattern];
  let cells = [...p.cells];
  for (let r = s.row1; r <= s.row2; r++) {
    cells[r * p.channels + a - 1] = p.cells[r * p.channels + b - 1];
    cells[r * p.channels + b - 1] = p.cells[r * p.channels + a - 1];
  }

  state.setCells(s.pattern, cells);
}

// Random numbers for edits: the same row for the same seed on every machine.
export class EditRandom {
  state = 0;

  // Starts a row; seeds that differ start different rows.
  constructor(seed) {
    this.state = seed % 2147483646.0 + 1;
  }

  // A number from 0 up to a limit. The row is that of Park and Miller: times 48271, modulo the prime 2^31 - 1, which stays whole in a
  // double.
  below(limit) {
    this.state = this.state * 48271 % 2147483647.0;
    return (Math.floor(this.state / 2147483647.0 * limit) | 0);
  }
}
