import test from 'node:test';
import assert from 'node:assert/strict';
import { ringmodAudio } from '../clientside-ringmod.mjs';
import { sameSamples } from './sample-compare.mjs';

const RATE = 8000, FRAMES = 800;
const quiet = Float32Array.from({ length: FRAMES }, (_, i) => (i === 5 ? 4 : 3.162e-5 * Math.sin(i * 0.37)));

test('at mix 0 the -90 dBFS sine and the +12 dB peak come through unchanged', async () => {
  const out = await ringmodAudio({ sampleRate: RATE, channels: [quiet] }, { frequency: '440 Hz', mix: '0' }, 120, 1);
  sameSamples([...out.channels[0]], [...quiet]);
});

test('at mix 100 the quiet part is unrounded and the peak is never above the input', async () => {
  const out = await ringmodAudio({ sampleRate: RATE, channels: [quiet] }, { frequency: '440 Hz', mix: '100' }, 120, 1);
  const y = out.channels[0];
  assert.ok(y.some((v) => v !== 0 && Math.abs(v) < 1 / 32768));
  assert.ok(y.every((v) => Math.abs(v) <= 4));
});
