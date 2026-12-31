import test from 'node:test';
import assert from 'node:assert/strict';
import { blockLines } from '../sequencer-lanes.mjs';

test('the text of a block ends at its own brace, not at one in a text or a comment', () => {
  const song = ['sequencer a {', '  name "x {"', String.raw`  title "y \" {"   # and {`, '}', 'volume b {', '  gain 1', '}'].join('\n');
  assert.equal(blockLines(song, 0).length, 4);
  assert.equal(blockLines(song, 4).length, 3);
});
