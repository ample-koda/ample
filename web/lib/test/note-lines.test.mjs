import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { collapse, expand, noteHint, readEntry, rewrite, summary, toEntry, toLine } from '../note-lines.mjs';
import { compactMidiNotes } from '../expanded-midi-notes.js';
import { gutterAt } from '../line-actions.mjs';

const table = JSON.parse(readFileSync(new URL('../../../spec-tests/note-lines/cases.json', import.meta.url), 'utf8'));

test('every case of the shared table gives its text (twin of NoteLinesTests)', () => {
  const wrong = [];
  const check = (name, expected, actual) => { if (expected !== actual) wrong.push(`${name}: expected ${expected}, got ${actual}`); };
  for (const c of table.entries) {
    check(c.name, c.line, toLine(c.entry));
    check(`${c.name} (back)`, c.entry, toEntry(c.line));
  }
  for (const c of table.lines) check(c.name, c.entry, toEntry(c.line));
  for (const c of table.expand) {
    const actual = expand(c.line);
    check(c.name, c.lines ? c.lines.join('\n') : null, actual ? actual.join('\n') : null);
    if (actual) check(`${c.name} (collapsed)`, c.collapsed, collapse(actual));
  }
  for (const c of table.collapse) check(c.name, c.line, collapse(c.lines));
  for (const c of table.rewrite) {
    const actual = rewrite(c.block, c.value);
    check(c.name, c.lines ? c.lines.join('\n') : null, actual ? actual.join('\n') : null);
  }
  for (const c of table.summary) check(c.name, c.text, summary(c.line)?.text ?? null);
  for (const c of table.hints) check(c.name, c.text, noteHint(readEntry(c.entry)));
  assert.deepEqual(wrong, []);
});

test('the browser reads one-line notes inside notes { } as the parser does', () => {
  const source = 'notes {\n  note A2  at 1:0  len 1  vel 100\n  note C#4  at 1:2  len 1  vel 90  ch 0  bank 0  prog 5  pan=20\n}';
  assert.equal(compactMidiNotes(source, 1_000_000), '1:0:1:45:100 1:2:1:61:90:0:0:5;pan=20');
  assert.equal(compactMidiNotes(source.replace('vel 100', 'vel 100  gate 2'), 1_000_000), null);
});

const song = 'composition "x" { ample 2  tempo 120  master-seed 1 }\n\nmidi-clip lead {\n  notes 1:0:1:45:100 1:2:1:45:90\n  bars 2\n}\n';

test('the gutter of a notes line folds and expands; the expanded block collapses (twin of LineActions.GutterAt)', () => {
  const lines = song.split('\n');
  assert.deepEqual(gutterAt(lines, 3, 2).map((g) => g.kind), ['fold', 'expand']);
  assert.deepEqual(gutterAt(lines, 3, 1).map((g) => g.kind), ['fold']);
  const expanded = [...lines.slice(0, 3), ...expand(lines[3]), ...lines.slice(4)];
  assert.deepEqual(gutterAt(expanded, 3, 2).map((g) => [g.kind, g.glyph, g.actionId]), [['collapse', '-', 'notes.collapse']]);
  assert.deepEqual(gutterAt(expanded, 4, 2), []);
  const other = song.replace('midi-clip lead', 'synth lead').split('\n');
  assert.deepEqual(gutterAt(other, 3, 2), []);
  const two = song.replace('1:2:1:45:90\n  bars 2', '1:2:1:45:90; bars 2').split('\n');
  assert.deepEqual(gutterAt(two, 3, 2), []);
});
