// A song with later tempos or meters in the browser (T-26, T-27): what plays live and what plays its built sound, the loop range on its bar lines, and the cut of a range.
import assert from 'node:assert/strict';
import { test } from 'node:test';
import { planChain, windowGate } from '../live-chain-model.mjs';
import { positionIn, regionOnMap } from '../loop-region.mjs';
import { cutTakeToRange } from '../range-take.mjs';
import { SongPlaces } from '../song-places.mjs';
import { readSongTimeline } from '../song-timeline.mjs';
import { playsOnTempoMap } from '../tempo-map-play.mjs';

const read = readSongTimeline('composition "x" { ample 4  tempo 120  tempo 60 at 3  meter 3/4 at 5  master-seed 1 }');
const places = new SongPlaces({ ...read.project, timeline: read.entries });   // bars start at 0, 2, 4, 8, 12, 15, 18 s
const secondsAt = (bar) => places.secondsAt(bar), barAt = (seconds) => Math.floor(places.barsAt(seconds) + 1e-6);

const effects = [
  ['volume', { gain: '-3 dB' }, true], ['volume', { gain: 'auto(1:0, 5:-12)' }, false], ['eq', { low: '3' }, true], ['delay', { time: '250 ms' }, true],
  ['delay', { sync: '1/8' }, false], ['compressor', { threshold: '-18' }, true], ['reverb', { size: '40' }, true], ['filter', { cutoff: '900' }, true],
  ['filter', { cutoff: '900', lfo_rate: '1/4' }, false], ['chorus', { rate: '0.8' }, true], ['distortion', { drive: '40' }, true], ['limiter', {}, true], ['pan', { pan: '20' }, true],
  ['tremolo', { rate: '4' }, false], ['chop', {}, false], ['autotune', {}, false],
];

test('T-27 an effect plays live when nothing of it is counted in bars, beats or a curve', () => {
  for (const [tpl, params, live] of effects) assert.equal(playsOnTempoMap({ tpl, params }), live, `${tpl} ${JSON.stringify(params)}`);
  assert.equal(playsOnTempoMap({ tpl: 'reverb', params: {}, hasSections: true }), false);
});

// the synth, the bass and the plain sampler are made on the clock: tempo-map-clock.test.mjs
test('T-26 the chain of such a song loops the built sound of eight instruments and runs its effects live', () => {
  for (const tpl of ['piano', 'guitar', 'drums', 'gm', 'sequencer', 'midi', 'physical', 'opl']) {
    const nodes = [{ id: 'clip', tpl: 'midi-clip', params: {} }, { id: 'one', tpl, params: { file: 'a.wav' } }, { id: 'fx', tpl: 'eq', params: {} }];
    const links = [{ from: 'clip', to: 'one', type: 'midi', inName: 'notes' }, { from: 'one', to: 'fx', type: 'audio', inName: 'in' }];
    const plan = planChain({ nodes, links, target: 'fx', takeOf: () => 't', mapped: true });
    assert.equal(plan.ok, true, `${tpl}: ${plan.reason}`);
    assert.deepEqual(plan.items.map((i) => i.kind), ['source', 'effect'], tpl);
    assert.match(plan.notes.join(' '), /changes its tempo/);
  }
});

test('T-26 a tracker follows the tempos itself, with the notes of a clip as they are; behind a block that changes them it plays its built sound', () => {
  const nodes = [{ id: 'clip', tpl: 'midi-clip', params: {} }, { id: 'up', tpl: 'transpose', params: {} }, { id: 'one', tpl: 'tracker', params: { file: 'a.it' } },
    { id: 'steer', tpl: 'curve', params: {} }, { id: 'fx', tpl: 'eq', params: {} }];
  const sound = { from: 'one', to: 'fx', type: 'audio', inName: 'in' }, notes = (from, to) => ({ from, to, type: 'midi', inName: 'notes' });
  const kinds = (links, mapped = true) => planChain({ nodes, links: [...links, sound], target: 'fx', takeOf: () => 't', mapped }).items.map((i) => i.kind);
  assert.deepEqual(kinds([]), ['local', 'effect']);
  assert.deepEqual(kinds([notes('clip', 'one')]), ['local', 'effect']);
  assert.deepEqual(kinds([notes('clip', 'up'), notes('up', 'one')]), ['source', 'effect']);
  assert.deepEqual(kinds([notes('clip', 'up'), notes('up', 'one')], false), ['local', 'effect'], 'in a song of one tempo it is as it was');
  assert.deepEqual(kinds([{ from: 'steer', to: 'one', type: 'control', inName: 'gain' }]), ['source', 'effect']);
});

test('T-27 a synced delay is made on the clock from the built sound that comes in, and a sound that is not built is asked for', () => {
  const nodes = [{ id: 'one', tpl: 'synth', params: {} }, { id: 'echo', tpl: 'delay', params: { sync: '1/8' } }], links = [{ from: 'one', to: 'echo', type: 'audio', inName: 'in' }];
  // the synth has no clip here: its take comes in
  assert.deepEqual(planChain({ nodes, links, target: 'echo', takeOf: () => 't', mapped: true }).items.map((i) => [i.id, i.kind]), [['one', 'source'], ['echo', 'local']]);
  const plan = planChain({ nodes, links, target: 'echo', takeOf: () => undefined, mapped: true });
  assert.deepEqual([plan.ok, plan.reason], [false, 'Build one first.']);
});

test('T-27 the loop range goes from a bar line to a bar line over a change', () => {
  const region = regionOnMap(5, 3, 18, 100, { barAt, secondsAt });   // from bar 3: two bars of 4 s and one of 3 s
  assert.deepEqual(region, { start: 4, length: 11, anchor: 5, at: 100 });
  assert.equal(positionIn(region, 110.5, 0, 18), 4.5);   // 10.5 s later: past the end at 15 s, and half a second on from bar 3
  assert.deepEqual(regionOnMap(17, 2, 18, 0, { barAt, secondsAt }), { start: 12, length: 6, anchor: 17, at: 0 });   // the last two bars
});

test('T-26 the window of an effect and the range of a take lie on the bars of the song', () => {
  const gate = windowGate({ first: 3, end: 5 }, { firstBar: 1, barSeconds: 2, loopSeconds: 18, sampleRate: 100, secondsAt });
  assert.deepEqual([gate[399], gate[400], gate[1199], gate[1200]], [0, 1, 1, 0]);
  const take = { sampleRate: 10, channels: [Float32Array.from({ length: 180 }, (_, i) => i)] };
  const cut = cutTakeToRange(take, { firstBar: 4, bars: 2, origin: 3, barSeconds: 2, secondsAt }).channels[0];   // the take starts at bar 3 (4 s): bars 4 and 5 are 4 to 11 s of it
  assert.equal(cut.length, 70);
  assert.deepEqual([cut[0], cut[69]], [40, 109]);
});
