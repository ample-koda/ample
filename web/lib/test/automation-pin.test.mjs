import test from 'node:test';
import assert from 'node:assert/strict';
import { panPoints } from '../live-pan-auto.mjs';
import { curveAt } from '../clientside-control-curves.mjs';

// The texts and checksums of tests/Ample.Engine.Tests/AutomationPinTests.cs: what auto/lfo/env give without a shape (plan ID13) must not change.
const RATE = 44100, BAR = 8820;
const PINS = [
  ['auto(1:0, 3:100)', false, 2537985901],
  ['auto(1:-60, 5:0, 33:0)', false, 2338495005],
  ['auto(2:50, 1:0)', false, 3540437411],
  ['auto(1:0, 2.5:80, 4:20)', false, 988321585],
  ['auto(0.5s:0, 1.2s:100)', false, 2968443057],
  ['auto(1:-6.5 dB, 3:0)', true, 1277231201],
  ['lfo(4, -12, 0)', false, 1387715469],
  ['env(1, 2, 2, 2, -40, 0)', false, 3026047197],
  ['auto(3:7)', false, 425962909],
];
const checksum = (text, decibels) => {
  const raw = panPoints(text, BAR, RATE, decibels);
  const points = decibels ? raw.map((p) => ({ sample: p.sample, value: Math.round(p.value * 100) })) : raw;   // the server holds decibels in hundredths
  const curve = curveAt(points, 1, BAR, 6 * BAR);
  let hash = 2166136261;
  for (const v of curve) hash = Math.imul((hash ^ (v >>> 0)) >>> 0, 16777619) >>> 0;
  return hash;
};

test('the texts written without a shape give the curve they always gave (twin of AutomationPinTests)', () => {
  for (const [text, decibels, expected] of PINS) assert.equal(checksum(text, decibels), expected, text);
});
