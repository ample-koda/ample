import test from 'node:test';
import assert from 'node:assert/strict';
import { evaluateDrumLine, effectivePattern } from '../drum-helpers.mjs';
import { playParams, upgradeGrids } from '../drum-grid.mjs';

// The drum helpers read and write the grids of the song's version (issue 1837); twin of tests/Ample.Language.Tests/DrumHelpersVersionTests.cs.
const lines = [{ voice: 'snare', expression: 'kick | reverse()' }];

test('an ample 1 pattern is read and written as ample 1', () => {
  assert.deepEqual(effectivePattern('kick:x7x.', lines, 4, 4, 1), { pattern: 'kick:x7x. snare:.x7x', errors: [] });
  assert.equal(effectivePattern('kick:x7x.', lines, 4, 4).pattern, 'kick:x7x. snare:.xx7');   // ample 2: x7 is one step
});

test('a grid in a voice line is read as ample 1', () => {
  assert.equal(evaluateDrumLine('grid("x7..") | reverse()', 4, 4, {}, 1).grid, '..7x');
  assert.equal(evaluateDrumLine('grid("f5..")', 4, 4, {}, 1).grid, 'f5..');
  assert.equal(evaluateDrumLine('grid("x7..") | reverse()', 4, 4).grid, '..x7');
});

test('a strength is written as the digit of ample 1', () => {
  assert.equal(evaluateDrumLine('grid("x.x.") | strength(7)', 4, 4, {}, 1).grid, '7.7.');
  assert.equal(evaluateDrumLine('grid("x.x.") | strength(7)', 4, 4).grid, 'x7.x7.');
});

test('the build plays the steps the ample 1 song wrote', () => {
  const written = { pattern: 'kick:x7x.', snare: '= kick | reverse()', hat: '= grid("x7..")' };
  const built = playParams(written, 1);
  assert.equal(built.hat, '= grid("xx7..")');
  const asWritten = effectivePattern(written.pattern, [...lines, { voice: 'hat', expression: 'grid("x7..")' }], 4, 4, 1).pattern;
  const played = effectivePattern(built.pattern, [...lines, { voice: 'hat', expression: 'grid("xx7..")' }], 4, 4).pattern;
  assert.equal(played, upgradeGrids(asWritten));
});
