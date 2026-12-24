// The catalogue the garbage gates play (worklet-gate-specs.mjs) against the worklets of web/lib: every processor a worklet registers is played, and
// every entry names a processor that its file registers, so a new worklet cannot miss the gates and a renamed or removed one cannot leave an entry
// that tests nothing (#2744). It reads the sources only; no worklet is loaded.
import test from 'node:test';
import assert from 'node:assert/strict';
import { readdirSync, readFileSync } from 'node:fs';
import { FLOAT_FILES, SPECS } from './worklet-gate-specs.mjs';

const LIB = new URL('../', import.meta.url);
// [file, processor name] of every registerProcessor('name', ...) in the modules of web/lib and its folder tracker-host
const FILES = ['', 'tracker-host/'].flatMap((folder) => readdirSync(new URL(folder, LIB)).filter((f) => f.endsWith('.mjs')).sort().map((f) => folder + f));
const REGISTERED = FILES
  .flatMap((f) => [...readFileSync(new URL(f, LIB), 'utf8').matchAll(/registerProcessor\('([a-z0-9-]+)'/g)].map((m) => [f, m[1]]));

test('every processor a worklet of web/lib registers is played by the gates', () => {
  const gated = new Set(SPECS.map((s) => `${s.file} ${s.name}`));
  assert.equal(REGISTERED.length, 32, 'the processors of web/lib (change this count with the catalogue)');
  assert.deepEqual(REGISTERED.map(([f, name]) => `${f} ${name}`).filter((pair) => !gated.has(pair)), []);
});

test('every worklet that knows the float mode of ample 3 is played in it', () => {
  const known = FILES.filter((f) => /-worklet\.mjs$/.test(f) && /\bthis\.float\b/.test(readFileSync(new URL(f, LIB), 'utf8')));
  assert.deepEqual([...FLOAT_FILES].sort(), known.sort());
});

// the measured loop of a garbage gate makes nothing itself: what stands in for the browser is made before it, or the test blames the processor for its own arrays
const MADE_IN_A_LOOP = /\bfor \([^\n]*\.process\((?:[^()\n]*[[{])/;

test('a garbage gate hands the processor the same objects every block', () => {
  const tests = new URL('./', import.meta.url), gates = readdirSync(tests).filter((f) => f.endsWith('.mjs')).map((f) => [f, readFileSync(new URL(f, tests), 'utf8')])
    .filter(([f, text]) => f !== 'worklet-gate-catalogue.test.mjs' && /\bheapGrowth\(/.test(text));
  assert.ok(gates.length >= 5, 'the gates are found');
  const loops = gates.flatMap(([f, text]) => [...text.matchAll(/^const (?:playSecond|second)\b[\s\S]*?\n\};/gm)].map(([body]) => [f, body]));
  assert.deepEqual(loops.filter(([, body]) => body.split('\n').some((line) => MADE_IN_A_LOOP.test(line) || /^\s+\w+\.process\([^()]*[[{]/.test(line))).map(([f]) => f), []);
  assert.ok(MADE_IN_A_LOOP.test('  for (let at = 0; at < RATE; at += BLOCK) { processor.process([], outputs); }'), 'the shape that made 32 bytes a block is seen');
});

test('every entry of the catalogue names a processor its file registers', () => {
  const registered = new Set(REGISTERED.map(([f, name]) => `${f} ${name}`));
  assert.deepEqual(SPECS.filter((s) => !registered.has(`${s.file} ${s.name}`)).map((s) => `${s.id}: ${s.file} ${s.name}`), []);
});
