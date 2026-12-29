// The recording of a take with a clock of its own: 120 BPM and 4/4, so a beat is 500 ms and a bar is 2 s.
import test from 'node:test';
import assert from 'node:assert/strict';
import { createTakeSession } from '../take-session.mjs';
import { keepKnobs, knobBars, readKnobs } from '../take-knobs.mjs';

function rig(chosen = {}, { late = 0 } = {}) {
  const at = { ms: 1000, tape: null, turns: [], past: [], beside: [], song: null, timers: [], clicks: [], plays: 0, ended: [] };
  const settings = { click: false, countIn: 0, playSong: false, loopBars: 0, punchIn: 0, punchOut: 0, ...chosen };
  let zero = 0;
  const metronome = {
    start(o) { at.clicks.push(o); zero = at.ms - (o.from ?? 0) * 500; return zero; }, stop() { at.clicks.push('stop'); }, left: () => Math.max(0, Math.ceil((zero - at.ms) / 500)),
  };
  const session = createTakeSession({
    now: () => at.ms, meter: () => ({ tempo: 120, beatsPerBar: 4 }), settings: () => settings, latency: () => late, metronome,
    song: () => (at.song ? { playing: true, tempo: 120, loop: null, song: 'a', ...at.song } : { playing: false }), playSong: () => { at.plays++; },
    later: (fn, ms) => { const timer = { fn, ms: at.ms + ms }; at.timers.push(timer); return () => at.timers.splice(at.timers.indexOf(timer), 1); }, onFinish: (take) => at.ended.push(take),
    knobs: {
      open() { at.tape = 'open'; at.turns = []; }, close() { const heard = at.tape ? at.turns : []; at.tape = null; at.turns = []; return heard; },
      played: () => at.past, beside: (list) => at.beside.push(...list),
    },
  });
  const key = (kind, number, value = 100) => session.hear({ kind, number, value, channel: 1, drums: false });
  return {
    at, session, settings,
    on: (n) => key('on', n), off: (n) => key('off', n, 0), knob: (n, v) => key('control', n, v),
    turn(value, name = 'cutoff') { const one = { block: 'pad', name, ms: at.ms, value }; at.past.push({ ...one, from: 1 }); if (at.tape) at.turns.push(one); },
    /** Goes on in steps of 50 ms; the song goes along, round its loop. */
    run(ms) {
      for (let gone = 0; gone < ms; gone += 50) {
        at.ms += 50;
        for (const timer of at.timers.filter((t) => t.ms <= at.ms)) { at.timers.splice(at.timers.indexOf(timer), 1); timer.fn(); }
        if (at.song) { at.song.beat += 0.1; const { loop } = at.song; if (loop && at.song.beat >= loop.to - 1e-9) at.song.beat -= loop.to - loop.from; }
        session.follow();
      }
    },
  };
}
const notes = (take) => take.parts[0].notes.map((n) => [Math.round(n.start * 100) / 100, Math.round(n.length * 100) / 100, n.pitch, n.lap]);

test('without a count-in the first note is beat one', () => {
  const r = rig();
  r.session.arm();
  assert.equal(r.session.state, 'waiting');
  r.run(700); r.on(60); r.run(500); r.off(60); r.run(500); r.on(62); r.run(250); r.off(62);
  r.session.finish();
  assert.deepEqual(notes(r.at.ended[0]), [[0, 1, 60, 0], [2, 0.5, 62, 0]]);
  assert.equal(r.at.ended[0].inSong, false);
  assert.equal(r.session.active, false);
});

test('a count-in of a bar: what is played in it is left out, but not a note just ahead of beat one', () => {
  const r = rig({ countIn: 1 });
  r.session.arm();
  assert.equal(r.session.countLeft, 4);
  r.on(50); r.run(100); r.off(50); r.run(1800); r.on(60); r.run(100);
  assert.equal(r.session.state, 'recording');
  r.run(500); r.off(60); r.session.finish();
  assert.deepEqual(notes(r.at.ended[0]), [[0, 1, 60, 0]]);
});

test('a take that begins while the song plays has its place in the song, less the latency', () => {
  const r = rig({}, { late: 100 });
  r.at.song = { beat: 9 };
  r.session.arm();
  assert.equal(r.session.state, 'recording');
  r.run(600); r.on(60); r.run(500); r.off(60); r.session.finish();
  const take = r.at.ended[0];
  assert.deepEqual([take.inSong, take.firstBar], [true, 2]);
  assert.deepEqual(notes(take), [[10, 1, 60, 0]]);   // 9 + 600 ms - 100 ms
});

