import test from 'node:test';
import assert from 'node:assert/strict';
import { shapeNote, EMPTY_VOICE, bendFactor, reserveShaped, worstLength, MAX_SHAPED_FRAMES } from '../voice-sampler.mjs';

const ramp = (n) => Int16Array.from({ length: n }, (_, i) => 1000 + (i % 7) * 100);   // never silent: a hole in the output shows
const bent = (cents, n = 4000) => shapeNote(ramp(n), EMPTY_VOICE, 44100, 60, 100, Number.MAX_SAFE_INTEGER, 0, 120, 4, 0, false, 0, { curves: { pitch: [[0, cents]] } });

test('a bend up plays the whole sample in less time and does not leave a silent half', () => {
  const out = bent(1200);
  assert.ok(out.length >= 1999 && out.length <= 2001, `length ${out.length}`);
  assert.ok(out.every((v) => v !== 0));
});

test('a bend down plays the whole sample, longer, with its tail', () => {
  const out = bent(-1200);
  assert.ok(out.length >= 7999 && out.length <= 8001, `length ${out.length}`);
  assert.ok(out.every((v) => v !== 0));
});

test('no bend or a curve at zero keeps the length of the sample', () => {
  assert.equal(bent(0).length, 4000);
  assert.equal(shapeNote(ramp(4000), EMPTY_VOICE, 44100, 60, 100, Number.MAX_SAFE_INTEGER, 0, 120, 4, 0, false, 0, {}).length, 4000);
});

test('the factor a held loop is made longer by', () => {
  assert.equal(bendFactor(EMPTY_VOICE, null), 1);
  assert.equal(bendFactor(EMPTY_VOICE, { pitch: [[0, 1200]] }), 2);
  assert.equal(bendFactor(EMPTY_VOICE, { pitch: [[0, -1200]] }), 1);
  assert.equal(bendFactor({ ...EMPTY_VOICE, mods: [{ destination: 'amp.pitch' }] }, null), 4);
});

const slot = (amount) => ({ ...EMPTY_VOICE, mods: [{ source: 'constant', destination: 'amp.pitch', amount, curve: 'linear', via: '', smoothMs: 0, table: null, stepCc: 0 }] });
const withSlot = (amount, cents) => shapeNote(ramp(4000), slot(amount), 44100, 60, 100, Number.MAX_SAFE_INTEGER, 0, 120, 4, 0, false, 0, { curves: { pitch: [[0, cents]] } });

test('a bend far down still plays the whole sample to its end (the combined bend is limited to 36 semitones)', () => {
  const out = withSlot(-1, -2400);
  assert.ok(out.length >= 31998 && out.length <= 32002, `length ${out.length}`);
});

test('a bend far up is limited to the factor a held loop is made longer by', () => {
  const out = withSlot(1, 2400);
  assert.ok(out.length >= 998 && out.length <= 1002, `length ${out.length}`);
});

test('a bent note of a very long sample is refused before its array is made, and the frames of a block are reserved together', () => {
  assert.throws(() => shapeNote(new Int16Array(40_000_000), EMPTY_VOICE, 44100, 60, 100, Number.MAX_SAFE_INTEGER, 0, 120, 4, 0, false, 0, { curves: { pitch: [[0, 100]] } }), /more than/);
  assert.equal(reserveShaped(0, worstLength(1_000_000, true)), 8_000_016);
  assert.throws(() => reserveShaped(MAX_SHAPED_FRAMES - 10, 11));
  assert.equal(reserveShaped(MAX_SHAPED_FRAMES - 10, 10), MAX_SHAPED_FRAMES);
});

test('a tied piece goes on with the piece of its own channel when two channels play one pitch (review 5, finding 9)', async () => {
  const { tieHeads } = await import('../voice-sampler.mjs');
  const notes = [{ pitch: 60, channel: 0 }, { pitch: 60, channel: 1 }, { pitch: 60, channel: 0, tie: true }, { pitch: 60, channel: 1, tie: true }];
  const spans = [[1000, 2000], [1000, 2000], [2000, 3000], [2000, 3000]];
  assert.deepEqual(tieHeads(notes, spans), [0, 1, 0, 1]);
});
