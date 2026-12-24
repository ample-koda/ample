// The clock of the ticks against whole numbers of any size: nothing is ever lost, however long a song is (ClockTests.cs).
import test from 'node:test';
import assert from 'node:assert/strict';
import { TrackerPlayer, trackerTimeline } from '../tracker/index.mjs';
import { TempoMode } from '../tracker/model/profile.mjs';
import { TickClock } from '../tracker/playing/tick-clock.mjs';
import { optionRulesText } from '../tracker/playing/option-rules.mjs';
import { TrackerTicks, trackerPlayOptions } from '../tracker/playing/options.mjs';
import { nextOf, sameSound, songPlan, textPlan, wholeOf } from './tracker-play.mjs';

const RATE = 44100, EVEN = 2 ** 24, LONG = 45 * 60 * RATE;

// The frames of a tick as a fraction; the tempo is in ten-thousandths.
function tickOf(mode, tempo, speed, rows, [up, down]) {
  const [a, b] = mode === TempoMode.Classic ? [RATE * 25000, tempo] : mode === TempoMode.Alternative ? [RATE * 10000, tempo]
    : [RATE * 600000, tempo * speed * rows];
  return [BigInt(a) * BigInt(down), BigInt(b) * BigInt(up)];
}

test('KP-04 a thousand changes of tempo lose less than a frame', () => {
  // the sum of all ticks in 1/2^200 of a frame: what that leaves out is far below one frame
  const clock = new TickClock(RATE, TempoMode.Classic, { numerator: 1, denominator: 1 });
  let sum = 0n, frames = 0;
  for (let row = 0; row < 1000; row++) {
    const tempo = 320000 + row * 7919 % 2230000, [up, down] = tickOf(TempoMode.Classic, tempo, 3, 4, [1, 1]);
    for (let tick = 0; tick < 3; tick++) {
      assert.ok(Math.abs(frames - Number(sum >> 200n)) <= 1, `row ${row}, tick ${tick}`);
      frames += clock.next(tempo, 3, 4, EVEN);
      sum += (up << 200n) / down;
    }
  }
});

for (const [word, mode] of Object.entries({ classic: TempoMode.Classic, alternative: TempoMode.Alternative, modern: TempoMode.Modern })) {
  for (const factor of [[1, 1], [125001, 125000], [2147483647, 2147483645]]) {
    test(`KP-21 KP-22 after 45 minutes every tick starts at its exact frame: ${word}, ${factor.join('/')}`, () => {
      const tempo = 1337000, speed = 5, clock = new TickClock(RATE, mode, { numerator: factor[0], denominator: factor[1] });
      // a long row and a short one in the modern mode; the other modes know no swing. Everything is counted in halves of an even tick.
      const halves = mode === TempoMode.Modern ? [3, 1] : [2, 2], [even, below] = tickOf(mode, tempo, speed, 4, factor);
      let sum = 0n, frames = 0;
      for (let tick = 0; frames < LONG; tick++) {
        const half = halves[Math.floor(tick / speed) % 2], wanted = Number(sum / (below * 2n));
        if (wanted !== frames) assert.fail(`tick ${tick} starts at ${frames}, not ${wanted}`);
        frames += clock.next(tempo, speed, 4, EVEN / 2 * half);
        sum += even * BigInt(half);
      }
    });
  }

  test(`KP-21 a song of 45 minutes has every row at its exact frame: ${word}`, () => {
    const swing = mode === TempoMode.Modern ? 'swing 25165824,8388608\n' : '';
    const text = `tracker 1\nformat mptm\ntempo 133.7\ntempo-mode ${word}\n${swing}channel 1 pan 128\nsample 1 empty\n`
      + 'pattern 0 rows 64 {\n  10 1 ... .. ... SE2\n}\nsequence 1 { 0 } speed 5\n';
    const repeats = Math.trunc(LONG / textPlan(text).lengthFrames), plan = textPlan(text, { repeats }), rows = trackerTimeline.rows(plan);
    assert.equal(rows.length, 64 * (repeats + 1));
    const [even, below] = tickOf(mode, 1337000, 5, 4, [1, 1]);
    let sum = 0n;
    for (const row of rows) {
      const wanted = Number(sum / (below * 2n));
      if (row.frame !== wanted) assert.fail(`row ${row.row} of pass ${row.pass} starts at ${row.frame}, not ${wanted}`);
      sum += even * BigInt((mode !== TempoMode.Modern ? 2 : row.row % 2 === 0 ? 3 : 1) * (row.row === 10 ? 15 : 5));
    }
    assert.equal(plan.lengthFrames, Number(sum / (below * 2n)));
  });
}

