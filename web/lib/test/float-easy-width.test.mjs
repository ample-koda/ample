import test from 'node:test';
import assert from 'node:assert/strict';
import { widthAudio } from '../clientside-width.mjs';

const RATE = 8000, FRAMES = 800;
const left = Float32Array.from({ length: FRAMES }, (_, i) => (i === 5 ? 4 : 3.162e-5 * Math.sin(i * 0.37)));
const right = Float32Array.from({ length: FRAMES }, (_, i) => (i === 5 ? -4 : 1.7e-5 * Math.cos(i * 0.21)));

test('at 100 percent the -90 dBFS sine and the +12 dB peak come through unrounded and unclipped', async () => {
  const out = await widthAudio({ sampleRate: RATE, channels: [left, right] }, { width: '100' }, undefined, 120, 1);
  for (let i = 0; i < FRAMES; i++) {
    assert.ok(Math.abs(out.channels[0][i] - left[i]) <= 1e-12, `left ${i}`);
    assert.ok(Math.abs(out.channels[1][i] - right[i]) <= 1e-12, `right ${i}`);
  }
  assert.equal(out.channels[0][5], 4);
  assert.ok(out.channels[0].some((v) => v !== 0 && Math.abs(v) < 1 / 32768));
});

test('at 0 percent both sides are the mono sum, exact for this input', async () => {
  const a = Float32Array.from([0, 4, 2]), b = Float32Array.from([0, 2, 6]);
  const out = await widthAudio({ sampleRate: RATE, channels: [a, b] }, { width: '0' }, undefined, 120, 1);
  assert.deepEqual([...out.channels[0]], [0, 3, 4]);
  assert.deepEqual([...out.channels[1]], [0, 3, 4]);
});

test('a mono take passes as it is', async () => {
  const mono = { sampleRate: RATE, channels: [left] };
  assert.equal(await widthAudio(mono, { width: '200' }, undefined, 120, 1), mono);
});

test('a 16-bit song keeps the old operation order bit for bit (side times percent over 200)', async () => {
  const a = Float32Array.from([0.3, -0.2, 0.11]), b = Float32Array.from([0.1, 0.25, -0.4]);
  const out = await widthAudio({ sampleRate: RATE, channels: [a, b] }, { width: '37.5' }, undefined, 120, 1);
  for (let i = 0; i < 3; i++) {
    const mid = (a[i] + b[i]) / 2, side = (a[i] - b[i]) * 37.5 / 200;
    assert.equal(out.channels[0][i], Math.fround(mid + side));
    assert.equal(out.channels[1][i], Math.fround(mid - side));
  }
});
