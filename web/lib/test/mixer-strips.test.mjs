import test from 'node:test';
import assert from 'node:assert/strict';
import { laneWords, shownTracks, stripCount } from '../mixer-strips.mjs';

test('the strips follow the inputs of the block, between 2 and 512 (issue 162)', () => {
  assert.equal(stripCount({ inputs: '8' }), 8);
  assert.equal(stripCount({ inputs: '2' }), 2);
  assert.equal(stripCount({}), 4);
  assert.equal(stripCount({ inputs: '40' }), 40);
  assert.equal(stripCount({ inputs: '512' }), 512);
  assert.equal(stripCount({ inputs: '900' }), 512);
  assert.equal(stripCount({ inputs: '1' }), 2);
});

test('more words than declared inputs show all of them', () => {
  assert.equal(stripCount({ inputs: '4', gains: '"0 0 0 0 0 0"' }), 6);
  assert.equal(stripCount({ inputs: '4', pan: 'c l r c c' }), 5);
});

test('a list is padded to the lanes and nothing is lost', () => {
  assert.deepEqual(laneWords('"-3 0"', 4, '0'), ['-3', '0', '0', '0']);
  assert.deepEqual(laneWords('c l r', 2, 'c'), ['c', 'l', 'r']);
  assert.deepEqual(laneWords(undefined, 3, 'c'), ['c', 'c', 'c']);
});

test('the row of the mixer track offers 16 strips, the used ones, its own and the next free one, never all 512', () => {
  assert.deepEqual(shownTracks(new Map(), 0), Array.from({ length: 16 }, (_, i) => i));
  const taken = new Map([[1, 'a'], [2, 'b'], [20, 'c'], [300, 'd']]);
  const shown = shownTracks(taken, 300);
  assert.deepEqual(shown.slice(0, 16), Array.from({ length: 16 }, (_, i) => i));
  assert.deepEqual(shown.slice(16), [19, 299]);   // the strips 20 and 300 are used; the first free one (3) is among the 16 already
  assert.deepEqual(shownTracks(new Map(Array.from({ length: 16 }, (_, i) => [i + 1, 'x'])), 1).slice(16), [16]);   // all 16 taken: the next one is 17
  assert.ok(shownTracks(new Map(Array.from({ length: 512 }, (_, i) => [i + 1, 'x'])), 512).length <= 512);
});
