// Compares takes sample by sample and reports the first difference only. assert.deepEqual on whole takes prints a diff
// of the whole array when it fails: one run on 64,000 samples grew to 9 GB (tools/check-sample-asserts.mjs refuses it).
import assert from 'node:assert/strict';

const equal = (a, b) => a === b || (Number.isNaN(a) && Number.isNaN(b));

/** Fails with the first index where `actual` and `expected` differ (length first), and both values there. */
export function sameSamples(actual, expected, what = 'samples') {
  // a number has no length: two of them would compare nothing and pass
  assert.ok(typeof actual?.length === 'number' && typeof expected?.length === 'number', `${what}: not a list of samples; use sameSamples for one channel`);
  assert.equal(actual.length, expected.length, `${what}: length ${actual.length}, expected ${expected.length}`);
  for (let i = 0; i < actual.length; i++) {
    if (typeof actual[i] === 'object' || typeof expected[i] === 'object') {
      assert.fail(`${what}: item ${i} is not a sample; use sameChannels for a list of channels`);
    }
    if (!equal(actual[i], expected[i])) assert.fail(`${what}: first difference at sample ${i}: ${actual[i]}, expected ${expected[i]}`);
  }
}

/** sameSamples per channel of two lists of channels. */
export function sameChannels(actual, expected, what = 'channels') {
  assert.equal(actual.length, expected.length, `${what}: ${actual.length} channels, expected ${expected.length}`);
  for (let c = 0; c < actual.length; c++) sameSamples(actual[c], expected[c], `${what}, channel ${c}`);
}
