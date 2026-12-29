// sound-worker.js with the walk of a new version held back: how long a walk takes is up to this test, so nothing here depends on how fast the machine is.
import assert from 'node:assert/strict';
import { test } from 'node:test';
import { ModulePacker } from '../tracker-host/module-pack.mjs';
import { prepareTracker } from '../tracker-host/prepared.mjs';
import { renderTracker } from '../tracker-host/render.mjs';
import { namesOf } from '../tracker-host/settings.mjs';
import { sentClock } from '../tracker-host/song-time.mjs';
import { WalkMaker } from '../tracker-host/walk-maker.mjs';
import { SongClock } from '../song-clock.mjs';
import { TrackerLimitsK } from '../tracker/model/limits.mjs';
import { TrackerEffect, TrackerNote, trackerCell, VolumeCommand } from '../tracker/model/cell.mjs';
import { loadSong } from './tracker-songs.mjs';
import { tempoSongs } from './tracker-tempo-songs.mjs';

const RATE = 44100, clock = { rate: RATE, samplesPerBar: 84672, beatsPerBar: 4, tempoMilli: 125000 };
const toPage = [], turns = [];
globalThis.postMessage = (message) => toPage.push(structuredClone(message));
const RealChannel = globalThis.MessageChannel;
// the turns of the worker to itself come at once when the test asks for them
globalThis.MessageChannel = class { constructor() { this.port1 = {}; this.port2 = { postMessage: () => turns.push(() => this.port1.onmessage({})) }; } };
await import('../tracker-host/sound-worker.js');
globalThis.MessageChannel = RealChannel;
const worker = (data) => globalThis.onmessage({ data });
let held = false;   // while it is, the worker gets no turn of its own
const settle = () => { while (!held && turns.length > 0) turns.shift()(); };
let ids = 0;

/** A player as the page has it: its pieces are played at once, its walks wait in walks until answer() is called. */
function player(kind, module) {
  const id = ++ids, packers = [new ModulePacker(), new ModulePacker()], pieces = [], walks = [], port = { close() {} }, makerPort = { close() {} };
  const answers = { postMessage: (m) => { answers.last = structuredClone(m); } }, walker = new WalkMaker(answers, RATE);
  port.postMessage = (message) => { if (message.sounds) pieces.push(message); };
  makerPort.postMessage = (question) => walks.push(question);
  worker({ open: kind, id, port, maker: makerPort, rate: RATE, outputs: [0] });
  let version = 0, back = 0;
  return {
    walks, pieces,
    give(now, message, extra = {}, time = clock) {
      const block = { params: {}, written: {}, sections: [], notes: false, parts: [], ...extra };
      const v = ++version, state = { block: kind === 'chain' ? block : null, names: namesOf(now), missing: [], clock: sentClock(time), bars: 2, notes: null };
      walker.take(v, structuredClone({ ...state, packed: packers[1].pack(now) }));
      worker({ id, v, ...message, state: structuredClone({ ...state, packed: packers[0].pack(now) }) });
      settle();
    },
    tell(message) { worker({ id, ...message }); settle(); },
    answer() {
      const question = walks.shift();
      walker.answer(structuredClone(question));
      makerPort.onmessage({ data: answers.last });
      settle();
    },
    /** Plays n pieces as the audio thread does: gives them back and gets the next ones. */
    play(n) {
      const from = back;
      while (back < from + n) {
        assert.ok(pieces.length > back, `no piece was made after ${back - from} of ${n}`);
        const { sounds } = pieces[back++];
        port.onmessage({ data: { back: [sounds.map((s) => new Float32Array(s.length))], short: 0 } });
        settle();
      }
      return pieces.slice(from, back);
    },
    module,
  };
}
const typed = (module, row) => {
  const cell = trackerCell(TrackerNote.Min + 60, 1, VolumeCommand.None, 0, TrackerEffect.None, 0), pattern = module.patterns[0], cells = [...pattern.cells];
  cells[row * pattern.channels] = cell;
  return { ...module, patterns: [{ ...pattern, cells }, ...module.patterns.slice(1)] };
};
const placesRise = (pieces) => pieces.every((p, i) => i === 0 || p.place > pieces[i - 1].place);
const loud = (pieces) => pieces.some((p) => p.sounds[0].some((v) => Math.abs(v) > 0.005));

