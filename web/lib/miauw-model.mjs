// The Miauw block in the browser, without any page objects: how the controls read and write the lines of the block, the presets, and the cat avatar
// (vector layers whose numbers follow named values: mouth, level, pitch, vibrato, blink, beat, singing). Drawing lives in app/miauw-avatar.js. @ample:miauw

import { CAT_AVATAR } from './miauw-avatar-data.mjs';
import { CAT_CONTROLS } from './miauw-controls-data.mjs';

export { CAT_AVATAR, CAT_CONTROLS };
export const VALUE_NAMES = ['mouth', 'level', 'pitch', 'vibrato', 'blink', 'beat', 'singing'];
const LIMITS = { layers: 400, depth: 4, path: 2000, number: 5000, bytes: 256 * 1024 };
const clamp = (v, lo, hi) => Math.min(hi, Math.max(lo, v));
const clean = (v) => String(v ?? '').replace(/^"|"$/g, '').trim();

export const PARAMS = CAT_CONTROLS.params;
export const PRESETS = CAT_CONTROLS.presets;
export const PAGES = CAT_CONTROLS.pages;
export const paramById = (id) => PARAMS.find((p) => p.id === id);

/** The control kind: what the file says, a labelled step list is a choice, else a knob. */
export function controlOf(param) {
  if (param.control) return param.control;
  return param.labels ? 'choice' : 'knob';
}

/** The text a line of the block gets for a value: names for voice and say, on/off for poly, plain numbers otherwise. */
export function lineValue(param, value) {
  const v = Number(value);
  if (param.labels) return param.labels[clamp(Math.round(v), 0, param.labels.length - 1)];
  if (param.id === 'poly') return v >= 0.5 ? 'on' : 'off';
  if (param.step === 1) return String(Math.round(clamp(v, param.min, param.max)));
  return String(Number(clamp(v, param.min, param.max).toFixed(3)));
}

/** The number of a line's text (a name for voice and say, on/off for poly), or the default when there is no such line or it cannot be read. */
export function readValue(param, text) {
  const t = clean(text);
  if (t === '') return param.default;
  if (param.labels) {
    const i = param.labels.findIndex((l) => l.toLowerCase() === t.toLowerCase());
    if (i >= 0) return i;
  }
  if (param.id === 'poly') return /^(on|1|true)$/i.test(t) ? 1 : /^(off|0|false)$/i.test(t) ? 0 : param.default;
  const v = Number.parseFloat(t);
  return Number.isFinite(v) ? clamp(v, param.min, param.max) : param.default;
}

export const readAll = (params) => Object.fromEntries(PARAMS.map((p) => [p.id, readValue(p, params?.[p.id])]));

/** The lines a preset writes: one { name, value } for each value it lists (there is no preset line). */
export function presetLines(preset) {
  const lines = [];
  for (const [id, value] of Object.entries(preset?.values || {})) {
    const param = paramById(id);
    if (param) lines.push({ name: id, value: lineValue(param, value) });
  }
  return lines;
}

/** Choosing a preset: its values are written and every other cat line the block has is removed, as one change (like the native Studio). */
export function presetChanges(params, preset) {
  const values = preset?.values || {}, changes = [];
  for (const p of PARAMS) {
    if (values[p.id] !== undefined) changes.push({ name: p.id, value: lineValue(p, values[p.id]) });
    else if (params && params[p.id] !== undefined) changes.push({ name: p.id, remove: true });
  }
  return changes;
}

/** The preset whose values are exactly the cat lines the block has (nothing else of the cat written), else "(none)". */
export function presetOf(params) {
  const written = PARAMS.filter((p) => params && params[p.id] !== undefined);
  for (const preset of PRESETS) {
    const ids = Object.keys(preset.values || {});
    if (ids.length !== written.length) continue;
    if (written.every((p) => preset.values[p.id] !== undefined && readValue(p, params[p.id]) === readValue(p, lineValue(p, preset.values[p.id])))) return preset.name;
  }
  return '(none)';
}

/** "(none)": removes every line of the cat that the block has (enabled stays). */
export const removeLines = (params) => PARAMS.filter((p) => params && params[p.id] !== undefined).map((p) => ({ name: p.id, remove: true }));

/** The pad of the Mouth section: x and y in 0..1 become the two lines. */
export function padLines(xParam, yParam, x, y) {
  const at = (p, f) => p.min + clamp(f, 0, 1) * (p.max - p.min);
  return [{ name: xParam.id, value: lineValue(xParam, at(xParam, x)) }, { name: yParam.id, value: lineValue(yParam, at(yParam, y)) }];
}

