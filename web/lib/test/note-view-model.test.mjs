import test from 'node:test';
import assert from 'node:assert/strict';
import { noteViewOf, viewCommandsAt } from '../note-view-model.mjs';

const song = 'composition "x" { ample 2  tempo 120  master-seed 1 }\n\nmidi-clip lead {\n  notes 1:0:1:45:100 1:2:1:45:90\n  bars 2\n}\n';
const notesLine = '  notes 1:0:1:45:100 1:2:1:45:90';
const lineStart = song.indexOf(notesLine);

test('a hint chip follows every note of a notes line, the text stays as it is', () => {
  const v = noteViewOf(song, { hints: true });
  assert.deepEqual(v.hints, [
    { pos: lineStart + '  notes 1:0:1:45:100'.length, text: 'A2 · 1 beat · v100' },
    { pos: lineStart + notesLine.length, text: 'A2 · 1 beat · v90' },
  ]);
  assert.deepEqual(v.folds, []);
  assert.deepEqual(v.controls[4].map((c) => [c.kind, c.glyph, c.tooltip]), [['fold', '▾', 'Fold line'], ['expand', '+', 'Expand notes']]);
  assert.deepEqual(noteViewOf(song, { hints: false }).hints, []);
});

test('a notes line wider than the editor is folded to its summary, unless the person opened it', () => {
  const v = noteViewOf(song, { columns: 20 });
  assert.deepEqual(v.folds, [{ from: lineStart + 8, to: lineStart + notesLine.length, text: '2 notes · A2 · bar 1', line: 3 }]);
  assert.deepEqual(v.hints, []);
  assert.equal(v.controls[4][0].glyph, '▸');
  assert.deepEqual(noteViewOf(song, { columns: 20, unfolded: new Set([notesLine]) }).folds, []);
  assert.deepEqual(noteViewOf(song, { columns: 20, foldWide: false }).folds, []);
  assert.equal(noteViewOf(song, { folded: new Set([notesLine]) }).folds.length, 1);
});

test('the quick actions of the view at a notes line', () => {
  assert.deepEqual(viewCommandsAt(song, 3, { hints: true }).map((c) => c.label), ['Fold line', 'Hide note hints']);
  assert.deepEqual(viewCommandsAt(song, 3, { hints: false, folded: true }).map((c) => c.label), ['Unfold line', 'Show note hints']);
  assert.deepEqual(viewCommandsAt(song, 4), []);
});
