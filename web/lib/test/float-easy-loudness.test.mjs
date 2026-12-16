import test from 'node:test';
import assert from 'node:assert/strict';
import { loudnessAudio } from '../clientside-mda-loudness.mjs';
import { setFloatAll } from '../float-all.mjs';

const RATE = 8000, FRAMES = 800;
const quiet = Float32Array.from({ length: FRAMES }, (_, i) => (i === 5 ? 4 : 3.162e-5 * Math.sin(i * 0.37)));
const off = (x) => Math.abs(x * 32768 - Math.round(x * 32768)) > 1e-3;

test('in float-all mode the quiet sine is kept off the 16-bit grid and the peak is not clipped', async () => {
  setFloatAll(true);
  try {
    const out = await loudnessAudio({ sampleRate: RATE, channels: [quiet, quiet] }, { loudness: '0 dB' }, undefined);
    assert.ok(out.channels[0].some((v) => v !== 0 && off(v)));
    assert.ok(out.channels[0].some((v) => Math.abs(v) > 1));
  } finally {
    setFloatAll(false);
  }
});
