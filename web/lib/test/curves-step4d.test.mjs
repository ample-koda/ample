// Curves step 4d in the browser twins: convolution mix and level, and the gain of piano, sampler and sequencer follow curves as the build does
// (ExtraConvolution.cs, GainCurve.cs; 16 kHz, tempo 120: a bar is 2 s). A flat curve gives exactly the samples of the fixed value.
import test from 'node:test';
import assert from 'node:assert/strict';
import { processConvolutionBuffer } from '../clientside-convolution.mjs';
import { PLATFORM } from '../sample-math.mjs';
import { renderSequenceChannels } from '../clientside-sequencer.mjs';
import { renderSampler2Channels } from '../clientside-sampler-two.mjs';
import { gainCurvePlan, scaleByCurve, GAIN_SPECS } from '../gain-curve.mjs';
import { readFileSync } from 'node:fs';
import { sectionSpecs } from '../dsp-conformance.mjs';
import { sameSamples } from './sample-compare.mjs';

const rate = 16000, bar = 2 * rate;
const energy = (x, from, count) => { let e = 0; for (let i = from; i < from + count; i++) e += x[i] * x[i]; return e; };
const tone = (seconds = 4) => Float32Array.from({ length: seconds * rate }, (_, i) => Math.round(8000 * Math.sin(2 * Math.PI * 330 * i / rate)) / 32768);

test('convolution: a mix curve goes from dry to wet, a level curve scales the wet sound, flat curves are the fixed values', () => {
  const impulse = new Float32Array(400); impulse[399] = 1;   // the wet sound is the input 399 samples later
  const input = [tone()], timing = { tempo: 120, firstBar: 1 }, others = { predelay: '0', level: '0' };
  const dry = processConvolutionBuffer(input, impulse, { ...others, mix: '0' }, rate, PLATFORM, undefined, timing)[0];
  const curved = processConvolutionBuffer(input, impulse, { ...others, mix: 'auto(1:0, 3:100)' }, rate, PLATFORM, undefined, timing)[0];
  assert.ok(energy(curved.map((v, i) => v - dry[i]), 0, 300) < 1e-4 * energy(dry, 0, 300));
  const wet = processConvolutionBuffer(input, impulse, { ...others, mix: '100' }, rate, PLATFORM, undefined, timing)[0], late = 4 * rate - 600;
  assert.ok(energy(curved.map((v, i) => v - wet[i]), late, 500) < 0.01 * energy(wet, late, 500));
  const quiet = processConvolutionBuffer(input, impulse, { mix: '100', predelay: '0', level: 'auto(1:-24, 3:0)' }, rate, PLATFORM, undefined, timing)[0];
  assert.ok(energy(quiet, 1000, 2000) < 0.05 * energy(wet, 1000, 2000));
  const fixed = processConvolutionBuffer(input, impulse, { mix: '35', level: '-4.5', predelay: '0' }, rate, PLATFORM, undefined, timing)[0];
  const flat = processConvolutionBuffer(input, impulse, { mix: 'auto(1:35, 3:35)', level: 'auto(1:-4.5, 2:-4.5)', predelay: '0' }, rate, PLATFORM, undefined, timing)[0];
  assert.deepEqual(flat, fixed);
});

test('the gain plan: a flat curve is its value, a moving curve renders at the default and scales after, a number stays', () => {
  const opts = { samplesPerBar: bar, rate, firstBar: 1, length: 2 * bar };
  assert.equal(gainCurvePlan('piano', { gain: 'auto(1:-3, 3:-3)' }, opts).params.gain, '-3');
  assert.equal(gainCurvePlan('sampler', { gain: 'lfo(2, -7.5, -7.5)' }, opts).params.gain, '-7.5');
  const moving = gainCurvePlan('sequencer', { gain: 'auto(1:-30, 3:0)', channels: 'stereo' }, opts);
  assert.deepEqual(moving.params, { channels: 'stereo' });
  assert.equal(gainCurvePlan('piano', { gain: '-6' }, opts).curve, null);
  assert.equal(gainCurvePlan('bass', { gain: 'auto(1:-30, 3:0)' }, opts).curve, null);   // gm and bass have no gain twin (the guitar has one)
  assert.ok(gainCurvePlan('guitar', { gain: 'auto(1:-30, 3:0)' }, opts).curve);
  // the build rounds every scaled 16-bit sample half to even
  assert.deepEqual([...scaleByCurve(Float32Array.of(3 / 32768, -3 / 32768, 1 / 32768), [-6.020599913279624, -6.020599913279624, -6.020599913279624])].map((v) => v * 32768), [2, -2, 0]);
});

