// The shared corpus of the modal block (spec-tests/modal/render-cases.json): each case rendered by the JS twin (web/lib/modal-core.mjs), the
// same steps as tests/Ample.Audio.Tests/ModalCorpusTests.cs. The hash is FNV-1a over the float bits of left, then right.
import { readFileSync } from 'node:fs';
import { fileURLToPath } from 'node:url';
import { knobsOf, renderModal, moduleLength, toModuleRate, loadNodeSamples } from '../modal-core.mjs';
import { f } from '../macro-stmlib.mjs';

const root = fileURLToPath(new URL('../../../', import.meta.url));
export const corpus = () => JSON.parse(readFileSync(root + 'spec-tests/modal/render-cases.json', 'utf8'));
const template = JSON.parse(readFileSync(root + 'spec/templates/modal.json', 'utf8'));
export const DEFAULTS = Object.fromEntries(template.parameters.map((p) => [p.name, String(p.default ?? '')]));

/** The text of an option as ModalRenderer.Text reads it: the written value (trimmed, quotes cut) or the template default. */
export const textOf = (written) => (name) => {
  const v = String(written[name] ?? '').trim().replace(/^"+|"+$/g, '');
  return v.length > 0 ? v : DEFAULTS[name] ?? '';
};

const lcg = (s) => (Math.imul(s, 1664525) + 1013904223) >>> 0;

/** The 16-bit samples of an input of the corpus. */
export function inputSamples(c) {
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

/** An input at 32 kHz, `length` samples: mono (stereo: the mean of left and the left halved), /32768, resampled. */
export function inputOf(c, length) {
  const left = inputSamples(c), mono = new Float32Array(left.length);
  for (let i = 0; i < mono.length; i++) mono[i] = f((c.stereo ? f((left[i] + (left[i] >> 1)) * 0.5) : left[i]) / 32768);
  return toModuleRate(mono, c.rate, length);
}

export function fnvFloats(...channels) {
  let h = 2166136261;
  const bits = new Uint32Array(1), view = new Float32Array(bits.buffer);
  for (const ch of channels) for (let i = 0; i < ch.length; i++) { view[0] = ch[i]; h = Math.imul((h ^ bits[0]) >>> 0, 16777619) >>> 0; }
  return h;
}

/** Renders a case: { left, right, hash }. */
export async function renderCase(c, knobs = null) {
  await loadNodeSamples();
  const k = knobs ?? knobsOf(textOf(c.text ?? {}));
  const length = moduleLength(c.length, c.rate), given = c.inputs ?? {};
  const input = (name) => (given[name] ? inputOf(given[name], length) : null);
  const inputs = { blow: input('blow-in'), strike: input('strike-in'), fm: input('fm-in') };
  const notes = (c.notes ?? []).map(([start, held, pitch, velocity]) => ({ start, held, pitch: f(pitch), velocity }));
  const { left, right } = renderModal(k, notes, c.rate, BigInt(c.seed ?? '0'), c.length, inputs);
  return { left, right, hash: fnvFloats(left, right) };
}
