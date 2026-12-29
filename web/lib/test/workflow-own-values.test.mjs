import test from 'node:test';
import assert from 'node:assert/strict';

const kept = new Map();
globalThis.localStorage = { getItem: (k) => kept.get(k) ?? null, setItem: (k, v) => kept.set(k, String(v)), removeItem: (k) => kept.delete(k) };
const { behaviour, chooseWorkflow, ownBehaviours, setBehaviour } = await import('../../app/workflow.js');

test('an own value stays when the workflow changes, until it is given back', () => {
  chooseWorkflow('nectar');
  setBehaviour('block.open', 'source');
  chooseWorkflow('ample');
  chooseWorkflow('nectar');
  assert.equal(behaviour('block.open'), 'source');
  assert.deepEqual(ownBehaviours(), { 'block.open': 'source' });
  setBehaviour('block.open', null);
  assert.equal(behaviour('block.open'), 'editor');
});
