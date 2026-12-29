// FreePhase (FreePhase.cs, FreePhaseTests in C#): a free LFO counts from the song's first bar, so a clip that begins in bar 4 meets it a few bars on; the older word counts from the block.
// 120 BPM at 8000 Hz: a bar is 2 s, bar 4 starts at 6 s. The LFO of 0.1 Hz has run 0.6 of a cycle there; it drives amp.level by 25 % of 48 dB = 12 dB times its value.
// 0.5 s into the note: new 0.65 cycles, sin = -0.8090 (-9.708 dB); from the block 0.05 cycles, sin = 0.3090 (+3.708 dB); the ratio of the levels is 0.2133.
import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { renderSynth2Channels } from '../clientside-synth2.mjs';
import { renderSampler2Channels } from '../clientside-sampler-two.mjs';
import { SOUND_LEGACY, freePhaseBar } from '../sound-words.mjs';
import { sameSamples } from './sample-compare.mjs';

const synthSpecs = JSON.parse(readFileSync(new URL('../../../spec/templates/synth.json', import.meta.url), 'utf8')).sections;
const samplerSpecs = JSON.parse(readFileSync(new URL('../../../spec/templates/sampler.json', import.meta.url), 'utf8')).sections;
const rate = 8000, samplesPerBar = 16000;
const amplitude = (cycles) => 10 ** (12 * Math.sin(2 * Math.PI * cycles) / 20);
const wanted = amplitude(0.65) / amplitude(0.05);
const level = (a, from = 6) => a.subarray(from * rate + 4000 - 80, from * rate + 4000 + 80).reduce((m, v) => Math.max(m, Math.abs(v)), 0);   // 160 frames, 0.5 s into the note
const modulation = ['  lfo 1 { shape sine  rate 0.1 Hz  retrigger free }', '  mod 1 { from lfo1  to amp.level  amount 25 % }'];
const noteAt = (bar) => [{ bar, beat: 0, beats: 4, pitch: 45, velocity: 100 }];

const synth = (word = '', ample = 4, origin = 4) => {
  const bar = origin;
  const lines = [`composition "s" { ample ${ample}  tempo 120 }`, '', 'synth lead {', ...(word ? [`  free-phase ${word}`] : []), '  osc 1 { wave sine }', ...modulation, '}'];
  return renderSynth2Channels({ lines, header: 2, block: 'lead', specs: synthSpecs, notes: noteAt(bar), rate, firstBar: 1, bars: 5, samplesPerBar, beatsPerBar: 4, bpm: 120, origin }).left;
};

const tone = Uint8Array.from((() => {
  const values = Array.from({ length: 8 * rate }, (_, i) => Math.round(Math.sin(i * 2 * Math.PI * 110 / rate) * 12000));
  const bytes = new Uint8Array(44 + values.length * 2), view = new DataView(bytes.buffer), put = (at, t) => [...t].forEach((c, i) => { bytes[at + i] = c.charCodeAt(0); });
  put(0, 'RIFF'); view.setUint32(4, 36 + values.length * 2, true); put(8, 'WAVEfmt '); view.setUint32(16, 16, true); view.setUint16(20, 1, true); view.setUint16(22, 1, true);
  view.setUint32(24, rate, true); view.setUint32(28, rate * 2, true); view.setUint16(32, 2, true); view.setUint16(34, 16, true); put(36, 'data'); view.setUint32(40, values.length * 2, true);
  values.forEach((v, i) => view.setInt16(44 + i * 2, v, true));
  return bytes;
})());

const sampler = (word = '', ample = 4, origin = 4) => {
  const bar = origin;
  const lines = [`composition "s" { ample ${ample}  tempo 120 }`, '', 'sampler fx {', ...(word ? [`  free-phase ${word}`] : []), '  file tone.wav', '  root 45', '  mode hold', ...modulation, '}'];
  return renderSampler2Channels({
    lines, header: 2, block: 'fx', specs: samplerSpecs, notes: noteAt(bar), files: { 'tone.wav': tone }, rate, firstBar: 1, bars: 5, samplesPerBar, beatsPerBar: 4, origin,
  }).left;
};

test('the bar a free phase counts from: the song, or with the older word the block', () => {
  assert.equal(freePhaseBar({}, 4, 4), 1);
  assert.equal(freePhaseBar({ 'free-phase': SOUND_LEGACY }, 4, 4), 4);
  assert.equal(freePhaseBar({ 'free-phase': 'song' }, 3, 4), 1);
  assert.equal(freePhaseBar({}, 3, 4), 4, 'a song of ample 3 without the word counts from the block');
  assert.equal(freePhaseBar({}, 3, 1), 1);
});

for (const [name, render] of [['synth', synth], ['sampler', sampler]]) {
  test(`a ${name} in a clip in bar 4 has the free LFO of the song`, () => {
    assert.ok(Math.abs(wanted - 0.2133) < 0.0005, `worked out ${wanted}`);
    const now = level(render()), old = level(render(SOUND_LEGACY));
    assert.ok(old > 0 && now > 0);
    assert.ok(Math.abs(now / old - wanted) < wanted * 0.03, `ratio ${now / old}, wanted ${wanted}`);
  });

  test(`a ${name} of ample 3 keeps the count from the block, with the word and without it`, () => {
    sameSamples(render(undefined, 3), render(SOUND_LEGACY));
    // the old count does not know where the clip is: the clip in bar 4 (6 s) sounds as the clip in bar 1
    assert.ok(Math.abs(level(render(SOUND_LEGACY, 4, 4), 6) - level(render(SOUND_LEGACY, 4, 1), 0)) <= 1);
  });

  test(`a ${name} that begins in bar 1 is the same with both words`, () => {
    sameSamples(render(undefined, 4, 1), render(SOUND_LEGACY, 4, 1));
    assert.ok(level(render(undefined, 4, 1), 0) > 0);
  });
}
