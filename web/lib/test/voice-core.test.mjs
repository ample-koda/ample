import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { allocateVoices, envelopeLevel, envelopeTimes, pitchAt } from '../voice-core.mjs';
import { EXACT } from '../sample-math.mjs';   // the engine's maths (VoiceAllocator.cs, Envelope.cs) for the shared corpus

// The shared corpus of the voice engine core (plan instrument-depth ID01); tests/Ample.Audio.Tests/VoiceCoreTests.cs reads the same file.
const corpus = JSON.parse(readFileSync(new URL('../../../spec-tests/voice-core/cases.json', import.meta.url), 'utf8'));
const MAX = Number.MAX_SAFE_INTEGER, big = (v) => (v === MAX ? -1 : v), unbig = (v) => (v === -1 ? MAX : v);
const near = (a, b, what) => assert.ok(Math.abs(a - b) <= 1e-9, `${what}: ${a} against ${b}`);

test('voice handling gives the same voices', () => {
  for (const c of corpus.allocations) {
    const got = allocateVoices(c.events, c.settings, EXACT).map((s) => [s.slot, s.start, big(s.end), big(s.gateOff), s.note, s.velocity, s.retrigger, s.glideFrom, s.accent]);
    assert.deepEqual(got, c.segments, c.id);
  }
});

test('the envelope, the glide and the envelope times give the same numbers', () => {
  for (const c of corpus.envelopes) {
    c.frames.forEach((f, i) => near(envelopeLevel(c.spec, f, unbig(c.gateOff), c.rate, c.velocity ?? 127, c.note ?? 60, c.startLevel ?? 0, EXACT), c.levels[i], `${c.id} ${f}`));
  }
  for (const c of corpus.glides) c.frames.forEach((f, i) => near(pitchAt(c.segment, f, c.settings, EXACT), c.pitches[i], `${c.id} ${f}`));
  for (const c of corpus.times) {
    const got = envelopeTimes(allocateVoices(c.events, c.settings, EXACT), c.envelope, c.rate, EXACT);
    got.forEach(([a, b, l], i) => { assert.equal(a, c.times[i][0], c.id); assert.equal(big(b), c.times[i][1], c.id); near(l, c.times[i][2], c.id); });
  }
});

test('an envelope never leaves 0..1 and ends at 0 after its release', () => {
  for (const curve of ['linear', 'exponential', 'logarithmic', 's-curve']) {
    const spec = { attack: 30, decay: 30, sustain: 0.4, release: 30, attackCurve: curve, decayCurve: curve, releaseCurve: curve };
    for (let f = 0; f < 200; f++) { const v = envelopeLevel(spec, f, 100, 1000, 127, 60, 0, EXACT); assert.ok(v >= -1e-12 && v <= 1 + 1e-12, `${curve} ${f}`); }
    assert.equal(envelopeLevel(spec, 130, 100, 1000, 127, 60, 0, EXACT), 0);
  }
});

test('a glide that starts while the glide before it runs starts from the pitch that glide had reached (owner 2026-12-01)', () => {
  for (const [mode, glideCurve] of [['mono', 'linear'], ['legato', 'linear'], ['poly', 'linear'], ['mono', 'exponential'], ['legato', 'smooth'], ['poly', 'exponential']]) {
    const settings = { mode, glide: 'always', glideFrames: 1000, glideCurve, polyphony: 1 };
    const events = [
      { frame: 0, kind: 'on', note: 48, velocity: 100 }, { frame: 900, kind: 'off', note: 48 },
      { frame: 1000, kind: 'on', note: 60, velocity: 100 }, { frame: 1499, kind: 'off', note: 60 },
      { frame: 1500, kind: 'on', note: 72, velocity: 100 },
    ];
    const [, second, third] = allocateVoices(events, settings, EXACT);
    const reached = pitchAt(second, 1500, settings, EXACT);   // halfway from 48 to 60: 54
    if (glideCurve === 'linear') assert.ok(Math.abs(reached - 54) < 1e-9, `${mode}: ${reached}`);
    assert.ok(reached > 50 && reached < 59.5, `${mode} ${glideCurve}: ${reached}`);   // under way (exponential 59.09, smooth 54)
    assert.ok(Math.abs(pitchAt(third, 1500, settings, EXACT) - reached) < 1e-9, `${mode}: the third glide starts at ${pitchAt(third, 1500, settings, EXACT)}`);
    assert.equal(pitchAt(third, 2500, settings, EXACT), 72);
  }
});

test('the smooth glide is an S-curve: gentle at both ends, halfway at the middle', () => {
  const settings = { glideFrames: 1000, glideCurve: 'smooth' };
  const segment = { start: 0, note: 72, glideFrom: 60 };
  assert.ok(Math.abs(pitchAt(segment, 500, settings, EXACT) - 66) < 1e-9);
  assert.ok(pitchAt(segment, 50, settings, EXACT) - 60 < 0.1);       // linear would be at 60.6
  assert.ok(72 - pitchAt(segment, 950, settings, EXACT) < 0.1);
  assert.equal(pitchAt(segment, 1000, settings, EXACT), 72);
});