test('a note is typed while the song plays: the old music plays on until the walk of the new one is there, however long that takes', () => {
  const { module } = loadSong('two'), p = player('editor', module);
  p.give(module, { do: 'state' });
  p.answer();                                              // the keys
  p.tell({ do: 'play', what: { sequence: 0, pattern: -1, start: null, near: null } });
  assert.ok(!loud(p.pieces));                              // only the silence in which the keys run out
  p.answer();
  p.play(40);
  const first = p.pieces.at(-1).version;
  p.give(typed(module, 2), { do: 'state' });
  assert.equal(p.walks.length, 1, 'the walk is asked, not made here');
  const meanwhile = p.play(120);
  assert.ok(meanwhile.every((m) => m.version === first), 'the old music');
  assert.ok(placesRise(meanwhile), 'without a stop or a step back');
  assert.ok(loud(meanwhile));
  p.answer();
  const after = p.play(60);
  assert.ok(after.at(-1).version > first, 'then the new one, at the same place');
  assert.ok(placesRise([meanwhile.at(-1), ...after]));
  assert.ok(toPage.every((m) => !m.failed), JSON.stringify(toPage.filter((m) => m.failed)));
});

test('notes typed faster than they are walked ask one question at a time, and the last text is the one that plays', () => {
  const { module } = loadSong('two'), p = player('editor', module);
  p.give(module, { do: 'state' });
  p.answer();
  p.tell({ do: 'play', what: { sequence: 0, pattern: -1, start: null, near: null } });
  p.answer();
  p.play(10);
  for (let row = 2; row < 9; row++) p.give(typed(module, row), { do: 'state' });
  assert.equal(p.walks.length, 1);
  p.answer();                                              // the first of them is gone by now, or plays for a moment
  assert.equal(p.walks.length, 1);
  assert.equal(p.walks[0].v, 8);
  p.answer();
  assert.equal(p.walks.length, 0);
  const last = toPage.filter((m) => m.version).at(-1).version;
  assert.equal(p.play(60).at(-1).version, last);
});

test('Stop while a walk is on its way stays a stop, and Play after it plays', () => {
  const { module } = loadSong('two'), p = player('editor', module), what = { sequence: 0, pattern: -1, start: null, near: null };
  p.give(module, { do: 'state' });
  p.answer();
  p.tell({ do: 'play', what });
  p.tell({ do: 'stop' });
  p.answer();
  assert.ok(!loud(p.pieces) && p.pieces.every((m) => m.place < 0));
  p.tell({ do: 'play', what });
  p.answer();
  assert.ok(loud(p.play(40)));
});

test('what is told about an earlier Play has its number, so the page can leave it alone', () => {
  const { module } = loadSong('two'), p = player('editor', module), what = { sequence: 0, pattern: -1, start: null, near: null };
  p.give(module, { do: 'state' });
  p.answer();
  p.tell({ do: 'play', what, turn: 1 });
  p.answer();
  const [first] = p.play(20).slice(-1);
  const before = toPage.length;
  // Play from here while the song plays: the page stops everything first, and the answer to that comes after the new Play began
  p.tell({ do: 'stop' });
  p.tell({ do: 'play', what: { ...what, start: [0, 8] }, turn: 2 });
  p.answer();
  const [second] = p.play(40).slice(-1);
  assert.deepEqual([first.turn, second.turn], [1, 2]);
  assert.deepEqual(toPage.slice(before).filter((m) => m.stopped !== undefined).map((m) => m.stopped), [1]);
});

