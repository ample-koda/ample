// Whether a split of a clip must say that the second part begins again (placements restart). @ample:clip-places
import test from 'node:test';
import assert from 'node:assert/strict';
import { beginsAgainIn } from '../clip-places.mjs';

const clip = (placements, parts) => ({ name: 'tune', type: 'midi-clip', parts, parameters: placements ? [{ name: 'placements', value: placements }] : [] });
const synth = { name: 'lead', type: 'synth', froms: [{ block: 'tune', input: 'notes' }] };

// the fault: with ONE clip the split went on as two plain parts, and the second played the notes from their start
test('a block with placements restart begins again at a split, with one clip as with several', () => {
  assert.equal(beginsAgainIn([clip('restart', [{ at: 1, length: 8 }])], 'tune'), true);
  assert.equal(beginsAgainIn([clip('restart', [{ at: 1, length: 4 }, { at: 9, length: 4 }])], 'tune'), true);
  assert.equal(beginsAgainIn([clip('restart', undefined)], 'tune'), true);
});

test('the block that plays the notes of such a clip begins again too, and one without the word does not', () => {
  assert.equal(beginsAgainIn([clip('restart', [{ at: 1, length: 8 }]), synth], 'lead'), true);
  assert.equal(beginsAgainIn([clip('', [{ at: 1, length: 8 }]), synth], 'lead'), false);
  assert.equal(beginsAgainIn([clip('', [{ at: 1, length: 4 }, { at: 9, length: 4 }])], 'tune'), false);
  assert.equal(beginsAgainIn([synth], 'lead'), false);
  assert.equal(beginsAgainIn([{ ...synth, froms: [{ block: 'tune', input: 'notes', disabled: true }] }, clip('restart', [])], 'lead'), false);
});
