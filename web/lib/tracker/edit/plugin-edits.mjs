// The twin of src/Ample.Tracker/Editing/PluginEdits.cs: the same names, the same order of work, the same bits.
import { singleToInt32Bits } from '../base.mjs';
import { editRunIsLine, editRunParsed } from './run.mjs';
import { statementsPluginAt } from './statements.mjs';
import { numHex } from '../foundations/num.mjs';
import { TrackerPlaceK, TrackerSeverity, trackerIssue } from '../model/enums.mjs';
import { ModelLimits } from '../model/limits.mjs';
import { TrackerPluginK, trackerPlugin } from '../model/plugin.mjs';
import { base64TextRead } from '../text/base64-text.mjs';

// Changes the plugin slots of a module and what names them.

export function pluginEditsIsSlot(state, slot) {
  if (slot >= 1 && slot <= ModelLimits.Plugins) return true;
  state.notThere(`plugin slot ${slot}: the slots are 1 to ${ModelLimits.Plugins}`);
  return false;
}

// A slot that has a plugin, or null and the command is refused.
export function pluginEditsAt(state, slot) {
  let p = statementsPluginAt(state.now, slot);
  if (p === null) state.notThere(`plugin in slot ${slot}`);
  return p;
}

// The slots with one of them set, or empty when the plugin is null, in the order of their numbers.
export function pluginEditsPut(state, slot, plugin) {
  let all = [];
  let put = plugin === null;
  for (const p of state.now.plugins) {
    if (!put && p.slot >= slot) {
      all.push(plugin);
      put = true;
    }

    if (p.slot !== slot) all.push(p);
  }

  if (!put) all.push(plugin);
  state.now = ({ ...state.now, plugins: [...all] });
}

// The first number of the id of a plugin: 8 hex digits, or the 4 letters that stand in the file. -1 when it is neither.
export function pluginEditsMagic(word) {
  if (word.length === 8) return numHex(word);
  if (word.length !== 4) return -1;
  let value = 0;
  for (let i = 3; i >= 0; i--) {
    if (word[i] < ' ' || word[i] > '~') return -1;
    value = value * 256 + word[i].charCodeAt(0);
  }

  return (Math.trunc(value) + 0);
}

export function pluginEditsNamed(state, p, id) {
  let words = id.trim().split(' ');
  let magic = words.length === 2 ? pluginEditsMagic(words[0]) : -1, number = words.length === 2 ? numHex(words[1]) : -1;
  if (magic >= 0 && number >= 0) return ({ ...p, magic: (magic >>> 0), id: (number >>> 0) });
  state.bad('The id of a plugin is 4 letters or 8 hex digits, a space, and a number of up to 8 hex digits, such as PtsV 0A1B2C3D.');
  return null;
}

export function pluginEditsRoutingOf(state, routing) {
  if (routing.trim().length === 0) return 0;
  let r = editRunParsed(state, 'plugin', `plugin 1 {\nrouting ${routing.trim()}\n}`);
  return r === null ? 0 : r.plugin.routing;
}

// Sets a slot. What is null stays; an empty slot needs an id.
export function pluginEditsSet(state, slot, id, name, library, mix, gain, dry, to, routing, program) {
  if (!pluginEditsIsSlot(state, slot)) return;
  let p = statementsPluginAt(state.now, slot);
  if (p === null && id === null) {
    state.notThere(`plugin in slot ${slot}; one with an id makes it`);
    return;
  }

  p = p === null ? trackerPlugin(slot, 0, 0) : p;
  if (id !== null) {
    let other = pluginEditsNamed(state, p, id);
    if (other === null) return;

    // The settings of one plugin mean nothing to another.
    let bare = ({ ...trackerPlugin(slot, other.magic, other.id), mixMode: p.mixMode, gain: p.gain, dryWet: p.dryWet, output: p.output,
      routing: p.routing });
    p = other.magic === p.magic && other.id === p.id ? p : bare;
  }

  if ((name !== null && !editRunIsLine(state, 'A name', name)) || (library !== null && !editRunIsLine(state, 'A library',
    library))) return;
  if (mix !== null && !state.within('The mix mode', mix, 0, 255)) return;
  if (gain !== null && !state.within('The gain', gain, 0, 255)) return;
  if (dry !== null && !state.within('The dry part', dry, 0, 1)) return;
  if (program !== null && !state.within('The program', program, 0, 999999999)) return;
  if (to !== null && to !== 0 && (to <= slot || to > ModelLimits.Plugins)) {
    state.bad(`Slot ${slot} can go to the master (0) or to a slot behind it, up to ${ModelLimits.Plugins}; not to ${to}.`);
    return;
  }

  let bits = routing === null ? p.routing : pluginEditsRoutingOf(state, routing);
  if (state.refused) return;
  pluginEditsPut(state, slot, ({ ...p, name: name ?? p.name, library: library ?? p.library, mixMode: ((mix ?? p.mixMode) & 255),
    gain: ((gain ?? p.gain) & 255), dryWet: Math.fround((dry ?? p.dryWet)), output: to ?? p.output, routing: (bits & 255),
    program: program ?? p.program }));
}