test('a key that is pressed before the first instruments are there sounds when they are', () => {
  const { module } = loadSong('two'), p = player('editor', module);
  p.give(module, { do: 'state' });
  p.tell({ do: 'keyDown', key: 0, cell: trackerCell(TrackerNote.Min + 48, 1, VolumeCommand.None, 0, TrackerEffect.None, 0) });
  assert.equal(p.pieces.length, 0);
  p.answer();
  assert.ok(loud(p.play(40)));
});

test('a block in the live chain plays its old music on while a new one is walked, and a gain needs no walk', () => {
  const { module } = loadSong('two'), p = player('chain', module);
  p.give(module, { do: 'begin', loop: { from: 0, length: 3.84 }, at: 0, now: 0 });
  p.play(40);
  while (p.walks.length > 0) p.answer();                   // the walk of the start itself, when the song was not walked by then
  p.give(module, { do: 'state' }, { params: { gain: '-6 dB' }, written: { gain: '-6 dB' } });
  assert.equal(p.walks.length, 0);
  p.give(typed(module, 2), { do: 'state' });
  assert.equal(p.walks.length, 1);
  const meanwhile = p.play(200);
  assert.ok(loud(meanwhile) && meanwhile.every((m, i) => i === 0 || m.at === meanwhile[i - 1].at + 256));
  p.answer();
  assert.ok(loud(p.play(100)));
  assert.ok(toPage.every((m) => !m.failed), JSON.stringify(toPage.filter((m) => m.failed)));
});

/** The same music many times over: longer than what is walked before the first sound. */
const long = (module, times = 24) => {
  const [first, ...rest] = module.sequences;
  return { ...module, sequences: [{ ...first, orders: Uint16Array.from({ length: times * first.orders.length }, (_, i) => first.orders[i % first.orders.length]) }, ...rest] };
};
const versions = (from) => toPage.slice(from).filter((m) => m.version);

test('a long song sounds at once, while the walk through all of it is held back; the end and the rows follow without a stop', () => {
  const module = long(loadSong('two').module), p = player('editor', module), before = toPage.length;
  p.give(module, { do: 'state' });
  p.tell({ do: 'play', what: { sequence: 0, pattern: -1, start: null, near: null }, turn: 1 });   // not even the walk of the keys was answered
  const first = p.play(60);
  assert.ok(loud(first));
  const [head] = versions(before);
  assert.equal(head.frames, null, 'no length is told before it is known');
  assert.ok(head.known >= 10 * RATE && head.rows.length > 0 && head.rows.at(-1).frame <= head.known);
  p.answer();                                              // the keys
  p.answer();                                              // the walk of the song
  const [whole] = versions(before).slice(-1), after = p.play(60);
  assert.equal(whole.version, head.version, 'the same music');
  assert.equal(whole.known, null);
  assert.ok(whole.frames > head.known && whole.rows.length > head.rows.length);
  // sample-compare-ok: row records, not samples
  assert.deepEqual(whole.rows.slice(0, head.rows.length), head.rows);
  assert.ok(after.every((m) => m.version === head.version && m.turn === 1) && placesRise([...first, ...after]) && loud(after));
  assert.ok(toPage.every((m) => !m.failed), JSON.stringify(toPage.filter((m) => m.failed)));
});

test('when the walk never comes, the song still plays to its own end and its rows are there before they are heard', () => {
  const module = long(loadSong('two').module, 6), p = player('editor', module), before = toPage.length;
  p.give(module, { do: 'state' });
  p.tell({ do: 'play', what: { sequence: 0, pattern: -1, start: null, near: null } });
  const all = [];
  for (let i = 0; i < 20000 && !all.at(-1)?.last; i++) {
    const [piece] = p.play(1), told = versions(before).at(-1);
    all.push(piece);
    assert.ok(told.known === null || piece.place + 256 <= told.known);
  }
  const { frames } = versions(before).at(-1);
  assert.ok(all.at(-1).last && all.at(-1).place < frames && all.at(-1).place + 256 >= frames);
});

