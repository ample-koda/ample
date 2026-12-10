import test from 'node:test';
import assert from 'node:assert/strict';
import { evaluate, readNotes } from '../note-pipeline.mjs';

// swing(amount, grid) on notes that are near, not exactly on, a grid point (review of NT3, 2026-12-01)
const run = Array.from({ length: 16 }, (_, i) => `1:${i * 0.25}:0.25:${60 + i}:100`).join(' ');
const trip = Array.from({ length: 12 }, (_, i) => `1:${(Math.round(i * 1e6 / 3) / 1e6).toFixed(6)}:0.25:${60 + i}:100`).join(' ');
// the first piece of each note (a note pushed past the bar line is written as tied pieces)
const at = (text) => { const m = new Map(); for (const n of readNotes(text, [])) if (!m.has(n.pitch)) m.set(n.pitch, n.at); return m; };
const notesOf = (expr, sources) => { const r = evaluate(expr, { sources, tempo: 120, master: 1n }); assert.deepEqual(r.errors, []); return at(r.notes); };

test('a humanized note is swung by the parity of the grid step it is nearest to', () => {
  const before = notesOf('r.notes |> humanize(timing=2ms, seed=1)', { r: run });
  const after = notesOf('r.notes |> humanize(timing=2ms, seed=1) |> swing(50%, 0.25beat)', { r: run });
  for (let i = 0; i < 16; i++) assert.equal(after.get(60 + i) - before.get(60 + i), i % 2 === 1 ? 125000 : 0, `note ${i}`);
});

test('a grid that is not a whole number of micro-beats (1/12) swings every odd step', () => {
  const before = at(trip), after = notesOf('t.notes |> swing(50%, 1/12)', { t: trip });
  for (let i = 0; i < 12; i++) assert.equal(after.get(60 + i) - before.get(60 + i), i % 2 === 1 ? 166666 : 0, `note ${i}`);
});

test('a note far from every grid point stays where it is', () => {
  const after = notesOf('n.notes |> swing(50%, 0.25beat)', { n: '1:0.375:0.25:60:100' });
  assert.equal(after.get(60), 375000);
});
