import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { clickValue, nameWidth, paintLabel, paintValue, rightClick, shiftDrag, stepAt, stepsBetween, strength, trackAt } from '../rack-gestures.mjs';

const table = JSON.parse(readFileSync(new URL('../../../spec-tests/nectar/rack-gestures.json', import.meta.url), 'utf8'));

test('a drag draws what the shared table says', () => {
  for (const c of table.paint) assert.equal(paintValue(c), c.value, JSON.stringify(c));
});

test('a click asks for what the shared table says', () => {
  for (const c of table.click) {
    const value = clickValue(c), does = value === null ? 'next' : value === undefined ? 'nothing' : value;
    assert.equal(does, c.does, JSON.stringify(c));
  }
});

test('the right button on a clip does what the shared table says', () => {
  for (const c of table.right) assert.equal(rightClick(c), c.does, JSON.stringify(c));
});

test('the strength of a step goes round and never falls silent', () => {
  assert.deepEqual(['x', 'X', 'o'].map((v) => strength(v, 1)), ['X', 'o', 'x']);
  assert.deepEqual(['x', 'X', 'o'].map((v) => strength(v, -1)), ['o', 'x', 'X']);
});

test('a quick drag leaves no holes, in both directions', () => {
  assert.deepEqual(stepsBetween(5, 8), [5, 6, 7, 8]);
  assert.deepEqual(stepsBetween(3, 1), [3, 2, 1]);
  assert.deepEqual(stepsBetween(2, 2), [2]);
});

test('a place beside the row is the nearest step of it', () => {
  const boxes = [{ left: 0, right: 10 }, { left: 12, right: 22 }, { left: 30, right: 40 }];
  assert.deepEqual([-5, 11.5, 15, 27, 90].map((x) => stepAt(x, boxes)), [0, 1, 1, 2, 2]);
});

test('the words beside the mouse count from one', () => {
  assert.equal(paintLabel([6, 7, 15], 'x'), 'steps 7 to 16 on');
  assert.equal(paintLabel([0], '.'), 'step 1 off');
});

test('under the last track lies a new one, up to the highest there can be', () => {
  const lanes = [{ track: 1, bottom: 20 }, { track: 2, bottom: 54 }];
  assert.deepEqual([-3, 19, 20, 54].map((y) => trackAt(y, lanes, 999)), [1, 1, 2, 3]);
  assert.equal(trackAt(99, [{ track: 999, bottom: 20 }], 999), 999);
});

test('Shift copies in the Playlist and in the Nectar scheme, and keeps the bar in the sequencer of AMPLE', () => {
  assert.equal(shiftDrag({ scheme: 'ample', view: 'playlist' }), 'move');
  assert.equal(shiftDrag({ scheme: 'nectar', view: 'sequencer' }), 'copy');
  assert.equal(shiftDrag({ scheme: 'ample', view: 'sequencer' }), 'same-bar');
  assert.equal(nameWidth(200), 60);
  assert.equal(nameWidth(50), 20);
});
