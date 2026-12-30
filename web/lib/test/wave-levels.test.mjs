import test from 'node:test';
import assert from 'node:assert/strict';
import { blockWaveShape, waveLevels } from '../wave-shape.mjs';

const pairs = [-0.5, 0.25, -0.1, 0.1, 0, 0, -1, 0.2];

test('levels: the loudest part of each step, the loudest step is 1', () => {
  assert.deepEqual(waveLevels(pairs, 4), [0.5, 0.1, 0, 1]);
  assert.deepEqual(waveLevels(pairs, 2), [0.5, 1]);
  assert.deepEqual(waveLevels([0, 0.0001, 0, 0], 2), [0, 0]);
});

test('the shapes of the styles keep inside the area and leave silence out', () => {
  for (const style of ['head', 'bars', 'leds']) {
    for (const [x, y, w, h] of blockWaveShape(style, pairs, 300, 60).boxes) assert.ok(x >= 4 && y >= 0 && x + w <= 296 && y + h <= 60 - 3 + 1e-9, style);
  }
  const hills = blockWaveShape('hills', pairs, 300, 60).polygon;
  assert.deepEqual(hills[0], [4, 57]);
  assert.ok(hills.every(([x, y]) => x <= 296 && y >= 3 && y <= 57));
  assert.deepEqual(blockWaveShape('bars', [], 300, 60), { boxes: [] });
  assert.deepEqual(blockWaveShape('bars', pairs, 0, 0), { boxes: [] });
});
