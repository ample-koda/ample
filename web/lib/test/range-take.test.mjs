// A range preview took the built take of an instrument as it came (the whole song from bar 1), so the page played the whole song for a range of two bars,
// and a twin of the range (cut to the range) mixed with it landed at another place. The build makes such a take from its own start and its mixer cuts the range.
import test from 'node:test';
import assert from 'node:assert/strict';
import { blockOrigin, cutTakeToRange, isArranged } from '../range-take.mjs';
import { sameSamples } from './sample-compare.mjs';

const blocks = [
  { name: 'notes', type: 'midi-clip', parts: [{ at: 3, length: 4 }], froms: [] },
  { name: 'pad', type: 'synth', parts: [], froms: [{ block: 'notes', output: 'notes', input: 'notes', disabled: false }] },
  { name: 'echo', type: 'delay', parts: [], froms: [{ block: 'pad', output: 'audio', input: 'in', disabled: false }] },
  { name: 'mix', type: 'mixer', parts: [], froms: [{ block: 'echo', output: 'audio', input: 'in1', disabled: false }] },
  { name: 'after', type: 'reverb', parts: [], froms: [{ block: 'mix', output: 'mix', input: 'in', disabled: false }] },
];

test('instruments and the effects after them are not arranged; what follows a mixer is', () => {
  assert.equal(isArranged(blocks, 'pad'), false);
  assert.equal(isArranged(blocks, 'echo'), false);
  assert.equal(isArranged(blocks, 'mix'), true);
  assert.equal(isArranged(blocks, 'after'), true);
});

test('a take starts at the part of the clip that feeds it', () => {
  assert.equal(blockOrigin(blocks, 'pad'), 3);
  assert.equal(blockOrigin(blocks, 'echo'), 3);
  assert.equal(blockOrigin(blocks, 'mix'), 1);
});

test('the range is cut from a take that starts at its origin, with silence where the take has nothing', () => {
  const rate = 10, take = { sampleRate: rate, channels: [Float32Array.from({ length: 80 }, (_, i) => i)] };   // 8 bars of 1 s
  const cut = cutTakeToRange(take, { firstBar: 5, bars: 2, barSeconds: 1 });
  sameSamples([...cut.channels[0]], Array.from({ length: 20 }, (_, i) => 40 + i));
  const late = cutTakeToRange(take, { firstBar: 5, bars: 2, origin: 3, barSeconds: 1 });
  assert.equal(late.channels[0][0], 20);
  const before = cutTakeToRange(take, { firstBar: 1, bars: 2, origin: 2, barSeconds: 1 });
  assert.deepEqual([...before.channels[0]].slice(8, 12), [0, 0, 0, 1]);
  const after = cutTakeToRange(take, { firstBar: 8, bars: 2, barSeconds: 1 });
  assert.equal(after.channels[0].length, 20);
  assert.equal(after.channels[0][15], 0);
});

test('an effect before a mixer hears the sound before the range when a note of its chain starts before it', async () => {
  const { soundsBeforeRange, TAIL_EFFECTS } = await import('../range-take.mjs');
  const chain = () => [
    { name: 'clip', type: 'midi-clip', parts: [{ at: 1, length: 4 }], froms: [] },
    { name: 'pluck', type: 'sampler', parts: [], froms: [{ block: 'clip', output: 'notes', input: 'notes', disabled: false }] },
    { name: 'echo', type: 'delay', parts: [], froms: [{ block: 'pluck', output: 'audio', input: 'in', disabled: false }] },
  ];
  const notes = (bars) => async (name) => (name === 'pluck' ? bars.map((bar) => ({ bar, beat: 0, beats: 0.5, pitch: 60, velocity: 90 })) : null);
  assert.equal(TAIL_EFFECTS.has('delay'), true);
  assert.equal(await soundsBeforeRange(chain(), 'echo', 2, notes([1, 3])), true);    // a note in bar 1: its echoes ring into bar 2
  assert.equal(await soundsBeforeRange(chain(), 'echo', 2, notes([2, 3])), false);   // nothing before bar 2: the twin is the build
  assert.equal(await soundsBeforeRange(chain(), 'echo', 2, async () => null), true);  // notes not known here: counted as sound
  const late = chain(); late[0].parts = [{ at: 3, length: 2 }];
  assert.equal(await soundsBeforeRange(late, 'echo', 4, notes([1])), true);   // bar 1 of a clip placed at 3 is song bar 3
  assert.equal(await soundsBeforeRange(late, 'echo', 3, notes([1])), false);
});
