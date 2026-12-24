import { test } from 'node:test';
import assert from 'node:assert/strict';
import { LateWrites } from '../late-writes.mjs';

test('turned during a take, the take ends, turned again: the value is written', () => {
  const late = new LateWrites();
  late.ended([['pad.cutoff', 900]]);
  late.moved('pad.cutoff');   // a new turn is heard before it writes
  assert.equal(late.drops('pad.cutoff', 1200), false);
  assert.equal(late.drops('pad.cutoff', 900), false, 'and nothing waits for a later one');
});
test('the write of the movement that went on is dropped, once', () => {
  const late = new LateWrites();
  late.ended([['pad.cutoff', 900]]);
  assert.equal(late.drops('pad.cutoff', 900), true);
  assert.equal(late.drops('pad.cutoff', 900), false);
});
test('another value or another knob is not the write that was owed', () => {
  const late = new LateWrites();
  late.ended([['pad.cutoff', 900]]);
  assert.equal(late.drops('pad.gain', 900), false);
  assert.equal(late.drops('pad.cutoff', 0), false);
  assert.equal(late.drops('pad.cutoff', 900), false);
});
