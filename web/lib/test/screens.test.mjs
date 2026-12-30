import test from 'node:test';
import assert from 'node:assert/strict';
import { frameOf, LOW_TOUCH, NARROW } from '../screens.mjs';

const screen = (...queries) => (q) => queries.includes(q);

test('a low touch screen has the rail, also when it is narrow; a narrow one has the bar; the rest has the desktop', () => {
  assert.equal(frameOf(screen(LOW_TOUCH)), 'rail');
  assert.equal(frameOf(screen(LOW_TOUCH, NARROW)), 'rail');
  assert.equal(frameOf(screen(NARROW)), 'bar');
  assert.equal(frameOf(screen()), '');
});
