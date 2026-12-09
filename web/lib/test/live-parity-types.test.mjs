import test from 'node:test';
import assert from 'node:assert/strict';
import { PARITY_REFERENCES, LIVE_PARITY_TYPES } from '../dsp-references.mjs';
import { parityCheck } from '../../app/live-parity.js';

test('a block without a live effect graph (the instruments) has no parity check', async () => {
  for (const type of Object.keys(PARITY_REFERENCES).filter((t) => !LIVE_PARITY_TYPES.has(t))) assert.equal(await parityCheck(type, {}), null, type);
  assert.ok(Object.keys(PARITY_REFERENCES).some((t) => !LIVE_PARITY_TYPES.has(t)), 'at least the synth and the sampler');
  for (const type of LIVE_PARITY_TYPES) assert.ok(PARITY_REFERENCES[type], type);
});
