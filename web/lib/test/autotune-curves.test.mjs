import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { corrections } from '../clientside-autotune.mjs';
import { PLATFORM } from '../sample-math.mjs';

// Curves: the amount of the autotune follows a curve in the browser as in the engine (the shared case spec-tests/curves/autotune.json, made by AutotuneCurveTests)
const corpus = JSON.parse(readFileSync(new URL('../../../spec-tests/curves/autotune.json', import.meta.url), 'utf8'));
const cMajor = [true, false, true, false, true, true, false, true, false, true, false, true];
const track = { hop: 160, midi: Float64Array.from({ length: 400 }, (_, f) => (f >= 190 && f < 200 ? NaN : 68.6)) };

test('the amount curve gives the corrections of the engine', () => {
  const { correction } = corrections(track, { scale: cMajor, speedMs: 20, amount: 1, humanize: 0.3, vibrato: 1, amountCurve: corpus.curve }, [], [], PLATFORM);
  assert.equal(correction.length, corpus.corrections.length);
  correction.forEach((c, f) => assert.ok(Math.abs(c - corpus.corrections[f]) < 1e-9, `step ${f}: ${c} against ${corpus.corrections[f]}`));
});

test('a constant amount curve is the fixed amount', () => {
  const base = { scale: cMajor, speedMs: 0, humanize: 0, vibrato: 1 };
  const fixed = corrections(track, { ...base, amount: 0.35 }, [], [], PLATFORM).correction;
  const curved = corrections(track, { ...base, amount: 1, amountCurve: new Array(400).fill(0.35) }, [], [], PLATFORM).correction;
  fixed.forEach((c, f) => assert.ok(Math.abs(c - curved[f]) < 1e-12, `step ${f}`));
});
