import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { readPattern, collapsePattern, expandPattern, withSeparator, usesBars, laneHint, patternSummary, isOpener, collapseBlock } from '../drum-pattern-block.mjs';

// The shared table of the expanded drum pattern; tests/Ample.Language.Tests/DrumPatternBlockTests.cs reads the same file.
const corpus = JSON.parse(readFileSync(new URL('../../../spec-tests/drum-pattern-block/cases.json', import.meta.url), 'utf8'));

test('the lines of the corpus read into the same compact text and problems', () => {
  for (const c of corpus.read) assert.deepEqual(readPattern(c.lines), { compact: c.compact, problems: c.problems }, c.name);
});

test('a compact text expands to the lines of the corpus and reads back to itself', () => {
  for (const c of corpus.expand) {
    const lines = expandPattern(c.compact, c.stepsPerBar, c.beatsPerBar);
    assert.deepEqual(lines, c.lines, c.name);
    if (lines) assert.equal(collapsePattern(lines.slice(1, -1)), c.compact.replace(/^"|"$/g, ''), c.name);
  }
});

test('the separators, hints and summaries of the corpus', () => {
  for (const c of corpus.separator) {
    assert.equal(usesBars(c.lines), c.usesBars, c.name);
    const made = withSeparator(c.lines, c.bars);
    assert.deepEqual(made, c.out, c.name);
    assert.equal(readPattern(made).compact, readPattern(c.lines).compact, c.name);
  }
  for (const c of corpus.hint) assert.equal(laneHint(c.lane, c.stepsPerBar, c.beatsPerBar), c.hint, c.lane);
  for (const c of corpus.summary) assert.equal(patternSummary(c.compact, c.stepsPerBar), c.summary, c.compact);
});

test('the opener of an expanded pattern', () => {
  assert.equal(isOpener('  pattern {'), true);
  assert.equal(isOpener('pattern {   # the groove'), true);
  assert.equal(isOpener('pattern kick:x...'), false);
  assert.equal(isOpener('patterns {'), false);
});

test('collapse refuses a block with a comment instead of dropping it, and still takes the beat ruler', () => {
  const rows = ['  kick x... ....', '  snare .... x...'];
  assert.equal(collapseBlock(['pattern {', ...rows, '}']) !== null, true);
  assert.equal(collapseBlock(['pattern {  # opener', ...rows, '}']), null);
  assert.equal(collapseBlock(['pattern {', '  # own line', ...rows, '}']), null);
  assert.equal(collapseBlock(['pattern {', '  kick x... ....  # trailing', rows[1], '}']), null);
  assert.equal(collapseBlock(['pattern {', ...rows, '}  # closer']), null);
  assert.equal(collapsePattern(['  # own line', ...rows]), null);
  assert.notEqual(collapseBlock(['pattern {', '  #      1    2', ...rows, '}']), null);
});
