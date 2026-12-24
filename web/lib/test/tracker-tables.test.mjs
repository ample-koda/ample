// The tables of the tracker engine in JavaScript, with the numbers that TablesTests.cs asks of C#, and the generator's own output.
import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { Tables } from '../tracker/playing/tables.mjs';
import { Kernel } from '../tracker/playing/kernel.mjs';
import { PaulaTables } from '../tracker/playing/paula-tables.g.mjs';
import { places, paulaTables } from '../../../tools/gen-tracker-tables.mjs';

const data = JSON.parse(readFileSync(new URL('../../../spec-tests/tracker/tables.json', import.meta.url), 'utf8'));

test('KP-09 the tables of slides and periods have the numbers of their formulas', () => {
  for (const t of data.tables) {
    const table = Tables[t.name];
    assert.deepEqual([table.length, table.reduce((a, b) => a + b, 0), table[1], table.at(-1)], [t.count, t.sum, t.first, t.last], t.name);
  }
  assert.equal(Tables.ModSine.join(), data.modSine.join());
});

test('KP-06 the weights between two frames are those of the formulas', () => {
  for (const [phase, ...row] of data.cubic) row.forEach((v, i) => assert.equal(Kernel.Cubic[phase * 4 + i] * 16384 + 0, v));
  for (const { name, values } of data.kernels) {
    for (const [phase, tap, v] of values) assert.ok(Math.abs(Kernel[name][phase * 8 + tap] - v) < 1e-13, `${name} ${phase} ${tap}`);
  }
});

test('KP-15 a step of the sound chip goes from all to nothing, and the file is what the generator makes', () => {
  const now = paulaTables();
  for (const name of ['A500', 'A500Light', 'A1200', 'A1200Light', 'Plain']) {
    assert.deepEqual([PaulaTables[name].length, PaulaTables[name][0], PaulaTables[name][2047]], [2048, 131072, 0], name);
    assert.equal(PaulaTables[name].join(), now[name].join(), name);
  }
});

test('a layout gives every number its own place and refuses a name twice', () => {
  const r = places({ records: [{ name: 'V', doc: 'x', fields: [['A', 1, ''], ['B', 3, ''], ['C', 1, '']] }] })[0];
  assert.deepEqual([r.count, r.fields.map((f) => f.at)], [5, [0, 1, 4]]);
  assert.throws(() => places({ records: [{ name: 'V', fields: [['A', 1, ''], ['A', 1, '']] }] }));
});
