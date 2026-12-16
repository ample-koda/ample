import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { multiEnvelopeLevel, lfoValue, syncedSeconds, modOutput } from '../voice-modulators.mjs';
import { EXACT } from '../sample-math.mjs';   // the engine's maths, as the C# twins play

// The shared corpus of the envelopes and LFOs (plan instrument-depth ID04); tests/Ample.Audio.Tests/VoiceModulatorTests.cs reads the same file.
const corpus = JSON.parse(readFileSync(new URL('../../../spec-tests/voice-modulators/cases.json', import.meta.url), 'utf8'));
const near = (a, b, what) => assert.ok(Math.abs(a - b) <= 1e-9, `${what}: ${a} against ${b}`);

test('every envelope, LFO, synced time and output of the corpus gives the same value', () => {
  for (const c of corpus.envelopes) corpus.frames.forEach((f, i) => near(multiEnvelopeLevel(c.env, f, c.gateOff, corpus.rate, c.start ?? 0, EXACT), c.values[i], `${c.id} ${f}`));
  for (const c of corpus.lfos) corpus.frames.forEach((f, i) => near(lfoValue(c.spec, f, f + 12345, corpus.rate, 128, 3, EXACT), c.values[i], `${JSON.stringify(c.spec)} ${f}`));
  for (const s of corpus.synced) near(syncedSeconds(s.text, 128, 3), s.seconds, s.text);
  for (const o of corpus.outputs) near(modOutput(o.level, o.bipolar, o.invert), o.value, JSON.stringify(o));
});

test('a synced time outside 1/64 to 32 bars and an envelope over 32 points are refused', () => {
  for (const bad of ['1/128', '33/1', '0 bars', '33 bars', 'fast', '1/0']) assert.throws(() => syncedSeconds(bad, 120), /not a synced time/);
  assert.throws(() => multiEnvelopeLevel({ points: Array.from({ length: 33 }, () => ({ ms: 1, level: 1 })) }, 0, 1, 1000, 0, EXACT), /1 to 32/);
});

test('a free LFO is the same at a song frame whatever the note, a note LFO starts again with every note', () => {
  const free = { shape: 'sine', rateHz: 1.3, retrigger: 'free' }, note = { shape: 'sine', rateHz: 1.3 };
  near(lfoValue(free, 10, 5000, 1000, 120, 4, EXACT), lfoValue(free, 900, 5000, 1000, 120, 4, EXACT), 'free');
  near(lfoValue(note, 0, 5000, 1000, 120, 4, EXACT), lfoValue(note, 0, 9000, 1000, 120, 4, EXACT), 'note');
});

test('a one-shot LFO holds the end of its cycle: the random shapes do not start a second one', () => {
  for (const shape of ['smooth-random', 'sample-hold', 'saw-up', 'triangle']) {
    const spec = { shape, rateHz: 1, output: 'one-shot', seed: 3 };
    const frames = [999, 1000, 1001, 1500, 44100, 10_000_000];
    const values = frames.map((f) => lfoValue(spec, f, 0, 1000, 120, 4, EXACT));
    for (const v of values.slice(2)) near(v, values[1], `${shape} after the end`);
    assert.ok(Math.abs(values[0] - values[1]) < 0.05, `${shape} at the end is continuous`);
  }
  // the end of a smooth-random cycle is its second random value, the end of a sample-hold cycle stays its first
  const sh = { shape: 'sample-hold', rateHz: 1, output: 'one-shot', seed: 3 };
  near(lfoValue(sh, 500, 0, 1000, 120, 4, EXACT), lfoValue(sh, 5000, 0, 1000, 120, 4, EXACT), 'sample-hold keeps one value');
});
