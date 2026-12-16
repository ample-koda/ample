// #2018 review: delay llama and sampler 2.0 ranges with no note before them. The llama's random numbers and vibrato run from the first frame of the take, and a
// free LFO of a sampler reads the note's frame in the take, so a range that started its render at the range differed from the same bars of the take.
import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { renderLlamaRange } from '../clientside-delay-llama.mjs';
import { renderSampler2Channels } from '../clientside-sampler-two.mjs';

const rate = 8000, bar = 16000;
const only = [{ bar: 3, beat: 1, beats: 2, pitch: 62, velocity: 100 }, { bar: 4, beat: 0, beats: 1, pitch: 65, velocity: 90 }];
const difference = (render) => {
  const whole = render(1, 4), range = render(3, 2);
  let most = 0;
  for (let c = 0; c < 2; c++) for (let i = 0; i < range[c].length; i++) most = Math.max(most, Math.abs(range[c][i] - whole[c][i + 2 * bar]));
  return most;
};

test('delay llama: a range with no note before it is the same bars of the take', () => {
  for (const params of [{ release: '200 ms' }, { release: '200 ms', vibrato: '50', unison: '3' }]) {
    assert.equal(difference((f, b) => { const out = renderLlamaRange(only, params, rate, f, b, bar, 1, Infinity, 3); return [out.left, out.right]; }), 0, JSON.stringify(params));
  }
});

test('delay llama: a range past the cap is refused before it renders', () => {
  assert.throws(() => renderLlamaRange(only, {}, rate, 30, 1, bar, 1, 24), /29 bars into the take/);
});

const specs = JSON.parse(readFileSync(new URL('../../../spec/templates/sampler.json', import.meta.url), 'utf8')).sections;
const wav = (values) => {
  const bytes = new Uint8Array(44 + values.length * 2), view = new DataView(bytes.buffer), put = (at, t) => [...t].forEach((c, i) => { bytes[at + i] = c.charCodeAt(0); });
  put(0, 'RIFF'); view.setUint32(4, 36 + values.length * 2, true); put(8, 'WAVEfmt '); view.setUint32(16, 16, true); view.setUint16(20, 1, true); view.setUint16(22, 1, true);
  view.setUint32(24, rate, true); view.setUint32(28, rate * 2, true); view.setUint16(32, 2, true); view.setUint16(34, 16, true); put(36, 'data'); view.setUint32(40, values.length * 2, true);
  values.forEach((v, i) => view.setInt16(44 + i * 2, Math.round(v * 20000), true));
  return bytes;
};
const files = { 'hit.wav': wav(Array.from({ length: 6000 }, (_, i) => Math.sin(i * 0.05) * (1 - i / 6000))) };
const sampler = (extra, more = {}) => (f, b) => {
  const out = renderSampler2Channels({ lines: ['sampler fx {', '  file hit.wav', '  root 60', ...extra, '}'], header: 0, block: 'fx', specs, notes: only, files, rate,
    firstBar: f, bars: b, samplesPerBar: bar, beatsPerBar: 4, seed: 5n, ...more });
  return [out.left, out.right];
};

test('sampler 2.0: a free LFO in a range with no note before it reads the frame of the take', () => {
  // sample-hold at 2.7 Hz: the step a note starts in depends on its frame in the take
  assert.equal(difference(sampler(['  lfo 1 { shape sample-hold  rate 2.7 Hz  retrigger free }', '  mod 1 { from lfo1  to amp.pitch  amount 30 % }'])), 0);
  assert.equal(difference(sampler(['  lfo 1 { shape sine  rate 0.7 Hz  retrigger free }', '  mod 1 { from lfo1  to amp.pitch  amount 30 % }'])), 0);
});

test('sampler 2.0: random picks and note LFOs do not need a render from bar 1, a pre-roll past the cap is refused', () => {
  assert.equal(difference(sampler(['  filter 1 { cutoff 900 Hz }', '  mod 1 { from random  to filter1.cutoff  amount 50 % }'])), 0);
  const free = ['  lfo 1 { shape sine  rate 0.7 Hz  retrigger free }', '  mod 1 { from lfo1  to amp.pitch  amount 30 % }'];
  assert.throws(() => sampler(free, { maxPreRollBars: 1 })(3, 2), /2 bars before it/);
  assert.equal(sampler([], { maxPreRollBars: 1 })(3, 2)[0].length, 2 * bar);
});
