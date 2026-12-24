// A range preview of an effect that is not arranged (it sits before the mixer) must sound like the same bars of the build, which makes the effect's take from
// its own start. #2027 sent only the tail effects (TAIL_EFFECTS) to the built take; every other effect played its twin on the range alone, so a reverse
// or a peak normalize of the range was not the build's (review of #2027, boundary a). rangeTakeReason now fails closed: only the effects in
// RANGE_SAFE play their twin, and this file proves each of them against noise that runs up to the range.
import test from 'node:test';
import fs from 'node:fs';
import assert from 'node:assert/strict';
import { RANGE_SAFE, TAIL_EFFECTS, rangeSafe, rangeTakeReason } from '../range-take.mjs';
import { bitcrusherAudio } from '../clientside-bitcrusher.mjs';
import { distortionAudio } from '../clientside-distortion.mjs';
import { panAudio } from '../clientside-pan.mjs';
import { tremoloAudio } from '../clientside-tremolo.mjs';
import { ringmodAudio } from '../clientside-ringmod.mjs';
import { volumeAudio } from '../clientside-volume.mjs';
import { meterAudio } from '../clientside-meter.mjs';
import { reverseAudio, splitAudio } from '../clientside-sample-ops.mjs';
import { normalizeAudio } from '../clientside-normalize.mjs';

const RATE = 22050, TEMPO = 120, BAR = Math.floor(4 * 60 * RATE * 1000 / (TEMPO * 1000)), BARS = 4, FIRST = 3;

// noise in bars 1 and 2, up to the range (so a state is full when the range starts), and a tone at 211.3 Hz from bar 3 on, so no cycle lines up with a bar
const song = () => ({
  sampleRate: RATE,
  channels: [0, 1].map((channel) => {
    const out = new Float32Array(BAR * BARS);
    let seed = 7 + channel;
    for (let i = 0; i < out.length; i++) {
      seed = (seed * 1103515245 + 12345) >>> 0;
      const burst = i < BAR * 2 ? 0.8 * ((seed / 2 ** 32) * 2 - 1) : 0;
      out[i] = burst + (i >= BAR * 2 ? 0.4 * Math.sin(2 * Math.PI * 211.3 * i / RATE) : 0);
    }
    return out;
  }),
});
const slice = (audio, from, length) => ({ sampleRate: audio.sampleRate, channels: audio.channels.map((c) => c.slice(from, from + length)) });
const rangeOf = (audio) => slice(audio, (FIRST - 1) * BAR, (BARS - FIRST + 1) * BAR);
const signal = new AbortController().signal;

// each twin as the preview calls it: (audio, firstBar) => audio
const twins = {
  bitcrusher: (a) => bitcrusherAudio(a, { bits: '6', downsample: '1', mix: '80' }, signal),
  pan: (a, first) => panAudio(a, { pan: 'lfo(0.7, -80, 80)' }, signal, TEMPO, first),
  tremolo: (a, first) => tremoloAudio(a, { rate: '3.3', depth: '70' }, TEMPO, first, signal),
  ringmod: (a, first) => ringmodAudio(a, { frequency: '100.3' }, TEMPO, first, signal),
  volume: (a, first) => volumeAudio(a, { gain: 'lfo(0.7, -12, 0)' }, TEMPO, first),
  meter: async (a) => (await meterAudio(a, {}, signal)).audio,
  splitter: async (a) => { const parts = splitAudio(a); return { sampleRate: RATE, channels: Object.keys(parts).sort().flatMap((port) => parts[port].channels) }; },
};

const largestDifference = (a, b) => {
  let worst = 0;
  a.channels.forEach((channel, c) => channel.forEach((v, i) => { worst = Math.max(worst, Math.abs(v - b.channels[c][i])); }));
  return worst;
};

test('every range-safe effect gives the same range from the range alone as from bar 1, with sound before the range', async () => {
  assert.deepEqual(Object.keys(twins).sort(), [...RANGE_SAFE].sort());   // a new safe effect needs its case here
  for (const [name, run] of Object.entries(twins)) {
    const whole = rangeOf(await run(song(), 1)), part = await run(rangeOf(song()), FIRST);
    assert.equal(part.channels.length, whole.channels.length, name);
    assert.ok(largestDifference(part, whole) < 1e-4, `${name}: ${largestDifference(part, whole)}`);
  }
});

test('a reverse and a peak normalize of the range alone are not the build: they read their whole sound', async () => {
  const cases = {
    reverse: (a) => reverseAudio(a, signal),
    normalize: (a) => normalizeAudio(a, { mode: 'peak' }, signal),
  };
  for (const [name, run] of Object.entries(cases)) {
    const whole = rangeOf(await run(song())), part = await run(rangeOf(song()));
    assert.ok(largestDifference(part, whole) > 0.05, name);   // why these are not in RANGE_SAFE
    assert.equal(RANGE_SAFE.has(name) || TAIL_EFFECTS.has(name), false, name);
  }
});

const chain = (type, afterMixer = false) => [
  { name: 'clip', type: 'midi-clip', parts: [{ at: 1, length: 4 }], froms: [] },
  { name: 'pluck', type: 'sampler', parts: [], froms: [{ block: 'clip', output: 'notes', input: 'notes', disabled: false }] },
  { name: 'mix', type: 'mixer', parts: [], froms: [{ block: 'pluck', output: 'audio', input: 'in1', disabled: false }] },
  { name: 'fx', type, parts: [], froms: [{ block: afterMixer ? 'mix' : 'pluck', output: 'audio', input: 'in', disabled: false }] },
];
const notesIn = (bars) => async (name) => (name === 'pluck' ? bars.map((bar) => ({ bar, beat: 0, beats: 0.5, pitch: 60, velocity: 90 })) : null);

