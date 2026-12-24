// The level a sound of the keyboard dock was heard at (heard-level.mjs).
import test from 'node:test';
import assert from 'node:assert/strict';
import { auditionNotes, gainBetween, heardNotes } from '../heard-level.mjs';

const note = (at, length, pitch = 60, velocity = 100) => ({ at, length, pitch, velocity });
test('the first four seconds are measured, from the first note on', () => {
  assert.deepEqual(heardNotes([note(9, 0.5), note(6, 1), note(10.5, 1)]).map((n) => [n.at, n.length]), [[0, 1], [3, 0.5]]);
});
test('a note ends with its bar of two seconds, and is asked for in ticks of a thousandth of a beat', () => {
  const notes = heardNotes([note(0, 9), note(2.5, 0.25, 64, 80)]);
  assert.deepEqual(auditionNotes(notes), [
    { bar: 1, tick: 0, ticks: 4000, ppq: 1000, pitch: 60, velocity: 100 }, { bar: 2, tick: 1000, ticks: 500, ppq: 1000, pitch: 64, velocity: 80 },
  ]);
  for (const n of auditionNotes(heardNotes([note(0, 1), note(1.9999, 1), note(3.98, 1)]))) assert.ok(n.tick < 4000 && n.tick + n.ticks <= 4000 && n.ticks >= 1 && n.bar <= 2);
});
test('twice as high is 6 dB, one channel against two is no difference, and silence has no level', () => {
  const flat = (v) => new Float32Array(100).fill(v);
  assert.equal(gainBetween([flat(0.5)], [flat(0.25)]), 6);
  assert.equal(gainBetween([flat(0.5), flat(0.5)], [flat(0.5)]), 0);
  assert.equal(gainBetween([flat(0)], [flat(0.5)]), null);
  assert.equal(gainBetween([flat(1)], [flat(1e-5)]), 48);   // what take.connect takes at most
});
