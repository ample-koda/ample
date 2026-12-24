// The twin of src/Ample.Tracker/Playing/PluginStates.cs: the same names, the same order of work, the same bits.
import { TrackerPlaceK, TrackerSeverity, trackerIssue } from '../model/enums.mjs';
import { TrackerPluginK } from '../model/plugin.mjs';
import { dataWordsBig, dataWordsInt, dataWordsPut } from './data-words.mjs';

// What a slot gives the host: the bytes, or why there are none.
export function hostState(bytes, why) {
  return { bytes, why };
}

// The states of VST2 plugins, as a module keeps them and as the host of AMPLE takes them. A module has either four zero bytes and the
// values of all parameters as floats, or the word fEvN and a chunk that only the plugin understands. The program number says which chunk:
// below 0 it is one program, else the whole bank.
export const PluginStates = {
  Chunk: 0x4E764566,
  Wrapped: 0x43636E4B,
  ProgramChunk: 0x46504368,
  BankChunk: 0x46424368,
  ProgramValues: 0x4678436B,
  BankValues: 0x4678426B,
};

// The state of a slot for the host.
export function pluginStatesOf(plugin, backend) {
  if (plugin.magic !== TrackerPluginK.Vst2) {
    return pluginStatesWithout(plugin, 'is no VST2 plugin, so it has no state for a plugin host');
  }
  if (backend !== 'vst2') {
    return pluginStatesWithout(plugin, 'has the settings of a VST2 plugin; another kind of plugin cannot read them');
  }
  let data = plugin.data.slice();
  if (data.length < 4) return hostState(null, null);
  let kind = dataWordsInt(data, 0);
  if (kind === 0) {
    return hostState(pluginStatesValues(plugin.program, data, 4, Math.trunc((data.length - 4) / 4), false), null);
  }
  if (kind !== PluginStates.Chunk && dataWordsBig(data, 0) !== PluginStates.Wrapped) return pluginStatesWithout(plugin,
    'has settings in a form that AMPLE does not know');
  let at = kind === PluginStates.Chunk ? 4 : 0;
  if (data.length < at + 28 || dataWordsBig(data, at) !== PluginStates.Wrapped) {
    return hostState(pluginStatesTagged(plugin.program < 0 ? 3 : 1, data, at, data.length - at), null);
  }
  return pluginStatesUnwrap(plugin, data, at);
}

// Opens a program or a bank that is stored as a preset file: a head of 28 bytes, high bytes first, then what it holds.
export function pluginStatesUnwrap(plugin, data, at) {
  let form = dataWordsBig(data, at + 8), count = dataWordsBig(data, at + 24);
  if (form === PluginStates.ProgramChunk || form === PluginStates.BankChunk) {
    let size = at + 28 + (form === PluginStates.ProgramChunk ? 28 : 128);
    if (size + 4 > data.length) return pluginStatesWithout(plugin, 'has a preset that is cut off');
    let length = dataWordsBig(data, size);
    if (length < 0 || length > data.length - size - 4) return pluginStatesWithout(plugin, 'has a preset that is cut off');
    return hostState(pluginStatesTagged(form === PluginStates.ProgramChunk ? 3 : 1, data, size + 4, length), null);
  }

  if (form === PluginStates.ProgramValues) {
    if (count < 0 || count > Math.trunc((data.length - at - 56) / 4)) return pluginStatesWithout(plugin, 'has a preset that is cut off');
    return hostState(pluginStatesValues(plugin.program, data, at + 56, count, true), null);
  }

  if (form !== PluginStates.BankValues || count <= 0) return pluginStatesWithout(plugin,
    'has a preset in a form that AMPLE does not know');
  let first = at + 156;
  if (first + 28 > data.length) return pluginStatesWithout(plugin, 'has a preset that is cut off');
  let values = dataWordsBig(data, first + 24);
  if (values < 0 || values > Math.trunc(data.length / 4)) return pluginStatesWithout(plugin, 'has a preset that is cut off');
  let place = first + Math.min(count - 1, Math.max(0, plugin.program)) * (56 + values * 4) + 56;
  if (place + values * 4 > data.length) return pluginStatesWithout(plugin, 'has a preset that is cut off');
  return hostState(pluginStatesValues(plugin.program, data, place, values, true), null);
}

export function pluginStatesWithout(plugin, why) { return hostState(null, trackerIssue('AMP7051', TrackerSeverity.Warning,
  `Plugin ${plugin.slot} (${pluginStatesNameOf(plugin)}) ${why}.`, TrackerPlaceK.None)); }

export function pluginStatesNameOf(plugin) { return plugin.name.length > 0
  ? plugin.name : plugin.library.length > 0 ? plugin.library : 'without a name'; }

export function pluginStatesTagged(tag, data, from, length) {
  let state = new Uint8Array(length + 1);
  state[0] = (tag & 255);
  for (let i = 0; i < length; i++) state[i + 1] = data[from + i];
  return state;
}

// The number of the program and the values as floats, low byte first.
export function pluginStatesValues(program, data, from, count, highFirst) {
  let state = new Uint8Array(5 + count * 4);
  state[0] = 2;
  dataWordsPut(state, 1, Math.max(0, program));
  for (let i = 0; i < count; i++) {
    dataWordsPut(state, 5 + i * 4, highFirst ? dataWordsBig(data, from + i * 4) : dataWordsInt(data, from + i * 4));
  }
  return state;
}

// The slot with a state of the host.
export function pluginStatesWith(plugin, backend, state) {
  if (plugin.magic !== TrackerPluginK.Vst2
    || backend !== 'vst2') throw new RangeError('Only a VST2 plugin can put its settings into a module.');
  let tag = state.length > 0 ? state[0] : 0;
  let good = tag === 1 || tag === 3 || (tag === 2 && state.length >= 5 && state.length % 4 === 1);
  if (!good) throw new RangeError('The state of the plugin has another form.');
  let skip = tag === 2 ? 5 : 1;
  let data = new Uint8Array(4 + state.length - skip);
  dataWordsPut(data, 0, tag === 2 ? 0 : PluginStates.Chunk);
  for (let i = skip; i < state.length; i++) data[4 + i - skip] = state[i];
  let program = tag === 3 ? -1 : tag === 2 ? dataWordsInt(state, 1) : Math.max(0, plugin.program);
  return ({ ...plugin, data, program });
}
