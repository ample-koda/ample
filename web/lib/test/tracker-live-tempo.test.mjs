// A tracker in a song whose tempo and meter change, as the page plays it: the sound is that of the build (spec-tests/tracker-block/live-tempo.json, made by the CLI), from the
// start, from the middle and across a loop, and it stays so on the way through the workers (plan/tracker/LIVE-TEMPO.md, 5b).
import assert from 'node:assert/strict';
import { test } from 'node:test';
import { SongClock } from '../song-clock.mjs';
import { trackerArrangement } from '../tracker-host/arrangement.mjs';
import { TrackerCurve } from '../tracker-host/controls.mjs';
import { openPlan } from '../tracker-host/open-plan.mjs';
import { preparedNotes, prepareTracker } from '../tracker-host/prepared.mjs';
import { renderTracker } from '../tracker-host/render.mjs';
import { plansOf } from '../tracker-host/run.mjs';
import { PIECE as STEP, TrackerLoopEngine } from '../tracker-host/sound-engine.mjs';
import { curveOnSong, openClock, sentClock, songLine, songRange } from '../tracker-host/song-time.mjs';
import { barsFor } from '../tracker-host/tempo.mjs';
import { planOfWalk, walkOf } from '../tracker-host/walked.mjs';
import { TrackerLimitsK } from '../tracker/model/limits.mjs';
import { sameSamples } from './sample-compare.mjs';
import { blockOf, clipNotes, PIECE, pieceHashes, tempoSongs } from './tracker-tempo-songs.mjs';
import { clockOf, corpus, loadSong } from './tracker-songs.mjs';

const RATE = 44_100, LIMITS = TrackerLimitsK.Server, built = new Map(corpus('live-tempo.json').cases.map((c) => [c.name, c])), songs = tempoSongs();

/** What the page gives to the player, through a copy as postMessage makes it. */
function stateOf(one) {
  const block = blockOf(one), song = SongClock.ofText(one.song, RATE), own = song.isConstant ? null : song.from(Math.min(...block.parts.map((p) => p.at)));
  const clock = own ? { rate: RATE, samplesPerBar: own.barFrames(1), beatsPerBar: own.beatsInBar(1), tempoMilli: Math.round(own.tempoAt(0) * 1000), song: own } : clockOf(120_000);
  const notes = one.clip ? { ppq: 1_000_000, notes: clipNotes() } : null;
  return { block, loaded: { ...loadSong(one.file), missing: [] }, clock: openClock(structuredClone(sentClock(clock))), bars: one.bars, notes };
}
const ready = ({ block, loaded, clock, bars, notes }, prepare = undefined) => prepareTracker(block, loaded, clock, bars, notes, LIMITS, null, prepare);
const soundOf = (prepared, range) => {
  const { mix: [left, right] } = renderTracker(prepared, range), both = new Float32Array(2 * range.frames);
  for (let i = 0; i < range.frames; i++) { both[2 * i] = left[i]; both[2 * i + 1] = right[i]; }
  return both;
};
const whole = new Map();
const wholeOf = (one) => {
  if (!whole.has(one.name)) { const prepared = ready(stateOf(one)); whole.set(one.name, soundOf(prepared, { frames: prepared.places.frames })); }
  return whole.get(one.name);
};

for (const one of songs) {
  test(`${one.name}: the browser plays what the build made`, () => {
    const wanted = built.get(one.name), sound = wholeOf(one);
    assert.equal(one.song, wanted.song, 'the songs changed: node tools/gen-tracker-tempo-vectors.mjs');
    assert.equal(sound.length / 2, wanted.frames);
    assert.ok(sound.some((v) => Math.abs(v) > 0.01));
    const made = pieceHashes(sound), wrong = made.findIndex((h, i) => h !== wanted.pieces[i]);
    assert.equal(wrong, -1, `another sound from frame ${wrong * PIECE} on`);
  });

  test(`${one.name}: a window of the song is that part of it, also one that begins before the block`, () => {
    const state = stateOf(one), origin = Math.min(...state.block.parts.map((p) => p.at)), all = wholeOf(one), prepared = ready(state), { frames } = prepared.places;
    for (const [first, bars] of [[1, 3], [4, 2], [5, 1]]) {
      const range = songRange(state.clock, origin, first, bars, ['mix']), made = soundOf(prepared, range);
      const song = SongClock.ofText(one.song, RATE);
      assert.deepEqual([range.from, range.from + range.frames, range.lead], [song.barStart(first), song.barStart(first + bars), song.barStart(origin)]);
      const cut = new Float32Array(2 * range.frames);
      for (let i = 0; i < range.frames; i++) {
        const at = range.from + i - range.lead;
        if (at >= 0 && at < frames) { cut[2 * i] = all[2 * at]; cut[2 * i + 1] = all[2 * at + 1]; }
      }
      // behind its last bar the block goes on when it is asked to; the build ends its take there
      const last = 2 * Math.max(0, Math.min(range.frames, range.lead + frames - range.from));
      sameSamples(made.subarray(0, last), cut.subarray(0, last), `${bars} bars from bar ${first}`);
    }
  });
}

