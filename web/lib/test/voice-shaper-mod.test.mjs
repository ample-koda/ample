import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { findModDestination, applyModDestination } from '../voice-modmatrix.mjs';
import { createShaper } from '../voice-shaper.mjs';
import { readSection, sectionStart } from '../sections.mjs';
import { readSynthPatch, readSectionText } from '../voice-synth-patch.mjs';
import { renderSynth } from '../voice-synth.mjs';
import { sameSamples } from './sample-compare.mjs';
import { EXACT } from '../sample-math.mjs';   // the engine's maths, as the C# twins play

// The shaper as a destination of the matrix (plan instrument-depth M6 and M8): shaper.drive, shaper.bias, shaper.mix.
// The C# side is Ample.Audio.Tests.WaveshaperModTests; both read spec-tests/voice-synth/cases.json for the rendered cases.
const template = JSON.parse(readFileSync(new URL('../../../spec/templates/synth.json', import.meta.url), 'utf8'));
const counts = { oscillators: 1, filters: 0, envelopes: 0, lfos: 0, operators: 0, links: 0 };

test('the shaper destinations exist only for a block with a shaper section', () => {
  for (const path of ['shaper.drive', 'shaper.bias', 'shaper.mix']) {
    assert.equal(findModDestination(path, counts), null, path);
    assert.ok(findModDestination(path, { ...counts, shaper: true }), path);
  }
  assert.equal(findModDestination('shaper1.drive', { ...counts, shaper: true }), null);
  assert.equal(findModDestination('shaper.steps', { ...counts, shaper: true }), null);
});

test('the ranges: drive 0 to 48 dB, bias -100 to 100 %, mix 0 to 100 %', () => {
  const c = { ...counts, shaper: true };
  assert.equal(applyModDestination(findModDestination('shaper.drive', c), 6, 0.5, EXACT), 30);
  assert.equal(applyModDestination(findModDestination('shaper.drive', c), 6, 1, EXACT), 48);
  assert.equal(applyModDestination(findModDestination('shaper.drive', c), 6, -1, EXACT), 0);
  assert.equal(applyModDestination(findModDestination('shaper.bias', c), 10, -0.25, EXACT), -15);
  assert.equal(applyModDestination(findModDestination('shaper.mix', c), 40, 0.25, EXACT), 65);
  assert.equal(applyModDestination(findModDestination('shaper.mix', c), 40, -1, EXACT), 0);
});

test('a slot to the shaper is refused without a shaper section', () => {
  const read = (text) => {
    const { sections } = readSectionText(text, readSection, sectionStart);
    return readSynthPatch('synth', sections, template.sections, 8000, -6, true, EXACT);
  };
  assert.throws(() => read('osc 1 { wave saw }\nlfo 1 { rate 2 Hz }\nmod 1 { from lfo1  to shaper.drive }'), /not a destination of this instrument/);
  assert.ok(read('osc 1 { wave saw }\nshaper { }\nlfo 1 { rate 2 Hz }\nmod 1 { from lfo1  to shaper.drive }').patch.shaper);
});

test('the shaper with its own values given as moved values gives the same samples as without', () => {
  for (const type of ['soft', 'hard', 'fold', 'tube', 'asym', 'bits', 'rate', 'quantise']) {
    const spec = { type, driveDb: 9, bias: 12, mix: 70, after: false, bits: 5, downsample: 3, steps: 9, quality: 'normal' };
    const a = createShaper(spec, EXACT), b = createShaper(spec, EXACT);
    for (let i = 0; i < 400; i++) {
      const x = Math.sin(i * 0.13) * 0.9;
      assert.equal(b(x, 9, 12, 70), a(x), `${type} ${i}`);
    }
  }
});

test('moved values: mix 0 lets the input through, and drive and bias change the output by hand-worked numbers', () => {
  const spec = { type: 'hard', driveDb: 0, bias: 0, mix: 100, after: false, bits: 8, downsample: 1, steps: 8, quality: 'draft' };
  const w = createShaper(spec, EXACT);
  assert.equal(w(0.3, 0, 0, 0), 0.3);
  // drive 20 dB: gain 10, 0.3 * 10 = 3 clips to 1
  assert.equal(w(0.3, 20, 0, 100), 1);
  // bias 50 %: hard(0.2 + 0.5) - hard(0.5) = 0.2
  assert.ok(Math.abs(w(0.2, 0, 50, 100) - 0.2) < 1e-12);
  // half mix: 0.5 * 0.9 + 0.5 * hard(9) = 0.95
  assert.ok(Math.abs(w(0.9, 20, 0, 50) - 0.95) < 1e-12);
});

test('a slot on the shaper mix changes the render, a slot of 0 % leaves it as without the slot', () => {
  const render = (text) => {
    const { sections } = readSectionText(text, readSection, sectionStart);
    const { patch } = readSynthPatch('synth', sections, template.sections, 8000, -6, true, EXACT);
    return renderSynth(patch, [{ start: 0, held: 3000, pitch: 60, velocity: 100 }], 4000, 8000, 7n, { bpm: 120, beatsPerBar: 4, songStart: 0 }).left;
  };
  const plain = render('osc 1 { wave saw }\nshaper { type soft  drive 12 dB  mix 50 % }\nlfo 1 { rate 2 Hz }');
  const zero = render('osc 1 { wave saw }\nshaper { type soft  drive 12 dB  mix 50 % }\nlfo 1 { rate 2 Hz }\nmod 1 { from lfo1  to shaper.mix  amount 0 % }');
  const moved = render('osc 1 { wave saw }\nshaper { type soft  drive 12 dB  mix 50 % }\nlfo 1 { rate 2 Hz }\nmod 1 { from lfo1  to shaper.mix  amount 50 % }');
  sameSamples(Array.from(zero), Array.from(plain));
  assert.notDeepEqual(Array.from(moved), Array.from(plain));
});
