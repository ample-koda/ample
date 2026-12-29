// Pulse live P1 (#2299) and the master tail (#2285, #2293) read on the browser side. The browser plays an effect live on persistent Web Audio nodes and
// worklets that take their knobs in place, so what rang keeps ringing and a turned knob glides; an effect 2.0 plays its built take (live-chain-model.test.mjs).
// These tests pin those rules and the same reading of the values as the C# twins.
import test from 'node:test';
import assert from 'node:assert/strict';
import { liveEffectGraph, prepareWorklets } from '../../app/studio/preview/audio.js';
import { ReverbStream } from '../reverb-stream.mjs';
import { tailBars, tailOn, tailPlays } from '../master-tail.mjs';
import { playedParams } from '../ample-steps.mjs';

// a Web Audio stand-in: every parameter records how it was set (at once, or gliding)
function context() {
  const nodes = [];
  const param = () => ({ value: 0, sets: [], cancelScheduledValues() {}, setTargetAtTime(value) { this.value = value; this.sets.push('glide'); }, setValueAtTime(value) { this.value = value; this.sets.push('step'); }, linearRampToValueAtTime(value) { this.value = value; this.sets.push('ramp'); } });
  const make = (kind) => {
    const node = { kind, type: '', connect(target) { return target; }, disconnect() {}, gain: param(), frequency: param(), Q: param(), detune: param(), delayTime: param() };
    nodes.push(node);
    return node;
  };
  return { nodes, sampleRate: 48000, currentTime: 0, createGain: () => make('gain'), createBiquadFilter: () => make('biquad'), createDelay: () => make('delay'),
    createChannelSplitter: () => make('splitter'), createChannelMerger: () => make('merger'), createOscillator: () => ({ ...make('osc'), start() {}, stop() {} }) };
}
const eq = (initial) => { const c = context(); const g = liveEffectGraph(c, c.createGain(), c.createGain(), 'eq', initial, 120); return { c, g, bands: c.nodes.filter((n) => n.kind === 'biquad') }; };

test('a knob turned on a live eq moves the same nodes: the first value at once, later ones glide', () => {
  const { c, g, bands } = eq({ enabled: 'on' });
  const before = c.nodes.length;
  g.update({ enabled: 'on', low: '6 dB' });
  g.update({ enabled: 'on', low: '3 dB' });
  assert.equal(c.nodes.length, before, 'no node is made again');
  const low = bands.find((n) => n.type === 'lowshelf');
  assert.equal(low.gain.sets.at(-1), 'glide');
  assert.equal(low.gain.value, 3);
});

test('eq: writing the defaults equals leaving them out, and a non-default value is the one worked out by hand', () => {
  const left = eq({ enabled: 'on' }), written = eq({ enabled: 'on', low_hz: 250, high_hz: 3000, low: '0 dB', mid: '0 dB', high: '0 dB' });
  const read = (r, type, name) => r.bands.find((n) => n.type === type)[name].value;
  for (const [type, name] of [['lowshelf', 'frequency'], ['peaking', 'frequency'], ['highshelf', 'frequency'], ['lowshelf', 'gain']]) assert.equal(read(left, type, name), read(written, type, name), `${type} ${name}`);
  const own = eq({ enabled: 'on', low_hz: 400, high_hz: 100 });   // out of order: sorted, the middle is the geometric mean sqrt(100 * 400) = 200
  assert.equal(read(own, 'lowshelf', 'frequency'), 100);
  assert.equal(read(own, 'highshelf', 'frequency'), 400);
  assert.equal(read(own, 'peaking', 'frequency'), 200);
});

test('a live filter turned to another cutoff keeps its nodes and glides', () => {
  const c = context(), g = liveEffectGraph(c, c.createGain(), c.createGain(), 'filter', { enabled: 'on', cutoff: '1000' }, 120);
  const nodes = c.nodes.length, stage = c.nodes.find((n) => n.kind === 'biquad'), first = stage.frequency.value;
  g.update({ enabled: 'on', cutoff: '4000' });
  assert.equal(c.nodes.length, nodes);
  assert.equal(stage.frequency.sets.at(-1), 'glide');
  assert.equal(stage.frequency.value, first * 4, 'the cutoff is read in the same unit: four times the cutoff is four times the frequency');
});

test('the worklet of a live filter starts with the values of its block, not with a message that can come after the first buffers', async (t) => {
  const made = [];
  t.after(() => { delete globalThis.AudioWorkletNode; });
  globalThis.AudioWorkletNode = class {
    constructor(owner, name, options) { made.push({ name, options, posted: [] }); this.port = { postMessage: (data) => made[0].posted.push(data) }; }
    connect(target) { return target; }
    disconnect() {}
  };
  const c = { ...context(), audioWorklet: { addModule: async () => {} } };
  assert.equal(await prepareWorklets(c), true);
  const values = { enabled: 'on', type: 'highpass', cutoff: '4000', lfo_rate: '1/4', lfo_depth: '2' };
  liveEffectGraph(c, c.createGain(), c.createGain(), 'filter', values, 120);
  const [{ name, options, posted }] = made;
  assert.equal(name, 'ample-filter-pair');
  assert.equal(options.processorOptions.params.highpass, true);
  assert.equal(options.processorOptions.params.depth, 2);
  assert.ok(options.processorOptions.params.cutoff > 1000);
  assert.deepEqual(options.processorOptions.params, posted[0].params, 'the start values are what the first message says');
});

