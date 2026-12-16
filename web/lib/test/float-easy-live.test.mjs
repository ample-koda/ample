import test from 'node:test';
import assert from 'node:assert/strict';
import { OrbitKickStage } from '../orbitkick-core.mjs';

// the live orbitkick stage in float mode keeps its output off the 16-bit grid; in a 16-bit song the same input gives whole steps
const offGrid = (x) => Math.abs(x * 32768 - Math.round(x * 32768)) > 1e-3;

test('the live orbitkick stage in float mode gives float samples, not whole 16-bit steps', () => {
  const rate = 8000, n = 128;
  const input = [new Float32Array(n).fill(0.1234567), new Float32Array(n).fill(0.1234567)];
  const outs = [new Float32Array(n), new Float32Array(n)];
  new OrbitKickStage(rate, { mix: '50' }, true).process(input, outs, 0, n);
  assert.ok(outs[0].some((v) => v !== 0 && offGrid(v)));
});

test('the live orbitkick stage in a 16-bit song gives whole steps', () => {
  const rate = 8000, n = 128;
  const input = [new Float32Array(n).fill(0.1234567), new Float32Array(n).fill(0.1234567)];
  const outs = [new Float32Array(n), new Float32Array(n)];
  new OrbitKickStage(rate, { mix: '50' }, false).process(input, outs, 0, n);
  assert.ok(outs[0].every((v) => !offGrid(v)));
});
