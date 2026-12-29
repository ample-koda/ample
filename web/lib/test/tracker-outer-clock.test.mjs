// The tempo of the song around a module: the same whole numbers as tests/Ample.Tracker.Tests/OuterClockTests.cs, and a module that follows them.
import test from 'node:test';
import assert from 'node:assert/strict';
import { TrackerPlayer, trackerTimeline } from '../tracker/index.mjs';
import { OuterClock } from '../tracker/playing/outer-clock.mjs';
import { TempoMode } from '../tracker/model/profile.mjs';
import { TrackerTicks } from '../tracker/playing/options.mjs';
import { nextOf, optionsOf, planOf, songNames, songPlan, songs } from './tracker-play.mjs';
import { sameSamples } from './sample-compare.mjs';

const map = [{ steady: 0, frame: 0 }, { steady: 22050, frame: 22050 }, { steady: 44100, frame: 66151 }, { steady: 2 ** 25, frame: 2 ** 25 + 7 }];

test('a place of the steady time has its frame', () => {
  const clock = new OuterClock(map);
  for (const [steady, frame] of [[0, 0], [22049, 22049], [22051, 22052], [33333, 44616], [44100, 66151], [50000, 72047], [100000000, 99956297]]) assert.equal(clock.at(steady), frame);
});

test('points that do not rise are no map', () => {
  assert.equal(OuterClock.isPossible([]), true);
  assert.equal(OuterClock.isPossible(map), true);
  for (const wrong of [[[0, 0]], [[1, 0], [2, 2]], [[0, 0], [2, 0]], [[0, 0], [2 ** 26 + 1, 5]]]) {
    assert.equal(OuterClock.isPossible(wrong.map(([steady, frame]) => ({ steady, frame }))), false);
  }
});

test('the rows of a module follow the map, and a state in the middle goes on in it', () => {
  for (const name of songNames) {
    const plain = songPlan(name), moved = songPlan(name, { tempoMap: map }), clock = new OuterClock(map);
    assert.notEqual(plain.options.tempoMap, moved.options.tempoMap);
    const from = trackerTimeline.rows(plain, null), to = trackerTimeline.rows(moved, null);
    for (let i = 0; i < Math.min(from.length, to.length); i++) assert.ok(Math.abs(to[i].frame - clock.at(from[i].frame)) <= 1, `${name}, row ${i}`);
    const player = new TrackerPlayer(moved);
    nextOf(player, 30000);
    const state = player.saveState(), rest = nextOf(player, 20000), other = new TrackerPlayer(moved);
    other.restoreState(state);
    sameSamples(nextOf(other, 20000), rest, name);
  }
});

test('with the ticks of OpenMPT the rows follow the map, and a state holds what both clocks have saved up', () => {
  const cut = { ticks: TrackerTicks.OpenMpt, tempoFactor: { numerator: 137, denominator: 125 } }, clock = new OuterClock(map);
  for (const name of songNames) {
    for (const modern of [false, true]) {
      const one = songs.get(name), module = modern ? { ...one, profile: { ...one.profile, tempo: TempoMode.Modern } } : one;
      const moved = planOf(module, optionsOf({ ...cut, tempoMap: map }));
      const from = trackerTimeline.rows(planOf(module, optionsOf(cut)), null), to = trackerTimeline.rows(moved, null);
      for (let i = 0; i < Math.min(from.length, to.length); i++) assert.ok(Math.abs(to[i].frame - clock.at(from[i].frame)) <= 1, `${name}, row ${i}`);
      const first = new TrackerPlayer(moved), second = new TrackerPlayer(moved);
      nextOf(first, 30000);
      second.restoreState(first.saveState());
      sameSamples(nextOf(second, 20000), nextOf(first, 20000), name);
      assert.deepEqual(second.saveState(), first.saveState());
    }
  }
});

test('a pitch that goes along with the map is that of a tape at the tempo of the place', () => {
  assert.equal(new OuterClock(map).ratioAt(22049), 1);
  assert.equal(new OuterClock(map).ratioAt(22050), 22050 / 44101);
  // half the tempo from the start is the same as both factors at a half: the oracle does not know the map
  const slow = [{ steady: 0, frame: 0 }, { steady: 2 ** 25, frame: 2 ** 26 }], half = { numerator: 1, denominator: 2 };
  let heard = 0;
  for (const name of songNames) {
    const mapped = nextOf(new TrackerPlayer(songPlan(name, { tempoMap: slow, tempoMapMovesPitch: true })), 40000);
    const factors = nextOf(new TrackerPlayer(songPlan(name, { tempoFactor: half, pitchFactor: half })), 40000);
    const still = nextOf(new TrackerPlayer(songPlan(name, { tempoMap: slow })), 40000);
    sameSamples(mapped, factors, name);
    if (still.some((v, i) => v !== mapped[i])) heard++;
  }
  assert.ok(heard > 0, 'and it is heard');
});
