// The knobs of a take beside its notes, and those that were turned without a recording (the Studio: KnobTapeTests, TakeStoreTests).
import test from 'node:test';
import assert from 'node:assert/strict';
import { PlayedKnobs } from '../played-knobs.mjs';
import { heardNames, knobWrite } from '../mix-channels.mjs';
import { besideKnobs, contentWords, curveWords, heardAs, keepCurves, keepKnobs, knobBars, readCurves, readKnobs } from '../take-knobs.mjs';

const cutoff = { block: 'pad', name: 'cutoff' };
function rig(value = 800) {
  const past = new PlayedKnobs(), song = { value };
  const stood = () => song.value;
  return {
    past, song,
    move: (v, ms) => past.moved('a', cutoff, v, ms, stood),
    turn(v, ms) { past.moved('a', cutoff, v, ms, stood); past.letGo('a', cutoff, v, ms, stood); song.value = v; },
    write(v, ms) { past.letGo('a', cutoff, v, ms, stood); song.value = v; },
    heard: (ms = 1000, of = 'a') => past.played(of, ms, stood).map((t) => [t.from, t.value]),
  };
}

test('a turn is remembered with the value before it, for two minutes and for its own song', () => {
  const r = rig();
  r.turn(900, 0); r.turn(1200, 500);
  assert.deepEqual(r.heard(), [[800, 900], [900, 1200]]);
  assert.deepEqual(r.heard(1000, 'b'), []);
  assert.deepEqual(r.heard(120_200), [[900, 1200]]);
});
test('a turn that was undone or replaced does not count', () => {
  const r = rig();
  r.turn(900, 0); r.turn(1200, 500);
  r.song.value = 900;   // Undo
  assert.deepEqual(r.heard(), [[800, 900]]);
  r.write(850, 600);    // at once, without a turn: one point
  assert.deepEqual(r.heard(), [[800, 900], [900, 850]]);
  r.song.value = 5000;  // somebody typed in the song
  assert.deepEqual(r.heard(), []);
});
test('a movement that goes on counts, and Esc takes it back', () => {
  const r = rig();
  r.move(700, 0); r.move(600, 10);
  assert.deepEqual(r.heard(), [[800, 700], [700, 600]]);
  r.past.takenBack(cutoff);
  assert.deepEqual(r.heard(), []);
});
test('on a curve there is no value before it, and the turns count', () => {
  const r = rig(null);
  r.move(700, 0); r.past.letGo('a', cutoff, 700, 10, () => null);
  assert.deepEqual(r.heard(), [[null, 700]]);
});
test('a value that is written as it stood is no turn', () => {
  const r = rig();
  r.write(800, 0);
  assert.deepEqual(r.heard(), []);
});

const point = (beat, value, lap = 0) => ({ beat, value, lap });
const take = { bars: 2, firstBar: 4, beatsPerBar: 4, parts: [{ notes: [1, 2] }], knobs: [{ ...cutoff, from: 800, points: [point(16, 1), point(20, 2, 1), point(23, 3)] }] };
test('the chosen bars and the layer keep their own turns', () => {
  const kept = (choice) => keepKnobs(take, choice).flatMap((k) => k.points.map((p) => p.value));
  assert.deepEqual(kept({}), [1, 2, 3]);
  assert.deepEqual(kept({ fromBar: 1 }), [2, 3]);
  assert.deepEqual(kept({ toBar: 1 }), [1]);
  assert.deepEqual(kept({ lap: 1 }), [2]);
  assert.deepEqual(kept({ toBar: 1, lap: 1 }), []);
  assert.equal(knobBars(take), 2);
  assert.equal(knobBars({ ...take, knobs: undefined }), 1);
});
test('the words of the Studio', () => {
  assert.equal(curveWords(['a of b']), 'Curve: a of b');
  assert.equal(curveWords(['a', 'b', 'c', 'd']), 'Curves: a, b and 2 more');
  assert.deepEqual([keepCurves(1), keepCurves(2)], ['Keep as curve', 'Keep as curves']);
  assert.deepEqual([contentWords(take), contentWords({ ...take, parts: [] }), contentWords({ parts: [{ notes: [1] }] })], ['2 notes, 1 knob', '1 knob', '1 note']);
});
test('a knob that is only turned outside the bars gives its last value', () => {
  const turns = [{ ...cutoff, value: 1 }, { block: 'pad', name: 'gain', value: 2 }, { block: 'pad', name: 'gain', value: 3 }];
  assert.deepEqual(besideKnobs(turns, take.knobs), [{ block: 'pad', name: 'gain', value: 3 }]);
});
test('what the browser kept is read with the bounds of the Studio', () => {
  assert.deepEqual(readKnobs(take.knobs, 2), take.knobs);   // sample-compare-ok: points of a curve, no samples
  assert.deepEqual(readKnobs('x'), []);
  const bad = [null, { ...cutoff, block: 'pad {', points: [point(0, 1)] }, { ...cutoff, name: 'a\nb', points: [point(0, 1)] }, { ...cutoff, points: [] }, { ...cutoff, points: [point('0', 1)] }];
  assert.deepEqual(readKnobs(bad), []);
  assert.deepEqual(readKnobs([{ ...cutoff, from: 'x', points: [point(-5, 1e12, 9)] }], 2), [{ ...cutoff, points: [point(0, 1e9, 1)] }]);
  const curve = { ...cutoff, before: null, written: 'auto(1:1, 2:3)' };
  assert.deepEqual(readCurves([curve, { ...curve, before: '"1 2"' }]).length, 2);
  assert.deepEqual(readCurves([{ ...curve, written: '1\n}' }, { ...curve, written: '1 # x' }, { ...curve, before: '"1' }, { ...curve, written: '' }]), []);
});

test('an input of a mixer writes its item, or its own parameter when the song has that', () => {
  assert.deepEqual(knobWrite({ pan: '"1 c"' }, 'pan2', 20), { name: 'pan', value: '"1 20"' });
  assert.deepEqual(knobWrite({}, 'level2', -3.5, 'dB'), { name: 'levels', value: '"-12 -3.5"' });
  assert.deepEqual(knobWrite({ pan: '"1 c"', pan2: '5' }, 'pan2', 20), { name: 'pan2', value: '20' });
  assert.deepEqual(knobWrite({}, 'cutoff', 900.00001, 'Hz'), { name: 'cutoff', value: '900 Hz' });
  assert.deepEqual([heardNames('level1'), heardNames('cutoff')], [['level1', 'levels'], ['cutoff']]);
});
test('two inputs of one mixer are heard together, also when one has its own parameter', () => {
  const turned = new Map([['pan1', { value: 20 }], ['pan3', { value: 7 }], ['pan2', { value: -20 }]]);
  assert.deepEqual(heardAs({ pan: '"0 0 0"', pan3: '5' }, turned, 'pan2'), { name: 'pan', value: '"20 -20 0"' });
  assert.deepEqual(heardAs({ pan: '"0 0 0"', pan3: '5' }, turned, 'pan3'), { name: 'pan3', value: '7' });
});
