import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { renderOscillators, unisonOffsets, namedWavetable, wavetableFromSamples, frequency, levelFor } from '../voice-oscillators.mjs';
import { EXACT } from '../sample-math.mjs';   // the engine's maths, as the C# twins play

// The shared corpus of the oscillators (plan instrument-depth ID02); tests/Ample.Audio.Tests/VoiceOscillatorTests.cs reads the same file.
const corpus = JSON.parse(readFileSync(new URL('../../../spec-tests/voice-oscillators/cases.json', import.meta.url), 'utf8'));

test('every oscillator case of the corpus renders the same samples', () => {
  for (const c of corpus.cases) {
    const pitch = (f) => (c.glide ? c.glide.from + (c.glide.to - c.glide.from) * f / corpus.frames : 69);
    const r = renderOscillators(c.oscillators, pitch, corpus.frames, corpus.rate, BigInt(corpus.seed), c.startFrame, null,
      { 0: { frames: corpus.sample, rate: c.sampleRate ?? corpus.rate } }, null, null, EXACT);
    for (let i = 0; i < corpus.frames; i++) {
      assert.ok(Math.abs(r.left[i] - c.left[i]) <= 1e-9 && Math.abs(r.right[i] - c.right[i]) <= 1e-9, `${c.id} frame ${i}`);
    }
  }
});

test('the parts of an oscillator behave as the plan says', () => {
  assert.deepEqual(unisonOffsets(1, 'linear'), [0]);
  assert.deepEqual(unisonOffsets(3, 'linear'), [-1, 0, 1]);
  unisonOffsets(7, 'supersaw').forEach((v, i) => assert.ok(Math.abs(v - [-1, -0.6667, -0.3333, 0, 0.32, 0.64, 1][i]) < 1e-12));
  assert.equal(namedWavetable('basic', EXACT).frames, 4);
  assert.equal(namedWavetable('pwm', EXACT).frames, 8);
  assert.equal(levelFor(440, 8000), 3);
  assert.equal(levelFor(20, 44100), 10);
  assert.equal(wavetableFromSamples(new Float64Array(4096).map((_, i) => Math.sin(2 * Math.PI * i / 2048)), EXACT).frames, 2);
  assert.ok(Math.abs(frequency({ wave: 'sine' }, 69, 0, EXACT) - 440) < 1e-9);
  assert.ok(Math.abs(frequency({ wave: 'sine', octave: 1 }, 69, 0, EXACT) - 880) < 1e-9);
  assert.ok(Math.abs(frequency({ wave: 'sine', keyTracking: 0 }, 81, 0, EXACT) - frequency({ wave: 'sine' }, 60, 0, EXACT)) < 1e-9);
  assert.throws(() => renderOscillators([{ wave: 'saw', syncTo: 0 }], () => 69, 4, 8000, 1n, 0, null, null, null, null, EXACT), /earlier oscillator/);
  const a = renderOscillators([{ wave: 'white' }], () => 69, 64, 8000, 1n, 0, null, null, null, null, EXACT);
  const b = renderOscillators([{ wave: 'white' }], () => 69, 64, 8000, 2n, 0, null, null, null, null, EXACT);
  assert.notDeepEqual([...a.left], [...b.left]);   // another seed, other noise
});
