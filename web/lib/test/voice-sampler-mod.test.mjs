// The matrix of a sampler 2.0 note (twin of SamplerVoiceModTests.cs): the depth of an LFO comes from the matrix of the frame before, as in the synth 2.0.
// The expected values come from the definitions (amp.level spans 48 dB, lfo depth = 1 + offset), not from the other runtime.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { shapeSamplerVoice, movedNote } from '../voice-sampler.mjs';
import { readSampler } from '../voice-sampler-patch.mjs';
import { sectionsOfText } from '../effect-sections.mjs';
import { readFileSync } from 'node:fs';
import { sameSamples } from './sample-compare.mjs';
import { EXACT } from '../sample-math.mjs';   // the engine's maths, as the C# twins play

const specs = JSON.parse(readFileSync(new URL('../../../spec/templates/sampler.json', import.meta.url), 'utf8')).sections;
const lfo = readSampler('s', sectionsOfText('lfo 1 { shape sine  rate 5 }\nmod 1 { from lfo1  to amp.level }'), specs, 120, 4, EXACT).voice.lfos[0];
const slot = (source, destination, amount) => ({ source, destination, amount, curve: 'linear', via: '', smoothMs: 0, table: null, stepCc: 0 });
const spec = (...mods) => ({ filters: [], envelopes: new Array(8).fill(null), lfos: [lfo, ...new Array(7).fill(null)], mods, shaper: null });
const shape = (s) => shapeSamplerVoice(new Int16Array(4000).fill(16000), s, 8000, 60, 100, Number.MAX_SAFE_INTEGER, 0, 120, 4, 0, false, 0, {}, null, EXACT);

test('an lfo at depth zero moves nothing from the second frame on', () => {
  const moving = shape(spec(slot('lfo1', 'amp.level', 0.25)));
  assert.ok(Math.max(...moving) - Math.min(...moving) > 10000, 'the LFO alone moves the level');
  const still = shape(spec(slot('lfo1', 'amp.level', 0.25), slot('constant', 'lfo1.depth', -1)));
  for (let i = 1; i < still.length; i++) assert.equal(still[i], 16000, `frame ${i}`);
});

test('an lfo at half depth moves half as far (a source is clipped at 1, so a depth above 1 cannot double it)', () => {
  const once = shape(spec(slot('lfo1', 'amp.level', 0.1))), half = shape(spec(slot('lfo1', 'amp.level', 0.1), slot('constant', 'lfo1.depth', -0.5)));
  for (let i = 1; i < once.length; i += 97) {
    const db1 = 20 * Math.log10(once[i] / 16000), db2 = 20 * Math.log10(half[i] / 16000);
    assert.ok(Math.abs(db2 - 0.5 * db1) < 0.01, `frame ${i}: ${db1} and ${db2}`);
  }
});

test('a slot opens a shaper written at mix 0 as far as the shaper written at that mix, and needs a shaper section', () => {
  const read = (text) => readSampler('s', sectionsOfText(text), specs, 120, 4, EXACT).voice;
  const opened = read('shaper { type soft  drive 12 dB  mix 0 % }\nmod 1 { from constant  to shaper.mix  amount 100 % }');
  const written = read('shaper { type soft  drive 12 dB  mix 100 % }');
  const wave = Int16Array.from({ length: 4000 }, (_, i) => Math.round(20000 * Math.sin(i / 7)));
  const run = (s) => shapeSamplerVoice(wave, s, 8000, 60, 100, Number.MAX_SAFE_INTEGER, 0, 120, 4, 0, false, 0, {}, null, EXACT);
  const a = run(opened), b = run(written), dry = run(read('shaper { type soft  drive 12 dB  mix 0 % }'));
  assert.notDeepEqual(Array.from(dry.slice(10, 400)), Array.from(b.slice(10, 400)), 'the written shaper changes the sound');
  sameSamples(Array.from(a.slice(10)), Array.from(b.slice(10)));
  const moved = run(read('shaper { type soft  drive 12 dB  mix 100 % }\nmod 1 { from constant  to shaper.drive  amount -50 % }'));
  assert.notDeepEqual(Array.from(moved.slice(10, 400)), Array.from(b.slice(10, 400)), 'the drive moves');
  assert.throws(() => read('mod 1 { from constant  to shaper.mix  amount 100 % }'), /shaper\.mix/);
});

test('formant keep is opt-in, and it keeps the length and the ringing of a voice while the pulses move up', () => {
  const read = (text) => readSampler('s', sectionsOfText(text), specs, 120, 4, EXACT);
  assert.equal(read('tracking { tune 30 cents }').keepFormants, false);
  assert.equal(read('tracking { formant move }').keepFormants, false);
  assert.equal(read('tracking { formant keep }').keepFormants, true);
  // a pulse train at 200 Hz through a resonance at 1500 Hz (twin of SamplerTwoTwinTests.Psola_keeps_the_length_and_the_formant_of_a_pulse_train)
  const rate = 44100, voice = new Int16Array(rate / 2), w = 2 * Math.PI * 1500 / rate, rr = 0.995;
  let y1 = 0, y2 = 0;
  for (let i = 0; i < voice.length; i++) {
    const y = (i % (rate / 200) === 0 ? 6000 : 0) + 2 * rr * Math.cos(w) * y1 - rr * rr * y2;
    y2 = y1; y1 = y; voice[i] = Math.max(-32768, Math.min(32767, Math.round(y)));
  }
  const crossings = (x) => { let n = 0; for (let i = 1; i < x.length; i++) if ((x[i - 1] < 0) !== (x[i] < 0)) n++; return n / x.length; };
  const kept = movedNote(voice, 700, true, rate), moved = movedNote(voice, 700, false, rate);
  assert.equal(kept.length, voice.length);
  const ratio = (x) => crossings(x.subarray(4410, 17640)) / crossings(voice.subarray(4410, 17640));
  assert.ok(Math.abs(ratio(kept) - 1) < 0.1, `kept ${ratio(kept)}`);
  assert.ok(ratio(moved) > 1.3, `moved ${ratio(moved)}`);
});
