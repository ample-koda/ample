import test from 'node:test';
import assert from 'node:assert/strict';
import { distortionAudio } from '../clientside-distortion.mjs';
import { DistortionCore, legacyOversample } from '../distortion-core.mjs';
import { sameSamples } from './sample-compare.mjs';

test('distortion mix zero is dry and hard clipping bounds the wet output', async () => {
  const audio = { sampleRate: 12000, channels: [Float32Array.of(0.8, -0.8, 0.4)] };
  const dry = await distortionAudio(audio, { drive: '36', mode: 'hard', mix: '0%' }, new AbortController().signal, 120, 1, 3);
  sameSamples([...dry.channels[0]], [...audio.channels[0]]);
  const old = await distortionAudio(audio, { drive: '36', mode: 'hard', tone: '5000 Hz', mix: '100%', oversample: 'ample-legacy-v0.2.2' }, new AbortController().signal);
  assert.ok([...old.channels[0]].every((value) => value >= -1 && value <= 1));
  assert.notDeepEqual([...old.channels[0]], [...audio.channels[0]]);
  // 4x: a band-limited clip rings over the clip level (the build's too): about 1.15 on a sine, up to 1.36 on this burst of three samples
  const wet = await distortionAudio(audio, { drive: '36', mode: 'hard', tone: '5000 Hz', mix: '100%' }, new AbortController().signal, 120, 1, 3);
  assert.equal(wet.channels[0].length, 3);
  assert.ok([...wet.channels[0]].every((value) => value >= -1.5 && value <= 1.5));
  assert.notDeepEqual([...wet.channels[0]], [...audio.channels[0]]);
});

// the energy off the harmonics of 4990 Hz below 20 kHz against the energy on them, in dB (0.1 s, 499 whole cycles)
function inharmonic(y, from) {
  const n = 4410; let harmonic = 0, other = 0;
  for (let k = 1; k <= 2000; k++) {
    let re = 0, im = 0;
    for (let i = 0; i < n; i++) { const a = 2 * Math.PI * k * i / n; re += y[from + i] * Math.cos(a); im -= y[from + i] * Math.sin(a); }
    if (k % 499 === 0) harmonic += re * re + im * im; else other += re * re + im * im;
  }
  return 10 * Math.log10(other / harmonic);
}

test('4x folds far less of the clipping back than the shaping of 0.2.2', async () => {
  const rate = 44100, x = Float32Array.from({ length: rate / 2 }, (_, i) => 0.5 * Math.sin(2 * Math.PI * 4990 * i / rate));
  const params = { drive: '13 dB', mode: 'hard', tone: '16000 Hz', mix: '100%' };
  const now = inharmonic((await distortionAudio({ sampleRate: rate, channels: [x] }, params, undefined, 120, 1, 3)).channels[0], 8820);
  const old = inharmonic((await distortionAudio({ sampleRate: rate, channels: [x] }, { ...params, oversample: 'ample-legacy-v0.2.2' })).channels[0], 8820);
  assert.ok(now < -45, `4x: ${now.toFixed(1)} dB`);
  assert.ok(old > -35, `0.2.2: ${old.toFixed(1)} dB`);
});

test('distortion bypass preserves the original and checks cancellation', async () => {
  const audio = { sampleRate: 12000, channels: [Float32Array.of(0.2)] };
  assert.equal(await distortionAudio(audio, { enabled: 'off' }, new AbortController().signal), audio);
  const controller = new AbortController(); controller.abort();
  await assert.rejects(() => distortionAudio(audio, {}, controller.signal, 120, 1, 3), { name: 'AbortError' });
});

// the same rows as DistortionOversampleTests.The_word_decides_else_the_version (DistortionVersions.IsLegacyOversample)
const OVERSAMPLE_ROWS = [[null, 1, true], [null, 2, true], [null, 3, false], ['', 2, true], ['4x', 2, false], ['ample-legacy-v0.2.2', 3, true], ['"4x"  # written', 1, false]];

test('the oversample word decides, else the version of the block (twin of DistortionVersions.IsLegacyOversample)', () => {
  for (const [word, version, legacy] of OVERSAMPLE_ROWS) assert.equal(legacyOversample(word, version), legacy, `${word} in ample ${version}`);
  assert.throws(() => legacyOversample(undefined, undefined), /version of the block/);
  assert.equal(legacyOversample('4x', undefined), false);   // a written word needs no version
});

test('an ample 2 distortion handed over without the step plays the shaping of 0.2.2', async () => {
  const x = Float32Array.from({ length: 2000 }, (_, i) => 0.7 * Math.sin(2 * Math.PI * 997 * i / 44100));
  const params = { drive: '18 dB', mode: 'hard', tone: '9000', mix: '100' };
  const render = (p, version) => distortionAudio({ sampleRate: 44100, channels: [x] }, p, undefined, 120, 1, version).then((r) => [...r.channels[0]]);
  const raw = await render(params, 2), legacy = await render({ ...params, oversample: 'ample-legacy-v0.2.2' }, 3), now = await render(params, 3);
  assert.deepEqual(raw, legacy);
  assert.notDeepEqual(raw, now);
});

test('switching oversample on a playing core starts fresh, as the server twin does', () => {
  const x = Float32Array.from({ length: 512 }, (_, i) => 0.6 * Math.sin(i / 7));
  const run = (core) => { const y = new Float32Array(x.length); core.process([x], [y], 0, x.length); return [...y]; };
  const params = { drive: '12', mode: 'hard', mix: '100' };
  for (const [first, second] of [['ample-legacy-v0.2.2', '4x'], ['4x', 'ample-legacy-v0.2.2']]) {
    const playing = new DistortionCore(44100, 1);
    playing.configure({ ...params, oversample: first }, 3); run(playing);
    playing.configure({ ...params, oversample: second }, 3);
    const fresh = new DistortionCore(44100, 1);
    fresh.configure({ ...params, oversample: second }, 3);
    assert.deepEqual(run(playing), run(fresh), `${first} -> ${second}`);
    assert.equal(playing.latency, second === '4x' ? 24 : 0);
  }
});
