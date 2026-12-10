import test from 'node:test';
import assert from 'node:assert/strict';
import { processReverbBuffer } from '../clientside-reverb.mjs';
import { delayAudio } from '../clientside-delay.mjs';
import { sameSamples } from './sample-compare.mjs';

// Curves step 9 in the browser: a curve that holds one value is the fixed sound, a moving one changes it without a click (the parity with the engine is the
// conformance case reverb~curves / delay~curves of dsp-references.mjs)
const rate = 16000, timing = { tempo: 240, beatsPerBar: 4, firstBar: 1 };
const burst = Float32Array.from({ length: 2 * rate }, (_, i) => (i < rate / 2 ? Math.round(8000 * Math.sin(2 * Math.PI * 440 * i / rate)) / 32768 : 0));
const step = (y) => y.reduce((most, v, i) => (i ? Math.max(most, Math.abs(v - y[i - 1])) : 0), 0);

test('a reverb size or decay curve that holds one value is the fixed room', () => {
  const fixed = processReverbBuffer([burst], { size: '70', decay: '80', mix: '50' }, rate, undefined, timing);
  const curved = processReverbBuffer([burst], { size: 'auto(1:70, 3:70)', decay: 'auto(1:80, 3:80)', mix: '50' }, rate, undefined, timing);
  sameSamples(Array.from(curved[0]), Array.from(fixed[0]));
  sameSamples(Array.from(curved[1]), Array.from(fixed[1]));
});

test('a moving reverb size changes the room without a click', () => {
  const still = processReverbBuffer([burst], { size: '10', decay: '80', mix: '60' }, rate, undefined, timing)[0];
  const moving = processReverbBuffer([burst], { size: 'auto(1:10, 3:100)', decay: '80', mix: '60' }, rate, undefined, timing)[0];
  assert.notDeepEqual(Array.from(moving.subarray(rate)), Array.from(still.subarray(rate)));
  assert.ok(step(moving) < Math.max(step(still), 2000 / 32768) * 1.5, `${step(moving)} against ${step(still)}`);
});

test('a delay time curve that holds one value is the fixed delay, and a moving one has no click', async () => {
  const run = (params) => delayAudio({ sampleRate: rate, channels: [burst] }, { mix: '50', ...params }, undefined, 240, 1);
  const fixed = await run({ time: '250 ms', feedback: '50' }), curved = await run({ time: 'auto(1:250, 3:250)', feedback: 'auto(1:50, 3:50)' });
  sameSamples(Array.from(curved.channels[0]), Array.from(fixed.channels[0]));
  const still = (await run({ time: '150 ms', feedback: '50' })).channels[0], moving = (await run({ time: 'auto(1:150, 3:450)', feedback: '50' })).channels[0];
  assert.ok(step(moving) < Math.max(step(still), 2000 / 32768) * 1.5, `${step(moving)} against ${step(still)}`);
});
