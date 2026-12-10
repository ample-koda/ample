import test from 'node:test';
import assert from 'node:assert/strict';
import { parseTables } from '../macro-tables.mjs';

function file(type, name = 't') {
  const b = [...'MUTB'].map((c) => c.charCodeAt(0)).concat([1, 0, 0, 0, name.length], [...name].map((c) => c.charCodeAt(0)), [type, 1, 0, 0, 0, 7]);
  return Uint8Array.from(b);
}

test('a table file is read by the element type number', () => {
  const t = parseTables(file(1));
  assert.deepEqual([...t.t], [7]);
  assert.ok(t.t instanceof Uint8Array);
});

test('an unknown element type is refused, and a table named like an object member is only data', () => {
  assert.throws(() => parseTables(file(9)), /unknown table type/);
  const t = parseTables(file(1, '__proto__'));
  assert.deepEqual([...t['__proto__']], [7]);
  assert.equal(Object.getPrototypeOf(t), null);
});
