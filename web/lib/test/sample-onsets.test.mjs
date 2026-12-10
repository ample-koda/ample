// The transients of slices { mode transients } (twin: tests/Ample.Audio.Tests/SampleOnsetsTests.cs, the same sound and the same starts).
import test from 'node:test';
import assert from 'node:assert/strict';
import { sampleOnsets } from '../sample-onsets.mjs';

// 8000 Hz, one second: square bursts that fall to silence in 800 samples at 1000 (loud), 2600, 2800 (on the tail of 2600), and a steady tone
// from 4800 with a burst of the same level on it at 5600 (the energy rises about 3.8 times there)
export function onsetSound() {
  const x = new Int16Array(8000), sq = (i) => (((i >> 2) & 1) ? 1 : -1);
  const burst = (at, level) => { for (let t = 0; t < 800 && at + t < x.length; t++) x[at + t] += Math.trunc(sq(t) * level * (800 - t) / 800); };
  for (let i = 4800; i < x.length; i++) x[i] = sq(i) * 1000;
  burst(1000, 8000); burst(2600, 4000); burst(2800, 6000); burst(5600, 1000);
  return x;
}

test('each hit after silence starts a part, a hit on a tone only when the sensitivity allows its rise', () => {
  assert.deepEqual(sampleOnsets(onsetSound(), 8000, 50, 400, 36), [1000, 2600, 4800, 5600]);
  assert.deepEqual(sampleOnsets(onsetSound(), 8000, 0, 400, 36), [1000, 2600, 4800]);
});

test('the gap keeps two starts apart, and a smaller gap lets the hit on the tail through', () => {
  assert.deepEqual(sampleOnsets(onsetSound(), 8000, 50, 80, 36), [1000, 2600, 2800, 4800, 5600]);
});

test('count keeps the strongest rises, and a start closer to 0 than the gap is no start', () => {
  assert.deepEqual(sampleOnsets(onsetSound(), 8000, 50, 400, 3), [1000, 2600]);
  assert.deepEqual(sampleOnsets(onsetSound(), 8000, 50, 1200, 36), [2600, 4800]);
  assert.deepEqual(sampleOnsets(new Int16Array(100), 8000, 50, 400, 36), []);
});

test('a steady low saw (a cycle of 13.5 ms) has no hits', () => {
  const saw = Int16Array.from({ length: 8000 }, (_, i) => ((i * 37 % 4000) - 2000) * 8);
  assert.deepEqual(sampleOnsets(saw, 8000, 50, 80, 36), []);
});
