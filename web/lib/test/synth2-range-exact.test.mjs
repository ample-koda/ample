// #2018 review, part 2: a synth 2.0 range render is the same bars of a render from bar 1 in every case it renders. Notes before the render keep their place in
// the voice allocation (steals, glides, retriggers), a patch that draws random numbers renders from bar 1, a poly patch starts at the notes that sound into the
// range (not at the start of a chain of overlapping notes), and a pre-roll past the cap falls back to the built take.
import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { renderSynth2Channels, synth2PreRollBar, synth2DrawsRandom } from '../clientside-synth2.mjs';
import { readSynthPatch } from '../voice-synth-patch.mjs';
import { blockSections } from '../synth-editing.mjs';
import { sameSamples } from './sample-compare.mjs';

const specs = JSON.parse(readFileSync(new URL('../../../spec/templates/synth.json', import.meta.url), 'utf8')).sections;
const rate = 4000, bar = 8000;
const lines = (body) => ['synth lead {', ...body, '}'];
const render = (body, notes, firstBar, bars, extra = {}) => renderSynth2Channels({ lines: lines(body), header: 0, block: 'lead', specs, notes, rate, firstBar, bars,
  samplesPerBar: bar, beatsPerBar: 4, bpm: 120, ...extra });
const difference = (body, notes, firstBar, total) => {
  const whole = render(body, notes, 1, total), range = render(body, notes, firstBar, total - firstBar + 1), off = (firstBar - 1) * bar;
  let most = 0;
  for (let i = 0; i < range.left.length; i++) most = Math.max(most, Math.abs(range.left[i] - whole.left[i + off]), Math.abs(range.right[i] - whole.right[i + off]));
  return most;
};
const patchOf = (body) => readSynthPatch('lead', blockSections(lines(body), 0), specs, rate, -6, false).patch;
const inRange = { bar: 3, beat: 1, beats: 1, pitch: 60, velocity: 100 };

const cases = {
  // noise and a random phase are seeded with the chain's start in the take: also a range with no note before it differs unless it renders from bar 1
  'noise, nothing before the range': [['  osc 1 { wave white }', '  amp { release 50 ms }'], [inRange]],
  'random phase': [['  osc 1 { wave saw  phase-mode random }', '  amp { release 50 ms }'], [{ bar: 1, beat: 0, beats: 0.25, pitch: 48, velocity: 100 }, inRange]],
  // a mono glide starts from the note before it, however long ago that note ended
  'mono glide always': [['  voice { mode mono  glide always 300 ms }', '  osc 1 { wave saw }', '  amp { release 50 ms }'],
    [{ bar: 1, beat: 0, beats: 0.25, pitch: 48, velocity: 100 }, inRange]],
  // one voice: the note in the range steals the voice of a note that started long before it
  'steal': [['  voice { voices 1 }', '  osc 1 { wave saw }', '  amp { release 2000 ms }'],
    [{ bar: 1, beat: 0, beats: 0.5, pitch: 48, velocity: 100 }, { bar: 2, beat: 0, beats: 0.5, pitch: 52, velocity: 100 }, inRange]],
  // retrigger current starts the envelope from the level the voice had: the slot is the one the take gives it
  'retrigger current, nectar tail': [['  voice { voices 2 }', '  osc 1 { wave square }', '  amp { release 30 ms  retrigger current  note-end nectar }'],
    [{ bar: 1, beat: 3, beats: 0.5, pitch: 50, velocity: 100 }, { bar: 2, beat: 0, beats: 3.9, pitch: 55, velocity: 90 }, { bar: 2, beat: 3.5, beats: 1, pitch: 57, velocity: 90 }, inRange]],
  'legato chain': [['  voice { mode legato  glide legato 80 ms }', '  osc 1 { wave saw }', '  amp { release 80 ms }'],
    [{ bar: 1, beat: 0, beats: 4.5, pitch: 48, velocity: 100 }, { bar: 2, beat: 0, beats: 4.5, pitch: 50, velocity: 100 }, inRange]],
};
for (const [name, [body, notes]] of Object.entries(cases)) {
  test(`synth 2.0 range = the same bars of the render from bar 1: ${name}`, () => assert.equal(difference(body, notes, 3, 4), 0));
}

test('a patch that draws random numbers renders from bar 1; the others do not', () => {
  assert.equal(synth2DrawsRandom(patchOf(['  osc 1 { wave pink }'])), true);
  assert.equal(synth2DrawsRandom(patchOf(['  osc 1 { wave saw  unison { voices 3  phase random } }'])), true);
  assert.equal(synth2DrawsRandom(patchOf(['  osc 1 { wave saw }', '  filter 1 { cutoff 500 Hz }', '  mod 1 { from random  to filter1.cutoff }'])), true);
  assert.equal(synth2DrawsRandom(patchOf(['  osc 1 { wave saw }', '  voice { mode mono  glide always 50 ms }'])), false);
});

test('a poly patch starts at the notes that sound into the range, not at the start of a chain of overlapping notes', () => {
  // a note every bar, each overlapping the next: one chain from bar 1, but only the note of bar 11 sounds into bar 12
  const notes = Array.from({ length: 11 }, (_, i) => ({ bar: i + 1, beat: 0, beats: 4.5, pitch: 48 + (i % 7), velocity: 100 }));
  const body = ['  osc 1 { wave saw }', '  amp { release 20 ms }'], options = { rate, firstBar: 12, samplesPerBar: bar, beatsPerBar: 4, exactSamplesPerBar: bar };
  assert.equal(synth2PreRollBar(patchOf(body), notes, options), 11);
  assert.equal(synth2PreRollBar(patchOf(['  voice { mode legato }', ...body]), notes, options), 1, 'a legato voice follows the chain');
  assert.equal(difference(body, [...notes, { bar: 12, beat: 1, beats: 1, pitch: 60, velocity: 100 }], 12, 12), 0);
});

test('a pre-roll past the cap is refused before it renders', () => {
  const notes = [{ bar: 1, beat: 0, beats: 1, pitch: 48, velocity: 100 }, { bar: 12, beat: 0, beats: 1, pitch: 60, velocity: 100 }];
  assert.throws(() => render(['  osc 1 { wave white }'], notes, 12, 1, { maxPreRollBars: 8 }), /11 bars before the range/);
  assert.equal(render(['  osc 1 { wave saw }'], notes, 12, 1, { maxPreRollBars: 8 }).left.length, bar);
});

test('the worker renders the same as the module', async () => {
  const self = globalThis.self = { postMessage: (message) => { self.message = message; } };
  await import('../clientside-synth2-worker.js');
  const [body, notes] = cases['mono glide always'], args = { lines: lines(body), header: 0, block: 'lead', specs, notes, rate, firstBar: 3, bars: 2, samplesPerBar: bar, beatsPerBar: 4, bpm: 120 };
  self.onmessage({ data: args });
  const direct = renderSynth2Channels(args);
  sameSamples(new Float32Array(self.message.left), direct.left);
  sameSamples(new Float32Array(self.message.right), direct.right);
});
