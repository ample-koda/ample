// The twin of src/Ample.Tracker/Editing/PatternEdits.cs: the same names, the same order of work, the same bits.
import { CellEdits } from './cell-edits.mjs';
import { editRunColor, editRunIsLine } from './run.mjs';
import { emptyCell } from '../model/cell.mjs';
import { ModelLimits } from '../model/limits.mjs';
import { TrackerSequenceK, trackerPattern } from '../model/pattern.mjs';

// Changes the rows and the length of patterns, and the patterns themselves.

// Whether the channels of a command are there.
export function patternEditsAreThere(state, channels) {
  for (let i = 0; i < channels.length; i++) {
    if (!state.hasChannel(channels[i])) return false;
  }

  return true;
}

// A pattern whose rows come from other rows of it, in some channels or in all; from says which row, -1 is an empty one.
export function patternEditsTaken(p, from, channels) {
  let cells = new Array(from.length * p.channels).fill(emptyCell);
  for (let r = 0; r < from.length; r++) {
    for (let c = 0; c < p.channels; c++) {
      let source = channels.length === 0 || channels.indexOf(c + 1) >= 0 ? from[r] : r;
      cells[r * p.channels + c] = source < 0 || source >= p.rows ? CellEdits.Nothing : p.cells[source * p.channels + c];
    }
  }

  return ({ ...p, rows: from.length, cells: [...cells] });
}

// The raw periods of a pattern go along with their rows; to gives the new row of an old one, or -1.
export function patternEditsMovePeriods(state, pattern, to, channels) {
  let periods = [];
  for (const r of state.now.rawPeriods) {
    let moves = r.pattern === pattern && (channels.length === 0 || channels.indexOf(r.channel) >= 0);
    if (!moves) periods.push(r);
    else if (r.row < to.length && to[r.row] >= 0) periods.push(({ ...r, row: to[r.row] }));
  }

  state.now = ({ ...state.now, rawPeriods: [...periods] });
}

export function patternEditsTake(state, number, from, channels) {
  let p = state.now.patterns[number];
  let to = new Int32Array(p.rows);
  for (let i = 0; i < to.length; i++) to[i] = -1;
  for (let i = 0; i < from.length; i++) {
    if (from[i] >= 0 && from[i] < to.length) to[from[i]] = i;
  }

  state.setPattern(number, patternEditsTaken(p, from, channels));
  patternEditsMovePeriods(state, number, to, channels);
}

// Puts empty rows in: the rest goes down, or the pattern becomes longer, and then in all channels.
export function patternEditsInsertRows(state, pattern, row, channels, mode, count) {
  let p = state.pattern(pattern);
  if (p === null || !state.hasRow(p, row) || !patternEditsAreThere(state, channels) || state.choice('What happens to the end', mode,
    ['shift', 'resize']) < 0) return;
  if (!state.within('The number of rows', count, 1, ModelLimits.Rows)) return;
  let longer = mode === 'resize';
  if (longer && p.rows + count > ModelLimits.Rows) {
    state.over(`A pattern has at most ${ModelLimits.Rows} rows; this would make ${p.rows + count}.`);
    return;
  }

  let from = new Int32Array(longer ? p.rows + count : p.rows);
  for (let i = 0; i < from.length; i++) from[i] = i < row ? i : i < row + count ? -1 : i - count;
  patternEditsTake(state, pattern, from, longer ? [] : channels);
}

// Takes rows out: the rest comes up, or the pattern becomes shorter, and then in all channels.
export function patternEditsDeleteRows(state, pattern, row, channels, mode, count) {
  let p = state.pattern(pattern);
  if (p === null || !state.hasRow(p, row) || !patternEditsAreThere(state, channels) || state.choice('What happens at the end', mode,
    ['shift', 'resize']) < 0) return;
  if (!state.within('The number of rows', count, 1, ModelLimits.Rows)) return;
  let shorter = mode === 'resize';
  let gone = Math.min(count, p.rows - row);
  if (shorter && gone === p.rows) {
    state.over('A pattern has at least one row.');
    return;
  }

  let from = new Int32Array(shorter ? p.rows - gone : p.rows);
  for (let i = 0; i < from.length; i++) from[i] = i < row ? i : i + gone < p.rows ? i + gone : -1;
  patternEditsTake(state, pattern, from, shorter ? [] : channels);
}

// An empty pattern as wide as the module.
export function patternEditsEmpty(m, rows) { return trackerPattern(rows, m.channels.length,
  [...new Array(rows * m.channels.length).fill(emptyCell)]); }