test('an edit before the first walk is there: the music that plays goes on, and goes over to the new one', () => {
  const module = long(loadSong('two').module), p = player('editor', module);
  p.give(module, { do: 'state' });
  p.tell({ do: 'play', what: { sequence: 0, pattern: -1, start: null, near: null } });
  const first = p.play(40);
  p.give(typed(module, 2), { do: 'state' });
  while (p.walks.length > 0) p.answer();
  const after = p.play(200);
  assert.ok(placesRise([...first, ...after]) && after.at(-1).version > first.at(-1).version);
  assert.ok(toPage.every((m) => !m.failed), JSON.stringify(toPage.filter((m) => m.failed)));
});

test('Play from a place near the end does not wait for the walk either, and is the same music as with it', () => {
  const module = long(loadSong('two').module), what = { sequence: 0, pattern: -1, start: [40, 8], near: null };
  const sound = (answered) => {
    const p = player('editor', module);
    p.give(module, { do: 'state' });
    p.tell({ do: 'play', what });
    if (answered) while (p.walks.length > 0) p.answer();
    return p.play(100).filter((m) => m.place >= 0).map((m) => Array.from(m.sounds[0]));
  };
  const alone = sound(false), told = sound(true), n = Math.min(alone.length, told.length);
  assert.ok(n > 80);
  assert.equal(alone.slice(0, n).findIndex((piece, i) => piece.some((v, k) => v !== told[i][k])), -1);
});

test('a block of the live chain that starts late in a long song is silent on its way there, and then stands at its place', () => {
  const module = long(loadSong('two').module), from = 80, loop = { from, length: 8 }, block = { parts: [{ at: 1, length: 60 }] };
  const p = player('chain', module);
  p.give(module, { do: 'begin', loop, at: 0, now: 0 }, block);
  const pieces = p.play(800);
  assert.ok(pieces.every((m, i) => m.at === 256 * i), 'every piece keeps its time');
  assert.equal(pieces[700].place, Math.round(from * RATE) + 700 * 256);
  const q = player('chain', module);
  q.give(module, { do: 'begin', loop: { from: 0, length: 200 }, at: 0, now: 0 }, block);
  while (q.walks.length > 0) q.answer();
  const there = q.play(Math.ceil(from * RATE / 256) + 720).flatMap((m) => Array.from(m.sounds[0])), first = 2 * (Math.round(from * RATE) + 700 * 256);
  assert.deepEqual(Array.from(pieces[700].sounds[0]).findIndex((v, i) => v !== there[first + i]), -1);
  assert.ok(loud(pieces.slice(600)));
  assert.ok(toPage.every((m) => !m.failed), JSON.stringify(toPage.filter((m) => m.failed)));
});

