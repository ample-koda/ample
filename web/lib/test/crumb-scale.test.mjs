import test from 'node:test';
import assert from 'node:assert/strict';
import { CRUMB_ROOM, MIN_CRUMB_SCALE, crumbScale } from '../crumb-scale.mjs';

test('a crumb has 330 px of room and is drawn at full size when it fits', () => {
  assert.equal(CRUMB_ROOM, 330);
  assert.equal(crumbScale(100), 1);
  assert.equal(crumbScale(330), 1);
  assert.equal(crumbScale(0), 1);
});

test('a longer crumb is drawn just small enough to fit, never below 60 %', () => {
  assert.equal(crumbScale(440), 0.75);   // a third too long
  assert.equal(crumbScale(1000), MIN_CRUMB_SCALE);   // far too long: only then it is cut with an ellipsis
  assert.equal(MIN_CRUMB_SCALE, 0.6);
  assert.equal(crumbScale(550), 0.6);
});