test('with the song: Record starts it, after the count-in, and the take begins when it plays', () => {
  const r = rig({ countIn: 1, playSong: true });
  r.session.arm();
  r.run(1950); assert.equal(r.at.plays, 0);
  r.run(50); assert.equal(r.at.plays, 1);
  assert.equal(r.session.waitsForSong, true);
  r.run(3000);   // the song is still being built
  assert.equal(r.session.waitsForSong, true);
  r.at.song = { beat: 0 }; r.run(500);
  assert.equal(r.session.state, 'recording');
  r.on(60); r.run(500); r.off(60); r.session.finish();
  assert.deepEqual(notes(r.at.ended[0]), [[1, 1, 60, 0]]);
});

test('the take ends when the song stops, jumps or is another song', () => {
  const what = {
    stops: (r) => { r.at.song = null; }, jumps: (r) => { r.at.song.beat = 40; }, 'is another': (r) => { r.at.song = { beat: r.at.song.beat, song: 'b' }; },
  };
  for (const [name, happens] of Object.entries(what)) {
    const r = rig();
    r.at.song = { beat: 0 };
    r.session.arm(); r.run(500); r.on(60); r.run(500); happens(r); r.run(100);
    assert.equal(r.session.active, false, name);
    assert.equal(r.at.ended.length, 1, name);
    assert.deepEqual(notes(r.at.ended[0]), [[1, 1, 60, 0]], name);   // the held note ends where the song did
  }
});

test('a loop of the song is a layer for every lap', () => {
  const r = rig();
  r.at.song = { beat: 4, loop: { from: 4, to: 8 } };
  r.session.arm(); r.on(60); r.run(500); r.off(60);
  assert.equal(r.session.layer, 1);
  r.run(2000); assert.equal(r.session.layer, 2);
  r.on(62); r.run(500); r.off(62); r.session.finish();
  const take = r.at.ended[0];
  assert.deepEqual([take.laps, take.firstBar, take.bars], [2, 1, 1]);
  assert.deepEqual(notes(take), [[4, 1, 60, 0], [5, 1, 62, 1]]);
});

test('a loop length without the song goes round in its bars from the first note', () => {
  const r = rig({ loopBars: 1 });
  r.session.arm(); r.on(60); r.run(500); r.off(60); r.run(2000); assert.equal(r.session.layer, 2);
  r.on(62); r.run(500); r.off(62); r.session.finish();
  assert.deepEqual(notes(r.at.ended[0]), [[0, 1, 60, 0], [1, 1, 62, 1]]);
});

test('punch in and out keep what is played between those bars of the song', () => {
  const r = rig({ punchIn: 2, punchOut: 3 });
  r.at.song = { beat: 0 };
  r.session.arm(); r.run(500); r.on(60); r.run(500); r.off(60); r.run(1500); r.on(62); r.run(500); r.off(62); r.run(1500); r.on(64); r.run(500); r.off(64);
  r.session.finish();
  assert.deepEqual(notes(r.at.ended[0]), [[5, 1, 62, 0]]);
});

test('a take begins with the controllers where they stand', () => {
  const r = rig();
  r.knob(1, 90); r.run(500); r.session.arm(); r.on(60); r.run(500); r.off(60); r.session.finish();
  assert.deepEqual(r.at.ended[0].parts[0].lanes, [{ number: 1, initial: 90, points: [] }]);
});

test('Capture takes what was played without recording, in its place when the song played', () => {
  const free = rig();
  free.on(60); free.run(500); free.off(60);
  assert.deepEqual(notes(free.session.capture()), [[0, 1, 60, 0]]);
  assert.equal(free.session.capture(), null);
  const along = rig();
  along.at.song = { beat: 0 };
  along.run(3000); along.on(60); along.run(500); along.off(60); along.run(500);
  const take = along.session.capture();
  assert.deepEqual([take.inSong, take.firstBar], [true, 1]);
  assert.deepEqual(notes(take), [[6, 1, 60, 0]]);
});

