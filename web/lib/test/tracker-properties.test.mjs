// What must be true of every song, whatever it plays: the five full songs of songs.json have everything of their format at once (PropertyTests.cs).
import test from 'node:test';
import assert from 'node:assert/strict';
import { TrackerPlayer, limits, trackerTimeline } from '../tracker/index.mjs';
import { TrackerEffect, VolumeCommand, trackerCell } from '../tracker/model/cell.mjs';
import { bitsSum } from '../tracker/playing/bits.mjs';
import { trackerOutsideNote } from '../tracker/playing/options.mjs';
import {
  differs, failsWith, isHeard, isStopped, nearSamples, nextOf, optionsOf, planOf, sameSound, songNames, songPlan, songs, textPlan, wholeOf, withLanes,
} from './tracker-play.mjs';

// the songs without a plugin: there the parts add up to the whole
const plain = ['mod', 's3m', 'xm'];
const sameState = (a, b) => a.length === b.length && a.every((word, i) => word === b[i]);
const lanes = [1, 2, 3, 4, 5, 6, 7, 8];

for (const name of songNames) {
  test(`KQ-01 ${name}: the size of the blocks changes nothing`, () => {
    const plan = songPlan(name, { sampleRate: 22050 }), whole = wholeOf(plan);
    assert.ok(isHeard(whole));
    for (const block of [1, 7, 480, 4096]) sameSound(whole, wholeOf(plan, block), `${name} in blocks of ${block}`);
  });

  test(`KQ-02 ${name}: a saved state goes on as if nothing happened`, () => {
    const plan = songPlan(name, { sampleRate: 22050 }), whole = wholeOf(plan), first = new TrackerPlayer(plan);
    for (let i = 0; i < 20; i++) {
      // odd places, so inside a tick and inside a ramp as well
      const at = Math.trunc(plan.lengthFrames * i / 20) + i * 37;
      nextOf(first, at - first.position, 333);
      const state = first.saveState(), second = new TrackerPlayer(plan);
      assert.equal(state.length, first.stateWords);
      assert.equal(state[6], at);
      second.restoreState(state);
      assert.equal(second.position, at);
      assert.deepEqual(second.now, first.now);
      const rest = i % 5 === 4 ? plan.lengthFrames - at : Math.min(22050, plan.lengthFrames - at);
      sameSound(whole.subarray(at * 2, (at + rest) * 2), nextOf(second, rest), `${name} from frame ${at}`);
      assert.ok(sameState(state, first.saveState()));
    }
  });

  test(`KQ-03 ${name}: lanes change nothing in the mix`, () => {
    const plan = songPlan(name, { sampleRate: 22050, laneOfChannel: lanes }), all = withLanes(new TrackerPlayer(plan), plan.lengthFrames);
    sameSound(wholeOf(songPlan(name, { sampleRate: 22050 })), all[0], name);
    assert.ok(isHeard(all[1]));
    if (!plain.includes(name)) return;
    const sum = Float32Array.from(all[0], (_, i) => all.slice(1).reduce((total, lane) => total + lane[i], 0));
    nearSamples(all[0], sum, 1e-6, `${name}, the sum of the lanes`);
  });

  test(`KQ-05 ${name}: going ahead without sound ends in the same place`, () => {
    const plan = songPlan(name, { sampleRate: 22050 }), whole = wholeOf(plan);
    for (const at of [1, 33333, plan.lengthFrames - 9000]) {
      const player = new TrackerPlayer(plan);
      player.advance(at, null);
      assert.equal(player.position, at);
      sameSound(whole.subarray(at * 2), nextOf(player, plan.lengthFrames - at), `${name} from frame ${at}`);
    }
    isStopped(() => new TrackerPlayer(plan).advance(1000, AbortSignal.abort()));
  });

  test(`KQ-08 ${name}: a state of another song or a broken one is refused and the player goes on`, () => {
    const plan = songPlan(name, { sampleRate: 22050 }), player = new TrackerPlayer(plan);
    nextOf(player, 30000);
    const state = Array.from(player.saveState()), refuses = (words) => failsWith('AMP5801', () => player.restoreState(Float64Array.from(words)));
    refuses(new TrackerPlayer(songPlan(name, { sampleRate: 24000 })).saveState());
    for (const words of [[], state.slice(0, 1), state.slice(0, state.length >> 1), [...state, 0]]) refuses(words);
    for (let i = 0; i < state.length; i += Math.max(1, Math.trunc(state.length / 200))) refuses(state.with(i, state[i] + 1));
    sameSound(wholeOf(plan).subarray(60000, 80000), nextOf(player, 10000), name);
  });

  // 200 changes in C#; here enough to meet every kind of change
  test(`KQ-09 ${name}: two versions are the same until the frame that is told`, () => {
    const module = songs.get(name), options = optionsOf({ sampleRate: 11025 }), before = planOf(module, options), whole = wholeOf(before);
    let random = 77, later = 0;
    const next = (count) => { random = random * 48271 % 2147483647; return Math.trunc(random / 7) % count; };
    for (let n = 0; n < 40; n++) {
      const p = next(module.patterns.length), pattern = module.patterns[p], at = next(pattern.cells.length), what = next(4), value = next(60);
      const cell = { ...pattern.cells[at] };
      if (what === 0) cell.note = 37 + value % 36;
      else if (what === 1) cell.instrument = 1 + value % 5;
      else if (what === 2) Object.assign(cell, { effect: TrackerEffect.None, param: 0 });
      else cell.param = (cell.param ^ (1 + value)) & 255;
      const after = planOf({ ...module, patterns: module.patterns.with(p, { ...pattern, cells: pattern.cells.with(at, cell) }) }, options);
      const same = Math.min(trackerTimeline.sameUntil(before, after), before.lengthFrames, after.lengthFrames), fresh = new TrackerPlayer(after);
      sameSound(whole.subarray(0, same * 2), nextOf(fresh, same), `${name}, change ${n}, the same until ${same}`);
      if (same === 0) continue;
      later++;

      // the state of the old version goes on in the new one
      const old = new TrackerPlayer(before), adopted = new TrackerPlayer(after), rest = Math.min(4000, after.lengthFrames - same);
      old.advance(old.restorePoint(same), null);
      adopted.adoptState(old.saveState(), before);
      adopted.advance(same - adopted.position, null);
      sameSound(nextOf(fresh, rest), nextOf(adopted, rest), `${name}, change ${n}, adopted`);
    }
    assert.ok(later >= 20, `${later} changes after frame 0`);
  });
}

