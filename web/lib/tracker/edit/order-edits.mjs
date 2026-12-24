// The twin of src/Ample.Tracker/Editing/OrderEdits.cs: the same names, the same order of work, the same bits.
import { patternEditsDuplicate } from './pattern-edits.mjs';
import { editRunIsLine } from './run.mjs';
import { ModelLimits } from '../model/limits.mjs';
import { TrackerSequenceK, trackerSequence } from '../model/pattern.mjs';

// Changes the order lists.

// An order list by its number from 0, or null and refused.
export function orderEditsGet(state, sequence) {
  if (sequence >= 0 && sequence < state.now.sequences.length) return state.now.sequences[sequence];
  state.notThere(`sequence ${sequence + 1}`);
  return null;
}

export function orderEditsKeep(state, sequence, s) {
  if (s.orders.length > ModelLimits.Orders) {
    state.over(`A sequence has at most ${ModelLimits.Orders} orders.`);
    return;
  }

  let all = [...state.now.sequences];
  all[sequence] = s;
  state.now = ({ ...state.now, sequences: [...all] });
}

// The value of an order: -1 is skip, -2 is end; -1 and refused when there is no such pattern.
export function orderEditsValue(state, pattern) {
  if (pattern === -1) return TrackerSequenceK.Skip;
  if (pattern === -2) return TrackerSequenceK.End;
  return state.pattern(pattern) === null ? -1 : pattern;
}

export function orderEditsAreThere(state, s, order, count) {
  if (order >= 0 && order < s.orders.length && count >= 1 && order + count <= s.orders.length) return true;
  if (count < 1) state.bad('The number of orders is at least 1.');
  else {
    state.notThere(count === 1 ? `order ${order}` : `orders ${order} to ${order + count - 1}`);
  }
  return false;
}

// Sets an order.
export function orderEditsSet(state, sequence, order, pattern) {
  let s = orderEditsGet(state, sequence);
  if (s === null || !orderEditsAreThere(state, s, order, 1)) return;
  let value = orderEditsValue(state, pattern);
  if (value < 0) return;
  let orders = Uint16Array.from([...s.orders]);
  orders[order] = (value & 65535);
  orderEditsKeep(state, sequence, ({ ...s, orders: [...orders] }));
}

// The orders with others put in at a place; the restart goes along with its order.
export function orderEditsWith(s, at, more) {
  let orders = [];
  for (let i = 0; i <= s.orders.length; i++) {
    if (i === at) orders.push(...more);
    if (i < s.orders.length) orders.push(s.orders[i]);
  }

  return ({ ...s, orders: [...orders], restart: s.restart > 0 && s.restart >= at ? s.restart + more.length : s.restart });
}

export function orderEditsWithout(s, at, count) {
  let orders = [];
  for (let i = 0; i < s.orders.length; i++) {
    if (i < at || i >= at + count) orders.push(s.orders[i]);
  }

  let restart = s.restart >= at + count ? s.restart - count : s.restart > at ? at : s.restart;
  return ({ ...s, orders: [...orders], restart: Math.min(restart, Math.max(0, orders.length - 1)) });
}

// Puts an order in; the place behind the last one is good too.
export function orderEditsInsert(state, sequence, order, pattern) {
  let s = orderEditsGet(state, sequence);
  if (s === null) return;
  if (order < 0 || order > s.orders.length) {
    state.notThere(`order ${order}`);
    return;
  }

  let value = orderEditsValue(state, pattern);
  if (value >= 0) orderEditsKeep(state, sequence, orderEditsWith(s, order, [(value & 65535)]));
}

// Takes orders out.
export function orderEditsDelete(state, sequence, order, count) {
  let s = orderEditsGet(state, sequence);
  if (s !== null && orderEditsAreThere(state, s, order, count)) orderEditsKeep(state, sequence, orderEditsWithout(s, order, count));
}

