// #1813: a range render of a synth 2.0 is the same bars of a render from bar 1. The engine builds an instrument's take from bar 1 (BuildEngine: an instrument is not
// arranged, so its take starts at bar 1) and the range is cut from it, so a note that starts before the range and is still held or releasing in it is heard there.
import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { renderSynth2Channels } from '../clientside-synth2.mjs';

const template = JSON.parse(readFileSync(new URL('../../../spec/templates/synth.json', import.meta.url), 'utf8'));
const song = 'composition "s" { ample 1  tempo 120 }\n\nsynth lead {\n  gain -6 dB\n  osc 1 { wave saw }\n  amp { attack 5 ms  decay 100 ms  sustain 60 %  release 400 ms }\n'
  + '  filter 1 { type lowpass  cutoff 1200 Hz }\n  lfo 1 { shape sine  rate 3 Hz }\n  mod 1 { from lfo1  to filter1.cutoff  amount 20 % }\n}\n';
const lines = song.split('\n'), header = 2, rate = 8000, samplesPerBar = 16000;
const render = (notes, firstBar, bars) => renderSynth2Channels({
  lines, header, block: 'lead', specs: template.sections, notes, rate, firstBar, bars, samplesPerBar, beatsPerBar: 4, bpm: 120,
});
const peak = (a, from = 0, to = a.length) => a.subarray(from, to).reduce((m, v) => Math.max(m, Math.abs(v)), 0);

const cases = {
  // the release of a note that ends just before the range rings into it
  'release tail': [{ bar: 1, beat: 3, beats: 0.9, pitch: 57, velocity: 100 }, { bar: 3, beat: 1, beats: 1, pitch: 64, velocity: 90 }],
  // a note of a MIDI file that is held over the bar line (midiSourceEvents does not cut it) sounds on in the range
  'held over the start': [{ bar: 1, beat: 2, beats: 6, pitch: 60, velocity: 100 }, { bar: 2, beat: 2, beats: 1, pitch: 67, velocity: 80 }],
  // a note that ends long before the range is not heard, and the render still starts at the range
  'nothing before': [{ bar: 1, beat: 0, beats: 0.5, pitch: 48, velocity: 100 }, { bar: 3, beat: 0, beats: 2, pitch: 55, velocity: 100 }],
};

for (const [name, notes] of Object.entries(cases)) {
  test(`a range render is the same bars of the whole render: ${name}`, () => {
    const whole = render(notes, 1, 3), range = render(notes, 2, 2);
    assert.equal(range.left.length, 2 * samplesPerBar);
    let worst = 0;
    for (let i = 0; i < range.left.length; i++) {
      worst = Math.max(worst, Math.abs(range.left[i] - whole.left[i + samplesPerBar]), Math.abs(range.right[i] - whole.right[i + samplesPerBar]));
    }
    assert.ok(worst < 1e-6, `largest difference ${worst}`);
  });
}

test('the tail of a note before the range is heard at the start of the range', () => {
  const range = render(cases['release tail'], 2, 1);
  assert.ok(peak(range.left, 0, 400) > 0.01, 'the release rings into bar 2');
});
