import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { createFilter, createFilterBank, cutoffFor, takes } from '../voice-filters.mjs';

// The shared corpus of the filters (plan instrument-depth ID03); tests/Ample.Audio.Tests/VoiceFilterTests.cs reads the same file.
const corpus = JSON.parse(readFileSync(new URL('../../../spec-tests/voice-filters/cases.json', import.meta.url), 'utf8'));

test('every filter case of the corpus gives the same samples', () => {
  for (const c of corpus.cases) {
    const f = createFilter(c.spec, corpus.rate);
    corpus.input.forEach((x, i) => {
      const y = f.process(x, c.sweep ? c.sweep[0] + (c.sweep[1] - c.sweep[0]) * i / corpus.input.length : (c.spec.cutoff ?? 1000));
      assert.ok(Math.abs(y - c.output[i]) <= 1e-9, `${c.id} ${i}`);
    });
  }
  for (const c of corpus.cutoffs) assert.ok(Math.abs(cutoffFor(c.spec, c.note, c.velocity, c.envelope, corpus.rate) - c.hz) <= 1e-9);
});

test('every bank of the corpus (serial, parallel, split) gives the same samples', () => {
  for (const k of corpus.banks) {
    const bank = createFilterBank(k.specs, k.routing, k.mix, corpus.rate);
    corpus.input.forEach((x, i) => {
      const y = bank.process(x, corpus.second[i], k.specs.map((s) => (s.cutoff ?? 1000) * (1 + i / corpus.input.length)));
      assert.ok(Math.abs(y - k.output[i]) <= 1e-9, `${k.routing} ${i}`);
    });
  }
  assert.throws(() => createFilterBank([], 'serial', 100, 8000), /1 to 3/);
  assert.throws(() => createFilterBank([{}], 'crossed', 100, 8000), /routing/);
});

test('each model takes only the types it can do', () => {
  assert.equal(takes('ladder', 'notch'), false);
  assert.equal(takes('diode', 'highpass'), false);
  assert.throws(() => createFilter({ model: 'ladder', type: 'peak' }, 8000), /has no peak/);
});

// the Chamberlin recurrence is stable only while f^2 + 2 q f < 4; f stays within the nectar knob (f <= 1), also when the cutoff moves every sample (twin of
// SynthNectarModeTests.Nectar_svf_stays_finite_and_bounded_at_any_cutoff)
test('nectar-svf stays finite and bounded at any cutoff', () => {
  for (const rate of [44100, 48000, 96000]) {
    for (const res of [0, 50, 100]) {
      for (const fc of [rate * 0.2, rate * 0.3, rate * 0.45]) {
        const f = createFilter({ type: 'lowpass', model: 'nectar-svf', cutoff: fc, resonance: res }, rate);
        let peak = 0;
        for (let i = 0; i < rate; i++) peak = Math.max(peak, Math.abs(f.process(i % 3 === 0 ? 1 : -1, fc, res)));
        assert.ok(peak < 4, `${rate} Hz, cutoff ${fc} Hz, resonance ${res} %: peak ${peak}`);
      }
    }
    const swept = createFilter({ type: 'lowpass', model: 'nectar-svf', cutoff: 1000 }, rate);
    let top = 0;
    for (let i = 0; i < rate; i++) top = Math.max(top, Math.abs(swept.process((i & 1) === 0 ? 1 : -1, i % 2 === 0 ? rate * 0.45 : 300, i % 3 === 0 ? 100 : 0)));
    assert.ok(top < 8, `${rate} Hz, cutoff and resonance moved every sample: peak ${top}`);
  }
});
