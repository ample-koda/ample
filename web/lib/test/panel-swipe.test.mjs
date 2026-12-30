import test from 'node:test';
import assert from 'node:assert/strict';
import { claim, edgeAt, endsOpen, outBy } from '../panel-swipe.mjs';

test('a swipe starts in the strip inside an edge of the work area', () => {
  assert.equal(edgeAt(60, 56, 844), 'L');
  assert.equal(edgeAt(830, 56, 844), 'R');
  assert.equal(edgeAt(200, 56, 844), '');
});

test('only a sideways movement the right way is a swipe', () => {
  assert.equal(claim(4, 3, 1), 'wait');
  assert.equal(claim(30, 8, 1), 'yes');
  assert.equal(claim(-30, 8, 1), 'no');
  assert.equal(claim(12, 30, 1), 'no');
});

test('the panel follows the finger and ends by distance or speed', () => {
  assert.equal(outBy(500, 300, false), 300);
  assert.equal(outBy(-100, 300, true), 200);
  assert.equal(endsOpen({ out: 150, width: 300, speed: 0, wasOpen: false }), true);
  assert.equal(endsOpen({ out: 60, width: 300, speed: 0, wasOpen: false }), false);
  assert.equal(endsOpen({ out: 60, width: 300, speed: 0.6, wasOpen: false }), true);
  assert.equal(endsOpen({ out: 100, width: 300, speed: 0, wasOpen: true }), false);
  assert.equal(endsOpen({ out: 250, width: 300, speed: -0.6, wasOpen: true }), false);
});
