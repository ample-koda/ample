import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { knobEdits, knobLanes } from '../knob-take-writer.mjs';
import { learnCurveTargets, parseAuto } from '../automation-model.mjs';

const read = (name) => JSON.parse(readFileSync(new URL(`../../../spec/templates/${name}.json`, import.meta.url), 'utf8'));
const synth = read('synth');
learnCurveTargets([synth]);
const song = (cutoff) => ({ nodes: [{ id: 'pad', tpl: 'synth', params: cutoff === null ? {} : { cutoff } }], links: [],
  blocks: [{ name: 'pad', type: 'synth', parts: [], froms: [] }], template: () => synth, barsOfQuarters: (beats) => 1 + beats / 4 });
const turns = [[0, 800], [500, 1200], [1000, 2400]].map(([ms, value]) => ({ block: 'pad', name: 'cutoff', ms, value }));

test('turns become a lane, with the laps of the loop', () => {
  const [lane] = knobLanes(turns, (ms) => ms / 125, { loopFrom: 0, loopTo: 4 });
  assert.deepEqual(lane.points, [{ beat: 0, value: 800, lap: 0 }, { beat: 0, value: 1200, lap: 1 }, { beat: 0, value: 2400, lap: 2 }]);
  assert.deepEqual(knobLanes(turns, (ms) => ms / 125, { first: 1, last: 5 })[0].points.map((p) => p.value), [1200]);
});
test('a take writes one curve and the value that held before stands in front of it', () => {
  const { edits, curves } = knobEdits(knobLanes(turns, (ms) => 4 + ms / 250), song('500 Hz'));
  assert.equal(edits.length, 1);
  assert.equal(parseAuto(edits[0].value, 2)[0].value, 500);
  assert.deepEqual([curves[0].before, curves[0].written], ['500 Hz', edits[0].value]);
});
test('kept again: the value of before is put back first; what somebody changed since stays', () => {
  const lanes = knobLanes(turns, (ms) => 4 + ms / 250), first = knobEdits(lanes, song('500 Hz'));
  const again = knobEdits(lanes, song(first.edits[0].value), first.curves);
  assert.equal(again.curves[0].before, '500 Hz');
  const changed = knobEdits(lanes, song('700 Hz'), first.curves);
  assert.equal(changed.edits.length, 0);
  assert.equal(changed.remarks.length, 1);
});
test('a clip that lies inside its bar: a move is written where it was heard, so earlier in the time of the block', () => {
  const placed = (shift) => ({
    ...song('500 Hz'),
    blocks: [{ name: 'pad', type: 'synth', parts: [], froms: [] },
      ...(shift ? [{ name: 'pad-place', type: 'shift', parts: [], froms: [{ input: 'in', block: 'pad' }], parameters: [{ name: 'beats', value: '2' }, { name: 'of', value: 'clip' }] }] : [])],
  });
  const lanes = knobLanes(turns, (ms) => 4 + ms / 250);
  const plain = parseAuto(knobEdits(lanes, placed(false)).edits[0].value, 2), late = parseAuto(knobEdits(lanes, placed(true)).edits[0].value, 2);
  assert.equal(late.length, plain.length);
  assert.ok(Math.abs(late.at(-1).bar - (plain.at(-1).bar - 0.5)) < 1e-6, `${late.at(-1).bar} and ${plain.at(-1).bar}`);   // two beats of four
  assert.equal(late.at(-1).value, plain.at(-1).value);
});
// the numbers of A_hair_back_in_time_does_not_cut_the_turn_in_two in KnobTakeWriterTests.cs
test('a hair back in time does not cut the turn in two', () => {
  const points = [[0, 1000], [4, 3000], [3.9999, 3000], [8, 3000]].map(([beat, value]) => ({ beat, value, lap: 0 }));
  assert.equal(knobEdits([{ block: 'pad', name: 'cutoff', points }], song('800 Hz')).edits[0].value, 'auto(1:1000, 1.99:1000, 2:3000, 3:3000)');
});