/** What the avatar's numbers follow. state: { singing, level 0..1, mouth 0..1, pitch (midi note) or null, vibrato 0..1 }. */
export function avatarValues(state, seconds) {
  const singing = Boolean(state?.singing);
  const level = singing ? clamp(Number(state.level) || 0, 0, 1) : 0;
  return {
    singing: singing ? 1 : 0,
    level,
    mouth: singing ? clamp((Number(state.mouth) || 0) * (0.4 + level), 0, 1) : 0,
    pitch: singing && state.pitch != null ? clamp((state.pitch - 36) / 60, 0, 1) : 0,
    vibrato: singing ? Math.sin(seconds * 2 * Math.PI * 4) * (Number(state.vibrato) || 0) : 0,   // sample-math-ok: the face of the cat, no sample
    blink: !singing && seconds % 4.2 < 0.16 ? 1 : 0,
    beat: singing ? Math.sin(seconds * 2 * Math.PI * 1.6) : 0,   // sample-math-ok: the face of the cat, no sample
  };
}

const limit = (x) => (Number.isFinite(x) ? clamp(x, -LIMITS.number, LIMITS.number) : 0);
const colour = (text) => { if (!/^#[0-9a-fA-F]{6}$/.test(String(text))) throw new Error('A colour of the avatar is not #rrggbb.'); return String(text); };
const nameOf = (text) => { if (!VALUE_NAMES.includes(text)) throw new Error(`The avatar uses an unknown value '${text}'.`); return text; };
function number(raw) {
  if (raw === undefined) return { base: 0, parts: [] };
  if (typeof raw === 'number') return { base: limit(raw), parts: [] };
  if (!raw || typeof raw !== 'object') throw new Error('A number of the avatar is not valid.');
  let base = 0; const parts = [];
  for (const [key, factor] of Object.entries(raw)) {
    if (key === 'base') base = limit(Number(factor));
    else parts.push([nameOf(key), limit(Number(factor))]);
  }
  return { base, parts };
}
export const numberAt = (n, values) => n.parts.reduce((x, [name, factor]) => x + factor * values[name], n.base);

/** Reads avatar data (an object or its text) with the same limits as the native Studio: size, layers, depth, path length, number range. Throws when it is not acceptable. */
export function parseAvatar(source) {
  if (typeof source === 'string' && source.length > LIMITS.bytes) throw new Error('The avatar file is too big.');
  const root = typeof source === 'string' ? JSON.parse(source) : source;
  const width = Number(root?.width), height = Number(root?.height);
  if (!(width >= 10 && width <= 2000) || !(height >= 10 && height <= 2000)) throw new Error('The avatar has an unusable size.');
  let count = 0;
  const read = (list, depth) => list.map((e) => {
    if (++count > LIMITS.layers) throw new Error('The avatar has too many layers.');
    const layer = { shape: e.shape, when: e.when === undefined ? null : nameOf(e.when), unless: e.unless === undefined ? null : nameOf(e.unless),
      fill: e.fill === undefined ? null : colour(e.fill), stroke: null, strokeWidth: 1 };
    if (e.stroke !== undefined) { layer.stroke = colour(e.stroke); layer.strokeWidth = e.strokeWidth === undefined ? 1 : clamp(Number(e.strokeWidth) || 0, 0, 100); }
    if (e.shape === 'ellipse') Object.assign(layer, { a: number(e.cx), b: number(e.cy), c: number(e.rx), d: number(e.ry) });
    else if (e.shape === 'path') {
      const d = String(e.d ?? '');
      if (d.length > LIMITS.path || /[^0-9MmLlHhVvCcSsQqTtAaZz .,-]/.test(d)) throw new Error('A path of the avatar is not valid.');
      layer.d = d;
    } else if (e.shape === 'group') {
      if (depth >= LIMITS.depth) throw new Error('The groups of the avatar are too deep.');
      const pivot = e.pivot ? [limit(Number(e.pivot[0])), limit(Number(e.pivot[1]))] : [0, 0];
      Object.assign(layer, { a: number(e.dx), b: number(e.dy), c: number(e.rotate), pivot, children: read(e.layers, depth + 1) });
    } else throw new Error(`The avatar has an unknown shape '${e.shape}'.`);
    return layer;
  });
  const layers = read(root.layers, 0);
  return { width, height, layers, count };
}

/** The layers that show for these values, in drawing order, with their numbers: when / unless as in the native drawing; a group moves, then turns about its pivot. */
export function visibleLayers(layers, values, out = []) {
  for (const layer of layers) {
    if (layer.when && values[layer.when] <= 0) continue;
    if (layer.unless && values[layer.unless] > 0) continue;
    if (layer.shape === 'group') {
      out.push({ layer, enter: true, dx: numberAt(layer.a, values), dy: numberAt(layer.b, values), angle: numberAt(layer.c, values) });
      visibleLayers(layer.children, values, out);
      out.push({ layer, enter: false });
    } else if (layer.shape === 'ellipse') {
      const [cx, cy] = [numberAt(layer.a, values), numberAt(layer.b, values)];
      out.push({ layer, cx, cy, rx: Math.max(0, numberAt(layer.c, values)), ry: Math.max(0, numberAt(layer.d, values)) });
    }
    else out.push({ layer });
  }
  return out;
}