test('the gain table is the one of the templates', () => {
  for (const [type, spec] of Object.entries(GAIN_SPECS)) {
    const gain = JSON.parse(readFileSync(new URL(`../../../spec/templates/${type}.json`, import.meta.url), 'utf8')).parameters.find((p) => p.name === 'gain');
    assert.deepEqual([spec.min, spec.max, spec.defaultDb], [gain.min, gain.max, Number.parseFloat(String(gain.default))], type);
  }
});

test('sequencer: a gain curve fades the channels in, a flat curve is the fixed gain', async () => {
  const note = { bar: 1, beat: 0, beats: 8, pitch: 60, velocity: 60, beatMicro: 0, lengthMicro: 8_000_000 };
  const plan = { lanes: [], barMicro: 4_000_000, channels: [{ channel: { name: 'a', type: 'notes', settings: {} }, notes: [note], lanes: [] }] };
  const signal = new AbortController().signal;
  const curved = (await renderSequenceChannels(plan, { gain: 'auto(1:-30, 3:0)' }, rate, 1, 2, bar, signal)).mix.channels[0];
  assert.ok(energy(curved, 100, 2000) < 0.01 * energy(curved, 4 * rate - 2100 - rate / 20, 2000));
  const fixed = (await renderSequenceChannels(plan, { gain: '-4' }, rate, 1, 2, bar, signal)).mix.channels[0];
  const flat = (await renderSequenceChannels(plan, { gain: 'auto(1:-4, 3:-4)' }, rate, 1, 2, bar, signal)).mix.channels[0];
  assert.deepEqual(flat, fixed);
});

// review 3 of #2023: the twin played its own synth 26 dB down, about 41 dB under the build; it now plays the integer tones of Sequencer.PlayTone.
// Tolerance: every sample equal to the vector of the build (0 LSB), so the absolute level (RMS and peak per 50 ms) is the build's.
test('sequencer: the twin gives the samples of the build (absolute level, not a ratio)', async () => {
  const { loadVectors, serverChannels } = await import('../dsp-conformance.mjs');
  const { PARITY_REFERENCES, CONFORMANCE_PARAMS } = await import('../dsp-references.mjs');
  const vectors = loadVectors(), window = 2205;
  for (const key of ['sequencer~gain', 'sequencer~gain-flat', 'sequencer~gain-curve']) {
    const native = serverChannels(vectors.cases[key]);
    const twin = (await PARITY_REFERENCES.sequencer(null, CONFORMANCE_PARAMS[key], 120, 1, { specs: sectionSpecs('sequencer') })).channels;
    assert.equal(twin.length, native.length, key);
    for (let c = 0; c < native.length; c++) {
      for (let at = 0; at + window <= native[c].length; at += window) {
        const level = (x) => 10 * Math.log10(energy(x, at, window) / window + 1e-30);
        assert.ok(Math.abs(level(twin[c]) - level(native[c])) < 0.01, `${key} channel ${c} at ${at}: ${level(twin[c]).toFixed(2)} dBFS, build ${level(native[c]).toFixed(2)} dBFS`);
      }
      assert.deepEqual(twin[c], native[c], key);
    }
  }
});

test('sequencer: the integer tables are those of the build (FixedAudio.Increment, GainFromCentiDb, PanTable)', async () => {
  const { phaseIncrement, gainFromCentiDb, panGain, PAN_TABLE } = await import('../clientside-sequencer.mjs');
  // values printed by the build's Ample.Audio.dll (FixedAudio, PanTable); 8000 Hz wraps the 32-bit phase step as the cast to uint does
  const steps = [[60, 44100], [0, 48000], [127, 16000], [120, 8000], [127, 8000]].map(([midi, r]) => phaseIncrement(midi, r));
  assert.deepEqual(steps, [25480119, 731558, 3367215156, 199725690, 2439463017]);
  assert.deepEqual([-6000, -523, -1, 0, 1, 37, 1200, 4800].map(gainFromCentiDb), [33, 17945, 32730, 32768, 32806, 34194, 130452, 8230949]);
  assert.deepEqual([-3200, -1050, 0, 1, 3199].map((p) => [panGain(PAN_TABLE.left, p), panGain(PAN_TABLE.right, p)]), [[32768, 0], [26702, 18990], [23170, 23170], [23167, 23173], [41, 32765]]);
});