/** Plays pieces of the loop of the live chain and holds them against the whole block: from: the bar where the loop begins; the engine starts without a walk. */
function loops(one, first, bars, walk = 'here') {
  const state = stateOf(one), origin = Math.min(...state.block.parts.map((p) => p.at)), all = wholeOf(one), { from, frames, lead } = songRange(state.clock, origin, first, bars);
  const prepared = ready(state, openPlan);
  for (const plan of plansOf(prepared)) if (plan.open) plan.open.ahead = 2000;   // a short walk ahead, so the plans are open for most of the song
  const engine = new TrackerLoopEngine(RATE, prepared, [0], { from: from / RATE, length: frames / RATE, lead: lead / RATE }, 0);
  let open = 0;
  while (engine.underway) engine.warm(5);
  // so far everything was silent; play begins at the start of the loop
  engine.goTo(0);
  while (engine.underway) engine.warm(5);
  open = plansOf(engine.prepared).filter((p) => p.open).length;
  if (walk === 'later') assert.ok(open > 0, 'a walk is still on its way');
  const pass = Math.round(frames), piece = [new Float32Array(2 * STEP)], blockFrames = all.length / 2;
  for (let at = 0; at < 2 * frames + 8 * STEP; at += STEP) {
    if (walk === 'later' && at >= 40 * STEP && open > 0) {   // the walks of sound-maker.js come while it plays
      const walks = plansOf(ready(state)).map((plan) => structuredClone(walkOf(plan)));
      plansOf(engine.prepared).forEach((plan, i) => plan.open?.settle(walks[i], walks[i].rows));
      engine.planGrew();
      open = 0;
    }
    assert.equal(engine.fill(piece), at);
    for (let i = 0; i < STEP; i++) {
      const place = from + (at + i) % pass - lead;
      if (place >= blockFrames) continue;
      const wanted = place < 0 ? 0 : all[2 * place];
      if (piece[0][2 * i] !== wanted) assert.fail(`${one.name}, loop of bar ${first} for ${bars}: ${piece[0][2 * i]} and not ${wanted} at frame ${at + i}, place ${place}`);
    }
  }
}

for (const one of songs) {
  test(`${one.name}: the live chain plays it in a loop, from the start and from the middle`, () => {
    loops(one, 1, 4);
    loops(one, 3, 3);
    loops(one, 1, 2, 'later');
    loops(one, 5, 1);
  });
}

test('one walk for each plan gives the plans of the placements again', () => {
  const state = stateOf(songs.find((s) => s.name === 'placements restart')), plans = plansOf(ready(state)), walks = plans.map((plan) => structuredClone(walkOf(plan)));
  assert.equal(plans.length, 3);   // the last two placements begin where the tempo changes no more
  let made = 0;
  const again = ready(state, (module, options, limits) => planOfWalk(module, options, limits, walks[made++]));
  assert.equal(made, 3);
  sameSamples(soundOf(again, { frames: again.places.frames }), wholeOf(songs.find((s) => s.name === 'placements restart')), 'the sound of the walked plans');
  // a value that glides in asks for no plan: the ones that play stay
  assert.equal(plansOf(ready(state, () => plans[0])).length, 1);
});

test('the clock goes to a worker and back', () => {
  const song = SongClock.ofText(songs[0].song, RATE).from(3), clock = { rate: RATE, samplesPerBar: song.barFrames(1), beatsPerBar: 4, tempoMilli: 1, song };
  const back = openClock(structuredClone(sentClock(clock)));
  assert.equal(back.song.identity, song.identity);
  for (const bar of [1, 2, 3, 9]) assert.equal(back.song.barStart(bar), song.barStart(bar));
  assert.equal(songLine(back, 3, 3), song.zero);
  const plain = clockOf();
  assert.equal(sentClock(plain), plain);
  assert.equal(openClock(plain), plain);
  assert.equal(songLine(plain, 2, 4), 3 * plain.samplesPerBar);
});

