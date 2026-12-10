import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { sfzZones, under, MissingFile } from '../sfz-twin.mjs';
import { renderSeed, SEED_FREE_TYPES, deriveSeed } from '../stable-rng.mjs';

// The folders an SFZ file may write (spec-tests/sfz-paths/cases.json): the C# test SfzReaderTests reads the same table.
const table = JSON.parse(readFileSync(new URL('../../../spec-tests/sfz-paths/cases.json', import.meta.url), 'utf8'));
const wav = (() => {
  const bytes = new Uint8Array(48), view = new DataView(bytes.buffer), put = (at, text) => [...text].forEach((c, i) => { bytes[at + i] = c.charCodeAt(0); });
  put(0, 'RIFF'); view.setUint32(4, 40, true); put(8, 'WAVEfmt '); view.setUint32(16, 16, true); view.setUint16(20, 1, true); view.setUint16(22, 1, true);
  view.setUint32(24, 44100, true); view.setUint32(28, 88200, true); view.setUint16(32, 2, true); view.setUint16(34, 16, true); put(36, 'data'); view.setUint32(40, 4, true);
  return bytes;
})();
const text = (s) => new TextEncoder().encode(s);
const project = (sfz) => ({
  'kit.sfz': text(sfz), 't.wav': wav, 'sub/t.wav': wav, 'i.sfz': text('<region> sample=t.wav lokey=0'), 'sub/i.sfz': text('<region> sample=t.wav lokey=0'),
});
const BS = String.fromCharCode(92);
const join = (d, name) => (d.endsWith('/') || d.endsWith(BS) ? d : `${d}/`) + name;
const uses = {
  sample: (d) => `<region> sample=${join(d, 't.wav')} lokey=0`,
  default_path: (d) => `<region> default_path=${d} sample=t.wav lokey=0`,
  include: (d) => `#include "${join(d, 'i.sfz')}"`,
};
const read = (sfz) => sfzZones({ files: project(sfz), rate: 44100, dry: true }, 'kit.sfz', 0);

for (const [use, write] of Object.entries(uses)) {
  test(`${use}: the folders that stay inside the project are read`, () => {
    for (const d of table.allowed) assert.doesNotThrow(() => read(write(d)), `${use} ${JSON.stringify(d)}`);
  });
  test(`${use}: the folders that leave the project, or name a drive or an absolute path, are refused`, () => {
    for (const d of table.refused) {
      assert.throws(() => read(write(d)), (e) => !(e instanceof MissingFile) && /outside the allowed folder/.test(e.message), `${use} ${JSON.stringify(d)}`);
    }
  });
}

test('under: a path inside the folder of the SFZ file, and what it resolves to', () => {
  assert.equal(under('lib', 'a/../b.wav'), 'lib/b.wav');
  assert.equal(under('lib', '../top.wav'), 'top.wav');
  assert.equal(under('', `sub${BS}t.wav`), 'sub/t.wav');
  assert.throws(() => under('lib', '../../x.wav'), /outside/);
  assert.throws(() => under('lib', 'a\u0000b'), /outside/);
});

test('the render seed of the instruments is 0 whatever the master seed, and the seed-free set is the one of the engine', () => {
  assert.equal(renderSeed('sampler', 424242n, 'fx'), 0n);
  assert.equal(renderSeed('synth', 424242n, 'fx', '5'), 0n);
  assert.equal(renderSeed('drums', 9n, 'kit'), deriveSeed(9n, ['block', 'kit', 'seed', 'seed']));
  assert.equal(renderSeed('drums', 9n, 'kit', '77'), 77n);
  const cs = readFileSync(new URL('../../../src/Ample.Engine/Engine/BuildEngine.cs', import.meta.url), 'utf8');
  const set = /SeedFree = new\(StringComparer\.Ordinal\)\s*\{([^}]*)\}/.exec(cs)[1];
  assert.deepEqual([...set.matchAll(/"([^"]+)"/g)].map((m) => m[1]).sort(), [...SEED_FREE_TYPES].sort());
});
