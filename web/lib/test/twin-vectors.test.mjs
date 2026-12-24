// The JavaScript side of the shared twin vectors: every file of spec-tests/twins gives here what it gives in C#
// (tests/Ample.Serendipity.Tests/Twins). How to add one: spec-tests/twins/README.md.
import test from 'node:test';
import assert from 'node:assert/strict';
import { adapters, difference, expectedApart, plain, problemsOf, topics, unproven } from './twins/runner.mjs';

for (const topic of topics()) {
  test(`twin vectors: ${topic}`, async () => {
    const wrong = await problemsOf(topic);
    assert.equal(wrong.length, 0, `${wrong.length} wrong:\n${wrong.slice(0, 20).join('\n')}`);
  });
}

test('every adapter has a vector file', () => {
  assert.ok(topics().length > 0);
  assert.deepEqual(adapters().filter((a) => !topics().includes(a)), []);
});

test('the comparison sees a changed number, a missing field, an extra item and another type', () => {
  const base = { a: 1, b: ['x', { c: 2 }] };
  assert.equal(difference(base, structuredClone(base)), null);
  assert.match(difference(base, { a: 1.001, b: base.b }), /out\.a: expected 1, got 1\.001/);
  assert.equal(difference(base, { a: 1.001, b: base.b }, 0.01), null);
  assert.match(difference(base, { b: base.b }), /out\.a: expected 1, got nothing/);
  assert.match(difference(base, { ...base, d: 1 }), /out\.d: expected nothing/);
  assert.match(difference(base, { a: 1, b: ['x'] }), /expected 2 items, got 1/);
  assert.match(difference(base, { a: '1', b: base.b }), /out\.a/);
  assert.match(difference([], {}), /out/);
});

test('a difference on purpose needs what each side gives, a reason, and a difference', () => {
  assert.equal(expectedApart({ out: 1 }), null);
  assert.equal(expectedApart({ csharp: 1, js: 2, why: 'the browser has no such engine' }), null);
  assert.match(expectedApart({ csharp: 1, js: 2 }), /has "csharp", "js" and "why"/);
  assert.match(expectedApart({ csharp: 1, js: 2, out: 1, why: 'the browser has no such engine' }), /no "out"/);
  assert.match(expectedApart({ csharp: 1, js: 2, why: 'todo' }), /says why/);
  assert.match(expectedApart({ csharp: { a: 1 }, js: { a: 1 }, why: 'the browser has no such engine' }), /the same/);
});

test('a filled value waits for its reason, and a null field is refused where it would not be compared', () => {
  assert.equal(unproven({ out: 1 }), null);
  assert.equal(unproven({ out: 1, rule: 'a bar of 3/4 is 3 beats' }), null);
  assert.match(unproven({ out: 1, rule: '' }), /"rule" is empty/);   // as --fill leaves it
  assert.match(unproven({ out: 1, rule: ' js ' }), /"rule" is empty/);
  assert.match(unproven({ out: { a: null } }), /null field/);
  assert.match(unproven({ csharp: [{ a: { b: null } }], js: 1 }), /null field/);
  for (const value of [null, [null], { a: [null] }, { a: '' }, { a: [] }, { a: 0 }, { a: false }]) assert.equal(unproven({ out: value }), null);
});

test('a value is kept plain: maps, sets, NaN and missing fields', () => {
  assert.deepEqual(plain(new Map([['a', { x: undefined, y: null, z: NaN }]])), { a: { z: 'NaN' } });
  assert.deepEqual(plain(new Set([1, undefined])), [1, null]);
  assert.deepEqual(plain(new Float32Array([0.5])), [0.5]);
  assert.ok(Object.is(plain(-0), 0));
});