test('a walk that is there before the way to a start in the middle was gone takes the place of that way', () => {
  const { module: two } = loadSong('two'), [first] = two.patterns, cells = [...first.cells];
  cells[first.channels - 1] = trackerCell(0, 0, VolumeCommand.None, 0, TrackerEffect.Tempo, 200);   // a tempo that a start at row 8 can only have from the rows before it
  const module = long({ ...two, patterns: [{ ...first, cells }, ...two.patterns.slice(1)] }), what = { sequence: 0, pattern: -1, start: [40, 8], near: null }, clockNow = performance.now, heard = [];
  let time = 0;
  for (const early of [false, true]) {
    for (const kind of ['editor', 'chain']) {
      const p = player(kind, module);
      if (early) performance.now = () => (time += 100);     // every look at the clock ends the turn: one step in each
      const go = () => {
        if (kind === 'editor') { p.give(module, { do: 'state' }); p.tell({ do: 'play', what }); return; }
        p.give(module, { do: 'begin', loop: { from: 0, length: 8 }, at: 0, now: 0 }, { params: { start: '40:8' }, parts: [{ at: 1, length: 60 }] });
      };
      try {
        held = early;
        go();
        if (early) assert.ok(!loud(p.pieces), 'it is still on its way');
        while (p.walks.length > 0) p.answer();
        held = false;
        p.tell({ do: kind === 'editor' ? 'keysUp' : 'soon' });
      } finally { performance.now = clockNow; held = false; }
      heard.push(new Map(p.play(400).filter((m) => m.sounds[0].some((v) => v !== 0)).map((m) => [m.place, Array.from(m.sounds[0])])));
      if (kind === 'editor') assert.equal(versions(0).at(-1).rows[0].row, 8);   // the rows from that start on
    }
  }
  for (const [now, then] of [[heard[2], heard[0]], [heard[3], heard[1]]]) {
    const both = [...now.keys()].filter((place) => then.has(place));
    assert.ok(both.length > 60);
    for (const place of both) assert.equal(now.get(place).findIndex((v, i) => v !== then.get(place)[i]), -1, `another sound at frame ${place}`);
  }
  assert.ok(toPage.every((m) => !m.failed), JSON.stringify(toPage.filter((m) => m.failed)));
});

test('in a song whose tempo changes every placement that begins again has a walk of its own, and the chain plays on while they are made', () => {
  const { module } = loadSong('seven'), song = SongClock.ofText(tempoSongs()[0].song, RATE), time = { rate: RATE, samplesPerBar: song.barFrames(1), beatsPerBar: 4, tempoMilli: 120_000, song };
  const block = { params: { tempo: 'song', end: 'loop', placements: 'restart' }, parts: [[1, 2], [3, 1], [4, 2]].map(([at, length]) => ({ at, length })) };
  const heard = (now) => {
    const prepared = prepareTracker({ ...block, sections: [], notes: false }, { module: now, names: namesOf(now), missing: [] }, time, 2, null, TrackerLimitsK.Server);
    return renderTracker(prepared, { frames: prepared.places.frames }).mix[0];
  };
  const p = player('chain', module), length = song.barStart(6), first = heard(module), other = typed(module, 1), second = heard(other);
  const same = (pieces, sound) => pieces.forEach(({ at, sounds: [both] }) => {
    for (let i = 0; i < both.length / 2; i++) if (both[2 * i] !== sound[(at + i) % length]) assert.fail(`frame ${at + i}: ${both[2 * i]} and not ${sound[(at + i) % length]}`);
  });
  p.give(module, { do: 'begin', loop: { from: 0, length: length / RATE }, at: 0, now: 0 }, block, time);
  const seen = p.play(Math.ceil(length / 256) + 200);          // round the loop, with whatever is asked still waiting
  assert.ok(loud(seen));
  // the way to the first sound has some milliseconds a turn, so on a busy machine the first pieces are silent; what sounds is at its own place
  const start = seen.findIndex((m) => m.sounds[0].some((v) => v !== 0));
  assert.ok(start < 100, `silent for ${start} pieces`);
  same(seen.slice(start + 1), first);
  while (p.walks.length > 0) p.answer();
  p.give(other, { do: 'state' }, block, time);
  assert.equal(p.walks.length, 1);
  same(p.play(100), first);
  p.answer();
  const pieces = p.play(300);                                  // the new music comes in at a frame of its own a little later
  same(pieces.slice(-200), second);
  assert.ok(toPage.every((m) => !m.failed), JSON.stringify(toPage.filter((m) => m.failed)));
});

test('a message with a name that is no task of the worker is left alone, also a name every object has', () => {
  const p = player('editor', loadSong('two').module), before = toPage.length;
  for (const name of ['constructor', '__defineGetter__', 'nothing']) p.tell({ do: name });
  assert.deepEqual(toPage.slice(before), []);
});
