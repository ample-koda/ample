import test from 'node:test';
import assert from 'node:assert/strict';
import { sameChannels, sameSamples } from './sample-compare.mjs';

test('a comparison that would compare nothing fails', () => {
  const one = Float32Array.of(1, 2), other = Float32Array.of(1, 3);
  assert.throws(() => sameChannels(one, other), /not a list of samples/);
  assert.throws(() => sameSamples([one], [other]), /use sameChannels/);
});

test('the first difference is named', () => {
  sameChannels([Float32Array.of(1, 2)], [Float32Array.of(1, 2)]);
  assert.throws(() => sameChannels([Float32Array.of(1, 2)], [Float32Array.of(1, 3)]), /channel 0: first difference at sample 1/);
});