test('the arrangement puts patterns and notes on bars of unequal length', () => {
  const state = stateOf(songs.find((s) => s.name === 'tempo song')), { song } = state.clock, { spans, channels } = trackerArrangement(state);
  // seven has fourteen rows of a sixteenth: a pattern every 3.5 beats, whatever the tempo; bars 1 to 3 have four beats and the ones from bar 4 on have 3.5
  const barsOf = (quarters) => song.barsAt(quarters < 12 ? song.frameOf(1 + Math.floor(quarters / 4), (quarters % 4) * 1e6)
    : song.frameOf(4 + Math.floor((quarters - 12) / 3.5), ((quarters - 12) % 3.5) * 1e6)) - 1, near = (a, b) => assert.ok(Math.abs(a - b) < 1e-4, `${a} and not ${b}`);
  assert.equal(spans.length, 7);
  assert.deepEqual(spans.map((s) => Math.round(s.at * 1000) / 1000).filter((at, i) => i !== 3), [0, 0.875, 1.75, 3.571, 4.571, 5.571]);   // the fourth lies in the ramp
  spans.forEach((s, i) => { near(s.at, barsOf(3.5 * i)); near(s.at + s.bars, Math.min(6, barsOf(3.5 * (i + 1)))); });
  channels[0].notes.forEach((n, i) => near(n.at, barsOf(i / 2)));
  // a placement that begins again has the rows of its own place
  const again = trackerArrangement(stateOf(songs.find((s) => s.name === 'placements restart')));
  assert.deepEqual([...new Set(again.spans.map((s) => s.at).filter((at) => Number.isInteger(at)))], [0, 2, 3, 4, 6]);
  assert.equal(song.barsAt(song.barStart(5)), 5);
});

test('the bars that a sound needs are counted on the clock', () => {
  const { clock } = stateOf(songs[0]), { song } = clock;
  for (const bar of [1, 3, 4, 6]) {
    assert.equal(barsFor(song.barStart(bar + 1), clock), bar);
    assert.equal(barsFor(song.barStart(bar + 1) + 1, clock), bar + 1);
  }
  assert.equal(barsFor(0, clock), 1);
  assert.equal(barsFor(2 * 84672 + 1, clockOf()), 2);
});

test('the notes output stands on the beats of the song, cut at its bar lines', () => {
  const state = stateOf(songs.find((s) => s.name === 'tempo song')), { notes: { ppq, notes } } = preparedNotes(ready(state), ['notes'], []), { song } = state.clock;
  assert.equal(ppq, 1_000_000);
  const heads = notes.filter((n) => !n.tie);
  assert.ok(heads.length >= 42);
  heads.forEach((n, i) => {
    const quarters = song.quartersAt(song.barStart(n.bar)) + n.beat;
    assert.ok(Math.abs(quarters - i / 2) < 2e-4, `note ${i} at ${quarters}`);
    assert.ok(n.beat + n.beats <= song.beatsInBar(n.bar) + 1e-6);
  });
});

test('a curve counts its places on the clock, and one in a song of one tempo is read as before', () => {
  const { song } = stateOf(songs[0]).clock, clock = { rate: RATE, samplesPerBar: 88_200, song };
  for (const [text, bars] of [['auto(1:0, 2.5:-12, 5:3)', [1, 2.5, 5]], ['env(1, 2, 1, 2, -40, 60)', [1, 3, 4, 6]], ['lfo(4, -1, 1)', [1, 3, 5, 7]]]) {
    const curve = TrackerCurve.of(text, clock, -6000, 6000);
    bars.forEach((b, i) => assert.ok(Math.abs(curve.samples[i] - song.frameAt(b)) <= 0.5, text));
  }
  for (const text of ['auto(0.5s:0, 2s:3)', 'auto(0:1)', 'lfo(3, 0, 1)', '-3 dB', 'auto(x:1)']) assert.equal(curveOnSong(text, song).replace(/, /g, ','), text.replace(/, /g, ','));
  assert.equal(curveOnSong('auto(1:0, 2:1)', undefined), 'auto(1:0, 2:1)');
});