test('a live filter with a model runs the filters of the build in its own worklet, and another filter does not', async (t) => {
  const made = [];
  t.after(() => { delete globalThis.AudioWorkletNode; });
  globalThis.AudioWorkletNode = class {
    constructor(owner, name, options) { this.name = name; this.options = options; this.posted = []; made.push(this); this.port = { postMessage: (data) => this.posted.push(data) }; }
    connect(target) { this.to = target; return target; }
    disconnect() {}
  };
  const c = { ...context(), audioWorklet: { addModule: async () => {} } };
  assert.equal(await prepareWorklets(c), true);
  const of = (name) => made.filter((n) => n.name === name), gainOf = (name) => of(name)[0].to.gain.value;
  const values = { enabled: 'on', model: 'ladder', type: 'lowpass', slope: '24', cutoff: '700 Hz', resonance: '60 %', drive: '20 %', lfo_rate: '1/4', lfo_depth: '2' };
  const graph = liveEffectGraph(c, c.createGain(), c.createGain(), 'filter', values, 120);
  const want = { type: 'lowpass', model: 'ladder', slope: 24, cutoff: 700, resonance: 60, drive: 20, gainDb: 0, vowel: 0, depth: 2 };
  assert.deepEqual(of('ample-filter-model').map((n) => n.options.processorOptions.spec), [want]);
  assert.deepEqual([gainOf('ample-filter-model'), gainOf('ample-filter-pair')], [1, 0]);
  graph.update({ ...values, cutoff: '1.4 kHz' });
  assert.deepEqual(of('ample-filter-model').map((n) => n.posted.at(-1)), [{ spec: { ...want, cutoff: 1400 } }], 'the same node gets the new value');
  graph.update({ enabled: 'on', cutoff: '1.4 kHz' });
  assert.deepEqual([gainOf('ample-filter-model'), gainOf('ample-filter-pair')], [0, 1]);
  made.length = 0;
  liveEffectGraph(c, c.createGain(), c.createGain(), 'filter', { enabled: 'on', cutoff: '700 Hz' }, 120);
  assert.equal(of('ample-filter-model').length, 0, 'a filter without a model makes no node for one');
});

// the reverb: a knob message keeps the rings (what rang keeps ringing); only the rounding unit makes an empty room
const fill = (stream) => { for (let i = 0; i < 20000; i++) stream.process(i % 50 < 25 ? 20000 : -20000); };
const tailLevel = (stream) => { let sum = 0; for (let i = 0; i < 4000; i++) sum += Math.abs(stream.process(0)); return sum; };

test('a reverb knob turned while it rings keeps ringing; a room made again is empty', () => {
  const room = new ReverbStream(44100, 0);
  room.configure({ size: 80, decay: 90, mix: 100 });
  fill(room);
  room.configure({ size: 70, decay: 85, mix: 100 });
  assert.ok(tailLevel(room) > 1000, 'the old sound rings on');
  const fresh = new ReverbStream(44100, 0);
  fresh.configure({ size: 70, decay: 85, mix: 100 });
  assert.equal(tailLevel(fresh), 0);
});

test('reverb: writing the defaults equals leaving them out', () => {
  const a = new ReverbStream(44100, 0), b = new ReverbStream(44100, 0);
  a.configure({}); b.configure({ size: 50, decay: 60, mix: 25 });
  for (let i = 0; i < 3000; i++) { const x = i % 40 < 20 ? 9000 : -9000; assert.equal(a.process(x), b.process(x), `sample ${i}`); }
});

// the master tail: the same defaults as MasterTail.IsOn, read through the version steps
test('master tail: ample 2 has it without a tail line, ample 1 only when tail on is written; writing the default equals leaving it out', () => {
  const plays = (params, version) => tailPlays({ tpl: 'master', params, hasSections: false }, version);
  assert.equal(plays({}, 2), plays({ tail: 'on' }, 2));
  assert.equal(plays({}, 2), true);
  assert.equal(plays({}, 1), false);
  assert.equal(plays({ tail: 'on' }, 1), true);
  assert.equal(plays({ tail: 'off' }, 2), false);
  assert.equal(tailOn({ tail: 'on', slice_to: '4' }), false);
  assert.equal(playedParams({ tpl: 'master', params: {} }, {}, 1).tail, 'off');
  assert.equal(tailBars(44100, 88200), 15, '30 s over a bar of 2 s');
  assert.equal(tailBars(44100, 88201), 15);
  assert.equal(tailBars(44100, 82000), 17, 'ceil(30 * 44100 / 82000) = ceil(16.13)');
});
