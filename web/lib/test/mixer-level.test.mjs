import test from 'node:test';
import assert from 'node:assert/strict';
import { MAX_DB, MIN_DB, SCALE_MAX_DB, aboveScale, faderAt, levelOfFader, readLevel, spokenLevel, stepLevel, typedLevel } from '../mixer-level.mjs';
import { readFileSync } from 'node:fs';

// The shared table spec-tests/twins/mixer-level.json holds 12, 12.1, 21, 48 and 48.1 for both Studios; these are the rules that only the page has.

test('the limits are the language: -60 to +48 dB, and the fader ends at +12', () => {
  // fails when the page goes back to cutting at 12: a song with 21 would read 12
  assert.deepEqual([MIN_DB, MAX_DB, SCALE_MAX_DB], [-60, 48, 12]);
  assert.equal(readLevel('21'), 21);
  assert.equal(typedLevel('48'), 48);
  assert.equal(typedLevel('48.1'), null);
});

test('a thumb that did not move keeps the real level, a thumb that moved is the level', () => {
  // fails when the level is read from the thumb alone: a press on the thumb at the top of +21 would write +12
  assert.equal(levelOfFader(21, 12), 21);
  assert.equal(levelOfFader(21, 11.5), 11.5);
  assert.equal(levelOfFader(null, 7), 7);
  assert.equal(levelOfFader(5, 5), 5);
});

test('a step on a level above the scale starts from the level', () => {
  // fails when the step starts from the thumb: 21 - 1 would be 11
  assert.equal(stepLevel(21, -1), 20);
  assert.equal(stepLevel(faderAt(21), -1), 11);   // what a range does by itself, and why the page takes the keys
  assert.equal(stepLevel(21, 6), 27);
  assert.equal(stepLevel(47, 6), 48);
});

test('the fader stands at the top above the scale, and the spoken value tells the level', () => {
  assert.equal(faderAt(21), 12);
  assert.equal(aboveScale(12), false);
  assert.equal(aboveScale(12.1), true);
  assert.equal(spokenLevel(21), '+21 dB, above the fader scale');
  assert.equal(spokenLevel(-6), '-6 dB');
  assert.equal(spokenLevel(0), '0 dB');
});

test('the page wires the rules: the range ends at the scale, the number types up to the limit, keys step from the real level', () => {
  // fails when one of the wires is cut (the range is made 48 high, the typing is left out, the keys go to the range alone)
  const source = readFileSync(new URL('../../app/mixer-view.js', import.meta.url), 'utf8');
  assert.match(source, /max: String\(SCALE_MAX_DB\)/);
  assert.match(source, /levelTyping\(readout, range\)/);
  assert.match(source, /levelKeys\(range\)/);
  assert.match(source, /'aria-valuetext', spokenLevel\(db\)/);
  assert.doesNotMatch(source, /max: '12'/);
});
