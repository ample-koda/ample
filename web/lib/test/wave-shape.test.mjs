import test from 'node:test';
import assert from 'node:assert/strict';
import { waveColumns, blockHue, blockColors, blockColorsOnLight, pairsOf } from '../wave-shape.mjs';

test('a column over several buckets keeps the loudest moment of them', () => {
  // eight buckets, one loud spike in bucket 5; two columns must still show it
  const pairs = [];
  for (let i = 0; i < 8; i++) pairs.push(i === 5 ? -0.9 : -0.1, i === 5 ? 0.8 : 0.1);
  const cols = waveColumns(pairs, 2);
  assert.equal(cols.length, 4);
  assert.ok(Math.abs(cols[2] + 0.9) < 1e-6 && Math.abs(cols[3] - 0.8) < 1e-6, `${[...cols]}`);
  assert.ok(Math.abs(cols[1] - 0.1) < 1e-6);
});

test('a part of the take reads only its own buckets', () => {
  const pairs = [-0.5, 0.5, -0.5, 0.5, -0.2, 0.2, -0.2, 0.2];
  const second = waveColumns(pairs, 4, 0.5, 1);
  for (let x = 0; x < 4; x++) assert.ok(Math.abs(second[x * 2 + 1] - 0.2) < 1e-6, `${[...second]}`);
});

test('more columns than buckets reads the bucket each column lies in, and silence stays at the middle line', () => {
  const cols = waveColumns([0, 0, -1, 1], 8);
  assert.equal(cols[1], 0);
  assert.equal(cols[15], 1);
  assert.equal(waveColumns([], 10).every((v) => v === 0), true);
  assert.equal(waveColumns([-0.3, 0.3], 0).length, 0);
});

test('a block keeps its colour on every call and different blocks mostly differ', () => {
  assert.equal(blockHue('bass'), blockHue('bass'));
  const hues = new Set(['bass', 'drums', 'lead', 'pad', 'vox', 'keys'].map(blockHue));
  assert.ok(hues.size >= 5);
  assert.match(blockColors('bass').body, /^hsl\(\d+ 70% 58%\)$/);
});

test('the pair list is found in the object of the peaks route and in a plain list', () => {
  assert.deepEqual(pairsOf({ peaks: [1, 2] }), [1, 2]);
  assert.deepEqual(pairsOf([3, 4]), [3, 4]);
  assert.deepEqual(pairsOf(null), []);
});

test('a clip that starts before its take or runs past its end shows silence there, not a stretched shape', () => {
  const cols = waveColumns([-0.5, 0.5, -0.5, 0.5], 4, -0.5, 1.5);
  assert.deepEqual([...cols].map((v) => Math.round(v * 10) / 10), [0, 0, -0.5, 0.5, -0.5, 0.5, 0, 0]);
});

test('on a light page a block keeps its hue, on a pale ground and with a wave darker than it', () => {
  const parts = (text) => /^hsl\((\d+) \d+% (\d+)%\)$/.exec(text).slice(1).map(Number);
  const [hue, ground] = parts(blockColorsOnLight('bass').ground), [same, body] = parts(blockColorsOnLight('bass').body);
  assert.deepEqual([hue, same], [blockHue('bass'), blockHue('bass')]);
  assert.ok(ground >= 85 && body <= 45);
});
