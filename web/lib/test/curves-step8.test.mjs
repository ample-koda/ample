// Curves step 8 (part 3) in the browser twins: the same cases as tests/Ample.Engine.Tests/CurvesStep8Tests.cs (16 kHz, tempo 120: a bar is 2 s).
import test from 'node:test';
import assert from 'node:assert/strict';
import { duckAudio } from '../clientside-duck.mjs';
import { trimAudio } from '../clientside-trim.mjs';
import { processGranularBuffer } from '../clientside-granular.mjs';
import { followSeries } from '../control-follow.mjs';
import { followControl } from '../clientside-control-curves.mjs';
import { distortionAudio } from '../clientside-distortion.mjs';

const rate = 16000, bar = 2 * rate;
const mono = (sample, seconds = 4) => ({ sampleRate: rate, channels: [Float32Array.from({ length: seconds * rate }, (_, i) => Math.round(sample(i)) / 32768)] });
const sine = (i, hz) => Math.sin(2 * Math.PI * hz * i / rate);
const energy = (x, from, count) => { let e = 0; for (let i = from; i < from + count; i++) e += x[i] * x[i]; return e; };

test('a duck depth curve dips deeper along the curve, a flat curve is the fixed depth', async () => {
  const tone = mono((i) => 8000 * sine(i, 440)), others = { pattern: 'x...............', release: '500 ms' };
  const none = (await duckAudio(tone, { ...others, depth: '0 dB' }, 120)).channels[0];
  const curved = (await duckAudio(tone, { ...others, depth: 'auto(1:0, 3:40)' }, 120)).channels[0];
  const w = rate / 20;
  assert.ok(energy(curved, 200, w) > 0.9 * energy(none, 200, w));
  assert.ok(energy(curved, bar + 200, w) < 0.05 * energy(none, bar + 200, w));
  const fixed = (await duckAudio(tone, { depth: '12 dB' }, 120)).channels[0], flat = (await duckAudio(tone, { depth: 'auto(1:12, 3:12)' }, 120)).channels[0];
  assert.deepEqual(flat, fixed);
});

test('a trim threshold curve ignores the sound while the threshold is above it', () => {
  const input = mono((i) => (i < rate || (i >= bar && i < bar + rate) ? 3300 * sine(i, 300) : 0));
  const plain = trimAudio(input, { threshold: '-45 dB', sections: 'all', padding: '0 ms' }, 120, 1).audio.channels[0].length;
  const curved = trimAudio(input, { threshold: 'auto(1:-10, 1.9:-10, 2:-45)', sections: 'all', padding: '0 ms' }, 120, 1).audio.channels[0].length;
  assert.ok(Math.abs(plain - 3 * rate) <= 100, `plain ${plain}`);
  assert.ok(Math.abs(curved - rate) <= 100, `curved ${curved}`);
});

test('granular: a density curve fills the sound along the curve, flat curves are the fixed values', () => {
  const tone = mono((i) => 8000 * sine(i, 330)).channels, timing = { tempo: 120, firstBar: 1 };
  const dense = processGranularBuffer(tone, rate, { grain: '10 ms', scatter: '0', density: '400' }, 7n, undefined, timing)[0];
  const curved = processGranularBuffer(tone, rate, { grain: '10 ms', scatter: '0', density: 'auto(1:1, 3:400)' }, 7n, undefined, timing)[0];
  const w = rate / 2, late = 4 * rate - w - 100;
  assert.ok(energy(curved, 0, w) < 0.1 * energy(dense, 0, w));
  assert.ok(energy(curved, late, w) > 0.5 * energy(dense, late, w));
  const fixed = processGranularBuffer(tone, rate, { grain: '80 ms', density: '30', scatter: '40' }, 7n, undefined, timing)[0];
  const flat = processGranularBuffer(tone, rate, { grain: 'auto(1:80, 3:80)', density: 'auto(1:30, 3:30)', scatter: 'auto(1:40, 3:40)' }, 7n, undefined, timing)[0];
  assert.deepEqual(flat, fixed);
});

test('follow: a threshold curve closes the gate along the curve, in both twins', () => {
  const input = mono((i) => (i < bar ? 9000 : 3600) * sine(i, 200)), others = { baseline: 'off', attack: '5 ms', release: '50 ms', hold: '100 ms' };
  const open = followSeries(input, { ...others, threshold: '0.2' }, { tempo: 120, firstBar: 1 }).gate;
  const curved = followSeries(input, { ...others, threshold: 'auto(1:20, 1.9:20, 2:50)' }, { tempo: 120, firstBar: 1 }).gate;
  assert.equal(open[3500], 1000); assert.equal(curved[1000], 1000); assert.equal(curved[3500], 0);
  const ints = Int32Array.from(input.channels[0], (v) => Math.round(v * 32768));
  const exact = followControl({ ...others, threshold: 'auto(1:20, 1.9:20, 2:50)' }, ints, rate, 1, bar).gate.values;
  assert.equal(exact[1000], 1000); assert.equal(exact[3500], 0);
});

test('a distortion tone curve that holds 500 Hz gives the fixed tone, then opens', async () => {
  const saw = mono((i) => 6000 * (((i * 220 / rate) % 1) * 2 - 1)), others = { drive: '6', mix: '100' };
  const dark = (await distortionAudio(saw, { ...others, tone: '500' }, undefined, 120, 1, 3)).channels[0];
  const bright = (await distortionAudio(saw, { ...others, tone: '16000' }, undefined, 120, 1, 3)).channels[0];
  const curved = (await distortionAudio(saw, { ...others, tone: 'auto(1:500, 1.5:500, 3:16000)' }, undefined, 120, 1, 3)).channels[0];
  const distance = (x, y, from) => { let d = 0; for (let i = from; i < from + 2000; i++) d += Math.abs(x[i] - y[i]); return d; };
  assert.ok(distance(curved, dark, 500) < 1e-6);
  const late = 4 * rate - 2500;
  assert.ok(distance(curved, bright, late) < 0.2 * distance(curved, dark, late));
});
