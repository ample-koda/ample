import test from 'node:test';
import assert from 'node:assert/strict';
import { shapeNote, EMPTY_VOICE, bendFactor, reserveShaped, worstLength, MAX_SHAPED_FRAMES, heardPart, MAX_READ_SPEED } from '../voice-sampler.mjs';
import { EXACT } from '../sample-math.mjs';   // the engine's maths, as the C# twins play

const ramp = (n) => Int16Array.from({ length: n }, (_, i) => 1000 + (i % 7) * 100);   // never silent: a hole in the output shows
const bent = (cents, n = 4000) => shapeNote(ramp(n), EMPTY_VOICE, 44100, 60, 100, Number.MAX_SAFE_INTEGER, 0, 120, 4, 0, false, 0, { curves: { pitch: [[0, cents]] } }, null, EXACT);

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
  assert.equal(shapeNote(ramp(4000), EMPTY_VOICE, 44100, 60, 100, Number.MAX_SAFE_INTEGER, 0, 120, 4, 0, false, 0, {}, null, EXACT).length, 4000);
});

test('the factor a held loop is made longer by', () => {
  assert.equal(bendFactor(EMPTY_VOICE, null, EXACT), 1);
  assert.equal(bendFactor(EMPTY_VOICE, { pitch: [[0, 1200]] }, EXACT), 2);
  assert.equal(bendFactor(EMPTY_VOICE, { pitch: [[0, -1200]] }, EXACT), 1);
  assert.equal(bendFactor({ ...EMPTY_VOICE, mods: [{ destination: 'amp.pitch' }] }, null, EXACT), 4);
});

const slot = (amount) => ({ ...EMPTY_VOICE, mods: [{ source: 'constant', destination: 'amp.pitch', amount, curve: 'linear', via: '', smoothMs: 0, table: null, stepCc: 0 }] });
const withSlot = (amount, cents) => shapeNote(ramp(4000), slot(amount), 44100, 60, 100, Number.MAX_SAFE_INTEGER, 0, 120, 4, 0, false, 0, { curves: { pitch: [[0, cents]] } }, null, EXACT);

test('a bend far down still plays the whole sample to its end (the combined bend is limited to 36 semitones)', () => {
  const out = withSlot(-1, -2400);
  assert.ok(out.length >= 31998 && out.length <= 32002, `length ${out.length}`);
});

test('a bend far up is limited to the factor a held loop is made longer by', () => {
  const out = withSlot(1, 2400);
  assert.ok(out.length >= 998 && out.length <= 1002, `length ${out.length}`);
});

test('a bent note of a very long sample is refused before its array is made, and the frames of a block are reserved together', () => {
  assert.throws(() => shapeNote(new Int16Array(40_000_000), EMPTY_VOICE, 44100, 60, 100, Number.MAX_SAFE_INTEGER, 0, 120, 4, 0, false, 0, { curves: { pitch: [[0, 100]] } }, null, EXACT), /more than/);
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

// #2443 (twin of SamplerHeardTests): a held note shaped from the part its hit can hear is the note shaped from the whole sample
for (const cents of [2400, 700, -2400, 0]) {
  test(`a held note shaped from its heard part is the same note (curve ${cents} cents)`, () => {
    const rate = 8000, gate = 4000, hit = gate + 1600, amp = { release: 50 }, whole = ramp(64000);
    const heard = heardPart(whole, gate, amp, rate);
    assert.equal(heard.length, hit * MAX_READ_SPEED + 2);
    const curves = cents === 0 ? null : { pitch: [[0, 0], [1_000_000, cents]] };
    const shaped = (from) => shapeNote(from, EMPTY_VOICE, rate, 60, 100, gate, 0, 120, 4, 0, false, 0, curves ? { curves } : {}, null, EXACT);
    const full = shaped(whole), cut = shaped(heard), frames = Math.min(hit, full.length);
    assert.ok(cut.length >= frames, `the cut note has ${cut.length} frames, the hit plays ${frames}`);
    for (let i = 0; i < frames; i++) if (full[i] !== cut[i]) assert.fail(`frame ${i}: ${full[i]} against ${cut[i]}`);
  });
}

test('a note that plays its whole sample, has no envelope or hears past the end keeps the whole sample', () => {
  const whole = ramp(64000), amp = { release: 50 };
  assert.equal(heardPart(whole, Number.MAX_SAFE_INTEGER, amp, 8000), whole);
  assert.equal(heardPart(whole, 4000, null, 8000), whole);
  assert.equal(heardPart(whole, 20000, amp, 8000), whole);
});
