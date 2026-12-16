// The synth 2.0 preview renders its voice chains in several workers (renderSynth2InParts): the chains are added in the order of one render, so every sample
// is the same as renderSynth2Channels, for any number of parts, with a pre-roll, ties, a mod, unison, noise and a silent release cut.
import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { clipNoteEvents } from '../preview-note-sources.mjs';
import { renderSynth2Channels, renderSynth2InParts, renderSynth2Chains, synth2Workers } from '../clientside-synth2.mjs';

const template = JSON.parse(readFileSync(new URL('../../../spec/templates/synth.json', import.meta.url), 'utf8'));
const patches = {
  pad: '  osc 1 { wave saw  unison { voices 3  detune 12 cents  spread 80 % } }\n  filter 1 { type lowpass  cutoff 1400 Hz  resonance 20 % }\n'
    + '  amp { attack 50 ms  decay 300 ms  sustain 80 %  release 300 ms }\n  lfo 1 { shape sine  rate 0.5 Hz }\n  mod 1 { from lfo1  to filter1.cutoff  amount 8 % }\n',
  noise: '  osc 1 { wave white }\n  filter 1 { type highpass  cutoff 3000 Hz }\n  amp { attack 0 ms  decay 60 ms  sustain 0 %  release 30 ms }\n',
  high: '  osc 1 { wave saw  quality high }\n  osc 2 { wave square  tune -12  level -6 dB }\n  filter 1 { type lowpass  model ladder  cutoff 500 Hz  resonance 30 % }\n'
    + '  amp { attack 2 ms  decay 120 ms  sustain 70 %  release 80 ms }\n',
};
const notes = clipNoteEvents('"1:0:4:57:76 1:0:4:60:76 1:2:1:64:90 2:0:4:55:76;tie=1 3:0:2:55:76;tie=1 2:1:0.5:67:100 2:3:0.5:69:80 3:0:1:72:90 3:2:0.75:64:96 4:0:0.4:60:90"');
const bytes = (out) => Buffer.concat([Buffer.from(out.left.buffer), Buffer.from(out.right.buffer)]);

for (const [name, body] of Object.entries(patches)) {
  const lines = `composition "s" { ample 1  tempo 110 }\n\nsynth lead {\n  gain -6 dB\n${body}}\n`.split('\n');
  const args = { lines, header: 2, block: 'lead', specs: template.sections, notes, rate: 8000, beatsPerBar: 4, bpm: 110, samplesPerBar: Math.floor(4 * 60 * 8000 * 1000 / 110000) };
  for (const [firstBar, bars] of [[1, 5], [3, 2]]) {
    test(`${name}, bars ${firstBar}-${firstBar + bars - 1}: a render in 1 to 5 parts has the samples of one render`, async () => {
      const one = renderSynth2Channels({ ...args, firstBar, bars });
      assert.ok(one.left.some((v) => v !== 0), 'the render is not silent');
      for (let count = 1; count <= 5; count++) {
        const parts = await renderSynth2InParts({ ...args, firstBar, bars }, count, async (partArgs) => renderSynth2Chains(partArgs));
        assert.ok(bytes(parts).equals(bytes(one)), `${count} parts`);
      }
    });
  }
}

test('the workers: one core is left to the page, at most four', () => {
  assert.deepEqual([0, 1, 2, 3, 4, 8, 32].map((cores) => synth2Workers(cores)), [1, 1, 1, 2, 3, 4, 4]);
});

test('renderSynth in parts: the Float64 sum of the chains is the one render, also with many overlapping voices', async () => {
  const { renderSynth, mixSynthChains } = await import('../voice-synth.mjs');
  const { readSynthPatch, readSectionText } = await import('../voice-synth-patch.mjs');
  const { readSection, sectionStart } = await import('../sections.mjs');
  const { sections } = readSectionText(patches.pad, readSection, sectionStart);
  const { EXACT } = await import('../sample-math.mjs');
  const patch = readSynthPatch('lead', sections, template.sections, 8000, -6, false, EXACT).patch;
  const chord = Array.from({ length: 24 }, (_, i) => ({ start: (i % 6) * 700, held: 6000 + (i % 5) * 300, pitch: 48 + i, velocity: 60 + i }));
  const one = renderSynth(patch, chord, 20000, 8000, 7n, { bpm: 110 });
  for (let count = 2; count <= 5; count++) {
    const parts = Array.from({ length: count }, (_, index) => renderSynth(patch, chord, 20000, 8000, 7n, { bpm: 110, part: { index, count } }));
    assert.ok(bytes(mixSynthChains(parts, 20000)).equals(bytes(one)), `${count} parts`);
  }
});
