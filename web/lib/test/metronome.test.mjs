import test from 'node:test';
import assert from 'node:assert/strict';
import { beatsLeft, createClickPlan, heardAt } from '../metronome.mjs';

test('a count-in of one bar and then the take: every click once, beat one of a bar is higher', () => {
  const plan = createClickPlan({ tempo: 120, beatsPerBar: 4, zero: 12, from: -4 });   // half a second a beat: the first click at 10
  assert.deepEqual(plan.due(10.2), [{ at: 10, beat: -4, accent: true }]);
  assert.deepEqual(plan.due(10.2), []);
  assert.deepEqual(plan.due(12.1).map((c) => [c.at, c.accent]), [[10.5, false], [11, false], [11.5, false], [12, true]]);
});
test('without the metronome the clicks end before the take', () => {
  assert.deepEqual(createClickPlan({ tempo: 120, beatsPerBar: 3, zero: 3, from: -6, until: 0 }).due(99).map((c) => c.accent), [true, false, false, true, false, false]);
});
test('a page that slept plays no late clicks', () => {
  assert.deepEqual(createClickPlan({ tempo: 60, beatsPerBar: 4, zero: 0 }).due(5.5, 3.9).map((c) => c.beat), [4, 5]);
});
test('the beats that are left', () => {
  assert.deepEqual([0, 0.1, 0.5, 1.99, 2, 3].map((now) => beatsLeft(2, now, 120)), [4, 4, 3, 1, 0, 0]);
});
test('when a click is heard: by the stamp of the output, else with the latency that is reported', () => {
  assert.equal(heardAt(2, { stamp: { contextTime: 1.5, performanceTime: 900 }, contextNow: 1.6, now: 990 }), 1400);
  assert.equal(heardAt(2, { stamp: { contextTime: 0, performanceTime: 0 }, contextNow: 1.5, now: 1000, latency: 0.02 }), 1520);
});