// twenty times a pattern of 64 rows; the lengths are the sums of the ticks that libopenmpt 0.8.10 plays at 44,100 Hz
const twenty = (format, head, speed, rows) => `tracker 1
format ${format}
${head}
channel 1${format === 'mod' ? '\nchannel 2\nchannel 3\nchannel 4' : ' pan 128'}
sample 1 file "s/loop.wav" rate 8363 volume 64 loop 0..64
${format === 'mptm' ? 'instrument 1 "" {\n  map C-0..B-9 = 1\n}\n' : ''}pattern 0 rows 64 {
  0 1 C-5 01
${rows}}
sequence 1 { ${new Array(20).fill(0).join(' ')} } speed ${speed}
`;
const SWUNG = 'tempo 133.7\ntempo-mode modern\nswing 20000000,13554432';
const MOVES = '  8 1 ... .. ... T96\n  30 1 ... .. ... T8B\n  40 1 ... .. ... A07\n';

for (const [format, head, speed, rows, openMpt, exact] of [
  ['mod', 'tempo 137', 6, '', 6_174_720, 6_180_437], ['mptm', 'tempo 137\ntempo-mode classic', 6, '', 6_174_720, 6_180_437],
  ['mptm', 'tempo 137\ntempo-mode alternative', 6, '', 2_465_280, 2_472_175], ['mptm', 'tempo 137\ntempo-mode modern', 6, '', 6_180_437, 6_180_437],
  ['mptm', SWUNG, 5, MOVES, 5_939_463, 5_939_463],
]) {
  test(`KP-23 with the ticks of OpenMPT a song is as long as there: ${format}, ${head.replaceAll('\n', ', ')}`, () => {
    const text = twenty(format, head, speed, rows), plan = textPlan(text, { ticks: TrackerTicks.OpenMpt });
    assert.deepEqual([plan.songFrames, plan.lengthFrames], [openMpt, openMpt]);
    assert.equal(textPlan(text).lengthFrames, exact);
  });
}

for (const [format, head, speed, rows] of [['mod', 'tempo 137', 6, ''], ['mptm', SWUNG, 5, MOVES]]) {
  test(`KP-23 with the ticks of OpenMPT a seek, a state and small blocks change nothing: ${format}`, () => {
    const plan = textPlan(twenty(format, head, speed, rows), { ticks: TrackerTicks.OpenMpt, maxFrames: 400_000 }), whole = wholeOf(plan);
    sameSound(whole, wholeOf(plan, 77), 'blocks of 77');
    for (const at of [1, 805, 99_999, 310_000]) {
      const [first, second, third] = Array.from({ length: 3 }, () => new TrackerPlayer(plan));
      nextOf(first, at);
      const state = first.saveState();
      second.restoreState(state);
      third.advance(at, null);
      assert.ok(third.saveState().every((word, i) => word === state[i]), `the state at frame ${at}`);
      for (const player of [second, third]) sameSound(whole.subarray(at * 2, at * 2 + 60_000), nextOf(player, 30_000), `from frame ${at}`);
    }
    const ticks = new Set(plan.ticks);
    for (const row of trackerTimeline.rows(plan)) assert.ok(ticks.has(row.frame), `row ${row.row} at ${row.frame}`);
  });
}

test('KP-23 the choice of the ticks is in the identity only when it is made', () => {
  const plain = trackerPlayOptions(), chosen = trackerPlayOptions({ ticks: TrackerTicks.OpenMpt });
  assert.doesNotMatch(optionRulesText(plain), /ticks/);
  assert.match(optionRulesText(chosen), /; ticks 1; /);
  assert.equal(trackerTimeline.sameUntil(songPlan('mod'), songPlan('mod', { ticks: TrackerTicks.OpenMpt })), 0);
  assert.throws(() => songPlan('mod', { ticks: 2 }), RangeError);
});
