// #2517: a live twin is compared with the build at its absolute level. Most do it through their DSP vectors (dsp-conformance); a live block without a
// vector names here the test that compares its absolute level (samples, a hash or the level per window) with a corpus the engine wrote.
import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync, readdirSync, existsSync } from 'node:fs';

const root = new URL('../../../', import.meta.url);
const WITHOUT_VECTOR = {
  'delay-llama': ['web/lib/test/delay-llama-twin.test.mjs', 'the level per 0.1 s within 0.5 dB of spec-tests/curves/delay-llama-twin.json (DelayLlamaTwinTests.cs)'],
  'mda-piano': ['web/lib/test/mda-piano-twin.test.mjs', 'the hash of every case of the MdaPianoCorpusTests.cs corpus, bit for bit'],
};

test('every live block has DSP vectors or names the test that compares its absolute level with the build', () => {
  const vectored = new Set(readdirSync(new URL('web/lib/dsp-vectors/', root)).filter((f) => f.endsWith('.json') && f !== 'index.json').map((f) => f.slice(0, -5)));
  const rows = readFileSync(new URL('docs/clientside-preview/coverage.md', root), 'utf8').split('\n').filter((l) => /^\| [a-z]/.test(l)).map((l) => l.split('|').map((c) => c.trim()));
  const live = rows.filter((r) => r[3] === 'live').map((r) => r[1]);
  assert.ok(live.length > 20, `live blocks read from coverage.md: ${live.length}`);
  const missing = live.filter((type) => !vectored.has(type) && !(type in WITHOUT_VECTOR));
  assert.deepEqual(missing, [], 'a live block without vectors: add vector cases, or name its absolute-level test in WITHOUT_VECTOR');
  for (const [type, [file]] of Object.entries(WITHOUT_VECTOR)) {
    assert.ok(live.includes(type) && !vectored.has(type), `${type} is not a live block without vectors any more: take it out of the list`);
    assert.ok(existsSync(new URL(file, root)), `${type}: ${file} is gone`);
  }
});
