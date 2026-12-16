import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { panPoints } from '../live-pan-auto.mjs';

// the number patterns of the pan/level reader and of the studio window read text from a song: a run of digits that
// does not fit at the end must be refused in linear time (\d+\.?\d* splits a digit run two ways, so it took quadratic time)
const hostile = '1'.repeat(100000) + 'x';
const limitMs = 300;
const timed = (name, run) => {
  const started = performance.now();
  const result = run();
  const took = performance.now() - started;
  // test-pattern-ok: quadratic reading of 100,000 digits takes seconds, this about 2 ms alone: 300 ms is a 100x margin, a bound on a hang
  assert.ok(took < limitMs, `${name} took ${Math.round(took)} ms`);
  return result;
};

test('a long word of digits that does not fit is refused at once in a level (decibels)', () => {
  assert.equal(timed('level', () => panPoints(`auto(1:${hostile})`, 88200, 44100, true)), null);
});

test('a long word of digits that does not fit is refused at once as a position', () => {
  assert.equal(timed('position', () => panPoints(`auto(${hostile}:0)`, 88200, 44100)), null);
});

test('the numbers read as before: whole, with a fraction, a trailing dot, a bare fraction, signed', () => {
  const level = (v) => panPoints(`auto(1:${v})`, 88200, 44100, true)?.[0]?.value;
  assert.equal(level('5'), 5);
  assert.equal(level('5.5'), 5.5);
  assert.equal(level('5.'), 5);
  assert.equal(level('.5'), 0.5);
  assert.equal(level('-3.25dB'), -3.25);
  assert.equal(level('+2'), 2);
  for (const bad of ['.', '', '5.5.5', '--5', '5x', '1e3']) assert.equal(level(bad), undefined, bad);
});

test('the number of a studio window knob is read in linear time and with the same shapes', () => {
  const source = readFileSync(new URL('../../app/studio/modal.js', import.meta.url), 'utf8');
  const found = /function numericValue\([^)]*\) \{[\s\S]*?\n\}\n/.exec(source);
  assert.ok(found, 'numericValue not found in modal.js');
  const numericValue = new Function(`${found[0]}; return numericValue;`)();
  assert.equal(timed('knob', () => numericValue(hostile)), null);
  assert.equal(numericValue('5'), 5);
  assert.equal(numericValue('5.'), 5);
  assert.equal(numericValue('.5'), 0.5);
  assert.equal(numericValue('-5.5'), -5.5);
  assert.equal(numericValue('5 dB', 'dB'), 5);
  assert.equal(numericValue('.'), null);
  assert.equal(numericValue('5.5.5'), null);
});

test('the new patterns accept exactly the texts the old ones did (every text up to 6 characters)', () => {
  const old = /^[+-]?(\d+\.?\d*|\.\d+)$/, now = /^[+-]?(\d+(?:\.\d*)?|\.\d+)$/;
  const alphabet = ['0', '5', '.', '+', '-', 'e', 'x'];
  let count = 0;
  const walk = (prefix, left) => {
    count++;
    assert.equal(now.test(prefix), old.test(prefix), JSON.stringify(prefix));
    if (left) for (const c of alphabet) walk(prefix + c, left - 1);
  };
  walk('', 6);
  assert.ok(count > 100000);
});
