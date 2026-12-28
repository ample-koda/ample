// A text from outside never decides how deep a reader calls itself (the twin of tests/Ample.Language.Tests/ReadingLimitsTests.cs): the same limits, the same words.
import test from 'node:test';
import assert from 'node:assert/strict';
import { MAX_CHAIN, evaluate, helperTableFrom, parseDeclaration, parseExpression } from '../note-pipeline.mjs';
import { MAX_DEPTH, readSection } from '../sections.mjs';

const note = '"1:0:1:60:100"', deep = /chained or nested too deeply \(more than 200 levels\)/;
const chain = (clips) => Object.fromEntries(Array.from({ length: clips - 1 }, (_, i) => [`b${i + 1}`, i + 2 < clips ? `b${i + 2}.notes |> transpose(0st)` : note]));

test('clips that read each other in a row have a limit', () => {
  assert.deepEqual(evaluate('b1.notes', { sources: chain(MAX_CHAIN) }).errors, []);
  for (const clips of [MAX_CHAIN + 1, 5000]) assert.equal(evaluate('b1.notes', { sources: chain(clips) }).errors[0].id, 'unknown-reference');
  // the clip that reads one too many says why
  const guard = new Set(Array.from({ length: MAX_CHAIN - 1 }, (_, i) => `x${i}`));
  const { errors } = evaluate('a.notes', { sources: { a: note }, guard });
  assert.equal(errors[0].message, 'The notes of "a" are not read: more than 256 clips read each other in a row');
});

test('notes that cross more than a million bars are refused', () => {
  const ids = (expr, sources = {}) => evaluate(expr, { sources }).errors.map((e) => e.id);
  assert.deepEqual(ids('1:0:999999999:60:100 |> transpose(0st)'), ['cap-events']);
  assert.deepEqual(ids(`${'1:0:40000:60:100 '.repeat(101)}|> transpose(0st)`), ['cap-events']);
  assert.deepEqual(ids(`a.notes${' |> stretch(64)'.repeat(4)}`, { a: note }), ['cap-events']);
  assert.equal(evaluate('1:0:40000:60:100 |> transpose(0st)').notes.split(' ').length, 10000);
});

test('a clip that several others read is worked out once', () => {
  // each reads the next two; every way through 40 of them would be 100 million ways, and one silent source keeps the music small
  const sources = Object.fromEntries(Array.from({ length: 40 }, (_, i) => [`b${i}`, i < 38 ? `b${i + 1}.notes |> merge(b${i + 2}.notes) |> unique()` : note]));
  assert.deepEqual(evaluate('b0.notes', { sources }).errors, []);
  sources.b38 = 'nobody.notes';   // also one that has problems
  assert.equal(evaluate('b0.notes', { sources }).errors[0].id, 'unknown-reference');
});

test('a chain without brackets has the limit of the tree', () => {
  for (const links of [201, 20_000]) {
    assert.match(parseExpression(`f(${'a='.repeat(links)}1)`).errors[0].message, deep);
    assert.match(parseExpression(`${'1 == 1 ? 2 : '.repeat(links)}3`).errors[0].message, deep);
    assert.match(parseExpression(`f(${'x |> f('.repeat(links)}1${')'.repeat(links + 1)}`).errors[0].message, deep);
    assert.match(parseDeclaration(`type t = ${'List<'.repeat(links)}Int${'>'.repeat(links)}`).errors[0].message, deep);
  }
  for (const text of [`f(${'a='.repeat(50)}1)`, `${'1 == 1 ? 2 : '.repeat(50)}3`]) assert.deepEqual(parseExpression(text).errors, []);
});

test('constants that read each other end', () => {
  const helpers = helperTableFrom(Array.from({ length: 9000 }, (_, i) => ({ text: `let c${i} = ${i < 8999 ? `c${i + 1}` : '1'}`, line: i })));
  assert.equal(evaluate('n.notes |> transpose(c0 * 1st)', { sources: { n: note }, helpers }).notes, null);
});

test('sections in sections end at eight levels', () => {
  const open = readSection(['a {'.repeat(20_000)], 0, 0), closed = readSection([`${'a {'.repeat(20_000)}${'}'.repeat(20_000)} rest`], 0, 0);
  assert.equal(MAX_DEPTH, 8);
  assert.equal(open.problems.filter((p) => p.id === 'too-deep').length, 1);
  assert.deepEqual(closed.problems.map((p) => p.id), ['too-deep']);
  assert.equal(closed.section.closeColumn, 79_999);
});
