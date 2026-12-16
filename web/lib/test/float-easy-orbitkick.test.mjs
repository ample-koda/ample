import test from 'node:test';
import assert from 'node:assert/strict';
import { orbitkickAudio } from '../clientside-orbitkick.mjs';
import { setFloatAll } from '../float-all.mjs';
import { sameSamples } from './sample-compare.mjs';

const RATE = 8000, FRAMES = 800;
const sound = Float32Array.from({ length: FRAMES }, (_, i) => (i === 5 ? 4 : 3.162e-5 * Math.sin(i * 0.37 + 0.2)));
const off = (x) => Math.abs(x * 32768 - Math.round(x * 32768)) > 1e-3;

test('in float-all mode at mix 0 the sine and the peak come through exactly', async () => {
  setFloatAll(true);
  try {
    const out = await orbitkickAudio({ sampleRate: RATE, channels: [sound] }, { mix: '0' });
    sameSamples([...out.channels[0]], [...sound]);
  } finally {
    setFloatAll(false);
  }
});

test('in float-all mode at mix 50 the output is off the 16-bit grid', async () => {
  setFloatAll(true);
  try {
    const out = await orbitkickAudio({ sampleRate: RATE, channels: [sound] }, { mix: '50' });
    assert.ok(out.channels[0].some((v) => v !== 0 && off(v)));
  } finally {
    setFloatAll(false);
  }
});
