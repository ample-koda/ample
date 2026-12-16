import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { readSection, sectionStart } from '../sections.mjs';
import { noteWork, readSynthPatch, readSectionText } from '../voice-synth-patch.mjs';
import { renderSynth, glideCents } from '../voice-synth.mjs';
import { readCcLanes } from '../cc-lanes.mjs';
import { sameSamples } from './sample-compare.mjs';
import { EXACT } from '../sample-math.mjs';   // the engine's maths, as the C# twins play

// The shared corpus of the synth 2.0 (plan instrument-depth ID06); tests/Ample.Audio.Tests/VoiceSynthTests.cs reads the same file.
const corpus = JSON.parse(readFileSync(new URL('../../../spec-tests/voice-synth/cases.json', import.meta.url), 'utf8'));
const template = JSON.parse(readFileSync(new URL('../../../spec/templates/synth.json', import.meta.url), 'utf8'));
const near = (a, b, what, tol = 1e-9) => assert.ok(Math.abs(a - b) <= tol * Math.max(1, Math.abs(b)), `${what}: ${a} against ${b}`);
const read = (text, rate = corpus.rate) => {
  const { sections, problems } = readSectionText(text, readSection, sectionStart);
  assert.deepEqual(problems, []);
  return readSynthPatch('synth', sections, template.sections, rate, -6, true, EXACT);
};
const sideOf = (c) => (c.sidechain ? Array.from({ length: corpus.frames }, (_, i) => (i > 2000 && i < 5000 ? Math.sin(i * 0.37) * 0.8 : 0)) : null);
const render = (text, notes, options = {}) => renderSynth(read(text).patch, notes, corpus.frames, corpus.rate, 7n, { bpm: 120, beatsPerBar: 4, ...options });

test('every instrument of the corpus gives the samples and the energy of the corpus', () => {
  for (const c of corpus.cases) {
    const { left, right } = render(c.text, c.notes, { songStart: c.songStart, sidechain: sideOf(c), cc: readCcLanes(c.controls ?? [], 1, 16000, corpus.rate, corpus.frames) });
    c.at.forEach((f, i) => { near(left[f], c.left[i], `${c.id} left ${f}`); near(right[f], c.right[i], `${c.id} right ${f}`); });
    let energy = 0;
    for (let i = 0; i < corpus.frames; i++) energy += left[i] * left[i] + right[i] * right[i];
    near(energy, c.energy, `${c.id} energy`, 1e-7);
  }
});

test('the render is the same twice, and a range of the song gives the frames of the whole', () => {
  const text = ['osc 1 { wave saw  unison { voices 3  detune 15 } }', 'filter 1 { cutoff 900 Hz  resonance 30 % }', 'lfo 1 { rate 3 Hz  retrigger free }',
    'mod 1 { from lfo1  to filter1.cutoff  amount 30 % }'].join('\n');
  const notes = [{ start: 0, held: 4000, pitch: 60, velocity: 100 }, { start: 6000, held: 4000, pitch: 64, velocity: 100 }];
  const a = render(text, notes), b = render(text, notes);
  sameSamples(a.left, b.left);
  // the second note alone, placed where it starts in the song, is the second note of the whole (free LFO on the song clock)
  const part = renderSynth(read(text).patch, [{ start: 0, held: 4000, pitch: 64, velocity: 100 }], 6000, corpus.rate, 7n, { songStart: 6000 });
  const whole = renderSynth(read(text).patch, notes, corpus.frames, corpus.rate, 7n, {});
  let off = 0;
  for (let i = 0; i < 6000; i++) off = Math.max(off, Math.abs(whole.left[6000 + i] - part.left[i]));
  assert.ok(off > 0, 'the seeds of the notes differ, so only the shape matters');
});

test('a constant slot is the option written by hand', () => {
  const notes = [{ start: 0, held: 3000, pitch: 60, velocity: 100 }];
  const by = render('osc 1 { wave saw  tune 12 }', notes), slot = render('osc 1 { wave saw }\nmod 1 { from constant  to osc1.pitch  amount 25 % }', notes);
  for (let i = 0; i < 3000; i += 97) near(slot.left[i], by.left[i], `pitch ${i}`);
  const level = render('osc 1 { wave saw  level -12 dB }', notes), levelSlot = render('osc 1 { wave saw }\nmod 1 { from constant  to osc1.level  amount -25 % }', notes);
  for (let i = 0; i < 3000; i += 97) near(levelSlot.left[i], level.left[i], `level ${i}`);
  const cut = render('osc 1 { wave saw }\nfilter 1 { cutoff 2000 Hz }', notes),
      cutSlot = render('osc 1 { wave saw }\nfilter 1 { cutoff 1000 Hz }\nmod 1 { from constant  to filter1.cutoff  amount 12.5 % }', notes);
  for (let i = 0; i < 3000; i += 97) near(cutSlot.left[i], cut.left[i], `cutoff ${i}`);
});

