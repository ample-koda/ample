// The way of the sound of a tracker in the browser: the queue of the audio thread, the loop of the live chain, the module on its way to a worker, and the render of a preview.
import assert from 'node:assert/strict';
import { test } from 'node:test';
import { ModulePacker, ModuleUnpacker } from '../tracker-host/module-pack.mjs';
import { prepareTracker } from '../tracker-host/prepared.mjs';
import { renderTracker } from '../tracker-host/render.mjs';
import { PieceRing } from '../tracker-host/ring.mjs';
import { OUTPUTS, TrackerRun } from '../tracker-host/run.mjs';
import { namesOf } from '../tracker-host/settings.mjs';
import { PIECE, TrackerLoopEngine, TrackerSoundEngine } from '../tracker-host/sound-engine.mjs';
import { TrackerMusicMaker } from '../tracker-host/music.mjs';
import { TrackerLimitsK } from '../tracker/model/limits.mjs';
import { sameSamples } from './sample-compare.mjs';
import { loadSong } from './tracker-songs.mjs';

const RATE = 44100, clock = { rate: RATE, samplesPerBar: 84672, beatsPerBar: 4, tempoMilli: 125000 };
const block = (params = {}, parts = []) => ({ params, written: params, sections: [], notes: false, parts });
const ready = async (params = {}, parts = [], name = 'tiny') => {
  const { module } = loadSong(name);
  return prepareTracker(block(params, parts), { module, names: namesOf(module), missing: [] }, clock, 2, null, TrackerLimitsK.Default);
};
const piece = (at, value, frames = 4) => ({ at, place: at, version: 1, sounds: [new Float32Array(2 * frames).fill(value)], levels: null, pause: false, last: false });
const pull = (ring, frames, now = 0) => { const out = [[new Float32Array(frames), new Float32Array(frames)]]; ring.pull(out, now); return [...out[0][0]]; };

test('B14 ring: pieces without a place play one after another, and a gap counts once', () => {
  const ring = new PieceRing(1);
  ring.push(piece(-1, 1)); ring.push(piece(-1, 2));
  assert.deepEqual(pull(ring, 6), [1, 1, 1, 1, 2, 2]);
  assert.deepEqual(pull(ring, 6), [2, 2, 0, 0, 0, 0]);
  assert.equal(ring.short, 1);
  pull(ring, 6);
  assert.equal(ring.short, 1, 'silence after a gap is not counted again');
  assert.equal(ring.takeUsed().length, 2);
  assert.equal(ring.takeUsed().length, 0);
});

test('B14 ring: a piece with a place waits for its frame, and a late one is dropped', () => {
  const ring = new PieceRing(1);
  ring.push(piece(2, 1)); ring.push(piece(6, 2));
  assert.deepEqual(pull(ring, 8, 0), [0, 0, 1, 1, 1, 1, 2, 2]);
  const late = new PieceRing(1);
  late.push(piece(0, 1)); late.push(piece(4, 2));
  assert.deepEqual(pull(late, 4, 6), [2, 2, 0, 0]);
});

test('B14 ring: cut takes away what belongs after a frame, flush fades what waits and keeps what comes after it', () => {
  const ring = new PieceRing(1);
  ring.push(piece(0, 1)); ring.push(piece(4, 1)); ring.cut(2); ring.push(piece(2, 5));
  assert.deepEqual(pull(ring, 6, 0), [1, 1, 5, 5, 5, 5]);
  const faded = new PieceRing(1);
  faded.push(piece(-1, 1, 8)); faded.flush(); faded.push(piece(-1, 3, 4));
  assert.deepEqual(pull(faded, 4), [1, 0.75, 0.5, 0.25]);
  assert.deepEqual(pull(faded, 4), [3, 3, 3, 3]);
});

test('B14 module: the sound of a sample goes over once, and the same module stays the same object', async () => {
  const { module } = loadSong('tiny'), packer = new ModulePacker(), unpacker = new ModuleUnpacker();
  const first = packer.pack(module), there = unpacker.unpack(structuredClone(first));
  assert.ok(first.data.length > 0);
  module.samples.forEach((s, i) => sameSamples(there.samples[i].data, s.data));
  assert.equal(unpacker.unpack(packer.pack(module)), there);
  const edited = packer.pack({ ...module, name: 'other' });
  assert.equal(edited.data.length, 0, 'nothing is copied for an edit of a cell');
  sameSamples(unpacker.unpack(edited).samples[0].data, module.samples[0].data);
});

