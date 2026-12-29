// The live filter with a model (filter 2.0) in the browser: the worklet plays the samples of the offline render, for every model and type, with the wobble too.
import test from 'node:test';
import assert from 'node:assert/strict';
import { FilterModelCore, GLIDE, filterModelSpec } from '../filter-model-core.mjs';
import { filterAudio } from '../clientside-filter.mjs';
import { filterWave } from '../live-lfo.mjs';
import { MODELS, TYPES, takes } from '../voice-filters.mjs';
import { sameSamples } from './sample-compare.mjs';

const RATE = 44100, FRAMES = 12800;
const noise = (seed) => { let s = seed; return Float32Array.from({ length: FRAMES }, () => { s = (Math.imul(s, 1664525) + 1013904223) >>> 0; return (s / 4294967296 - 0.5) * 0.8; }); };
const input = [noise(1), noise(7)];

let Processor;
globalThis.AudioWorkletProcessor = class { constructor() { this.port = {}; } };
globalThis.registerProcessor = (name, cls) => { if (name === 'ample-filter-model') Processor = cls; };
globalThis.sampleRate = RATE;
await import('../filter-model-worklet.mjs');

// the worklet in blocks of 128, with a message before block `at`
function played(spec, lfo = null, at = -1, message = null) {
  const node = new Processor({ processorOptions: { spec } }), out = input.map(() => new Float32Array(FRAMES));
  for (let from = 0, block = 0; from < FRAMES; from += 128, block++) {
    if (block === at) node.port.onmessage({ data: { spec: message } });
    node.process([input.map((c) => c.subarray(from, from + 128)), lfo ? [lfo.subarray(from, from + 128)] : []], [out.map((c) => c.subarray(from, from + 128))]);
  }
  return out;
}
const rendered = async (params) => (await filterAudio({ sampleRate: RATE, channels: input }, params, 120, 1)).channels;
const furthest = (a, b, from = 0) => { let most = 0; for (let c = 0; c < a.length; c++) for (let i = from; i < a[c].length; i++) most = Math.max(most, Math.abs(a[c][i] - b[c][i])); return most; };

test('the worklet plays the samples of the render, for every model and every type it has', async () => {
  let count = 0;
  for (const model of MODELS) {
    for (const type of TYPES.filter((t) => takes(model, t))) {
      for (const slope of ['12', '24']) {
        const params = { model, type, slope, cutoff: '900 Hz', resonance: '45 %', drive: '30 %', gain: '6 dB', vowel: '1.5' };
        const live = played({ ...filterModelSpec(params), depth: 0 }), reference = await rendered(params);
        for (let c = 0; c < 2; c++) sameSamples(live[c], reference[c], `${model} ${type} ${slope}`);
        count++;
      }
    }
  }
  assert.equal(count, 36);   // 11 types of clean, 3 of ladder, 2 of diode and the two of nectar, at two slopes
});

test('every knob is heard', () => {
  const base = { model: 'clean', type: 'peak', cutoff: '900 Hz', resonance: '45 %', gain: '6 dB' }, plain = played({ ...filterModelSpec(base), depth: 0 });
  for (const change of [{ cutoff: '1.8 kHz' }, { resonance: '10 %' }, { drive: '50 %' }, { gain: '-6 dB' }, { type: 'lowpass' }, { model: 'ladder', type: 'lowpass' }]) {
    assert.ok(furthest(played({ ...filterModelSpec({ ...base, ...change }), depth: 0 }), plain) > 0.01, JSON.stringify(change));
  }
  const spoken = { model: 'clean', type: 'formant' };
  assert.ok(furthest(played(filterModelSpec({ ...spoken, vowel: '0' })), played(filterModelSpec({ ...spoken, vowel: '3' }))) > 0.01);
});

test('the wobble of the cutoff is that of the render', async () => {
  const params = { model: 'ladder', cutoff: '400 Hz', resonance: '60 %', lfo_rate: '1/8', lfo_depth: '3', lfo_shape: 'triangle' }, bar = Math.floor(240 * RATE / 120);
  const wave = filterWave('triangle', 8, bar), lfo = Float32Array.from({ length: FRAMES }, (_, i) => wave(i)), reference = await rendered(params);
  // the wave comes in as 32-bit floats
  assert.ok(furthest(played({ ...filterModelSpec(params), depth: 3 }, lfo), reference) < 1e-5);
  assert.ok(furthest(played({ ...filterModelSpec(params), depth: 0 }, lfo), reference) > 0.01);
});

test('a turned knob glides to its value on the same memories, and another model is another filter', () => {
  const at = 40, cut = at * 128, spec = (cutoff, model = 'ladder') => ({ ...filterModelSpec({ model, cutoff, resonance: '50 %' }), depth: 0 });
  const before = played(spec('300 Hz')), after = played(spec('3 kHz')), turned = played(spec('300 Hz'), null, at, spec('3 kHz'));
  for (let c = 0; c < 2; c++) sameSamples(turned[c].subarray(0, cut), before[c].subarray(0, cut));
  assert.ok(Math.abs(turned[0][cut] - before[0][cut]) < 1e-3, 'the first sample jumps');
  assert.ok(furthest(turned, after, cut + GLIDE + 4000) < 1e-6, 'it does not arrive');
  assert.ok(furthest(played(spec('300 Hz'), null, at, spec('300 Hz', 'diode')), before, cut) > 0.01);
});

test('a type the model does not have leaves the filter that plays', () => {
  const core = new FilterModelCore(RATE, 1), out = [new Float32Array(128)];
  core.configure(filterModelSpec({ model: 'diode', type: 'highpass' }));
  core.process([input[0].subarray(0, 128)], out, null, 0, 128);
  sameSamples(out[0], input[0].slice(0, 128));   // nothing yet: the sound goes through
  core.configure(filterModelSpec({ model: 'diode' }));
  const shape = core.shape;
  core.configure(filterModelSpec({ model: 'diode', type: 'notch' }));
  assert.equal(core.shape, shape);
});
