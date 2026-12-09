import test from 'node:test';
import assert from 'node:assert/strict';
import { previewToneSamples } from '../preview-tone.mjs';

// The fallback tone of a note that no instrument plays (twin of NotePreview.Tone): values worked out by hand from that rule.
test('the fallback tone has the length, attack, level and decay of the Studio preview tone', () => {
  const rate = 44100, samples = previewToneSamples(69, 127, 0.5, rate);
  assert.equal(samples.length, 22050);
  assert.equal(samples[0], 0);
  const step = 2 * Math.PI * 440 / rate, attack = 220;   // 5 ms
  const phase = (attack * step) % (2 * Math.PI);
  assert.ok(Math.abs(samples[attack] - 0.18 * (Math.sin(phase) + 0.25 * Math.sin(2 * phase))) < 1e-6);
  const last = samples.length - 1, fall = 1 - (last - attack) / (samples.length - attack);
  assert.ok(Math.abs(samples[last]) <= 0.18 * 1.25 * fall * fall + 1e-9);
  const quiet = previewToneSamples(69, 64, 0.5, rate);
  assert.ok(Math.abs(quiet[attack] / samples[attack] - 64 / 127) < 1e-6);
});