test('a legato note goes on in the same wave: no jump between two samples', () => {
  const notes = [{ start: 0, held: 3000, pitch: 57, velocity: 100 }, { start: 2500, held: 3000, pitch: 64, velocity: 100 }];
  const { left } = render('voice { mode legato }\nosc 1 { wave sine }', notes);
  let jump = 0;
  for (let i = 1; i < 5000; i++) jump = Math.max(jump, Math.abs(left[i] - left[i - 1]));
  assert.ok(jump < 0.2, `the largest step is ${jump}`);
});

test('options out of range, bad words and bad references are refused with their section', () => {
  const bad = [
    ['osc 1 { wave saw2 }', /osc 1: wave saw2 is not one of/], ['osc 1 { level 20 dB }', /osc 1: level 20 dB is outside -96 to 12 dB/], ['osc 1 { tune high }', /tune high is not a number/],
    ['osc 2 { wave saw }', /numbered 1, 2, 3 without gaps/], ['osc 1 { sync 1 }', /must be off or the number of an earlier oscillator/],
    ['filter 1 { model ladder  type notch }', /a ladder filter has no notch/], ['voice { glide sideways }', /the mode is off, always or legato/],
    ['mod 1 { from nothing  to amp.level }', /not a modulation source/], ['mod 1 { from env1  to osc3.pitch }', /not a destination of this instrument/],
    ['env 1 { points 0:0 1ms:2 }', /level from 0 to 1/], ['lfo 1 { shape custom }', /at least two points/], ['lfo 1 { sync 1/128 }', /not a synced time/],
    ['voice { voices 512 }\nosc 1 { unison { voices 64 } }\nosc 2 { unison { voices 64 }  quality high }', /more than 65536/],
  ];
  for (const [text, message] of bad) assert.throws(() => read(text), message, text);
});

// the same table as VoiceSynthTests.The_work_of_a_patch_is_the_voices_times_the_oscillator_voices_of_one_note
test('the work of a patch is the voices times the oscillator voices of one note', () => {
  const cases = [
    ['voice { voices 16 }\nosc 1 { unison { voices 32 } }\nosc 2 { unison { voices 32 } }\nosc 3 { unison { voices 32 } }', 1536],
    ['voice { voices 512 }\nosc 1 { unison { voices 64 } }\nosc 2 { unison { voices 64 } }', 65536],
    ['voice { voices 512 }\nosc 1 { unison { voices 64 } }\nosc 2 { unison { voices 64 }  quality high }', -1],
    ['voice { voices 256 }\nosc 1 { unison { voices 64 }  quality high }', 65536],
    ['voice { voices 512 }\nosc 1 { unison { voices 64 } }\nosc 2 { unison { voices 63 } }\nop 1 { output 100 % }', 65536],
    ['voice { voices 512 }\nosc 1 { unison { voices 64 } }\nosc 2 { unison { voices 63 } }\nop 1 { output 100 %  quality high }', -1],
    ['voice { voices 512 }\nop 1 { output 100 % }\nop 2 { output 100 % }', 1024],
  ];
  for (const [text, work] of cases) {
    if (work < 0) {
      assert.throws(() => read(text), /more than 65536/, text);
      continue;
    }

    const { patch } = read(text);
    assert.equal(patch.voice.polyphony * noteWork(patch.oscillators, patch.fm), work, text);
  }
});

test('the slide path in cents is the integer path of the 1.x synth', () => {
  assert.equal(glideCents(60, 0, [[100, 200, 64]]), 0);
  assert.equal(glideCents(60, 150, [[100, 200, 64]]), 200);
  assert.equal(glideCents(60, 250, [[100, 200, 64]]), 400);
});

test('the source follow needs a sound on the key input', () => {
  const { sections, problems } = readSectionText('osc 1 { wave saw }\nmod 1 { from follow  to amp.level  amount 20 % }', readSection, sectionStart);
  assert.deepEqual(problems, []);
  assert.throws(() => readSynthPatch('synth', sections, template.sections, corpus.rate, -6, false, EXACT), /connect a sound to key/);
  assert.doesNotThrow(() => readSynthPatch('synth', sections, template.sections, corpus.rate, -6, true, EXACT));
});

test('a shaper works on each voice: a chord through it is the sum of its notes through it', async () => {
  const { sections } = readSectionText(['osc 1 { wave saw }', 'shaper { type soft  drive 18 dB }'].join(String.fromCharCode(10)), readSection, sectionStart);
  const { patch } = readSynthPatch('synth', sections, template.sections, 8000, -6, true, EXACT);
  const note = (pitch) => ({ start: 0, held: 3000, pitch, velocity: 100 });
  const render = (notes) => renderSynth(patch, notes, 4000, 8000, 7n, { bpm: 120, beatsPerBar: 4, songStart: 0, sidechain: null });
  const chord = render([note(57), note(61), note(64)]), parts = [57, 61, 64].map((p) => render([note(p)]));
  let worst = 0, shaped = 0;
  for (let i = 0; i < 4000; i++) {
    worst = Math.max(worst, Math.abs(chord.left[i] - (parts[0].left[i] + parts[1].left[i] + parts[2].left[i])));
    shaped = Math.max(shaped, Math.abs(chord.left[i]));
  }
  assert.ok(shaped > 0.1, 'the chord sounds');
  assert.ok(worst < 1e-9, 'a shaper on the sum would differ: ' + worst);
});
