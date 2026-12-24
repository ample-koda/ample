// Presets of mappings and of pads as text (M25, contract part 9): read only after a person chose the file. A preset never opens a port and never switches a device on: `device` is a name to
// compare with. What is not valid is left out and counted. MidiPresets.cs of the Studio reads the same files; the shared examples are in spec-tests/twins/midi-presets.json.
import { ENCODINGS, TAKEOVERS, isAction } from './midi-learn-model.mjs';
import { VOICES } from './pad-map.mjs';

export const MOST_BYTES = 64 * 1024, MOST_MAPPINGS = 512, MOST_PADS = 128, MOST_NAME = 80;
const MAPPINGS = 'ample-midi-mappings', PADS = 'ample-pads', VERSION = 1;
const CONTROL = /^(?:(?:[1-9]|1[0-6]):(?:\d|[1-9]\d|1[01]\d|12[0-7])|n:(?:[1-9]|1[0-6]):(?:\d|[1-9]\d|1[01]\d|12[0-7]))$/;
const isName = (value) => typeof value === 'string' && value.length > 0 && value.length <= 200, short = (value) => (typeof value === 'string' ? value.slice(0, MOST_NAME) : '');
const part = (value) => typeof value === 'number' && value >= 0 && value <= 1;

/** One mapping with only what is known, or null: { control, block, name } or { control, command }, with encoding, takeover, min, max, invert and press when they are not the default. */
function mapping(one) {
  if (!one || typeof one !== 'object' || !CONTROL.test(one.control)) return null;
  const target = isAction(one.command) ? { command: one.command } : isName(one.block) && isName(one.name) ? { block: one.block, name: one.name }
    : Number.isInteger(one.chosen) && one.chosen >= 1 && one.chosen <= 8 ? { chosen: one.chosen } : null;
  if (!target) return null;
  if ((one.encoding !== undefined && !ENCODINGS.includes(one.encoding)) || (one.takeover !== undefined && !TAKEOVERS.includes(one.takeover))) return null;
  if ((one.min !== undefined && !part(one.min)) || (one.max !== undefined && !part(one.max)) || (one.min ?? 0) >= (one.max ?? 1)) return null;
  if (one.press !== undefined && one.press !== 'toggle' && one.press !== 'momentary') return null;
  const pressed = one.press === 'momentary' || (one.press === 'toggle' && !target.command && !one.control.startsWith('n:'));   // a controller that is a button says so
  return {
    control: one.control, ...target, ...(one.encoding && one.encoding !== 'absolute' ? { encoding: one.encoding } : {}),
    ...(one.takeover && one.takeover !== 'pickup' ? { takeover: one.takeover } : {}), ...(one.min > 0 ? { min: one.min } : {}), ...(one.max < 1 ? { max: one.max } : {}),
    ...(one.invert === true ? { invert: true } : {}), ...(pressed ? { press: one.press } : {}),
  };
}
function pad(one) {
  if (!one || typeof one !== 'object' || !Number.isInteger(one.note) || one.note < 0 || one.note > 127) return null;
  if (typeof one.drum === 'string' && /^[a-z][a-z0-9-]{0,39}$/.test(one.drum)) return { note: one.note, drum: one.drum };
  return Number.isInteger(one.pitch) && one.pitch >= 0 && one.pitch <= 127 ? { note: one.note, pitch: one.pitch } : null;
}

/**
 * A preset from its text: { kind: 'mappings' | 'pads', name, device or layout, items, total } where total counts what the file has; { error } when it is no preset. A control or pad that is there
 * twice counts once, the last.
 */
export function readPreset(text) {
  if (typeof text !== 'string' || new TextEncoder().encode(text).length > MOST_BYTES) return { error: 'too large' };
  let file = null;
  try { file = JSON.parse(text); } catch { return { error: 'no preset' }; }
  const kind = file?.format === MAPPINGS ? 'mappings' : file?.format === PADS ? 'pads' : null, list = kind && file[kind];
  if (!kind || !Array.isArray(list)) return { error: 'no preset' };
  if (file.version !== VERSION) return { error: 'newer version' };
  const most = kind === 'pads' ? MOST_PADS : MOST_MAPPINGS, items = new Map();
  for (const one of list) {
    const made = kind === 'pads' ? pad(one) : mapping(one);
    if (made && (items.size < most || items.has(made.control ?? made.note))) items.set(made.control ?? made.note, made);
  }
  return { kind, name: short(file.name), ...(kind === 'pads' ? { layout: short(file.layout) } : { device: short(file.device) }), items: [...items.values()], total: list.length };
}
export const writeMappings = ({ name, device, items }) => `${JSON.stringify({ format: MAPPINGS, version: VERSION, name: short(name), device: short(device), mappings: items }, null, 2)}\n`;
export const writePads = ({ name, layout, items }) => `${JSON.stringify({ format: PADS, version: VERSION, name: short(name), layout: short(layout), pads: items }, null, 2)}\n`;

/** The pads of a preset for a kit (its voices, or null for General MIDI): { pads: { note: to }, used }. A voice the kit has not is skipped. */
export function padsFor(items, voices) {
  const known = new Set(voices ?? VOICES.map(([voice]) => voice)), fit = items.filter((one) => one.pitch !== undefined || known.has(one.drum));
  return { pads: Object.fromEntries(fit.map(({ note, ...to }) => [note, to])), used: fit.length };
}
/** What is said after loading. */
export function loadedText(used, total, what) {
  const left = total - used;
  return left ? `Loaded ${used} of ${total} ${what}; ${left} ${left === 1 ? 'was' : 'were'} not valid.` : `Loaded ${used} ${used === 1 ? what.replace(/s$/, '') : what}.`;
}
