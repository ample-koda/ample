import test from 'node:test';
import assert from 'node:assert/strict';
import { chopChannel, chopSettings, sliceStarts, parsePattern } from '../clientside-chop.mjs';

const RATE = 8000;
const sound = Float32Array.from({ length: 800 }, (_, i) => (i === 100 ? 4 : 3.162e-5 * Math.sin(i * 0.37)));

test('a single slice keeps the quiet sine unrounded and the peak above full scale', () => {
  const starts = sliceStarts(sound, RATE, { slices: '0' });
  const out = chopChannel(sound, starts, parsePattern('1', starts.length), RATE, 200, chopSettings({ slices: '0', pattern: '1' }));
  assert.ok([...out].some((v) => v !== 0 && Math.abs(v) < 1 / 32768));
  assert.ok([...out].some((v) => Math.abs(v) > 1));
});
