import assert from 'node:assert/strict';
import test from 'node:test';
import { createHash } from 'node:crypto';
import { readFileSync } from 'node:fs';
import { CENTS_Q16, centsToRatioQ16, renderSynthOne, synthOneVoices, SYNTH_ONE_DEFAULTS } from '../synth-one.mjs';

const note = (extra = {}) => ({ bar: 1, beat: 0, beats: 1, pitch: 69, velocity: 127, ...extra });
const at = { rate: 44100, samplesPerBar: 88200 };

test('the cents table is the build\'s (the hash pinned in InstrumentTables.g.cs)', () => {
  const bytes = Buffer.alloc(CENTS_Q16.length * 4);
  CENTS_Q16.forEach((v, i) => bytes.writeInt32LE(v, i * 4));
  const pinned = /CentsQ16Sha256 = "([0-9a-f]{64})"/.exec(readFileSync(new URL('../../../src/Ample.Audio/Instruments/InstrumentTables.g.cs', import.meta.url), 'utf8'))[1];
  assert.equal(createHash('sha256').update(bytes).digest('hex'), pinned);
  assert.deepEqual([0, 1200, -1200, 100, -50].map(centsToRatioQ16), [65536, 131072, 32768, 69433, 63671]);
});

test('a square note at full velocity is 20000 times the -6 dB gain (16423) over 32768 once the attack is over', () => {
  // no filter (20 kHz is above the 19 kHz the build filters below); at sample 441 the 10 ms attack is over and the phase is in the first half
  const { left } = renderSynthOne([note()], { wave: 'square', cutoff: '20000 Hz' }, at);
  assert.equal(left[441], Math.floor(20000 * 16423 / 32768));   // 10023
  const soft = renderSynthOne([note({ velocity: 64 })], { wave: 'square', cutoff: '20000 Hz' }, at).left;
  assert.equal(soft[441], Math.floor(20000 * Math.trunc(64 * 16423 / 127) / 32768));   // 5051
});

test('writing every default gives the samples of leaving them out', () => {
  const notes = [note(), note({ beat: 1.5, pitch: 60, velocity: 90 }), note({ bar: 2, pitch: 48 })];
  const plain = renderSynthOne(notes, {}, { ...at, bars: 2 }), written = renderSynthOne(notes, { ...SYNTH_ONE_DEFAULTS }, { ...at, bars: 2 });
  const same = (a, b) => a.length === b.length && a.every((v, i) => v === b[i]);   // never a full array diff: it builds a text of many GB
  assert.ok(same(written.left, plain.left));
  assert.ok(!same(renderSynthOne(notes, { gain: '-5 dB' }, { ...at, bars: 2 }).left, plain.left));
});

test('a piece tied over the bar line plays on in the voice before it; a slide and a portamento become its path', () => {
  const { voices, paths } = synthOneVoices([note({ beat: 3 }), note({ bar: 2, tie: true }), note({ bar: 2, beat: 1, pitch: 72, slide: true }), note({ bar: 2, beat: 3, pitch: 60, port: 50 })],
    { firstBar: 1, barCount: 2, samplesPerBar: 88200, rate: 44100 });
  assert.equal(voices.length, 1);
  // the voice starts at beat 3 (66150); the tie makes it 44100 long, the slide (bar 2 beat 1, one beat) holds it to 132300, the 50 ms portamento at bar 2 beat 3 to 156555
  assert.equal(voices[0].held, 156555 - 66150);
  assert.deepEqual(paths.get(0), [[110250, 132300, 72], [154350, 156555, 60]]);
});

test('the take is mono unless a voice is panned, and a panned voice makes it stereo through the pan table', () => {
  assert.equal(renderSynthOne([note()], {}, at).right, null);
  const { left, right } = renderSynthOne([note({ pan: -100 })], { wave: 'square', cutoff: '20000 Hz' }, at);
  assert.equal(right[441], 0);
  assert.equal(left[441], 10023);   // pan -100: position -32, the left gain is 32768
});
