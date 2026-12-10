import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { evaluateDrumLine, evaluateLines, effectivePattern, NAMES } from '../drum-helpers.mjs';

// The shared corpus of the drum helpers (NT12); tests/Ample.Language.Tests/DrumHelpersTests.cs reads the same file.
const corpus = JSON.parse(readFileSync(new URL('../../../spec-tests/drum-helpers/cases.json', import.meta.url), 'utf8'));
const catalog = JSON.parse(readFileSync(new URL('../../../spec/note-ops.json', import.meta.url), 'utf8'));

test('every expression of the corpus makes the same grid', () => {
  for (const c of corpus.cases) {
    const r = evaluateDrumLine(c.expr, c.stepsPerBar ?? 16, c.beatsPerBar ?? 4, corpus.voices);
    if (c.error) { assert.equal(r.grid, null, c.expr); assert.ok(r.error, c.expr); continue; }
    assert.equal(r.error, null, `${c.expr}: ${r.error}`);
    assert.equal(r.grid, c.grid, c.expr);
    assert.equal(r.swing, c.swing, c.expr);
  }
});

test('the voice lines of a block make the pattern the build plays', () => {
  for (const b of corpus.blocks) {
    const r = effectivePattern(b.written, b.lines, 16, 4);
    assert.equal(r.pattern, b.pattern);
    assert.deepEqual(r.errors.map((e) => e.voice), b.errors);
  }
  assert.equal(effectivePattern('kick:x...', [], 16, 4).pattern, 'kick:x...');   // without voice lines the pattern is the text as written
});

test('the step editors show what each line makes with the other lines, as the build', () => {
  for (const b of corpus.blocks.filter((x) => x.shown)) {
    assert.deepEqual(evaluateLines(b.written, b.lines, 16, 4).map((r) => r.grid), b.shown, b.written);
  }
  assert.deepEqual(evaluateLines('kick:x...', [], 16, 4), []);
});

test('the helpers are the drumOps of the catalog', () => {
  assert.deepEqual([...catalog.drumOps.map((o) => o.id)].sort(), [...NAMES].sort());
  for (const op of catalog.drumOps) assert.equal(op.kind, 'drums');
});

test('limits: a pattern that is too long or nested too deep is refused, and a seed is required where it draws', () => {
  assert.match(evaluateDrumLine('every(1/16) | variation(64, seed=1) | variation(64, seed=1)', 16, 4).error, /more than 4096 steps/);
  assert.match(evaluateDrumLine('('.repeat(40) + 'kick' + ')'.repeat(40), 16, 4, { kick: 'x' }).error, /nested/);
  assert.match(evaluateDrumLine('every(1/16) | mutate(10%)', 16, 4).error, /seed/);
});
