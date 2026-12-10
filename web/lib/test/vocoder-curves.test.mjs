import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { vocodeAudio } from '../clientside-vocoder.mjs';
import { sameSamples } from './sample-compare.mjs';

// Curves step 7: the vocoder of the browser follows the same curves as the engine (the shared case spec-tests/curves/vocoder.json, made by VocoderCurveTests)
const corpus = JSON.parse(readFileSync(new URL('../../../spec-tests/curves/vocoder.json', import.meta.url), 'utf8'));
const rate = 16000;
const voice = Float32Array.from({ length: 2 * rate }, (_, i) =>
  Math.round(6000 * Math.sin(2 * Math.PI * (i < rate ? 700 : 300) * i / rate) + 3000 * Math.sin(2 * Math.PI * (i < rate ? 1200 : 2300) * i / rate)) / 32768);
const saw = Float32Array.from({ length: 2 * rate }, (_, i) => Math.round(8000 * ((((i * 110 / rate) % 1) * 2) - 1)) / 32768);
const params = Object.fromEntries(corpus.settings.split(';').map((pair) => pair.split('=')));
// tempo 240 in 4/4: a bar is one second at 16 kHz, as in the engine test
const timing = { tempo: 240, beatsPerBar: 4, firstBar: 1 };

const levels = (y) => Array.from({ length: 8 }, (_, k) => {
  const part = y.subarray(k * y.length / 8, (k + 1) * y.length / 8);
  return 10 * Math.log10(Math.max(1e-9, part.reduce((sum, v) => sum + (v * 32768) ** 2, 0) / part.length));
});

test('the curves of the vocoder give the levels of the engine within 0.5 dB', async () => {
  const run = (p) => vocodeAudio({ sampleRate: rate, channels: [voice] }, { sampleRate: rate, channels: [saw] }, p, undefined, timing);
  const startParams = Object.fromEntries(corpus.start.split(';').map((pair) => pair.split('=')));
  const start = levels((await run(startParams)).channels[0]), moved = levels((await run(params)).channels[0]);
  // how far each part moves from the start values, in dB, as in the engine
  moved.forEach((level, k) => assert.ok(Math.abs(level - start[k] - corpus.levels[k]) < 0.5, `part ${k}: ${(level - start[k]).toFixed(2)} against ${corpus.levels[k].toFixed(2)} dB`));
});

test('a constant curve of the vocoder is the fixed value', async () => {
  const run = (p) => vocodeAudio({ sampleRate: rate, channels: [voice] }, { sampleRate: rate, channels: [saw] }, p, undefined, timing);
  const fixed = await run({ shift: '5', mix: '70' }), curved = await run({ shift: 'auto(1:5, 3:5)', mix: 'auto(1:70, 3:70)' });
  sameSamples(Array.from(curved.channels[0]), Array.from(fixed.channels[0]));
});

// the voice of VocoderCurveTests.VowelThenS: an ah for a second, then an s (a difference of noise from a fixed generator)
const vowelThenS = (() => {
  let rng = 12345, last = 0;
  return Float32Array.from({ length: 2 * rate }, (_, i) => {
    if (i < rate) return Math.round(6000 * Math.sin(2 * Math.PI * 700 * i / rate)) / 32768;
    rng = (Math.imul(rng, 1103515245) + 12345) >>> 0;
    const noise = (((rng >>> 16) & 0x7fff) / 16384) - 1, high = noise - last;
    last = noise;
    return Math.round(3000 * high) / 32768;
  });
})();

// the band settings (plan/findings.md 2026-12-02): the twin follows width, shift, low/high, bands and sibilance as the engine does, in level per part
const bandCorpus = JSON.parse(readFileSync(new URL('../../../spec-tests/curves/vocoder-bands.json', import.meta.url), 'utf8'));
for (const { settings, levels: expected } of bandCorpus.cases) {
  test(`the band case ${settings} gives the levels of the engine within 0.5 dB`, async () => {
    const { voice: which, ...p } = Object.fromEntries(settings.split(';').map((pair) => pair.split('=')));
    const out = await vocodeAudio({ sampleRate: rate, channels: [which === 's' ? vowelThenS : voice] }, { sampleRate: rate, channels: [saw] }, p, undefined, timing);
    levels(out.channels[0]).forEach((level, k) => assert.ok(Math.abs(level - expected[k]) < 0.5, `part ${k}: ${level.toFixed(2)} against ${expected[k].toFixed(2)} dB`));
  });
}
