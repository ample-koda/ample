import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import { checkMirror, mirrored, LEFT_OUT_TIER } from './check-pack-mirror.mjs';

// no network: the fetch is a table of what the mirror answers
const base = 'https://mirror.test/audio-packs-2/';
const index = [
  { id: 'a', tier: 'free', asset: 'a.zip', bytes: 100 },
  { id: 'b', tier: 'free', asset: 'b.zip', bytes: 200 },
  { id: 'c', tier: 'free', asset: 'c.zip', bytes: 300 },
  { id: 'd', tier: 'free', asset: 'd.zip', bytes: 400 },
  { id: 'e', tier: 'licensed', asset: 'e.zip', bytes: 500 },
];
const answer = (status, length) => ({ status, headers: { get: (name) => (name.toLowerCase() === 'content-length' && length !== undefined ? String(length) : null) } });
const mirror = (table) => async (url, init) => {
  assert.equal(init.method, 'HEAD');
  const hit = table[url.slice(base.length)];
  if (hit instanceof Error) throw hit;
  return hit ?? answer(404);
};

test('a mirror with every pack at the size of the index has no problem, and the licensed tier is not asked', async () => {
  const asked = [];
  const table = { 'a.zip': answer(200, 100), 'b.zip': answer(200, 200), 'c.zip': answer(200, 300), 'd.zip': answer(200, 400) };
  const result = await checkMirror(index, base, async (url, init) => { asked.push(url); return mirror(table)(url, init); });
  assert.deepEqual(result, { checked: 4, problems: [] });
  assert.deepEqual(asked, ['a.zip', 'b.zip', 'c.zip', 'd.zip'].map((n) => base + n));
});

test('a missing file, a wrong size, no size and a failed request are each one problem that names the pack', async () => {
  const table = { 'a.zip': answer(200, 99), 'b.zip': answer(200), 'd.zip': new Error('connection reset') };   // c.zip is not there at all
  const { checked, problems } = await checkMirror(index, base, mirror(table));
  assert.equal(checked, 4);
  assert.deepEqual(problems, [
    `a: ${base}a.zip is 99 bytes, the index says 100`,
    `b: ${base}b.zip gives no Content-Length, the size cannot be checked`,
    `c: ${base}c.zip answers 404`,
    `d: ${base}d.zip could not be asked (connection reset)`,
  ]);
});

test('only the licensed tier is left out, and the real index has packs to check', () => {
  assert.equal(LEFT_OUT_TIER, 'licensed');
  assert.deepEqual(mirrored(index).map((p) => p.id), ['a', 'b', 'c', 'd']);
  const real = JSON.parse(fs.readFileSync(new URL('../audio-packs/packs-index.json', import.meta.url), 'utf8'));
  assert.ok(mirrored(real).length >= 15);
  assert.ok(mirrored(real).every((p) => p.tier !== 'licensed' && typeof p.asset === 'string' && Number.isInteger(p.bytes)));
});
