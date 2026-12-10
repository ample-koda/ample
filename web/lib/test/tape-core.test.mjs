// The tape twin (web/lib/tape-core.mjs) against the Airwindows ToTape9 compiled from its own sources: the reference driver (g++, the double path
// processDoubleReplacing, the generators started at SEED_LEFT and SEED_RIGHT, an input that is never exactly 0) gave these FNV-1a 64 hashes of the
// output rounded to 16 bits. The C# twin (ToTape9Tests) checks the same hashes.
import test from 'node:test';
import assert from 'node:assert/strict';
import { ToTape9Core, TapeDustCore, tapeSettings, unit, xorshift, SEED_LEFT } from '../tape-core.mjs';

const REFERENCE = [
  [44100, [0.5, 0.5, 0.5, 0.5, 0.5, 0.5, 0.5, 0.5, 0.5], '2198837b64b2de44'],
  [44100, [0.8, 0.3, 0.7, 0.9, 0.8, 0.2, 0.9, 0.3, 0.6], 'f22f87efeb7a3cdf'],   // under-bias, deep flutter, strong head bump
  [48000, [0.7, 0.6, 0.3, 0.8, 0.9, 0.35, 0.7, 0.9, 0.55], '62bf060d3493f7a4'],
  [44100, [1, 1, 1, 1, 1, 0, 1, 1, 1], '922fd14ad47e283a'],   // every knob at an end: the clipper works hard
];

// the driver's signal: a rising sweep on the left, 97 Hz on the right, 16-bit, plus half a step so it is never 0
export function referenceInput(rate, i) {
  const t = i / rate;
  return [Math.trunc(0.6 * 32767 * Math.sin(2 * Math.PI * 220 * t * (1 + t))) / 32768 + 1 / 65536,
    Math.trunc(0.9 * 32767 * Math.sin(2 * Math.PI * 97 * t)) / 32768 + 1 / 65536];
}

function hash16(core, rate, frames) {
  let h = 0xcbf29ce484222325n;
  const P = 0x100000001b3n, M = (1n << 64n) - 1n;
  for (let i = 0; i < frames; i++) {
    const [l, r] = referenceInput(rate, i);
    for (const v of core.next(l, r)) {
      const u = BigInt(Math.max(-32768, Math.min(32767, Math.round(v * 32768))) & 0xffff);
      h = ((h ^ (u & 0xffn)) * P) & M;
      h = ((h ^ (u >> 8n)) * P) & M;
    }
  }
  return h.toString(16).padStart(16, '0');
}

test('the twin gives the 16-bit samples of the compiled ToTape9 in four settings', () => {
  for (const [rate, knobs, expected] of REFERENCE) {
    assert.equal(hash16(new ToTape9Core(rate, knobs), rate, rate), expected, `${rate} ${knobs}`);
  }
});

test('the knobs are read as the engine reads them, and writing each default equals leaving it out', () => {
  assert.deepEqual(tapeSettings({}), { knobs: Array(9).fill(0.5), dust: 0 });
  assert.deepEqual(tapeSettings({ input: '50 %', 'head-frequency': '"50"', dust: '0 %' }), tapeSettings({}));
  assert.equal(unit('140 %', 50), 1);
  assert.equal(unit('-5', 50), 0);
  assert.equal(unit('abc', 30), 0.3);
});

test('the generators are the plugin xorshift on 32 bits', () => {
  let v = SEED_LEFT;
  for (let i = 0; i < 1000; i++) v = xorshift(v);
  assert.ok(v > 0 && v <= 0xffffffff && Number.isInteger(v));
  assert.equal(xorshift(1), 270369);   // 1 ^ 1<<13 = 8193; ^ >>17 = 8193; ^ <<5 = 8193 ^ 262176 = 270369
});

test('an under-biased tape (bias below 50 %) is not silent and stays finite: pow of a negative bias is taken of its size', () => {
  const core = new ToTape9Core(44100, [0.5, 0.5, 0.5, 0.5, 0.5, 0.1, 0.5, 0.5, 0.5]);
  let energy = 0;
  for (let i = 0; i < 44100; i++) {
    const [l, r] = core.next(...referenceInput(44100, i));
    assert.ok(Number.isFinite(l) && Number.isFinite(r), `frame ${i}`);
    energy += l * l;
  }
  assert.ok(energy > 100);
});

test('dust 0 passes the sound unchanged; dust scales each sample by a random gain at most 1 and adds a little noise', () => {
  const clean = new TapeDustCore(0);
  for (let i = 0; i < 1000; i++) {
    const [l, r] = referenceInput(44100, i);
    assert.deepEqual([...clean.next(l, r)], [l, r]);
  }
  const dusty = new TapeDustCore(1);
  let changed = 0;
  for (let i = 0; i < 1000; i++) {
    const [l, r] = referenceInput(44100, i), [a] = dusty.next(l, r);
    assert.ok(Math.abs(a) <= Math.abs(l) + 0.01, `frame ${i}`);
    if (a !== l) changed++;
  }
  assert.ok(changed > 900);
});
