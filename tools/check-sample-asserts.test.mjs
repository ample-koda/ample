// The rule of check-sample-asserts.mjs: a whole-take deepEqual in a web test is refused, a written expectation is not.
import assert from 'node:assert/strict';
import test from 'node:test';
import { findIn, check } from './check-sample-asserts.mjs';
import { sameSamples, sameChannels } from '../web/lib/test/sample-compare.mjs';

const refused = (line) => findIn(line).filter((h) => !h.marked).length;

test('a comparison of two takes is refused in every spelling', () => {
  for (const line of [
    'assert.deepEqual([...a.channels[0]], [...b.channels[0]]);',
    'assert.deepStrictEqual(Array.from(curved), Array.from(fixed));',
    'assert.deepEqual(result.channels[0], expected.channels[0].slice(8000, 16000));',
    'assert.deepEqual(render(a), render(b));',
    'assert.deepEqual(range, whole.slice(6 * bar));',
    'assert.deepEqual(win, full.subarray(6 * BAR, 9 * BAR));',
    'deepEqual(heard.left, song.left);',
    'assert.deepEqual(\n  [...out],\n  [...reference],\n);',
  ]) assert.equal(refused(line), 1, line);
});

test('a written expectation, a sorted list and a marked line pass', () => {
  for (const line of [
    'assert.deepEqual([...out.channels[0]], [1, 1, 0.5]);',
    'assert.deepEqual(render(x), { ok: true });',
    'assert.deepEqual([...names].sort(), [...other].sort());',
    'assert.deepEqual(h.log.adopted, []);',
    '// sample-compare-ok: two short lists\nassert.deepEqual([...a], [...b]);',
    'sameSamples([...a], [...b]);',
  ]) assert.equal(refused(line), 0, line);
});

test('the tree has no refused comparison', () => {
  assert.equal(check(), 0);
});

test('sameSamples names the first difference only, and passes on equal takes', () => {
  const a = new Float32Array(64000), b = new Float32Array(64000);
  sameSamples(a, b);
  b[40000] = 0.5;
  assert.throws(() => sameSamples(a, b, 'take'), { message: 'take: first difference at sample 40000: 0, expected 0.5' });
  assert.throws(() => sameSamples(a, b.subarray(1)), /length 64000, expected 63999/);
  sameSamples([NaN], [NaN]);
  assert.throws(() => sameChannels([a, a], [a, b]), /channel 1: first difference at sample 40000/);
});
