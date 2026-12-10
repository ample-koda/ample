// The shared corpus of the mda-piano block (spec-tests/mda-piano/render-cases.json): each case rendered by the JS twin (web/lib/mda-piano-core.mjs), the
// same steps as tests/Ample.Audio.Tests/MdaPianoCorpusTests.cs. The hash is FNV-1a over the float bits of left, then right.
import { readFileSync } from 'node:fs';
import { fileURLToPath } from 'node:url';
import { knobsOf, renderMdaPiano, loadNodeWaves } from '../mda-piano-core.mjs';

const root = fileURLToPath(new URL('../../../', import.meta.url));
export const corpus = () => JSON.parse(readFileSync(root + 'spec-tests/mda-piano/render-cases.json', 'utf8'));
const template = JSON.parse(readFileSync(root + 'spec/templates/mda-piano.json', 'utf8'));
export const DEFAULTS = Object.fromEntries(template.parameters.map((p) => [p.name, String(p.default ?? '')]));

/** The text of an option as MdaPianoRenderer.TextOf reads it: the written value (trimmed, quotes cut) or the template default. */
export const textOf = (written) => (name) => {
  const v = String(written[name] ?? '').trim().replace(/^"+|"+$/g, '');
  return v.length > 0 ? v : DEFAULTS[name] ?? '';
};

export function fnvFloats(...channels) {
  let h = 2166136261;
  const bits = new Uint32Array(1), view = new Float32Array(bits.buffer);
  for (const ch of channels) for (let i = 0; i < ch.length; i++) { view[0] = ch[i]; h = Math.imul((h ^ bits[0]) >>> 0, 16777619) >>> 0; }
  return h;
}

/** The notes of a case: { start, held, pitch, velocity }. */
export const notesOf = (c) => c.notes.map(([start, held, pitch, velocity]) => ({ start, held, pitch, velocity }));

/** Renders a case: { left, right, hash }. */
export async function renderCase(c) {
  await loadNodeWaves();
  const { left, right } = renderMdaPiano(knobsOf(textOf(c.text ?? {})), notesOf(c), c.rate, c.length);
  return { left, right, hash: fnvFloats(left, right) };
}
