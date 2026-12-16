// The odd-context DSP vectors (#2517): the twins against the server in another meter, tempo, start bar and at the preview rate.
import test from 'node:test';
import assert from 'node:assert/strict';
import { loadVectors, oddDeviations, oddLimitDb, ODD_LIMITS_DB, buildTake, quantizedInput } from '../dsp-conformance.mjs';
import { ODD_CONTEXTS, ODD_CASES, CONFORMANCE_PARAMS, PARITY_REFERENCES, OFFLINE_REFERENCES, blockOf, samplesPerBarOf, beatsOfMeter } from '../dsp-references.mjs';
import { barBeats } from '../meter.mjs';

const vectors = loadVectors();
const references = { ...OFFLINE_REFERENCES, ...PARITY_REFERENCES };
// bus and mixer: their --block take starts at bar 1, so with the source at a later bar the window is silence (the base cases check them)
const NOT_IN_ODD_SET = new Set(['bus', 'mixer']);

test('every block family whose reference reads the tempo, the meter or the start bar has an odd-context case', () => {
  const body = (f) => f.toString().split('=>').slice(1).join('=>');
  const cased = new Set(Object.entries(CONFORMANCE_PARAMS).filter(([, p]) => p.song === undefined).map(([k]) => blockOf(k)));
  const families = Object.entries(references).filter(([k, f]) => cased.has(k) && /tempo|firstBar|beatsOf/.test(body(f))).map(([k]) => k);
  const covered = new Set(Object.keys(ODD_CASES).map(blockOf));
  assert.ok(families.length >= 25, `only ${families.length} families found: the search of the references is broken`);
  assert.deepEqual(families.filter((k) => !covered.has(k) && !NOT_IN_ODD_SET.has(k)), []);
});

test('every odd case has a vector in every context, made with the same parameters and context', () => {
  for (const [name, context] of Object.entries(ODD_CONTEXTS)) {
    for (const [type, params] of Object.entries(ODD_CASES)) {
      const entry = vectors.oddContext?.[`${name}:${type}`];
      assert.ok(entry, `${name}:${type} has no vector (run node tools/gen-dsp-vectors.mjs odd)`);
      assert.deepEqual(entry.params, params, `${name}:${type}: other parameters`);
      assert.deepEqual(entry.context, context, `${name}:${type}: another context`);
    }
  }
  assert.equal(Object.keys(vectors.oddContext).length, Object.keys(ODD_CONTEXTS).length * Object.keys(ODD_CASES).length, 'a vector that is no longer in the list');
});

test('the twins stay as close to the server in an odd context as in 4/4 at bar 1', async () => {
  const deviations = await oddDeviations(vectors);
  const worse = Object.entries(deviations).filter(([key, db]) => !(db <= oddLimitDb(key))).map(([key, db]) => `${key} ${db.toFixed(1)} dB (limit ${oddLimitDb(key)})`);
  assert.deepEqual(worse, []);
  for (const key of Object.keys(ODD_LIMITS_DB)) assert.ok(key in deviations, `${key}: an exception for a case that is not measured`);
  assert.equal(barBeats(), 4, 'the meter of the open song is put back after the measure');
});

test('a bar has the samples of the engine (FixedAudio.SamplesPerBar, rounded down) and the take is one bar of the context', () => {
  // worked out by hand: 4 * 7 * 60 * 44100 * 1000 / (8 * 173000) = 53531.79; 4 * 3 * 60 * 22050 * 1000 / (4 * 97000) = 40917.5
  assert.equal(samplesPerBarOf(44100, 173, [7, 8]), 53531);
  assert.equal(samplesPerBarOf(22050, 97, [3, 4]), 40917);
  assert.equal(samplesPerBarOf(44100, 120), 88200);
  assert.equal(beatsOfMeter([7, 8]), 3.5);
  const take = buildTake(quantizedInput(0.25, 44100), 173, [7, 8]);
  assert.equal(take.channels[0].length, 53531);
});
