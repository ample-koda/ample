// The browser twin of the mda RoundPan (mda-roundpan-core.mjs): the float output of the compiled original (spec-tests/mda/roundpan-reference.json, made by the
// vectors lane from tools/mda-reference/fxref.cpp) by a hash of every float, the knobs from the option text, and a state that does not depend on the buffers.
// @ample:pan
import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync, existsSync } from 'node:fs';
import { createHash } from 'node:crypto';
import { fileURLToPath } from 'node:url';
import { RoundPanEngine, knobsOfText, toSample, DEFAULTS, sinOf, needsExact } from '../mda-roundpan-core.mjs';
import { sin } from '../deterministic-math.mjs';

const root = fileURLToPath(new URL('../../../', import.meta.url));
const file = `${root}spec-tests/mda/roundpan-reference.json`;

/** The test input of fxref.cpp (Input): a saw and a 32-bit LCG noise, silent in every third stretch of gap frames, as floats of 16-bit samples. */
function input(length, saw, noise, gap) {
  const L = new Float32Array(length), R = new Float32Array(length), st = [12345, 67890];
  for (let i = 0; i < length; i++) {
    for (let ch = 0; ch < 2; ch++) {
      st[ch] = (Math.imul(st[ch], 1664525) + 1013904223) >>> 0;
      const s = ((i * (ch + 2)) % 200) * 300 - 30000, n = (st[ch] >>> 16) - 32768;
      let v = Math.trunc((s * saw + n * noise) / 100);
      if (gap > 0 && Math.floor(i / gap) % 3 === 2) v = 0;
      v = Math.max(-32768, Math.min(32767, v));
      (ch ? R : L)[i] = Math.fround(v / 32768);
    }
  }
  return [L, R];
}

/** The sha256 of the float output as the harness writes it: interleaved left and right, little-endian float32. */
function sha256Of(left, right) {
  const bytes = Buffer.alloc(left.length * 8);
  for (let i = 0; i < left.length; i++) {
    bytes.writeFloatLE(left[i], 8 * i);
    bytes.writeFloatLE(right[i], 8 * i + 4);
  }
  return createHash('sha256').update(bytes).digest('hex');
}

test('the defaults are the original defaults: angle 0.5 and turn 0.8', () => {
  assert.deepEqual(DEFAULTS, [Math.fround(0.5), Math.fround(0.8)]);
  assert.deepEqual(knobsOfText({}), DEFAULTS);
  assert.deepEqual(knobsOfText({ angle: '"90 deg"', turn: '50 %' }), [0.75, 0.5]);
  assert.deepEqual(knobsOfText({ angle: '900 deg', turn: '-5 %' }), [1, 0]);
});

test('the float output is the compiled original (roundpan-reference.json): sha256 of every frame and the sampled difference', () => {
  assert.ok(existsSync(file), 'spec-tests/mda/roundpan-reference.json is made by tools/mda-reference/make-roundpan-reference.mjs');
  const reference = JSON.parse(readFileSync(file, 'utf8'));
  let worst = 0;
  for (const c of reference.cases) {
    const [L, R] = input(c.length, c.saw, c.noise, c.gap);
    const oL = new Float32Array(c.length), oR = new Float32Array(c.length);
    new RoundPanEngine(c.rate, c.params.map(Math.fround)).process(L, R, oL, oR, c.length, true);
    c.samples.forEach(([l, r], k) => {
      worst = Math.max(worst, Math.abs(oL[k * c.every] - l), Math.abs(oR[k * c.every] - r));
    });
    assert.equal(sha256Of(oL, oR), c.sha256, `case rate ${c.rate} length ${c.length} params ${c.params}`);
  }
  assert.equal(worst, 0, 'largest sampled difference from the compiled original');
});

test('the knobs of one take do not depend on how the buffers are cut', () => {
  const length = 9000, [L, R] = input(length, 60, 30, 0);
  const whole = new Float32Array(length), wholeR = new Float32Array(length);
  new RoundPanEngine(44100, [0.1, 0.8]).process(L, R, whole, wholeR, length);
  const cut = new Float32Array(length), cutR = new Float32Array(length), e = new RoundPanEngine(44100, [0.1, 0.8]);
  let at = 0;
  for (const n of [1, 63, 100, 7777]) { const m = Math.min(n, length - at); e.process(L.subarray(at), R.subarray(at), cut.subarray(at), cutR.subarray(at), m); at += m; }
  e.process(L.subarray(at), R.subarray(at), cut.subarray(at), cutR.subarray(at), length - at);
  assert.equal(sha256Of(cut, cutR), sha256Of(whole, wholeR));
});

test('the 16-bit output is the sample rounded half away from zero and clipped', () => {
  assert.equal(toSample(0.5 / 32768), 1);
  assert.equal(toSample(-0.5 / 32768), -1);
  assert.equal(toSample(2), 32767);
  assert.equal(toSample(-2), -32768);
});

/** The shared arguments of MdaRoundPanCore.SharedArguments (xorshift32, the same steps as in C#): 300000 floats in -13..13. */
function sharedArguments(count) {
  let st = 2463534242;
  const x = new Float32Array(count);
  for (let i = 0; i < count; i++) {
    st = (st ^ (st << 13)) >>> 0;
    st = (st ^ (st >>> 17)) >>> 0;
    st = (st ^ (st << 5)) >>> 0;
    x[i] = Math.fround((st / 4294967296) * 26 - 13);
  }
  return x;
}

// the same hash as MdaRoundPanTests.SharedSinHash: sha256 of the float bits (little endian) of the sinOf values
const SHARED_SIN_HASH = '3ba09ae858d7aad5f0c7819c1fba29447b6a5a73ea0ac35082173d9bb8426b97';
const NEAR_MIDPOINT = [0.00044363269, 0.46212298, 1.5529906, -1.5529906, -57.127098].map(Math.fround);

test('the fast sine is the exact float sine on the shared arguments, with the hash of the C# check', () => {
  const x = sharedArguments(300000), out = new Float32Array(x.length);
  let differ = 0;
  for (let i = 0; i < x.length; i++) {
    out[i] = sinOf(x[i]);
    if (out[i] !== Math.fround(sin(x[i]))) differ++;
  }
  assert.equal(differ, 0);
  assert.equal(createHash('sha256').update(Buffer.from(out.buffer)).digest('hex'), SHARED_SIN_HASH);
});

test('the fallback is taken near a float midpoint, where the exact sine decides, and not one step away', () => {
  for (const x of NEAR_MIDPOINT) {
    const s = Math.sin(x);
    assert.equal(needsExact(s, Math.fround(s)), true, `x = ${x} is not in the margin`);
    assert.equal(sinOf(x), Math.fround(sin(x)));
  }
  assert.equal(needsExact(0.5, 0.5), false);
  assert.equal(needsExact(0, 0), false);
});
