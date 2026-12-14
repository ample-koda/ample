import { test } from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import { execFileSync } from 'node:child_process';
import { MODELS, SCALES, dejaVuOfKnob, runMarbles } from '../marbles-core.mjs';
import { marblesMidiEvents, readInt } from '../clientside-midi-marbles.mjs';

const root = new URL('../../../', import.meta.url);
const fixture = JSON.parse(fs.readFileSync(new URL('spec-tests/marbles/reference.json', root), 'utf8'));
const f = Math.fround;

// the twin against the original C++ run sample by sample (tools/dsp-fixtures/marbles-reference.cc), as MarblesReferenceTests does
for (const [index, c] of fixture.cases.entries()) {
  test(`marbles case ${index} (${c.model}): the values and pulses of the original`, () => {
    const dejaVu = dejaVuOfKnob(c.dejaVu);
    const settings = {
      model: c.model, tBias: c.tBias, jitter: c.jitter, tDejaVu: c.dejaVuOn === 'x' ? 0 : dejaVu, xDejaVu: c.dejaVuOn === 't' ? 0 : dejaVu,
      length: c.length, spread: c.spread, xBias: c.xBias, steps: c.steps, scale: SCALES[c.scale], range: c.range,
    };
    const durations = [];
    const port = runMarbles(settings, c.seeds, c.ticks + 20, [true, true, true], durations);
    // the module's ramps are floats summed sample by sample, so a pulse of a divider can sit a few samples off the exact ratio (at most 0.0033
    // of a step in these cases): places are compared within 0.005 of a step, every value bit for bit
    const last = c.ticks - 4, at = (step, fraction) => step + fraction;
    for (let channel = 0; channel < 3; channel++) {
      const expected = c.events.filter((e) => e[0] === channel && at(e[1], e[2]) >= -0.005 && at(e[1], e[2]) < last);
      const mine = port.filter((e) => e.channel === channel);
      assert.ok(expected.length > 0);
      assert.ok(mine.length >= expected.length, `channel ${channel}: ${mine.length} pulses, the original ${expected.length}`);
      if (mine.length > expected.length) assert.ok(at(mine[expected.length].step, mine[expected.length].fraction) >= last - 0.005);
      expected.forEach((e, i) => {
        const a = mine[i], where = `channel ${channel} pulse ${i}`;
        assert.ok(Math.abs(at(a.step, a.fraction) - at(e[1], e[2])) < 0.005, `${where}: at ${a.step} + ${a.fraction}, the original ${e[1]} + ${e[2]}`);
        assert.equal(a.voltage, f(e[3]), where);
        assert.equal(a.quantized, f(e[4]), where);
      });
    }
    for (let k = 0; k < Math.min(c.stepSamples.length, durations.length) - 1; k++) {
      const original = c.stepSamples[k] / 16000;
      // measured: at most 0.027 % off (the module counts whole samples); 0.04 % is just above it
      assert.ok(Math.abs(durations[k] - original) <= 0.0004 * original, `step ${k - 1}: ${durations[k]} against ${original}`);
    }
  });
}

test('the notes of the corpus are the ones the twin makes now (MarblesNotesTests builds the same cases)', () => {
  execFileSync(process.execPath, [new URL('tools/gen-marbles-corpus.mjs', root).pathname.replace(/^\/([A-Za-z]:)/, '$1'), '--check']);
});

test('the twin knows every word of the template', () => {
  const template = JSON.parse(fs.readFileSync(new URL('spec/templates/marbles.json', root), 'utf8'));
  const options = (name) => template.parameters.find((p) => p.name === name).options;
  assert.deepEqual(options('model'), MODELS);
  assert.deepEqual(options('scale'), Object.keys(SCALES));
});

test('readInt reads the leading whole number as the build does, and refuses one past an int', () => {
  assert.equal(readInt('42 %', 1), 42);
  assert.equal(readInt('-7', 1), -7);
  assert.equal(readInt('12.9', 1), 12);
  assert.equal(readInt('x', 5), 5);
  assert.equal(readInt('99999999999', 5), 5);
});

test('the same seed gives the same notes, another seed others, and a range the bars of the whole song', () => {
  const params = { model: 'clusters', jitter: '40', 't-bias': '75', voices: 'all', 'deja-vu': '60' };
  const whole = marblesMidiEvents(null, params, '99', 4, { firstBar: 1, bars: 12 }).notes;
  // sample-compare-ok: lists of note objects, not samples
  assert.deepEqual(marblesMidiEvents(null, params, '99', 4, { firstBar: 1, bars: 12 }).notes, whole);
  assert.notDeepEqual(marblesMidiEvents(null, params, '98', 4, { firstBar: 1, bars: 12 }).notes, whole);
  const range = marblesMidiEvents(null, params, '99', 4, { firstBar: 7, bars: 3 }).notes;
  assert.ok(range.length > 0);
  // sample-compare-ok: lists of note objects, not samples
  assert.deepEqual(range, whole.filter((n) => n.bar >= 7 && n.bar <= 9));
});

test('with notes coming in, it plays only inside the chords, rooted at the lowest note', () => {
  const notes = [
    { bar: 1, beat: 0, beats: 4, pitch: 67, velocity: 90 }, { bar: 1, beat: 0, beats: 4, pitch: 60, velocity: 90 },
    { bar: 3, beat: 0, beats: 4, pitch: 36, velocity: 90 },
  ];
  const out = marblesMidiEvents({ notes }, { voices: 't2', steps: '100' }, '4', 4).notes;
  assert.equal(out.length, 16);
  for (const n of out) assert.ok(n.bar === 1 ? [60, 72, 84].includes(n.pitch) : n.bar === 3 && [36, 48, 60].includes(n.pitch));
  assert.deepEqual(marblesMidiEvents({ notes }, { enabled: 'off' }, '4', 4).notes, notes);
});
