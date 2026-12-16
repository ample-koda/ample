import test from 'node:test';
import assert from 'node:assert/strict';
import { instrumentFloatOut, instrumentFloatSample, synthFloatSample } from '../instrument-float.mjs';

test('an instrument sample is the core sample times the gain over 32768, with no clip', () => {
  assert.equal(instrumentFloatSample(65536, 1), 2);
  assert.equal(instrumentFloatSample(16384, 0.5), Math.fround(0.25));
});

test('a missing right channel is the left channel', () => {
  const [l, r] = instrumentFloatOut(Float32Array.from([1, 2]), null, 1);
  assert.equal(l, r);
});

test('the synth sum above full scale stays', () => {
  assert.equal(synthFloatSample(49152), 1.5);
});
