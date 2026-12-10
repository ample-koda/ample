// The shared corpus of the macro block (spec-tests/macro/render-cases.json): each case rendered by the JS twin (web/lib/macro-core.mjs), the
// same steps as tests/Ample.Audio.Tests/MacroCorpusTests.cs. The hash is FNV-1a over the float bits of left, then right.
import { readFileSync } from 'node:fs';
import { fileURLToPath } from 'node:url';
import { knobsOf, renderMacro, checkUserData, userDataSlots, MODULE_RATE } from '../macro-core.mjs';
import { resample, sourceLength } from '../mutable-resampler.mjs';
import { f } from '../macro-stmlib.mjs';
import { loadNodeTables } from '../macro-tables.mjs';

const root = fileURLToPath(new URL('../../../', import.meta.url));
export const corpus = () => JSON.parse(readFileSync(root + 'spec-tests/macro/render-cases.json', 'utf8'));
const template = JSON.parse(readFileSync(root + 'spec/templates/macro.json', 'utf8'));
export const DEFAULTS = Object.fromEntries(template.parameters.map((p) => [p.name, String(p.default ?? '')]));

/** The text of an option as MacroRenderer.Text reads it: the written value (trimmed, quotes cut) or the template default. */
export const textOf = (written) => (name) => {
  const v = String(written[name] ?? '').trim().replace(/^"+|"+$/g, '');
  return v.length > 0 ? v : DEFAULTS[name] ?? '';
};

const lcg = (s) => (Math.imul(s, 1664525) + 1013904223) >>> 0;
export function lcgBytes(seed, n) {
  const out = new Uint8Array(n);
  let s = seed >>> 0;
  for (let i = 0; i < n; i++) { s = lcg(s); out[i] = s >>> 24; }
  return out;
}

/** The 16-bit samples of a CV input of the corpus. */
export function cvSamples(c) {
  const out = new Int16Array(c.samples);
  let s = (c.seed ?? 1) >>> 0;
  for (let i = 0; i < c.samples; i++) {
    switch (c.shape) {
      case 'constant': out[i] = c.value; break;
      case 'ramp': out[i] = Math.trunc((i * c.value) / c.samples); break;
      case 'square': out[i] = i % c.period < c.width ? c.value : 0; break;
      default: s = lcg(s); out[i] = ((s >>> 16) - 32768) >> 2; break;
    }
  }
  return out;
}

/** A CV input at 48 kHz, `moduleLength` samples: mono (stereo: the mean of left and the left halved), /32768, resampled. */
export function cvOf(c, moduleLength) {
  const left = cvSamples(c), mono = new Float32Array(left.length);
  for (let i = 0; i < mono.length; i++) mono[i] = f((c.stereo ? f((left[i] + (left[i] >> 1)) * 0.5) : left[i]) / 32768);
  const module = new Float32Array(moduleLength);
  resample(mono, c.rate, module, MODULE_RATE);
  return module;
}

/** The bytes of a user data file of the corpus (a six-op bank may be wrapped as a 32-voice .syx). */
export function dataBytes(kind, d) {
  const page = lcgBytes(d.seed, 4096);
  if (kind === 'wavetable-bank') for (let i = 0; i < 64; i++) page[i] %= 207;
  if (kind !== 'six-op-bank' || !d.syx) return page;
  const syx = new Uint8Array(4104);
  syx.set([0xF0, 0x43, 0x00, 0x09, 0x20, 0x00]);
  syx.set(page, 6);
  let sum = 0;
  for (const b of page) sum += b;
  syx[4102] = (-sum) & 0x7F;
  syx[4103] = 0xF7;
  return syx;
}

/** A curve of the corpus: [[sample, percent], ...] held until the next point, as floats 0..1 per sample of the take. */
export function curveOf(points, length) {
  const out = new Float32Array(length);
  let j = 0;
  for (let i = 0; i < length; i++) {
    while (j + 1 < points.length && points[j + 1][0] <= i) j++;
    out[i] = f(points[j][1] / 100);
  }
  return out;
}

export function fnvFloats(...channels) {
  let h = 2166136261;
  const bits = new Uint32Array(1), view = new Float32Array(bits.buffer);
  for (const ch of channels) for (let i = 0; i < ch.length; i++) { view[0] = ch[i]; h = Math.imul((h ^ bits[0]) >>> 0, 16777619) >>> 0; }
  return h;
}

/** Renders a case: { left, right, hash }. */
export async function renderCase(c) {
  await loadNodeTables();
  const text = textOf(c.text ?? {});
  let k = knobsOf(text);
  const curves = c.curves ?? {};
  k = { ...k, harmonicsCurve: curves.harmonics ? curveOf(curves.harmonics, c.length) : null,
    timbreCurve: curves.timbre ? curveOf(curves.timbre, c.length) : null, morphCurve: curves.morph ? curveOf(curves.morph, c.length) : null };
  const moduleLength = sourceLength(c.length, MODULE_RATE, c.rate);
  const cvIn = c.cv ?? {}, cv = {};
  for (const [input, key] of [['engine-in', 'engine'], ['fm-in', 'fm'], ['harmonics-in', 'harmonics'], ['timbre-in', 'timbre'], ['morph-in', 'morph'],
    ['trigger-in', 'trigger'], ['level-in', 'level']]) cv[key] = cvIn[input] ? cvOf(cvIn[input], moduleLength) : null;
  const data = c.data ?? {};
  const read = (kind) => (data[kind] ? checkUserData('fx', kind, 'file', kind, dataBytes(kind, data[kind])) : null);
  const userData = userDataSlots(k, read('wavetable-bank'), read('terrain'), read('six-op-bank'));
  const notes = (c.notes ?? []).map(([start, held, pitch, velocity]) => ({ start, held, pitch: f(pitch), velocity }));
  const { left, right } = renderMacro(k, notes, c.rate, BigInt(c.seed ?? '0'), c.length, cv, userData);
  return { left, right, hash: fnvFloats(left, right) };
}
