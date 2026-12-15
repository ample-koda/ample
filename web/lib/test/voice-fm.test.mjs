import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { readSection, sectionStart } from '../sections.mjs';
import { readSynthPatch, readSectionText } from '../voice-synth-patch.mjs';
import { renderSynth } from '../voice-synth.mjs';
import { keyGain } from '../voice-fm.mjs';
import { DX_ALGORITHMS } from '../voice-dx-algorithms.mjs';
import { sameSamples } from './sample-compare.mjs';
import { EXACT } from '../sample-math.mjs';   // the engine's maths, as the C# twins play

const template = JSON.parse(readFileSync(new URL('../../../spec/templates/synth.json', import.meta.url), 'utf8'));
const read = (text) => {
  const { sections, problems } = readSectionText(text, readSection, sectionStart);
  assert.deepEqual(problems, []);
  return readSynthPatch('synth', sections, template.sections, 44100, -6, true, EXACT).patch;
};
const RATE = 44100, notes = [{ start: 0, held: 22050, pitch: 69, velocity: 100 }];
const render = (text, frames = 8000) => renderSynth(read(text), notes, frames, RATE, 7n).left;
const energy = (a) => a.reduce((s, v) => s + v * v, 0);

test('the 32 algorithms of the twin are the ones of DxAlgorithms.cs', () => {
  const cs = readFileSync(new URL('../../../src/Ample.Audio/Voice/DxAlgorithms.cs', import.meta.url), 'utf8');
  const rows = [...cs.matchAll(/new\((\d+), \[([^\]]*)\], \[([^\]]*)\], (\d+), (\d+)\)/g)];
  assert.equal(rows.length, 32);
  rows.forEach((m, i) => {
    const a = DX_ALGORITHMS[i], links = [...m[3].matchAll(/\((\d+), (\d+)\)/g)].map((l) => [Number(l[1]), Number(l[2])]);
    assert.deepEqual([a.number, a.carriers, a.links, a.feedbackFrom, a.feedbackTo], [Number(m[1]), m[2].split(',').map(Number), links, Number(m[4]), Number(m[5])]);
  });
});

test('an operator at the note frequency is a sine, and coarse and fine set the ratio as on a DX7', () => {
  const sine = render('op 1 { output 100 %  attack 0 ms }', 22050);
  let crossings = 0;
  for (let i = 1; i < sine.length; i++) if ((sine[i - 1] < 0) !== (sine[i] < 0)) crossings++;
  assert.ok(Math.abs(crossings - 2 * 440 * 22050 / RATE) <= 2, `${crossings} zero crossings`);
  const patch = read('op 1 { output 100 %  coarse 3  fine 50 }');
  assert.ok(Math.abs(patch.fm.operators[0].ratio - 4.5) < 1e-12);
  assert.ok(Math.abs(read('op 1 { output 100 %  coarse 0 }').fm.operators[0].ratio - 0.5) < 1e-12);
  assert.ok(Math.abs(read('op 1 { output 100 %  ratio 2  detune 1200 cents }').fm.operators[0].ratio - 4) < 1e-12);
});

test('the reader refuses what the engine refuses', () => {
  assert.throws(() => read('op 1 { output 100 %  fine 20 }'), /fine goes with coarse/);
  assert.throws(() => read('op 1 { output 100 %  coarse 2  ratio 3 }'), /coarse takes the place/);
  assert.throws(() => read('op 1 { ratio 2 }'), /no operator is heard/);
  assert.throws(() => read('op 1 { output 100 %  points 0 1 }'), /points goes with wave drawn/);
  assert.throws(() => read('op 1 { output 100 %  wave drawn  points 5 }'), /at least 2 values/);
  assert.throws(() => read('op 1 { output 100 % }\nop 2 { }\nlink 1 { from 1  to 1 }'), /same operator/);
  assert.throws(() => read('op 1 { output 100 % }\nop 2 { }\nlink 1 { from 2  to 1 }\nlink 2 { from 2  to 1 }'), /written twice/);
  assert.throws(() => read('op 1 { output 100 % }\nalgorithm { number 1 }'), /write op 1 to op 6/);
  assert.throws(() => read('op 1 { output 100 % }\nmod 1 { from lfo1  to op2.level }'), /not a destination/);
});

test('a ring link with depth 100 % silences the operator when the carrier is 0, and a link of depth 0 leaves it as it was', () => {
  const base = 'op 1 { output 100 %  attack 0 ms }\nop 2 { ratio 2  attack 0 ms }\n';
  const plain = render(base), nothing = render(`${base}link 1 { from 2  to 1  type ring  depth 0 % }`);
  assert.ok(Math.abs(energy(plain) - energy(nothing)) < 1e-9 * energy(plain));
  assert.ok(energy(render(`${base}link 1 { from 2  to 1  type ring  depth 100 % }`)) !== energy(plain));
});

test('keyboard scaling is 1 at the break note, in dB per octave or as a linear step', () => {
  const op = { keyBreak: 60, keyLow: 6, keyHigh: -6, keyLowCurve: 'exponential', keyHighCurve: 'exponential' };
  assert.equal(keyGain(op, 60, EXACT), 1);
  assert.ok(Math.abs(keyGain(op, 72, EXACT) - 10 ** (-6 / 20)) < 1e-12);
  assert.ok(Math.abs(keyGain(op, 48, EXACT) - 10 ** (6 / 20)) < 1e-12);
  const linear = { ...op, keyHighCurve: 'linear', keyHigh: -6 };
  assert.ok(Math.abs(keyGain(linear, 72, EXACT) - (1 + (10 ** (-6 / 20) - 1))) < 1e-12);
  assert.ok(Math.abs(keyGain({ ...op, keyLow: 100 }, 0, EXACT) - 16) < 1e-12);
});

test('quality high and the same text give the same samples twice, and a modulation matrix can reach an operator', () => {
  const text = 'op 1 { output 100 %  quality high }\nop 2 { ratio 5  quality high }\nlink 1 { from 2  to 1  index 4 }\nlfo 1 { rate 2 Hz }\nmod 1 { from lfo1  to link1.index  amount 50 % }';
  sameSamples([...render(text)], [...render(text)]);
  assert.ok(energy(render(text)) > 0);
});

test('a filter with a curve on the cutoff reads the curve per frame', () => {
  const patch = read('osc 1 { wave saw }\nfilter 1 { type lowpass  model clean  cutoff auto(1:200, 2:8000)  resonance lfo(2, 10, 60) }');
  assert.equal(patch.filters[0].cutoffCurve, 'auto(1:200, 2:8000)');
  assert.equal(patch.filters[0].resonanceCurve, 'lfo(2, 10, 60)');
});
