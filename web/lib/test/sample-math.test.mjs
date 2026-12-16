import test from 'node:test';
import assert from 'node:assert/strict';
import * as engine from '../engine-math.mjs';
import { EXACT, PLATFORM, LEGACY_MATH, mathWordOf, mathOf, sampleMath, dbToLinear } from '../sample-math.mjs';
import { kWeighting, LoudnessMeter } from '../lufs-core.mjs';

test('the word of a block: its own line, else its version (twin of MathReading.WordOf)', () => {
  assert.equal(mathWordOf({}, 3), 'exact');
  assert.equal(mathWordOf({}, 2), LEGACY_MATH);
  assert.equal(mathWordOf({ math: 'exact' }, 2), 'exact');
  assert.equal(mathWordOf({ math: '"ample-legacy-v0.2.2"' }, 3), LEGACY_MATH);
  assert.equal(mathWordOf({ math: 'ample-legacy-v0.2.2  # keep the old bits' }, 3), LEGACY_MATH);
  assert.equal(mathOf({}, 2), PLATFORM);
  assert.equal(mathOf({}, 3), EXACT);
  assert.equal(sampleMath(true), EXACT);
  assert.equal(sampleMath(false), PLATFORM);
});

test('each choice calls its own functions', () => {
  for (const x of [0.1, 0.7, 1.3, 2.9]) {
    assert.equal(EXACT.cos(x), engine.cos(x));
    assert.equal(PLATFORM.cos(x), Math.cos(x));
    assert.equal(EXACT.pow(10, x), engine.pow(10, x));
    assert.equal(PLATFORM.log10(x), Math.log10(x));
  }
  assert.equal(dbToLinear(-6, PLATFORM), Math.pow(10, -6 / 20));
  assert.throws(() => dbToLinear(-6), TypeError);   // #2707: no default maths
  assert.equal(dbToLinear(-6, EXACT), engine.pow(10, -6 / 20));
});

test('the helpers keep the platform maths when nobody chooses, and take the exact maths when asked', () => {
  assert.deepEqual(kWeighting(44100), kWeighting(44100, PLATFORM));
  const exact = kWeighting(44100, EXACT), platform = kWeighting(44100);
  assert.ok(Math.abs(exact.shelf.b[0] - platform.shelf.b[0]) < 1e-12);
  assert.equal(LoudnessMeter.lufs(0.5), LoudnessMeter.lufs(0.5, PLATFORM));
  assert.equal(LoudnessMeter.lufs(0.5, EXACT), -0.691 + 10 * engine.log10(0.5));
});
