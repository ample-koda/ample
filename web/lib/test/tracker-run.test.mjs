// The run of a tracker block in the browser: places, gain, cuts and states, against the player on its own (twin of TrackerBuildTests.cs, E-05 to E-12).
import test from 'node:test';
import assert from 'node:assert/strict';
import { TrackerPlayer } from '../tracker/index.mjs';
import { TrackerLimitsK } from '../tracker/model/limits.mjs';
import { gainFactor, TrackerCurve } from '../tracker-host/controls.mjs';
import { prepareTracker } from '../tracker-host/prepared.mjs';
import { CUT_FRAMES, OUTPUTS, TrackerRun, trackerPlaces } from '../tracker-host/run.mjs';
import { sameSamples } from './sample-compare.mjs';
import { bandLevels } from './sound-bands.mjs';
import { BAR, clockOf, loadSong } from './tracker-songs.mjs';

const ready = (name, bars, params = {}, parts = [], sections = []) => prepareTracker({ params, sections, parts }, loadSong(name), clockOf(), bars, null, TrackerLimitsK.Default);

function play(run, frames, size = 1024, output = 0) {
  const all = new Float32Array(2 * frames), part = new Float32Array(2 * size), outputs = new Array(OUTPUTS).fill(null);
  outputs[output] = part;
  for (let at = 0; at < frames; at += size) {
    const count = Math.min(size, frames - at);
    run.render(outputs, count);
    all.set(part.subarray(0, 2 * count), 2 * at);
  }
  return all;
}

function core(prepared, frames) {
  const sound = new Float32Array(2 * frames);
  new TrackerPlayer(prepared.plan, null, null, null).render(sound, null, frames);
  return sound;
}

test('E-05 the places of a block: a gap, placements that touch, and one that begins inside another', () => {
  const parts = (list, restart) => trackerPlaces(list.map(([at, length]) => ({ at, length })), 100, 1, restart);
  assert.deepEqual(parts([[3, 1], [1, 1]], false), { parts: [{ start: 0, end: 100 }, { start: 200, end: 300 }], restart: false, frames: 300, longest: 300 });
  assert.deepEqual(parts([[1, 1], [2, 2]], false).parts, [{ start: 0, end: 300 }]);
  assert.deepEqual(parts([[1, 4], [3, 1]], true), { parts: [{ start: 0, end: 200 }, { start: 200, end: 300 }], restart: true, frames: 300, longest: 200 });
  assert.deepEqual(trackerPlaces([], 100, 3, false), { parts: [{ start: 0, end: 300 }], restart: false, frames: 300, longest: 300 });
});

test('E-01 the run is the player, in every block length', () => {
  const prepared = ready('two', 2), whole = core(prepared, 2 * BAR);
  assert.ok(whole.some((v) => Math.abs(v) > 0.01));
  for (const size of [64, 441, 1024, 4096]) sameSamples(play(new TrackerRun(prepared), 2 * BAR, size), whole, `blocks of ${size}`);
});

test('E-05 restart begins the module again and cuts it short over 64 frames', () => {
  const prepared = ready('two', 1, { placements: 'restart' }, [{ at: 1, length: 1 }, { at: 3, length: 1 }]);
  const sound = play(new TrackerRun(prepared), 3 * BAR), whole = core(prepared, BAR);
  sameSamples(sound.subarray(0, 2 * (BAR - CUT_FRAMES)), whole.subarray(0, 2 * (BAR - CUT_FRAMES)), 'before the cut');
  sameSamples(sound.subarray(4 * BAR), sound.subarray(0, 2 * BAR), 'bar 3 is bar 1');
  assert.ok(sound.subarray(2 * BAR, 4 * BAR).every((v) => v === 0));
  for (let i = 0; i < CUT_FRAMES; i++) {
    const at = 2 * (BAR - CUT_FRAMES + i);
    assert.equal(sound[at], Math.fround(whole[at] * ((CUT_FRAMES - i) / CUT_FRAMES)));
  }
});

test('E-08 the gain moves per frame', () => {
  const prepared = ready('tiny', 1, { gain: 'auto(1: 0, 2: -12)' }), sound = play(new TrackerRun(prepared), BAR), whole = core(prepared, BAR);
  const curve = TrackerCurve.of('auto(1: 0, 2: -12)', clockOf(), -6000, 1200);
  for (let i = 0; i < BAR; i += 7) assert.equal(sound[2 * i], Math.fround(whole[2 * i] * gainFactor(curve.at(i))), `frame ${i}`);
});