test('sampler: a gain curve makes the same notes louder along the curve, a flat curve is the fixed gain', () => {
  const wav = (samples) => {
    const bytes = new Uint8Array(44 + samples.length * 2), view = new DataView(bytes.buffer);
    [...'RIFF'].forEach((c, i) => view.setUint8(i, c.charCodeAt(0))); view.setUint32(4, 36 + samples.length * 2, true);
    [...'WAVEfmt '].forEach((c, i) => view.setUint8(8 + i, c.charCodeAt(0)));
    view.setUint32(16, 16, true); view.setUint16(20, 1, true); view.setUint16(22, 1, true); view.setUint32(24, rate, true); view.setUint32(28, rate * 2, true);
    view.setUint16(32, 2, true); view.setUint16(34, 16, true); [...'data'].forEach((c, i) => view.setUint8(36 + i, c.charCodeAt(0))); view.setUint32(40, samples.length * 2, true);
    samples.forEach((s, i) => view.setInt16(44 + i * 2, s, true));
    return bytes;
  };
  const files = { 'hit.wav': wav(Array.from({ length: rate / 2 }, (_, i) => Math.round(9000 * Math.sin(2 * Math.PI * 440 * i / rate)))) };
  const render = (gain) => {
    const lines = ['sampler fx {', '  file hit.wav', '  root 60', ...(gain ? [`  gain ${gain}`] : []), '}'];
    const notes = [1, 2].flatMap((b) => [0, 2].map((beat) => ({ bar: b, beat, beats: 1, pitch: 60, velocity: 100 })));
    return renderSampler2Channels({ lines, header: 0, block: 'fx', specs: sectionSpecs('sampler'), notes, files, rate, firstBar: 1, bars: 2, samplesPerBar: bar }).left;
  };
  const curved = render('auto(1:-30, 3:0)'), plain = render(null);
  assert.ok(energy(curved, 0, 4000) < 0.01 * energy(plain, 0, 4000));
  assert.ok(energy(curved, bar + rate, 4000) > 0.1 * energy(plain, bar + rate, 4000));
  sameSamples(render('auto(1:-4, 3:-4)'), render('-4'));
});

test('piano: the built-in piano plays its fixed gain and follows a gain curve; a flat curve is the fixed gain', async () => {
  const { renderSongPiano } = await import('../dsp-song-render.mjs');
  const song = (gain) => 'composition "vec" { ample 1  tempo 120  master-seed 17 }\n\nmidi-clip m at 1 for 1 {\n  melody C4:1 E4:1 G4:1 C5:1\n  bars 1\n}\n\n'
    + `piano fx {\n  from m.notes -> notes\n${gain ? `  gain ${gain}\n` : ''}}\n`;
  const plain = renderSongPiano(song(null)).channels[0], loud = renderSongPiano(song('6')).channels[0];
  assert.ok(energy(loud, 0, 20000) > 3 * energy(plain, 0, 20000));
  const curved = renderSongPiano(song('auto(1:-30, 2:0)')).channels[0];
  assert.ok(energy(curved, 0, 4000) < 0.01 * energy(plain, 0, 4000));
  sameSamples(renderSongPiano(song('auto(1:-3.5, 2:-3.5)')).channels[0], renderSongPiano(song('-3.5')).channels[0]);
});

test('vectors: the twin moves the level along a gain curve as the build does, also where the instrument twin is only close (piano, sequencer)', async () => {
  const { loadVectors, serverChannels } = await import('../dsp-conformance.mjs');
  const { PARITY_REFERENCES, CONFORMANCE_PARAMS } = await import('../dsp-references.mjs');
  const vectors = loadVectors(), window = 2205;
  for (const type of ['piano', 'sampler', 'sequencer']) {
    const render = async (key) => (await PARITY_REFERENCES[type](null, CONFORMANCE_PARAMS[key], 120, 1, { specs: sectionSpecs(type) })).channels[0];
    const [nativeFixed, nativeCurve] = [`${type}~gain`, `${type}~gain-curve`].map((key) => serverChannels(vectors.cases[key])[0]);
    const twinFixed = await render(`${type}~gain`), twinCurve = await render(`${type}~gain-curve`);
    let worst = 0;
    for (let at = 0; at + window <= nativeFixed.length; at += window) {
      if (energy(nativeFixed, at, window) < 1e-3 || energy(twinFixed, at, window) < 1e-9) continue;
      const native = 10 * Math.log10(energy(nativeCurve, at, window) / energy(nativeFixed, at, window));
      const twin = 10 * Math.log10(energy(twinCurve, at, window) / energy(twinFixed, at, window));
      worst = Math.max(worst, Math.abs(native - twin));
    }
    assert.ok(worst < 0.5, `${type}: the curve moves the level ${worst.toFixed(2)} dB apart`);
  }
});