for (const name of plain) {
  test(`KQ-04 ${name}: a channel that is muted glides to silence in 10 ms`, () => {
    const plan = songPlan(name), at = 40001, rest = plan.lengthFrames - at;
    const [late, early, never, back] = Array.from({ length: 4 }, () => new TrackerPlayer(plan));
    early.setMute(2, true);
    back.setMute(2, true);
    for (const player of [late, early, never, back]) nextOf(player, at);
    late.setMute(2, true);
    back.setMute(2, false);
    const muted = nextOf(late, rest), full = nextOf(never, rest);
    sameSound(nextOf(early, rest).subarray(882), muted.subarray(882), name);
    assert.ok(differs(muted, full));
    // a note that ends inside the glide leaves its last sample to fade, and that sample was softer
    nearSamples(full.subarray(882), nextOf(back, rest).subarray(882), 1e-7, `${name}, and back`);
  });
}

// the voice of row 0 is over after 64 frames and the plugin has another one; both die out over about 3000 frames
const DYING = `tracker 1
format it
channel 1 pan 60
channel 2 pan 200 plugin 1
sample 1 file "s/ramp.wav" rate 44100 volume 64
plugin 1 "even" {
  id 44584D4F 120CED89
  gain 20
}
pattern 0 rows 4 {
  0 1 C-5 01 | 2 C-6 01
}
sequence 1 { 0 } speed 6
`;

test('KQ-01 what a sample leaves behind does not hang on the size of the blocks', () => {
  const plan = textPlan(DYING), whole = wholeOf(plan);
  assert.ok(whole[1000 * 2] !== 0 && whole[1000 * 2 + 1] !== 0 && whole.subarray(6000 * 2).every((x) => x === 0));
  for (const block of [1, 7, 63, 64, 65, 480]) sameSound(whole, wholeOf(plan, block), `blocks of ${block}`);
});

test('KQ-02 what a sample leaves behind is in a saved state and there after a seek', () => {
  const plan = textPlan(DYING), whole = wholeOf(plan);
  for (const at of [31, 32, 63, 64, 65, 881, 882, 1500]) {
    const first = new TrackerPlayer(plan), second = new TrackerPlayer(plan), third = new TrackerPlayer(plan);
    nextOf(first, at);
    second.restoreState(first.saveState());
    third.advance(at, null);
    assert.ok(sameState(first.saveState(), third.saveState()), `the state after a seek to frame ${at}`);
    for (const player of [second, third]) sameSound(whole.subarray(at * 2, at * 2 + 4000), nextOf(player, 2000), `from frame ${at}`);
  }
});

