// The notes over a bar line, from the cases the native roll reads too (tests/Ample.Serendipity.Tests/RollTiesTests.cs).
import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { drawRow, lengthRows, mergedRows, moveRows, placeRows, quantizeRowsBy, resizeRows } from '../lite-gestures.mjs';
import { barBeats, setBarBeats } from '../meter.mjs';
import { format, parse } from '../notes-model.mjs';

const PPQ = 1_000_000, END = 1000 * PPQ, ticks = (beats) => Math.round(beats * PPQ);
const { cases } = JSON.parse(readFileSync(new URL('../../../spec-tests/nectar/tied-notes.json', import.meta.url), 'utf8'));
const inOrder = (text) => text.split(' ').map((entry) => ({ entry, f: entry.split(':').map(Number.parseFloat) }))
  .sort((a, b) => a.f[0] - b.f[0] || a.f[1] - b.f[1] || a.f[3] - b.f[3]).map((e) => e.entry).join(' ');
const inMeter = (beats, run) => { const before = barBeats(); setBarBeats(beats); try { run(); } finally { setBarBeats(before); } };

for (const c of cases) {
  test(c.name, () => inMeter(c.beatsPerBar, () => {
    const model = parse(c.notes, PPQ), rows = mergedRows(model);
    assert.equal(format(model), c.notes);   // opened and not changed
    // sample-compare-ok: the notes of a case, not samples
    if (c.whole) assert.deepEqual(rows.map((r) => [r.at / PPQ, r.length / PPQ, r.pitch]), c.whole);
    if (!c.do) return;
    const next = 'move' in c.do ? moveRows(model, [rows[c.do.move]], ticks(c.do.by), c.do.pitch, END) : resizeRows(model, [rows[c.do.resize]], ticks(c.do.by), END);
    assert.equal(inOrder(format(next)), c.out);
  }));
}

test('three triplets that are drawn one after the other fill the last beat of a bar exactly', () => {
  let model = parse('', PPQ);
  for (const k of [9, 10, 11]) model = drawRow(model, Math.round((k * PPQ) / 3), 60, 333334, END);
  const rows = mergedRows(model);
  assert.equal(rows.length, 3);
  assert.ok(rows.every((r) => r.tie === undefined));
  assert.equal(rows.at(-1).at + rows.at(-1).length, 4 * PPQ);
});

test('a tool puts a whole note at a new place, also over a bar line', () => {
  const model = parse('1:0:4:60:96;tie=3 2:0:2:60:96;tie=3', PPQ), [row] = mergedRows(model);
  const next = placeRows(model, new Map([[row.index, { ...row, at: 2 * PPQ }]]), END);
  assert.equal(format(next), '1:2:2:60:96;tie=3 2:0:4:60:96;tie=3');
  assert.equal(placeRows(model, new Map([[row.index, { ...row }]]), END), model);   // nothing moved: the very same model
});

test('a note that grows stops at the next one of its pitch', () => {
  const model = parse('1:0:1:60:96 1:3:1:60:96', PPQ);
  assert.equal(format(lengthRows(model, new Map([[0, 8 * PPQ]]), END)), '1:0:3:60:96 1:3:1:60:96');
});

test('half a quantize moves a note half of the way and keeps its length', () => {
  const model = parse('1:0.1:0.5:60:96', PPQ);
  assert.equal(format(quantizeRowsBy(model, mergedRows(model), PPQ / 4, END, 0.5)), '1:0.05:0.5:60:96');
  assert.equal(format(quantizeRowsBy(model, mergedRows(model), PPQ / 4, END, 1)), '1:0:0.5:60:96');
});
