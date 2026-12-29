import test from 'node:test';
import assert from 'node:assert/strict';
import { TINTS, tintColour, tintOf, tintWritten } from '../tint.mjs';

test('the tint of a block is a known name, with or without quotes', () => {
  assert.equal(tintOf({ tint: 'purple' }), 'purple');
  assert.equal(tintOf({ tint: '"pink"' }), 'pink');
  assert.equal(tintOf({ tint: 'mauve' }), '');
  assert.equal(tintOf({ tint: 'royalblue' }), 'royalblue');
  assert.equal(tintOf({ tint: '"#FF8800"' }), '#ff8800');
  for (const wrong of ['#ff880', '#ff88000', '#gg8800', 'ff8800']) assert.equal(tintOf({ tint: wrong }), '');
  assert.equal(tintOf({ tint: '"#ff8800"   # warm' }), '#ff8800');
  assert.equal(tintOf({ tint: '#ff8800   # warm' }), '#ff8800');
  assert.equal(tintOf({ tint: 'blue   # cold' }), 'blue');
  assert.equal(tintColour('#ff8800'), '#ff8800');
  assert.equal(tintColour('blue'), TINTS.blue);
  assert.equal(tintWritten('#ff8800'), '"#ff8800"');
  assert.equal(tintWritten('blue'), 'blue');
  assert.equal(tintOf({}), '');
  assert.equal(tintOf(undefined), '');
  assert.equal(tintOf({ tint: 'constructor' }), '');
});

test('every tint is a colour', () => {
  for (const colour of Object.values(TINTS)) assert.match(colour, /^#[0-9a-f]{6}$/i);
});