test('nothing played gives no take, and a cancel tells nothing', () => {
  const r = rig();
  r.at.song = { beat: 0 };
  r.session.arm(); r.run(500); r.session.finish();
  assert.deepEqual(r.at.ended, [null]);
  r.at.song = null; r.settings.countIn = 1; r.session.arm(); r.session.cancel(); r.run(3000);
  assert.deepEqual(r.at.ended, [null]);
  assert.equal(r.session.active, false);
});

const turned = (take) => (take?.knobs ?? []).map((k) => [k.name, k.points.map((p) => [Math.round(p.beat * 100) / 100, p.value, p.lap])]);

test('a knob that is turned while the take records with the song is in it, on the beats of the notes', () => {
  const r = rig({}, { late: 100 });
  r.at.song = { beat: 8 };
  r.run(500); r.turn(5); r.session.arm(); r.run(500); r.turn(10); r.run(500); r.turn(20); r.run(50); r.session.finish(); r.run(100); r.turn(30);
  // only knobs: a take too. 100 ms late is 0.2 beat
  assert.deepEqual(turned(r.at.ended[0]), [['cutoff', [[9.8, 10, 0], [10.8, 20, 0]]]]);
  assert.deepEqual(r.at.beside, []);
});
test('outside the punch a knob is written as a value, and a cancel drops it', () => {
  const r = rig({ punchIn: 2 });
  r.at.song = { beat: 0 };
  r.run(50); r.session.arm(); r.run(500); r.turn(7, 'gain'); r.turn(8); r.run(2000); r.turn(9); r.run(100); r.session.finish();
  assert.deepEqual(turned(r.at.ended[0]), [['cutoff', [[5.1, 9, 0]]]]);
  assert.deepEqual(r.at.beside, [{ block: 'pad', name: 'gain', value: 7 }]);
  r.session.arm(); r.turn(1); r.session.cancel();
  assert.equal(r.at.tape, null);
  assert.equal(r.at.ended.length, 1);
});
test('without the song the tape stays closed', () => {
  const r = rig();
  r.session.arm(); r.on(60); assert.equal(r.session.loose, true);
  r.turn(3); r.run(500); r.off(60); r.session.finish();
  assert.equal(r.at.ended[0].knobs, undefined);
});
test('Capture keeps the knobs that were turned with the song, from its first note on', () => {
  const r = rig();
  r.at.song = { beat: 4 };
  r.run(200); r.turn(2); r.run(300); r.on(60); r.run(500); r.turn(10); r.run(500); r.off(60);
  const take = r.session.capture();
  assert.deepEqual(turned(take), [['cutoff', [[6, 10, 0]]]]);
  assert.equal(take.knobs[0].from, 1);
  // after the last note too, until the song stops
  const after = rig();
  after.at.song = { beat: 4 };
  after.run(200); after.on(60); after.run(500); after.off(60); after.run(500); after.turn(20); after.run(100);
  after.at.song = null; after.run(1500); after.turn(30);
  assert.deepEqual(turned(after.session.capture()), [['cutoff', [[6.4, 20, 0]]]]);
  const free = rig();
  free.on(60); free.run(200); free.turn(10); free.off(60);
  assert.equal(free.session.capture().knobs, undefined);   // no bars to stand on
});
test('Capture keeps a turn bars after the last note, and the notes stay as long as they were', () => {
  const r = rig();
  r.at.song = { beat: 4 };
  r.run(200); r.on(60); r.run(500); r.off(60); r.run(2500); r.turn(20); r.run(100);
  const take = r.session.capture();
  assert.equal(take.bars, 2);
  assert.equal(take.bars, knobBars(take));
  assert.deepEqual(keepKnobs(take).map((k) => k.points.map((p) => p.value)), [[20]]);
  assert.deepEqual(take.parts[0].notes.map((n) => Math.round(n.length * 100) / 100), [1]);
});
test('Capture in a loop counts the lap of a turn after the last note', () => {
  const r = rig();
  r.at.song = { beat: 4, loop: { from: 0, to: 8 } };
  r.run(200); r.on(60); r.run(500); r.turn(5); r.off(60);
  r.run(1700); r.turn(20); r.run(100);
  const take = r.session.capture();
  assert.equal(take.laps, 2);
  assert.deepEqual(keepKnobs(take).map((k) => k.points.map((p) => [p.value, p.lap])), [[[5, 0], [20, 1]]]);
  assert.deepEqual(readKnobs(take.knobs, take.laps), take.knobs);   // sample-compare-ok: points of a curve, no samples
});