// Sets a parameter of a slot whose state is a list of values, from 0.
export function pluginEditsParameter(state, slot, index, value) {
  let p = pluginEditsAt(state, slot);
  if (p === null) return;
  let data = p.data.slice();
  let listed = p.magic === TrackerPluginK.Dmo && data.length % 4 === 0
    && (data.length === 0 || (data.length >= 4 && data[0] === 0 && data[1] === 0 && data[2] === 0 && data[3] === 0));
  if (!listed) {
    state.bad(`The state of the plugin in slot ${slot} is its own data, not a list of values.`);
    return;
  }

  if (!state.within('The number of a parameter', index, 0, 255) || !state.within('The value', value, -1000000, 1000000)) return;
  let made = new Uint8Array(Math.max(data.length, 8 + index * 4));
  for (let i = 0; i < data.length; i++) made[i] = data[i];
  let bits = singleToInt32Bits(Math.fround(value));
  for (let i = 0; i < 4; i++) made[4 + index * 4 + i] = ((bits >> (i * 8)) & 255);
  pluginEditsPut(state, slot, ({ ...p, data: made }));
}

// Sets the own data of a plugin.
export function pluginEditsSetState(state, slot, base64) {
  let p = pluginEditsAt(state, slot);
  if (p === null) return;
  let data = base64TextRead(base64);
  if (data === null) state.bad('The state is no base64 text.');
  else pluginEditsPut(state, slot, ({ ...p, data }));
}

// Changes every number of a slot in the channels, instruments, other slots and MIDI mappings: to[old] is the new one, 0 is none.
export function pluginEditsRenamed(state, to) {
  let channels = [];
  for (const c of state.now.channels) channels.push(to[c.plugin] === c.plugin ? c : ({ ...c, plugin: to[c.plugin] }));
  let plugins = [];
  for (const p of state.now.plugins) plugins.push(to[p.output] === p.output ? p : ({ ...p, output: to[p.output] }));
  state.now = ({ ...state.now, channels: [...channels], plugins: [...plugins],
    midiMappings: pluginEditsMapped(state.now.midiMappings.slice(), to) });
  for (let n = 1; n <= state.now.instruments.length; n++) {
    let i = state.now.instruments[n - 1];
    if (to[i.plugin] !== i.plugin) state.setInstrument(n, ({ ...i, plugin: to[i.plugin] }));
  }
}

// The MIDI mappings with other slots. One is a byte of flags (its highest two bits say how long the number of the parameter is),
// two bytes of the event, the slot, and the number of the parameter. A mapping of a slot that went goes too.
export function pluginEditsMapped(old, to) {
  let made = [];
  for (let at = 0; at < old.length; ) {
    let size = 4 + (1 << (old[at] >> 6)), end = Math.min(at + size, old.length);
    let slot = at + 3 < end ? old[at + 3] : 0, now = slot < to.length ? to[slot] : slot;
    for (let i = at; i < end && (slot === 0 || now !== 0); i++) made.push(i === at + 3 ? (now & 255) : old[i]);
    at = end;
  }

  return Uint8Array.from(made);
}

// Whether a channel, an instrument or another slot names a slot.
export function pluginEditsUses(m, slot) {
  let uses = 0;
  for (const c of m.channels) uses += c.plugin === slot ? 1 : 0;
  for (const i of m.instruments) uses += i.plugin === slot ? 1 : 0;
  for (const p of m.plugins) uses += p.output === slot ? 1 : 0;
  return uses;
}

export function pluginEditsSame() {
  let to = new Int32Array(256);
  for (let i = 0; i < to.length; i++) to[i] = i;
  return to;
}

// Empties a slot. Channels, instruments and slots that name it let go.
export function pluginEditsDelete(state, slot) {
  let p = pluginEditsAt(state, slot);
  if (p === null) return;
  let uses = pluginEditsUses(state.now, slot);
  if (uses > 0) {
    state.stillUsed(`${uses} ${(uses === 1 ? 'place' : 'places')} of the module named slot ${slot} and ${(uses === 1 ? 'lets' : 'let')} go of it.`);
  }
  pluginEditsPut(state, slot, null);
  let to = pluginEditsSame();
  to[slot] = 0;
  pluginEditsRenamed(state, to);
}

// Swaps two slots, and every number that names them. A slot may then go to one in front of it: that one is told.
export function pluginEditsMove(state, slot, to) {
  if (!pluginEditsIsSlot(state, slot) || !pluginEditsIsSlot(state, to)) return;
  let a = statementsPluginAt(state.now, slot), b = statementsPluginAt(state.now, to);
  if (a === null && b === null) state.notThere(`plugin in slot ${slot} or ${to}`);
  if (state.refused || slot === to) return;
  pluginEditsPut(state, slot, b === null ? null : ({ ...b, slot }));
  pluginEditsPut(state, to, a === null ? null : ({ ...a, slot: to }));
  let all = pluginEditsSame();
  all[slot] = to;
  all[to] = slot;
  state.move('plugin', all);
  pluginEditsRenamed(state, all);
  for (const p of state.now.plugins) {
    if (p.output === 0 || p.output > p.slot) continue;
    let what = `Slot ${p.slot} goes to slot ${p.output} in front of it now: it cannot be heard there. Give it another way.`;
    state.issues.push(trackerIssue('AMP7094', TrackerSeverity.Warning, what, TrackerPlaceK.None));
  }
}
