import test from 'node:test';
import assert from 'node:assert/strict';
import { mergeKeys } from '../merge-keys.mjs';

test('a change of this tab does not take the change of another tab away', () => {
  assert.deepEqual(mergeKeys({ a: 1 }, { a: 1, mine: 2 }, { a: 1, theirs: 3 }), { a: 1, mine: 2, theirs: 3 });
  assert.deepEqual(mergeKeys({ a: 1, b: 2 }, { b: 2 }, { a: 1, b: 5 }), { b: 5 });   // removed here, changed there
  assert.deepEqual(mergeKeys({ a: 1 }, { a: 1 }, {}), {});   // removed there
  assert.deepEqual(mergeKeys({ a: 1 }, { a: 2 }, { a: 3 }), { a: 2 });   // both: the last one that writes
});
test('one level deeper, for the lists inside the state of a project', () => {
  const base = { learn: { '1:1': 'x' }, order: [1] }, mine = { learn: { '1:1': 'x', '1:2': 'y' }, order: [1] }, theirs = { learn: { '1:3': 'z' }, order: [2] };
  assert.deepEqual(mergeKeys(base, mine, theirs, 2), { learn: { '1:2': 'y', '1:3': 'z' }, order: [2] });
  assert.deepEqual(mergeKeys({}, { learn: { a: 1 } }, { learn: { b: 2 } }, 2), { learn: { a: 1, b: 2 } });
});
