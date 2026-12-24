// The twin of src/Ample.Tracker/Editing/ChannelEdits.cs: the same names, the same order of work, the same bits.
import { CellEdits } from './cell-edits.mjs';
import { editRunColor, editRunIsLine } from './run.mjs';
import { emptyCell } from '../model/cell.mjs';
import { ModelLimits } from '../model/limits.mjs';
import { trackerChannel } from '../model/pattern.mjs';

// Changes the channels.

// Makes the channels anew: from has the old number of each new one, or 0 for an empty one; to has the new number of each old one,
// or -1.
export function channelEditsTake(state, from, to, strips) {
  let m = state.now;
  let patterns = [];
  for (const p of m.patterns) {
    let cells = new Array(p.rows * from.length).fill(emptyCell);
    for (let r = 0; r < p.rows; r++) {
      for (let c = 0; c < from.length; c++) {
        cells[r * from.length + c] = from[c] === 0 ? CellEdits.Nothing : p.cells[r * p.channels + from[c] - 1];
      }
    }

    patterns.push(({ ...p, channels: from.length, cells: [...cells] }));
  }

  let periods = [];
  for (const r of m.rawPeriods) {
    for (let c = 0; c < from.length; c++) {
      if (from[c] === r.channel) periods.push(({ ...r, channel: c + 1 }));
    }
  }

  state.move('channel', to);
  state.now = ({ ...m, channels: [...strips], patterns: [...patterns], rawPeriods: [...periods] });
}

// Puts a channel at a number; old is the channel that its cells come from, or 0.
export function channelEditsPut(state, at, old, strip) {
  let m = state.now;
  let count = m.channels.length;
  if (count >= ModelLimits.Channels) {
    state.over(`A module has at most ${ModelLimits.Channels} channels.`);
    return;
  }

  if (at < 1 || at > count + 1) {
    state.notThere(`channel ${at}: a new one can be 1 to ${count + 1}`);
    return;
  }

  let from = new Int32Array(count + 1), to = new Int32Array(count + 1);
  let strips = new Array(count + 1).fill(null);
  to[0] = -1;
  for (let i = 0; i <= count; i++) {
    from[i] = i + 1 < at ? i + 1 : i + 1 === at ? old : i;
    strips[i] = i + 1 === at ? strip : m.channels[(i + 1 < at ? i + 1 : i) - 1];
    if (i + 1 < at) to[i + 1] = i + 1;
    else if (i + 1 > at) to[i] = i + 1;
  }

  channelEditsTake(state, from, to, strips);
}

// Adds a channel, at a number or behind the last.
export function channelEditsAdd(state, at, name) {
  if (editRunIsLine(state, 'A name', name)) channelEditsPut(state, at ?? (state.now.channels.length + 1), 0, trackerChannel(name));
}

// Adds a copy of a channel right behind it.
export function channelEditsDuplicate(state, channel) {
  if (state.hasChannel(channel)) channelEditsPut(state, channel + 1, channel, state.now.channels[channel - 1]);
}

// Deletes a channel and its cells.
export function channelEditsDelete(state, channel) {
  let count = state.now.channels.length;
  if (!state.hasChannel(channel)) return;
  if (count === 1) {
    state.over('A module has at least one channel.');
    return;
  }

  let from = new Int32Array(count - 1), to = new Int32Array(count + 1);
  let strips = new Array(count - 1).fill(null);
  to[0] = -1;
  for (let i = 1; i <= count; i++) to[i] = i < channel ? i : i === channel ? -1 : i - 1;
  for (let i = 0; i < from.length; i++) {
    from[i] = i + 1 < channel ? i + 1 : i + 2;
    strips[i] = state.now.channels[from[i] - 1];
  }

  channelEditsTake(state, from, to, strips);
}

// Moves a channel to another number.
export function channelEditsMove(state, channel, number) {
  let count = state.now.channels.length;
  if (!state.hasChannel(channel) || !state.hasChannel(number)) return;
  let from = new Int32Array(count), to = new Int32Array(count + 1);
  let strips = new Array(count).fill(null);
  to[0] = -1;
  for (let i = 1; i <= count; i++) {
    let at = i === channel ? number : i > channel && i <= number ? i - 1 : i < channel && i >= number ? i + 1 : i;
    to[i] = at;
    from[at - 1] = i;
    strips[at - 1] = state.now.channels[i - 1];
  }

  channelEditsTake(state, from, to, strips);
}

// Sets what is said about a channel; null leaves it.
export function channelEditsSet(state, channel, name, pan, volume, surround, muted, plugin, color) {
  if (!state.hasChannel(channel) || (name !== null && !editRunIsLine(state, 'A name', name))) return;
  let c = state.now.channels[channel - 1];
  if (name !== null) c = ({ ...c, name });
  if (pan !== null && state.within('The pan', pan, 0, 256)) c = ({ ...c, pan });
  if (volume !== null && state.within('The volume of a channel', volume, 0, 64)) c = ({ ...c, volume });
  if (surround !== null) c = ({ ...c, surround });
  if (muted !== null) c = ({ ...c, muted });
  if (plugin !== null && state.within('The plugin', plugin, 0, ModelLimits.Plugins)) c = ({ ...c, plugin });
  if (color !== null) {
    let value = editRunColor(state, color);
    c = ({ ...c, color: value < 0 ? null : value });
  }

  if (state.refused) return;
  let all = [...state.now.channels];
  all[channel - 1] = c;
  state.now = ({ ...state.now, channels: [...all] });
}
