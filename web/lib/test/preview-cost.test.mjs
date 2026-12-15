// #2018 review, part 4 (owner 2026-12-07): the browser range preview estimates its render time from the notes, the patch and a table of measured costs before it
// loads or renders anything. Above the limit it plays the range from the built take; a cheap patch still renders in the browser.
import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { previewSynth2 } from '../clientside-synth2.mjs';
import { previewSampler2 } from '../clientside-sampler-two.mjs';
import { synth2Cost, sampler2Cost, llamaCost, guitarCost, checkPreviewCost, PREVIEW_COST_LIMIT_S } from '../preview-cost.mjs';

const synthSpecs = JSON.parse(readFileSync(new URL('../../../spec/templates/synth.json', import.meta.url), 'utf8')).sections;
const samplerSpecs = JSON.parse(readFileSync(new URL('../../../spec/templates/sampler.json', import.meta.url), 'utf8')).sections;
const rate = 44100, bar = 88200;
const pad = ['synth lead {', '  osc 1 { wave saw  unison { voices 7 } }', '  osc 2 { wave square }', '  filter 1 { cutoff 900 Hz }', '  lfo 1 { rate 3 Hz }',
  '  mod 1 { from lfo1  to filter1.cutoff  amount 30 % }', '  amp { release 400 ms }', '}'];
const lead = ['synth lead {', '  osc 1 { wave saw }', '  amp { release 50 ms }', '}'];
const chords = (bars) => Array.from({ length: bars }, (_, b) => [48, 55, 60, 64].map((pitch) => ({ bar: b + 1, beat: 0, beats: 4, pitch, velocity: 100 }))).flat();
const synthArgs = (lines, notes, firstBar, bars) => ({ lines, header: 0, block: 'lead', specs: synthSpecs, notes, rate, firstBar, bars, samplesPerBar: bar,
  beatsPerBar: 4, bpm: 120 });

test('an expensive synth 2.0 patch falls back before a file is loaded or a note rendered', async () => {
  let loads = 0;
  const started = performance.now();
  await assert.rejects(previewSynth2({ ...synthArgs(pad, chords(64), 1, 64), load: async () => { loads++; return new Uint8Array(); },
    costLimit: PREVIEW_COST_LIMIT_S }), /built take \(about \d+ s to render in the browser\)/);
  // a render of 64 bars of this pad takes minutes; the refusal comes from the estimate alone
  // test-pattern-ok: the refusal takes about 9 ms alone, a render of this pad takes minutes: 1 s is a 100x margin, a bound on a hang
  assert.ok(performance.now() - started < 1000, `refused after ${performance.now() - started} ms`);
  assert.equal(loads, 0);
});

test('a cheap synth 2.0 range still renders in the browser', async () => {
  const notes = [{ bar: 1, beat: 0, beats: 1, pitch: 60, velocity: 100 }, { bar: 1, beat: 2, beats: 1, pitch: 64, velocity: 100 }];
  assert.ok(synth2Cost(synthArgs(lead, notes, 1, 1)) < PREVIEW_COST_LIMIT_S);
  const out = await previewSynth2({ ...synthArgs(lead, notes, 1, 1), load: async () => new Uint8Array(), costLimit: PREVIEW_COST_LIMIT_S });
  assert.equal(out.left.length, bar);
  assert.ok(out.left.some((v) => v !== 0));
});

test('the estimate is made from the notes and the patch, never from a render', () => {
  // 2,000 bars of a seven-voice unison pad would render for hours: the estimate takes milliseconds; a range of one bar costs what sounds in it
  const started = performance.now(), whole = synth2Cost(synthArgs(pad, chords(2000), 1, 2000));
  // test-pattern-ok: the estimate takes about 40 ms alone, a render of 2,000 bars takes hours: 500 ms is a 13x margin, a bound on a hang
  assert.ok(performance.now() - started < 500, `estimate took ${performance.now() - started} ms`);
  assert.ok(whole > 1000);
  const one = synth2Cost(synthArgs(lead, chords(2000), 1000, 1)), none = synth2Cost(synthArgs(pad, [], 1, 1));
  assert.ok(one > 0 && one < whole / 100 && none === 0);
  // the costs follow the patch: a filter, more oscillators and mods cost more than one saw
  assert.ok(synth2Cost(synthArgs(pad, chords(4), 1, 4)) > synth2Cost(synthArgs(lead, chords(4), 1, 4)) * 1.3);
  // the bars before the range that the render starts from count too (a random phase renders from bar 1)
  const random = ['synth lead {', '  osc 1 { wave saw  phase-mode random }', '}'];
  assert.ok(synth2Cost(synthArgs(random, chords(40), 40, 1)) > synth2Cost(synthArgs(lead, chords(40), 40, 1)) * 10);
});

test('sampler 2.0, llama and guitar are estimated before they render', async () => {
  let loads = 0;
  const shaped = ['sampler fx {', '  file hit.wav', '  root 60', '  filter 1 { cutoff 900 Hz }', '  lfo 1 { shape sine  rate 3 Hz  retrigger free }',
    '  mod 1 { from lfo1  to filter1.cutoff  amount 30 % }', '}'];
  const args = { lines: shaped, header: 0, block: 'fx', specs: samplerSpecs, notes: chords(64), rate, firstBar: 62, bars: 2, samplesPerBar: bar, beatsPerBar: 4 };
  // a free LFO renders from bar 1: 64 bars of four notes with a filter (about 18 s)
  assert.ok(sampler2Cost(args) > PREVIEW_COST_LIMIT_S);
  await assert.rejects(previewSampler2({ ...args, load: async () => { loads++; return new Uint8Array(); }, costLimit: PREVIEW_COST_LIMIT_S }), /built take/);
  assert.equal(loads, 0);
  const plain = { ...args, lines: ['sampler fx {', '  file hit.wav', '  root 60', '}'], notes: chords(4), firstBar: 3, bars: 1 };
  assert.ok(sampler2Cost(plain) < PREVIEW_COST_LIMIT_S);
  // llama renders from bar 1, so a range late in a long song costs the whole song before it
  assert.ok(llamaCost({}, rate, 1, 4, bar) < PREVIEW_COST_LIMIT_S && llamaCost({}, rate, 200, 4, bar) > PREVIEW_COST_LIMIT_S);
  assert.ok(llamaCost({ unison: '7' }, rate, 1, 4, bar) > llamaCost({}, rate, 1, 4, bar) * 6);
  assert.ok(guitarCost(rate, 60, 4, bar) < PREVIEW_COST_LIMIT_S);
  assert.throws(() => checkPreviewCost(10.2), /about 11 s/);
  assert.equal(checkPreviewCost(9.9), 9.9);
});

test('the limit is 10 s (owner, 2026-12-09) and is the default of every check', () => {
  assert.equal(PREVIEW_COST_LIMIT_S, 10);
  assert.equal(checkPreviewCost(9.5), 9.5);
  assert.throws(() => checkPreviewCost(10.5), /built take \(about 11 s/);
});
