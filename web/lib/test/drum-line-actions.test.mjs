import test from 'node:test';
import assert from 'node:assert/strict';
import { drumFold, drumGutter, drumHints } from '../drum-line-actions.mjs';
import { gutterAt } from '../line-actions.mjs';
import { noteViewOf, viewCommandsAt } from '../note-view-model.mjs';

// The same song as tests/Ample.Language.Tests/DrumLineActionsTests.cs: the browser twin must give the same controls, hints and fold text.
const SONG = 'composition "x" { ample 2  tempo 120  master-seed 1 }\ndrums d {\n  kit ample-circuit\n'
  + '  pattern kick:x.......x.......@l-2 snare:....x.......x...\n}\n';
const EXPANDED = 'composition "x" { ample 2  tempo 120  master-seed 1 }\ndrums d {\n  kit ample-circuit\n  pattern {\n'
  + '    #      1    2    3    4\n    kick   x... .... x... ....  level -2 dB\n    snare  .... x... .... x...\n  }\n}\n';
const lines = (t) => t.split('\n');

test('the gutter: fold and + on a pattern line, - on the opener, as the C# provider', () => {
  assert.deepEqual(gutterAt(lines(SONG), 3, 2).map((m) => m.kind), ['fold', 'expand']);
  assert.deepEqual(drumGutter(lines(EXPANDED), 3, 2).map((m) => [m.kind, m.glyph, m.actionId]), [['collapse', '-', 'drums.collapse']]);
  assert.deepEqual(drumGutter(lines(EXPANDED), 5, 2), []);
  assert.deepEqual(gutterAt(lines(SONG.replace('ample 2', 'ample 1')), 3, 1).map((m) => m.kind), ['fold']);
  assert.deepEqual(drumGutter(lines(SONG.replace('drums d', 'tremolo t')), 3, 2), []);
  assert.deepEqual(drumGutter(lines(SONG.replace('@l-2 snare', '@l-2; swing 10%; snare')), 3, 2), []);
  // a line with more statements gets no hints and no fold, as in C# (Statements.Split)
  assert.deepEqual(drumHints(lines(SONG.replace('@l-2 snare', '@l-2; swing 10%; snare')), 3), []);
  assert.equal(drumFold(lines(SONG.replace('@l-2 snare', '@l-2; swing 10%; snare')), 3), null);
});

test('hints and fold text of a one-line pattern', () => {
  assert.deepEqual(drumHints(lines(SONG), 3), [{ column: 35, text: 'beats 1, 3 · level -2' }, { column: 58, text: 'beats 2, 4' }]);
  assert.deepEqual(drumFold(lines(SONG), 3), { from: 10, text: 'pattern 2 voices · 4 hits · 1 bar' });
});

test('the view: hints by default, the summary when folded, drum labels in the quick list', () => {
  const view = noteViewOf(SONG, { foldWide: false });
  assert.equal(view.hints.length, 2);
  assert.deepEqual(view.folds, []);
  const folded = noteViewOf(SONG, { folded: new Set([lines(SONG)[3]]) });
  assert.equal(folded.folds[0].text, 'pattern 2 voices · 4 hits · 1 bar');
  assert.deepEqual(folded.hints, []);
  assert.deepEqual(viewCommandsAt(SONG, 3).map((c) => c.label), ['Fold line', 'Hide drum hints']);
});
