// envelope legacy in the browser: the gate and the de-esser keep what version 1.0 of the server did (whole numbers), and precise (the default) does not.
import test from 'node:test';
import assert from 'node:assert/strict';
import { GateCore, DeesserCore, pinnedAtOne } from '../dynamics-core.mjs';

const rate = 44100, n = rate * 3;
// half a second loud, then a very quiet tone (about -60 dBFS)
const burst = (hz) => Float32Array.from({ length: n }, (_, i) => Math.round((i < rate / 2 ? 0.5 : 0.001) * Math.sin(2 * Math.PI * hz * i / rate) * 32768) / 32768);
const run = (core, input, params) => { core.configure(params); const out = new Float32Array(n); core.process([input], [out], 0, n); return out; };
const tail = (out, input) => { let a = 0, b = 0; for (let i = rate * 2; i < n; i++) { a += out[i] ** 2; b += input[i] ** 2; } return a === 0 ? -200 : 10 * Math.log10(a / b); };

test('a legacy gate stays open after a loud sound, as the server of version 1.0; precise closes', () => {
  const input = burst(440);
  assert.ok(Math.abs(tail(run(new GateCore(rate), input, { envelope: 'legacy' }), input)) < 0.1);
  assert.ok(tail(run(new GateCore(rate), input, {}), input) < -40);
});

test('a legacy de-esser keeps reducing after a loud sound when the threshold lies under where the envelope stops; precise lets go', () => {
  const input = burst(9000), params = { threshold: '-50 dB' };
  assert.ok(tail(run(new DeesserCore(rate, 1), input, { ...params, envelope: 'legacy' }), input) < -1);
  assert.ok(Math.abs(tail(run(new DeesserCore(rate, 1), input, params), input)) < 0.1);
});

test('a block pinned at version one is legacy however the version is written, as the server reads it (Envelopes)', () => {
  for (const v of ['1', '1.0', '1.0.0', '1.00']) assert.equal(pinnedAtOne(v), true, v);
  for (const v of ['1.1', '1.10', '10.0', '2.0', '', undefined]) assert.equal(pinnedAtOne(v), false, String(v));
});