// Puts a pattern at a number, or behind the last; the number that it got, or -1 and refused.
export function patternEditsAdd(state, p, at) {
  let number = at ?? state.now.patterns.length;
  if (number < 0 || number >= ModelLimits.Patterns) {
    state.over(`Patterns have the numbers 0 to ${ModelLimits.Patterns - 1}.`);
    return -1;
  }

  if (number < state.now.patterns.length && state.now.patterns[number].exists) {
    state.bad(`Pattern ${number} is there already.`);
    return -1;
  }

  let all = [...state.now.patterns];
  while (all.length <= number) all.push(({ ...patternEditsEmpty(state.now, 64), exists: false }));
  all[number] = p;
  state.now = ({ ...state.now, patterns: [...all] });
  return number;
}

// Adds an empty pattern.
export function patternEditsAddEmpty(state, rows, name, at) {
  if (!state.within('The number of rows', rows, 1, ModelLimits.Rows) || !editRunIsLine(state, 'A name', name)) return;
  patternEditsAdd(state, ({ ...patternEditsEmpty(state.now, rows), name }), at);
}

export function patternEditsCopy(state, from, to) {
  let periods = [...state.now.rawPeriods];
  for (const r of state.now.rawPeriods) {
    if (r.pattern === from) periods.push(({ ...r, pattern: to }));
  }

  state.now = ({ ...state.now, rawPeriods: [...periods] });
}

// Adds a copy of a pattern behind the last; its number, or -1 and refused.
export function patternEditsDuplicate(state, pattern) {
  let p = state.pattern(pattern);
  let number = p === null ? -1 : patternEditsAdd(state, p, null);
  if (number >= 0) patternEditsCopy(state, pattern, number);
  return number;
}

// How many orders name a pattern.
export function patternEditsUses(m, pattern) {
  let uses = 0;
  for (const s of m.sequences) {
    for (let i = 0; i < s.orders.length; i++) uses += s.orders[i] === pattern ? 1 : 0;
  }

  return uses;
}

// Takes the numbers without a pattern off the end of the list.
export function patternEditsTrim(state) {
  let all = [...state.now.patterns];
  while (all.length > 0 && !all[all.length - 1].exists) all.splice(all.length - 1, 1);
  state.now = ({ ...state.now, patterns: [...all] });
}

export function patternEditsDrop(state, pattern) {
  state.setPattern(pattern, ({ ...patternEditsEmpty(state.now, 64), exists: false }));
  let periods = [];
  for (const r of state.now.rawPeriods) {
    if (r.pattern !== pattern) periods.push(r);
  }

  state.now = ({ ...state.now, rawPeriods: [...periods] });
  patternEditsTrim(state);
}

// Deletes a pattern; its number stays free.
export function patternEditsDelete(state, pattern) {
  if (state.pattern(pattern) === null) return;
  let uses = patternEditsUses(state.now, pattern);
  patternEditsDrop(state, pattern);
  if (uses > 0) {
    state.stillUsed(`${uses} ${(uses === 1 ? 'order names' : 'orders name')} pattern ${pattern}, which is gone.`);
  }
}

// Cuts a pattern in two; every order of it is followed by the new one.
export function patternEditsSplit(state, pattern, row) {
  let p = state.pattern(pattern);
  if (p === null || !state.hasRow(p, row)) return;
  if (row === 0) {
    state.bad('A pattern is cut at a row behind the first one.');
    return;
  }

  let first = new Int32Array(row), second = new Int32Array(p.rows - row);
  for (let i = 0; i < first.length; i++) first[i] = i;
  for (let i = 0; i < second.length; i++) second[i] = row + i;
  let number = patternEditsDuplicate(state, pattern);
  if (number < 0) return;
  patternEditsTake(state, pattern, first, []);
  patternEditsTake(state, number, second, []);
  let sequences = [];
  for (const s of state.now.sequences) {
    let orders = [];
    let restart = s.restart;
    for (let i = 0; i < s.orders.length; i++) {
      orders.push(s.orders[i]);
      if (s.orders[i] !== pattern) continue;
      orders.push((number & 65535));
      if (i < s.restart) restart++;
    }

    if (orders.length > ModelLimits.Orders) {
      state.over(`A sequence has at most ${ModelLimits.Orders} orders.`);
      return;
    }

    sequences.push(({ ...s, orders: [...orders], restart }));
  }

  state.now = ({ ...state.now, sequences: [...sequences] });
}

