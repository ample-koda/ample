// PulseOffset (PulseOffset.cs, PulseOffsetTests in C#): a pulse of 22 % is high for 0.22 of a cycle and low for 0.78, so its average is -0.56. From ample 4 on it is heard without it.
import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { renderSynth2Channels } from '../clientside-synth2.mjs';
import { SOUND_LEGACY, pulseIsCentred } from '../sound-words.mjs';

const specs = JSON.parse(readFileSync(new URL('../../../spec/templates/synth.json', import.meta.url), 'utf8')).sections;
const rate = 44100;
const OSC = ['  osc 1 { wave pulse  pulse-width 22 % }'];
const FM = ['  op 1 { wave pulse  pulse-width 22 %  output 100 % }', '  op 2 { output 0 % }'];
const MOVING = ['  osc 1 { wave pulse  pulse-width 30 % }', '  lfo 1 { shape sine  rate 1 Hz }', '  mod 1 { from lfo1  to osc1.width  amount 40 % }'];
const render = (voice, word = '', ample = 4) => renderSynth2Channels({
  lines: [`composition "s" { ample ${ample}  tempo 120 }`, '', 'synth lead {', ...(word ? [`  pulse-offset ${word}`] : []), ...voice, '  amp { attack 1 ms  sustain 100 %  release 10 ms }', '}'],
  header: 2, block: 'lead', specs, notes: [{ bar: 1, beat: 0, beats: 3, pitch: 69, velocity: 100 }], rate, firstBar: 1, bars: 1, samplesPerBar: 2 * rate, beatsPerBar: 4, bpm: 120,
}).left;
const average = (take, from) => {
  const part = take.subarray(from, from + 4410);   // 44 cycles of the A of 440 Hz
  return part.reduce((s, v) => s + v, 0) / part.length / ((part.reduce((m, v) => Math.max(m, v), -9) - part.reduce((m, v) => Math.min(m, v), 9)) / 2);
};

test('a pulse is heard around zero, and the older word or an older song keeps its offset', () => {
  for (const voice of [OSC, FM]) {
    assert.ok(Math.abs(average(render(voice), 22050)) < 0.01);
    for (const old of [render(voice, SOUND_LEGACY), render(voice, '', 3)]) assert.ok(Math.abs(average(old, 22050) + 0.56) < 0.08);
  }
});

test('a width that moves leaves no offset at any moment', () => {
  const now = render(MOVING);
  for (let i = 1; i <= 12; i++) assert.ok(Math.abs(average(now, i * 4410)) < 0.02, `at ${i / 10} s`);
});

test('the line of the block decides, else the version of the song', () => {
  assert.equal(pulseIsCentred({}, 4), true);
  assert.equal(pulseIsCentred({}, 3), false);
  assert.equal(pulseIsCentred({ 'pulse-offset': SOUND_LEGACY }, 4), false);
  assert.equal(pulseIsCentred({ 'pulse-offset': 'none' }, 3), true);
});
