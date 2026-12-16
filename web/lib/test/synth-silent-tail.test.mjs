// A synth 2.0 voice stops AUDIBLE_MARGIN frames after its amp level stays 0 (the rest adds 0). The oversampled oscillators and FM operators look ahead, so
// the margin must cover that: with a pitch that moves up to the end, a margin of DECIMATION_PAD frames (15) has the bytes of a render of every frame,
// one frame less does not, and AUDIBLE_MARGIN (256) is at least that.
// The release level of the amp envelope is kept per gate and start level: two notes with other gates get their own release.
import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { renderSynth, AUDIBLE_MARGIN } from '../voice-synth.mjs';
import { readSynthPatch, readSectionText } from '../voice-synth-patch.mjs';
import { readSection, sectionStart } from '../sections.mjs';
import { envelopeLevel } from '../voice-core.mjs';
import { DECIMATION_PAD } from '../voice-oscillators.mjs';
import { EXACT } from '../sample-math.mjs';   // the engine's maths, as the C# twins play

const template = JSON.parse(readFileSync(new URL('../../../spec/templates/synth.json', import.meta.url), 'utf8'));
const RATE = 8000, FRAMES = 12000;
const patchOf = (text) => readSynthPatch('lead', readSectionText(text, readSection, sectionStart).sections, template.sections, RATE, -6, false, EXACT).patch;
const wobble = 'lfo 1 { shape saw-up  rate 37 Hz }\nmod 1 { from lfo1  to amp.pitch  amount 20 % }\namp { attack 1 ms  decay 50 ms  sustain 80 %  release 20 ms  release-curve linear }';
const PATCHES = {
  'oscillator, quality high': `osc 1 { wave saw  quality high }\n${wobble}`,
  'FM operators, quality high': `op 1 { wave sine  ratio 1  output 100 %  quality high }\nop 2 { wave sine  ratio 3  quality high }\nlink 1 { from 2  to 1  index 4 }\n${wobble}`,
};
const notes = [{ start: 100, held: 2000, pitch: 60, velocity: 100 }, { start: 3000, held: 1500, pitch: 67, velocity: 90 }, { start: 3200, held: 4000, pitch: 64, velocity: 70 }];
const bytes = (out) => Buffer.concat([Buffer.from(out.left.buffer), Buffer.from(out.right.buffer)]);
const render = (patch, audibleMargin) => bytes(renderSynth(patch, notes, FRAMES, RATE, 7n, { bpm: 120, audibleMargin }));

for (const [name, text] of Object.entries(PATCHES)) {
  test(`${name}: the silent tail cut gives the bytes of a render to the end of every voice, and a smaller margin does not`, () => {
    const patch = patchOf(text), full = render(patch, Infinity);
    assert.ok(AUDIBLE_MARGIN >= DECIMATION_PAD, `AUDIBLE_MARGIN ${AUDIBLE_MARGIN} covers the look-ahead of ${DECIMATION_PAD} frames`);
    assert.ok(render(patch, undefined).equals(full), `margin ${AUDIBLE_MARGIN}`);
    assert.ok(render(patch, DECIMATION_PAD).equals(full), `margin ${DECIMATION_PAD}`);
    for (const smaller of [0, 8, DECIMATION_PAD - 1]) assert.ok(!render(patch, smaller).equals(full), `margin ${smaller} must differ (the case looks ahead)`);
  });
}

test('the release of the amp envelope starts from the level at its own gate and start level', () => {
  const env = { attack: 100, decay: 200, sustain: 0.5, release: 50 };
  const fresh = (...args) => envelopeLevel({ ...env }, ...args, EXACT);   // a new object: nothing kept from an earlier call
  // frames inside the release (release 50 ms is 400 frames at 8 kHz): the gate in the attack, the decay and the sustain, and two start levels
  const cases = [[900, 0], [200, 0], [1500, 0], [500, 0.3], [500, 0.6], [900, 0]];
  for (const [gate, start] of cases) {
    const got = envelopeLevel(env, gate + 100, gate, RATE, 100, 60, start, EXACT);
    assert.ok(got > 0, `gate ${gate}: inside the release`);
    assert.equal(got, fresh(gate + 100, gate, RATE, 100, 60, start), `gate ${gate}, start ${start}`);
  }
});