// Puts a second pattern under the first and takes its orders out where they follow each other. The second pattern goes when no order names
// it any more.
export function patternEditsJoin(state, pattern, with_) {
  let p = state.pattern(pattern), q = state.pattern(with_);
  if (p === null || q === null) return;
  if (p.rows + q.rows > ModelLimits.Rows) {
    state.over(`A pattern has at most ${ModelLimits.Rows} rows; these two have ${p.rows + q.rows}.`);
    return;
  }

  state.setPattern(pattern, ({ ...p, rows: p.rows + q.rows, cells: [...p.cells, ...q.cells] }));
  let periods = [...state.now.rawPeriods];
  for (const r of state.now.rawPeriods) {
    if (r.pattern === with_ && r.row + p.rows < 64) periods.push(({ ...r, pattern, row: r.row + p.rows }));
  }

  let sequences = [];
  for (const s of state.now.sequences) {
    let orders = [];
    let restart = s.restart;
    for (let i = 0; i < s.orders.length; i++) {
      orders.push(s.orders[i]);
      if (s.orders[i] !== pattern || i + 1 >= s.orders.length || s.orders[i + 1] !== with_) continue;
      i++;
      if (i <= s.restart) restart--;
    }

    sequences.push(({ ...s, orders: [...orders], restart: Math.max(restart, Math.min(0, s.restart)) }));
  }

  state.now = ({ ...state.now, sequences: [...sequences], rawPeriods: [...periods] });
  if (pattern !== with_ && patternEditsUses(state.now, with_) === 0) patternEditsDrop(state, with_);
}

// Changes the number of rows at the end or at the start.
export function patternEditsResize(state, pattern, rows, where) {
  let p = state.pattern(pattern);
  if (p === null || !state.within('The number of rows', rows, 1, ModelLimits.Rows) || state.choice('Where the rows change', where,
    ['end', 'start']) < 0) return;
  let from = new Int32Array(rows);
  let by = where === 'start' ? p.rows - rows : 0;
  for (let i = 0; i < rows; i++) from[i] = i + by >= 0 && i + by < p.rows ? i + by : -1;
  patternEditsTake(state, pattern, from, []);
}

// Sets what is said about a pattern; null leaves it.
export function patternEditsSet(state, pattern, name, color, beat, measure, swing) {
  let p = state.pattern(pattern);
  if (p === null || (name !== null && !editRunIsLine(state, 'A name', name))) return;
  if (name !== null) p = ({ ...p, name });
  if (color !== null) {
    let value = editRunColor(state, color);
    p = ({ ...p, color: value < 0 ? null : value });
  }

  if (beat !== null && state.within('Rows per beat', beat, 0, ModelLimits.Rows)) p = ({ ...p, rowsPerBeat: beat });
  if (measure !== null && state.within('Rows per measure', measure, 0, ModelLimits.Rows)) p = ({ ...p, rowsPerMeasure: measure });
  if (swing !== null) {
    if (swing.length > ModelLimits.Rows) {
      state.over(`A swing has at most ${ModelLimits.Rows} weights.`);
      return;
    }

    let weights = new Uint32Array(swing.length);
    for (let i = 0; i < swing.length; i++) {
      if (!state.within('A weight of the swing', swing[i], 0, 4294967295)) return;
      weights[i] = (Math.floor(swing[i]) >>> 0);
    }

    p = ({ ...p, swing: [...weights] });
  }

  if (!state.refused) state.setPattern(pattern, p);
}

// Gives the patterns new numbers; to has the new number of each old one, or -1.
export function patternEditsNumber(state, to, count) {
  let m = state.now;
  let all = new Array(count).fill(null);
  for (let i = 0; i < to.length; i++) {
    if (to[i] >= 0) all[to[i]] = m.patterns[i];
  }

  let sequences = [];
  for (const s of m.sequences) {
    // An order without a pattern keeps saying nothing: it gets the first number behind the patterns.
    let orders = Uint16Array.from([...s.orders]);
    for (let i = 0; i < orders.length; i++) {
      if (orders[i] < TrackerSequenceK.Skip) {
        orders[i] = ((orders[i] < to.length && to[orders[i]] >= 0 ? to[orders[i]] : count) & 65535);
      }
    }

    sequences.push(({ ...s, orders: [...orders] }));
  }

  let periods = [];
  for (let i = 0; i < m.rawPeriods.length; i++) {
    let number = m.rawPeriods[i].pattern < to.length ? to[m.rawPeriods[i].pattern] : -1;
    if (number >= 0) periods.push(({ ...m.rawPeriods[i], pattern: number }));
  }

  state.move('pattern', to);
  state.now = ({ ...m, patterns: [...all], sequences: [...sequences], rawPeriods: [...periods] });
}

// Numbers the patterns as the song first plays them; those that no order names come behind, or go.
export function patternEditsRenumber(state, drop) {
  let m = state.now;
  let to = new Int32Array(m.patterns.length);
  for (let i = 0; i < to.length; i++) to[i] = -1;
  let count = 0;
  for (const s of m.sequences) {
    for (let i = 0; i < s.orders.length; i++) {
      let order = s.orders[i];
      if (!drop && order < to.length && m.patterns[order].exists && to[order] < 0) to[order] = count++;
      if (drop && order < to.length) to[order] = 0;
    }
  }

  for (let i = 0; i < to.length; i++) {
    if (!m.patterns[i].exists) to[i] = -1;
    else if (drop ? to[i] === 0 : to[i] < 0) to[i] = count++;
  }

  if (count === 0) state.bad('No order names a pattern: the song would have none left.');
  else patternEditsNumber(state, to, count);
}
