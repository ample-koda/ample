import test from 'node:test';
import assert from 'node:assert/strict';
import { tremoloAudio } from '../clientside-tremolo.mjs';
import { sameSamples } from './sample-compare.mjs';

const RATE = 8000, FRAMES = 800;
const quiet = Float32Array.from({ length: FRAMES }, (_, i) => (i === 5 ? 4 : 3.162e-5 * Math.sin(i * 0.37)));

test('at depth 0 the -90 dBFS sine and the +12 dB peak come through unchanged', async () => {
  const out = await tremoloAudio({ sampleRate: RATE, channels: [quiet] }, { depth: '0', rate: '4 Hz' }, 120, 1);
  sameSamples([...out.channels[0]], [...quiet]);
});

test('at depth 50 the quiet part is unrounded and the peak above full scale is kept', async () => {
  const out = await tremoloAudio({ sampleRate: RATE, channels: [quiet] }, { depth: '50', rate: '4 Hz' }, 120, 1);
  const y = out.channels[0];
  assert.ok(y.some((v) => v !== 0 && Math.abs(v) < 1 / 32768));
  assert.ok(Math.abs(y[5]) > 1);
});
