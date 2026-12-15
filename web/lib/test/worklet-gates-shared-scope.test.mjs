// The garbage gate of a shared worklet scope (#2774): a page plays all its blocks in one AudioWorkletGlobalScope, so a module's code meets every mode
// those blocks use. Here one process plays the same worklet in its modes one after another and back (the effects with a math word in
// exact and platform maths, the llama with its clean limit and its knee, the six-op engines of the macro block plain and as a drone), and each must still play with no young collection and less than
// BOUND bytes of heap growth in a second once warm. The order is the test: each sequence is one test, its steps in the order written.
import test from 'node:test';
import assert from 'node:assert/strict';
import { BOUND, RATE } from './worklet-gate.mjs';
import { LEGACY, gateOf, specOf } from './worklet-gate-specs.mjs';

// each step is a spec of the catalogue (worklet-gate-specs.mjs), by id
const SEQUENCES = {
  'llama clean limit, knee and back': ['llama ample 3', 'llama ample 2', 'llama ample 3'],
  'macro six-op plain, drone and back': [
    'macro six-op-1 plain', 'macro six-op-1 drone', 'macro six-op-2 plain', 'macro six-op-2 drone', 'macro six-op-3 plain', 'macro six-op-3 drone',
    'macro six-op-1 plain',
  ],
  'orbitkick exact, platform and back': ['orbitkick exact', `orbitkick ${LEGACY}`, 'orbitkick exact'],
  'talkbox exact, platform and back': ['talkbox exact', `talkbox ${LEGACY}`, 'talkbox exact'],
};

for (const [id, steps] of Object.entries(SEQUENCES)) {
  test(`${id}: every step plays with no garbage once warm, in one scope (the gate of an AudioWorklet)`, async () => {
    const failed = [];   // every step runs, so a red run names each step that made garbage
    for (const [n, step] of steps.entries()) {
      const { heard, grown, collections } = await gateOf(specOf(step));
      if (!(heard > RATE / 4)) failed.push(`${n + 1} ${step}: not heard (${heard} samples of the first second are not 0)`);
      if (collections !== 0) failed.push(`${n + 1} ${step}: ${collections} young collections in the quietest second`);
      if (!(grown < BOUND)) failed.push(`${n + 1} ${step}: the heap grew ${grown} bytes in a second`);
    }
    assert.deepEqual(failed, []);
  });
}