test('B14 preview: a range is the same frames of the whole, and a block that begins later is silent before', async () => {
  const prepared = await ready(), whole = renderTracker(prepared, { frames: 2 * clock.samplesPerBar });
  const range = renderTracker(prepared, { from: 30_001, frames: 5_000 });
  sameSamples(range.mix[0], whole.mix[0].slice(30_001, 35_001));
  const later = renderTracker(prepared, { lead: 1_000, from: 0, frames: 3_000 });
  assert.ok(later.mix[0].slice(0, 1_000).every((v) => v === 0));
  sameSamples(later.mix[0].slice(1_000), whole.mix[0].slice(0, 2_000));
});

const run = (engine, frames) => {
  const out = new Float32Array(2 * frames), sounds = [new Float32Array(2 * PIECE)];
  for (let done = 0; done < frames; done += PIECE) { engine.fill(sounds); out.set(sounds[0].subarray(0, 2 * Math.min(PIECE, frames - done)), 2 * done); }
  return out;
};
// the engine of the editor takes one piece for one output, that of a chain a list with a piece per output
const runAlone = (engine, frames) => { for (let done = 0; done < frames; done += PIECE) engine.fill(new Float32Array(2 * PIECE)); };
const plain = (prepared, from, frames) => {
  const player = new TrackerRun(prepared), out = new Float32Array(2 * frames), view = new Array(OUTPUTS).fill(null);
  player.advance(from);
  view[0] = out;
  player.render(view, frames);
  return out;
};

test('B14 chain: a loop plays its bars again from the exact state, with a length that is no whole number of frames', async () => {
  const prepared = await ready(), from = 5_292, length = 10_000.5, engine = new TrackerLoopEngine(RATE, prepared, [0], { from: from / RATE, length: length / RATE }, 0);
  const out = run(engine, 20_224), expected = plain(prepared, from, 10_001);
  sameSamples(out.slice(0, 2 * 10_001), expected);
  sameSamples(out.slice(2 * 10_001, 2 * 20_001), expected.slice(0, 2 * 10_000));
});

test('B14 chain: another loop goes on where the song is, and a block with a lead is silent before it', async () => {
  const prepared = await ready(), engine = new TrackerLoopEngine(RATE, prepared, [0], { from: 0, length: 60_000 / RATE }, 0);
  run(engine, 2_560);
  engine.moveLoop(0, 30_000 / RATE, 2_560, 20_000 / RATE);
  sameSamples(run(engine, 2_560), plain(prepared, 20_000, 2_560));
  const late = new TrackerLoopEngine(RATE, prepared, [0], { from: 0, length: 60_000 / RATE, lead: 1_000 / RATE }, 0), out = run(late, 2_560);
  assert.ok(out.slice(0, 2_000).every((v) => v === 0));
  sameSamples(out.slice(2_000), plain(prepared, 0, 1_560));
});

test('B14 chain: a gain that changes glides over 10 ms and then is the new one', async () => {
  const before = await ready({ gain: '0 dB' }), after = { ...await ready({ gain: '-6 dB' }), module: before.module };
  const engine = new TrackerLoopEngine(RATE, before, [0], { from: 0, length: 60_000 / RATE }, 0), whole = plain(before, 0, 5_120), quiet = plain(after, 0, 5_120);
  run(engine, 2_560);
  engine.change(after);
  const out = run(engine, 2_560);
  assert.equal(out[0], whole[2 * 2_560], 'the first frame still has the old gain');
  sameSamples(out.slice(2 * 512), quiet.slice(2 * (2_560 + 512)));
});

test('B14 editor: the song plays from a frame, and an edit is taken over at the same place', async () => {
  const { module } = loadSong('tiny'), loaded = { module, names: namesOf(module), missing: [] }, maker = new TrackerMusicMaker(RATE);
  const music = maker.song(loaded, null, clock, 0), engine = new TrackerSoundEngine(RATE);
  engine.play(music, 5_292);
  runAlone(engine, 2_560);
  assert.equal(engine.position, 5_292 + 2_560);
  assert.equal(engine.change(maker.song(loaded, null, clock, 0)), true);
  runAlone(engine, 5_120);
  assert.equal(engine.position, 5_292 + 7_680, 'the place in the song is kept');
  assert.equal(engine.playing, true);
});