test('in a range an effect before the mixer plays its built take unless its twin is range-safe', async () => {
  assert.equal(await rangeTakeReason(chain('reverse'), 'fx', 'reverse', 3, notesIn([3])), 'whole');   // sound after the range comes into a reverse
  assert.equal(await rangeTakeReason(chain('normalize'), 'fx', 'normalize', 3, notesIn([1, 3])), 'whole');
  assert.equal(await rangeTakeReason(chain('granular'), 'fx', 'granular', 3, notesIn([3])), 'whole');
  assert.equal(await rangeTakeReason(chain('some-new-effect'), 'fx', 'some-new-effect', 3, notesIn([3])), 'whole');   // unknown: fail closed
  assert.equal(await rangeTakeReason(chain('delay'), 'fx', 'delay', 3, notesIn([1, 3])), 'tail');
  assert.equal(await rangeTakeReason(chain('delay'), 'fx', 'delay', 3, notesIn([3])), null);
  assert.equal(await rangeTakeReason(chain('pan'), 'fx', 'pan', 3, notesIn([1, 3])), null);
  // denoise and autotune read their whole input: sound only in and after the range still decides the noise and the key
  for (const type of ['denoise', 'autotune']) {
    assert.equal(await rangeTakeReason(chain(type), 'fx', type, 3, notesIn([3, 5])), 'whole', type);
    assert.equal(await rangeTakeReason(chain(type), 'fx', type, 3, notesIn([3])), 'whole', type);
  }
  assert.equal(await rangeTakeReason(chain('pluck'), 'pluck', 'sampler', 3, notesIn([1])), null);   // an instrument is decided by its own pre-roll
});

test('a bitcrusher with a hold and a distortion with its tone filter are not range-safe: the range alone is not the build', async () => {
  const held = { bits: '6', downsample: '11', mix: '80' };   // the range starts 88200 samples in, not on a multiple of 11
  const crushed = (a) => bitcrusherAudio(a, held, signal);
  assert.ok(largestDifference(await crushed(rangeOf(song())), rangeOf(await crushed(song()))) > 0.01, 'bitcrusher hold');
  assert.equal(rangeSafe('bitcrusher', held), false);
  assert.equal(rangeSafe('bitcrusher', { bits: '6' }), true);   // the default hold is 1
  assert.equal(await rangeTakeReason(chain('bitcrusher'), 'fx', 'bitcrusher', 3, notesIn([3]), held), 'whole');
  const distorted = (a, first) => distortionAudio(a, { drive: '12', tone: '600', mix: '70' }, signal, TEMPO, first, 3);
  assert.ok(largestDifference(await distorted(rangeOf(song()), FIRST), rangeOf(await distorted(song(), 1))) > 1e-4, 'distortion tone');
  assert.equal(TAIL_EFFECTS.has('distortion') && !RANGE_SAFE.has('distortion'), true);
  assert.equal(await rangeTakeReason(chain('distortion'), 'fx', 'distortion', 3, notesIn([1, 3])), 'tail');
});

test('the preview asks rangeTakeReason, with the block parameters, before any effect twin runs', () => {
  const source = fs.readFileSync(new URL('../../app/clientside-preview.js', import.meta.url), 'utf8');
  const start = source.indexOf('const resolveNode = async (id, output) => {');
  const call = source.indexOf('await rangeTakeReason(S.doc?.blocks || [], id, node.tpl, S.range.firstBar, notesOfInstrument, node.params)', start);
  assert.ok(start > 0 && call > start, 'resolveNode calls rangeTakeReason');
  const twins = ['normalize', 'chop', 'denoise', 'granular', 'scratch', 'rewind', 'autotune', 'stretch', 'reverse', 'bitcrusher', 'distortion'];
  for (const text of [...twins.map((tpl) => `node.tpl === '${tpl}'`), 'await automatedMix(']) {
    const branch = source.indexOf(text, start);
    assert.ok(branch > call, `${text}: in resolveNode after the range rule`);
  }
});

test('after a mixer an effect that is not range-safe plays its built take: the build makes it over the whole song (#2062)', async () => {
  for (const type of ['reverse', 'normalize', 'granular', 'stretch', 'fade']) assert.equal(await rangeTakeReason(chain(type, true), 'fx', type, 3, notesIn([3])), 'whole', type);
  for (const type of ['delay', 'reverb', 'limiter']) assert.equal(await rangeTakeReason(chain(type, true), 'fx', type, 3, notesIn([1, 3])), 'tail', type);
  for (const type of ['volume', 'pan']) assert.equal(await rangeTakeReason(chain(type, true), 'fx', type, 3, notesIn([1, 3])), null, type);
});

test('the preview cuts every take to the range, arranged ones too', () => {
  const source = fs.readFileSync(new URL('../../app/clientside-preview.js', import.meta.url), 'utf8');
  const cut = source.indexOf('audio = cutTakeToRange(audio, { firstBar: S.range.firstBar');
  const rule = source.lastIndexOf('if (S.range', cut);
  assert.ok(cut > 0 && rule > 0 && cut - rule < 300, 'buildAudio cuts under a plain range rule');
  assert.equal(source.slice(rule, cut).includes('isArranged'), false, 'no arranged take is left uncut');
});
