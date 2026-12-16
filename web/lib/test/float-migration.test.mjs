import test from 'node:test';
import assert from 'node:assert/strict';
import { compareRenders, migrationTable } from '../float-migration.mjs';

test('the table counts per type and gives a reason for a 16-bit type', () => {
  const rows = migrationTable(['reverb', 'reverb', 'choir', 'no-such']);
  assert.deepEqual(rows.map((r) => [r.type, r.count, r.float]), [['choir', 1, false], ['no-such', 1, false], ['reverb', 2, true]]);
  assert.equal(rows[1].reason, 'no entry in the precision table');
  assert.equal(rows[0].reason, 'integer core (16-bit output)');
});

test('equal renders differ by minus infinity and a known difference gives its level', () => {
  const x = Float32Array.from([0.5, -0.5]);
  assert.equal(compareRenders(x, x, x, x).peakDb, -Infinity);
  const y = Float32Array.from([0.6, -0.5]);
  const d = compareRenders(x, x, y, x);
  assert.ok(Math.abs(d.peakDb - 20 * Math.log10(0.1)) < 1e-4);
  assert.ok(Math.abs(d.rmsDb - 20 * Math.log10(Math.sqrt(0.01 / 4))) < 1e-4);
});