// Moves orders; to is the place of the first one afterwards.
export function orderEditsMove(state, sequence, order, to, count) {
  let s = orderEditsGet(state, sequence);
  if (s === null || !orderEditsAreThere(state, s, order, count)) return;
  if (to < 0 || to + count > s.orders.length) {
    state.notThere(`order ${to} to move to: ${count} from there on do not fit`);
    return;
  }

  let moved = [];
  for (let i = 0; i < count; i++) moved.push(s.orders[order + i]);
  let made = orderEditsWith(orderEditsWithout(s, order, count), to, moved);
  let restart = s.restart;
  if (restart >= order && restart < order + count) restart = to + restart - order;
  else if (restart > 0) {
    let left = restart >= order + count ? restart - count : restart;
    restart = left >= to ? left + count : left;
  }

  orderEditsKeep(state, sequence, ({ ...made, restart }));
}

// Repeats orders behind themselves.
export function orderEditsDuplicate(state, sequence, order, count) {
  let s = orderEditsGet(state, sequence);
  if (s === null || !orderEditsAreThere(state, s, order, count)) return;
  let more = [];
  for (let i = 0; i < count; i++) more.push(s.orders[order + i]);
  orderEditsKeep(state, sequence, orderEditsWith(s, order + count, more));
}

// Gives an order its own copy of its pattern.
export function orderEditsMakeUnique(state, sequence, order) {
  let s = orderEditsGet(state, sequence);
  if (s === null || !orderEditsAreThere(state, s, order, 1)) return;
  if (s.orders[order] >= TrackerSequenceK.Skip) {
    state.bad('This order plays no pattern.');
    return;
  }

  let number = patternEditsDuplicate(state, s.orders[order]);
  if (number >= 0) orderEditsSet(state, sequence, order, number);
}

// Adds an order list, empty or a copy; -1 is empty.
export function orderEditsAdd(state, name, copyOf) {
  let m = state.now;
  if (m.sequences.length >= ModelLimits.Sequences) {
    state.over(`A module has at most ${ModelLimits.Sequences} sequences.`);
    return;
  }

  if (!editRunIsLine(state, 'A name', name)) return;
  let tempo = m.sequences.length > 0 ? m.sequences[0].tempo : 1250000, speed = m.sequences.length > 0 ? m.sequences[0].speed : 6;
  let s = copyOf < 0 ? trackerSequence('', [], 0, tempo, speed) : orderEditsGet(state, copyOf);
  if (s !== null) state.now = ({ ...m, sequences: [...m.sequences, ({ ...s, name })] });
}

// Deletes an order list; the last one stays.
export function orderEditsDeleteList(state, sequence) {
  let m = state.now;
  if (orderEditsGet(state, sequence) === null) return;
  if (m.sequences.length === 1) {
    state.over('A module has at least one sequence.');
    return;
  }

  let to = new Int32Array(m.sequences.length + 1);
  let left = [];
  for (let i = 0; i < m.sequences.length; i++) {
    to[i + 1] = i < sequence ? i + 1 : i === sequence ? -1 : i;
    if (i !== sequence) left.push(m.sequences[i]);
  }

  state.move('sequence', to);
  state.now = ({ ...m, sequences: [...left] });
}

// Sets the name, the restart order, the tempo or the speed; null leaves one.
export function orderEditsSetList(state, sequence, name, restart, tempo, speed) {
  let s = orderEditsGet(state, sequence);
  if (s === null || (name !== null && !editRunIsLine(state, 'A name', name))) return;
  if (name !== null) s = ({ ...s, name });
  if (restart !== null) {
    if (restart < -1 || restart >= Math.max(1, s.orders.length)) {
      state.notThere(`order ${restart} to start again at`);
      return;
    }

    s = ({ ...s, restart });
  }

  if (tempo !== null && state.within('The tempo', tempo, 1, 1000)) s = ({ ...s, tempo: (Math.floor(tempo * 10000 + 0.5) | 0) });
  if (speed !== null && state.within('The speed', speed, 1, 255)) s = ({ ...s, speed });
  if (!state.refused) orderEditsKeep(state, sequence, s);
}
