import test from 'node:test';
import assert from 'node:assert/strict';
import { floatExport, sample24 } from '../float-export.mjs';
import { decodeFloatTake, encodeFloatTake, hash32 } from '../float-take.mjs';
import { sameSamples } from './sample-compare.mjs';

const RATE = 8000, FRAMES = 6000;
const wave = (level) => Float32Array.from({ length: FRAMES }, (_, i) => Math.fround(level * Math.sin(2 * Math.PI * 313.7 * i / RATE)));

test('a 24-bit export of a float mix has real values in the low byte', () => {
  const out = floatExport([wave(0.3), wave(0.24)], RATE, { depth: 24, dither: true });
  let real = 0;
  for (let i = 0; i < FRAMES * 2; i++) if (out[44 + i * 3] !== 0) real++;
  assert.ok(real > FRAMES, `${real} real low bytes`);
});

test('a 32-bit float export without limiter and dither is the mix itself and keeps values above full scale', () => {
  const left = wave(1.7), right = wave(0.4);
  const out = floatExport([left, right], RATE, { depth: 32, limiter: false, dither: false });
  assert.deepEqual(out, encodeFloatTake(left, right, RATE));
  assert.ok(decodeFloatTake(out).left.reduce((m, v) => Math.max(m, Math.abs(v)), 0) > 1.5);
});

test('the limiter brings a 32-bit float export down to full scale', () => {
  const out = floatExport([wave(1.7)], RATE, { depth: 32, limiter: true });
  assert.ok(decodeFloatTake(out).left.reduce((m, v) => Math.max(m, Math.abs(v)), 0) <= 1);
});

test('the dither of a frame does not depend on where a segment starts', () => {
  const key = hash32(Number((99n ^ (99n >> 32n)) & 0xffffffffn)), w = wave(0.2);
  const whole = Array.from(w, (x, i) => sample24(x, key, 0, i, true));
  const parts = [...Array.from(w.subarray(0, 2500), (x, i) => sample24(x, key, 0, i, true)), ...Array.from(w.subarray(2500), (x, i) => sample24(x, key, 0, 2500 + i, true))];
  sameSamples(parts, whole);
});

test('digital silence stays silent', () => {
  const out = floatExport([new Float32Array(FRAMES)], RATE, { depth: 24, dither: true });
  assert.ok(out.subarray(44).every((b) => b === 0));
});