test('KQ-08 a state with any wrong word and a right sum never leads outside the song', () => {
  for (const name of ['mod', 'it']) {
    const plan = planOf(songs.get(name), optionsOf({ sampleRate: 8000 }), { ...limits.default, maxVoices: 12 }), player = new TrackerPlayer(plan);
    nextOf(player, 12345);
    const state = Float64Array.from(player.saveState()), values = [-1, 0, 2 ** 40, 2147483647, -2147483648], step = Math.max(1, Math.trunc(state.length / 1500)) | 1;
    const block = new Float32Array(256);
    for (let i = 0; i < state.length - 1; i += step) {
      const wrong = state.slice(), next = new TrackerPlayer(plan);
      wrong[i] = i % 6 === 5 ? state[i] + 1 : values[i % 6];
      wrong[wrong.length - 1] = bitsSum(wrong, wrong.length - 1);
      try {
        next.restoreState(wrong);
      } catch (error) {
        assert.equal(error.code, 'AMP5801', `${name}, word ${i}: ${error.stack}`);
        continue;
      }
      next.render(block, null, 128);
    }
  }
});

test('KQ-09 a state after the change is not adopted', () => {
  const module = songs.get('it'), last = module.patterns[2], before = planOf(module);
  // the song enters pattern 2 at row 4: a cell of row 8 is played
  const after = planOf({ ...module, patterns: module.patterns.with(2, { ...last, cells: last.cells.with(8 * last.channels, trackerCell(61, 1, 0, 0, 0, 0)) }) });
  const same = trackerTimeline.sameUntil(before, after), old = new TrackerPlayer(before);
  assert.ok(same >= 1 && same < before.songFrames, `${same}`);
  old.advance(same + 1, null);
  failsWith('AMP5802', () => new TrackerPlayer(after).adoptState(old.saveState(), before));
  assert.ok(trackerTimeline.sameUntil(before, before) > before.lengthFrames);
  assert.equal(trackerTimeline.sameUntil(before, planOf(module, optionsOf({ seed: 5 }))), 0);
});

test('KQ-10 notes from outside at the start of a row sound as notes in a pattern', () => {
  const head = `tracker 1
format it
flags instruments
channel 1 pan 128
sample 1 file "s/loop.wav" rate 8363 volume 64 loop 0..64
instrument 1 "" {
  map C-0..B-9 = 1
  volume-envelope on { 0:64 8:30 40:50 }
  filter cutoff 90 resonance 40
  nna fade
  fadeout 700
}
`;
  const end = '}\nsequence 1 { 0 } speed 6\n', ring = { tail: 1, tailSeconds: 1 }, frames = 16 * 5292;
  const written = textPlan(`${head}pattern 0 rows 16 {\n  0 1 C-5 01\n  4 1 E-5 01 v40 H48\n  8 1 G-4 01\n${end}`, ring);
  const notes = [
    trackerOutsideNote(0, 1, trackerCell(61, 1, 0, 0, 0, 0), false),
    trackerOutsideNote(4 * 5292, 1, trackerCell(65, 1, VolumeCommand.Volume, 40, TrackerEffect.Vibrato, 0x48), false),
    trackerOutsideNote(8 * 5292, 1, trackerCell(56, 1, 0, 0, 0, 0), false),
  ];
  const given = textPlan(`${head}pattern 0 rows 16 {\n${end}`, { ...ring, playPatterns: false, notes });
  assert.ok(given.lengthFrames >= frames);
  sameSound(wholeOf(written).subarray(0, frames * 2), nextOf(new TrackerPlayer(given), frames), 'notes from outside');
});

for (const name of ['s3m', 'xm']) {
  test(`KQ-11 ${name}: a song without an instrument is the song minus its lane`, () => {
    // without glides and with them: a silent voice lives as in the whole song, so what comes after it does too
    for (const ramping of [1, 0]) {
      const init = { sampleRate: 22050, ramping, interpolation: 2 };
      const full = songPlan(name, { ...init, laneOfInstrument: [1] }), without = songPlan(name, { ...init, silentInstruments: [1] });
      assert.equal(without.songFrames, full.songFrames);
      const all = withLanes(new TrackerPlayer(full), full.songFrames);
      assert.ok(isHeard(all[1]));
      nearSamples(all[0].map((x, i) => x - all[1][i]), nextOf(new TrackerPlayer(without), without.songFrames), 1e-6, `${name}, ramping ${ramping}`);
    }
  });
}
