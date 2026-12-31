import test from 'node:test';
import assert from 'node:assert/strict';
import { readdirSync, readFileSync } from 'node:fs';
import { wordPlayed } from '../sound-words.mjs';

const folder = new URL('../../../spec/templates/', import.meta.url);
const parameters = readdirSync(folder).filter((f) => f.endsWith('.json'))
  .flatMap((f) => (JSON.parse(readFileSync(new URL(f, folder), 'utf8')).parameters ?? []).map((p) => ({ ...p, block: f.slice(0, -5) })));

test('a word of a clip that is not written shows what the version plays: the old reading up to ample 3, the new one from ample 4', () => {
  const words = parameters.filter((p) => p.kind === 'choice' && p.default === '' && p.options.some((o) => o.startsWith('ample-legacy-')));
  // one more in this list: check that it too turns with ample 4 (wordPlayed says so for all of them)
  assert.deepEqual(words.map((p) => `${p.block} ${p.name} ${p.options[0]}`), ['midi-clip chord-symbols full', 'midi-clip level-decimals exact', 'midi-clip level-curves exact']);
  for (const p of words) for (const version of [1, 2, 3, 4]) assert.equal(wordPlayed(p, '', version), version < 4 ? 'ample-legacy-v0.3.1' : p.options[0], `${p.name} in ample ${version}`);
});

test('a written word, a choice with a default and one without an old reading stay as they are', () => {
  const of = (block, name) => parameters.find((p) => p.block === block && p.name === name);
  for (const word of ['full', 'ample-legacy-v0.3.1', 'other']) assert.equal(wordPlayed(of('midi-clip', 'chord-symbols'), word, 4), word);
  assert.equal(wordPlayed(of('filter', 'model'), '', 4), '');
  assert.equal(wordPlayed(of('synth', 'ties'), '', 4), '');
  assert.equal(wordPlayed(null, '', 4), '');
});
