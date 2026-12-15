import test from 'node:test';
import assert from 'node:assert/strict';
import { nectarFastCoefficients, nectarFastMomentum } from '../voice-filters.mjs';
import { peqLinearCost } from '../clientside-peq-two.mjs';
import { PLATFORM } from '../sample-math.mjs';

// the peak of the response (Hz, dB) of y = g x + a1 y1 + a2 y2 at a rate
function peak(rate, fc, res) {
  const { g, a1, a2 } = nectarFastCoefficients(fc, res, rate, PLATFORM);
  let best = { hz: 0, db: -Infinity };
  for (let hz = 200; hz < 9000; hz += 50) {
    const w = 2 * Math.PI * hz / rate, re = 1 - a1 * Math.cos(w) - a2 * Math.cos(2 * w), im = a1 * Math.sin(w) + a2 * Math.sin(2 * w);
    const db = 20 * Math.log10(g / Math.hypot(re, im));
    if (db > best.db) best = { hz, db };
  }
  return best;
}

test('nectar fast at 44100 Hz keeps the measured coefficients', () => {
  for (const res of [0, 0.2, 0.5, 0.6, 1]) {
    const g = 1 - Math.exp(-2 * Math.PI * 1500 / 44100), m = nectarFastMomentum(res, PLATFORM), c = nectarFastCoefficients(1500, res, 44100, PLATFORM);
    assert.deepEqual(c, { g, a1: 1 - g + m, a2: -m });
  }
});

test('nectar fast has the response of 44100 Hz at another rate', () => {
  const reference = peak(44100, 2000, 0.6);
  assert.ok(reference.hz >= 3500 && reference.hz <= 3700 && reference.db > 14.5 && reference.db < 15.5, JSON.stringify(reference));
  for (const rate of [22050, 48000, 96000]) {
    const other = peak(rate, 2000, 0.6);
    assert.ok(Math.abs(other.hz - reference.hz) <= reference.hz * 0.05 && Math.abs(other.db - reference.db) <= 1, `${rate}: ${JSON.stringify(other)}`);
  }
});

test('the cost of following linear phase counts the bands that move; one band costs what it did', () => {
  const long = 5 * 60 * 44100;
  assert.equal(peqLinearCost(2, long, 'medium'), peqLinearCost(2, long, 'medium', 1));
  assert.equal(peqLinearCost(2, long, 'medium', 8), 8 * peqLinearCost(2, long, 'medium', 1));
  assert.ok(peqLinearCost(2, long, 'medium', 1) < 400_000_000 && peqLinearCost(2, long, 'medium', 8) > 400_000_000);
});
