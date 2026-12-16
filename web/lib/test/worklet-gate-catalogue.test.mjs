// The catalogue the garbage gates play (worklet-gate-specs.mjs) against the worklets of web/lib: every processor a worklet registers is played, and
// every entry names a processor that its file registers, so a new worklet cannot miss the gates and a renamed or removed one cannot leave an entry
// that tests nothing (#2744). It reads the sources only; no worklet is loaded.
import test from 'node:test';
import assert from 'node:assert/strict';
import { readdirSync, readFileSync } from 'node:fs';
import { SPECS } from './worklet-gate-specs.mjs';

const LIB = new URL('../', import.meta.url);
// [file, processor name] of every registerProcessor('name', ...) in the modules of web/lib
const REGISTERED = readdirSync(LIB).filter((f) => f.endsWith('.mjs')).sort()
  .flatMap((f) => [...readFileSync(new URL(f, LIB), 'utf8').matchAll(/registerProcessor\('([a-z0-9-]+)'/g)].map((m) => [f, m[1]]));

test('every processor a worklet of web/lib registers is played by the gates', () => {
  const gated = new Set(SPECS.map((s) => `${s.file} ${s.name}`));
  assert.equal(REGISTERED.length, 29, 'the processors of web/lib (change this count with the catalogue)');
  assert.deepEqual(REGISTERED.map(([f, name]) => `${f} ${name}`).filter((pair) => !gated.has(pair)), []);
});

test('every entry of the catalogue names a processor its file registers', () => {
  const registered = new Set(REGISTERED.map(([f, name]) => `${f} ${name}`));
  assert.deepEqual(SPECS.filter((s) => !registered.has(`${s.file} ${s.name}`)).map((s) => `${s.id}: ${s.file} ${s.name}`), []);
});