test('E-09 the lanes together are the mix', () => {
  const prepared = ready('tiny', 1, { lanes: 'lane1=1 lane2=2 lane3=rest lane4=all' });
  const lanes = [1, 2, 3].map((o) => play(new TrackerRun(prepared), BAR, 1024, o)), mix = play(new TrackerRun(prepared), BAR);
  for (let i = 0; i < mix.length; i++) assert.ok(Math.abs(lanes[0][i] + lanes[1][i] + lanes[2][i] - mix[i]) <= 1e-6, `sample ${i}`);
  sameSamples(play(new TrackerRun(prepared), BAR, 1024, 4), mix, 'lane4=all is the mix');
});

test('E-12 a state goes on where it was, and a wrong one is refused', () => {
  const prepared = ready('nna', 2), whole = play(new TrackerRun(prepared), 2 * BAR), run = new TrackerRun(prepared), other = new TrackerRun(prepared);
  run.advance(50_001);
  other.restoreState(run.saveState());
  sameSamples(play(other, 10_000, 333), whole.subarray(2 * 50_001, 2 * 60_001), 'after the state');
  assert.throws(() => other.restoreState({ revision: 99, position: 0 }), /AMP5801/);
  assert.equal(other.skipTo(5), false);
  assert.equal(other.skipTo(0), true);
  sameSamples(play(other, 1_000), whole.subarray(0, 2_000), 'from the start');
});

test('V-29 with the ticks of OpenMPT the live player has the length and the sound of the plan', () => {
  // at 137 bpm a tick is 804.74 frames; here 804
  const cut = ready('two', 2, { tempo: '137', ticks: 'openmpt' }), exact = ready('two', 2, { tempo: '137' });
  assert.equal(cut.plan.songFrames, 192 * 804);
  assert.ok(exact.plan.songFrames > 192 * 804 + 100);
  const whole = play(new TrackerRun(cut), 2 * BAR), run = new TrackerRun(cut);
  run.advance(50_001);
  sameSamples(play(run, 10_000, 333), whole.subarray(2 * 50_001, 2 * 60_001), 'after a jump');
});

test('V-07 values that may change while it plays need no new player', () => {
  const section = (gain) => [{ kind: 'channel', label: '1', params: { gain } }];
  const run = new TrackerRun(ready('tiny', 1, {}, [], section('-6 dB')));
  play(run, 1_000);
  assert.equal(run.takeValues(ready('tiny', 1, { gain: '-3 dB' }, [], section('-12 dB'))), true);
  assert.equal(run.position, 1_000);
  assert.equal(run.takeValues(ready('tiny', 1)), false);
});

test('X-03 the music has the same level at 44,100 and 48,000 Hz, but for the interpolation that the module asks for', () => {
  const wide = [[60, 250], [250, 1000], [1000, 4000], [4000, 12_000]], narrow = Array.from({ length: 80 }, (_, i) => [4000 + 100 * i, 4100 + 100 * i]);
  const levels = (rate, interpolation) => {
    const clock = clockOf(125_000, 4, rate), frames = 2 * clock.samplesPerBar;
    const sound = play(new TrackerRun(prepareTracker({ params: { interpolation }, sections: [], parts: [] }, loadSong('two'), clock, 2, null, TrackerLimitsK.Default)), frames);
    return bandLevels(Float32Array.from({ length: frames }, (_, i) => sound[2 * i]), rate, [...wide, ...narrow]);
  };
  const apart = (one, two) => wide.map((_, i) => two[i] - one[i]);
  // eight points read a sample at any rate as it is
  apart(levels(44_100, 'sinc8'), levels(48_000, 'sinc8')).forEach((db, i) => assert.ok(Math.abs(db) < 0.02, `sinc8 ${wide[i]}: ${db}`));
  // The samples of 44,100 Hz are read frame by frame at their own rate, and between their frames at 48,000. Two points then give (2 + cos w) / 3 of the energy at w, the
  // mean over all the places between two frames. That is what an IT song sounds like (TA-08), in the build as well as live.
  const own = levels(44_100, 'song'), other = levels(48_000, 'song'), power = (db) => 10 ** (db / 10), sum = (list) => list.reduce((a, b) => a + b, 0);
  sameSamples(own, levels(44_100, 'linear'), 'an IT song is read by two points');
  const left = narrow.map(([low, high], i) => power(own[wide.length + i]) * (2 + Math.cos(Math.PI * (low + high) / 44_100)) / 3);
  const expected = 10 * Math.log10(sum(left) / sum(narrow.map((_, i) => power(own[wide.length + i])))), found = apart(own, other);
  assert.ok(expected < -0.5 && Math.abs(found[3] - expected) < 0.05, `two points: ${found[3]}, expected ${expected}`);
  found.slice(0, 3).forEach((db, i) => assert.ok(Math.abs(db) < 0.1, `two points ${wide[i]}: ${db}`));
});
