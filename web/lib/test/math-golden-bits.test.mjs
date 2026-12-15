// The golden table spec-tests/engine-math/golden-bits.tsv (written by tools/gen-math-golden.mjs) for the browser twins: every row is one function of
// EngineMath (web/lib/engine-math.mjs) or DeterministicMath (web/lib/deterministic-math.mjs) at one input, with the bits it must give. The C# test
// tests/Ample.Math.Tests/GoldenBitsTests.cs reads the same rows. A NaN, input or result, counts as 7FF8000000000000 on both sides.
import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import * as engine from '../engine-math.mjs';
import * as det from '../deterministic-math.mjs';

const NAN_BITS = '7FF8000000000000';
const view = new DataView(new ArrayBuffer(8));
const bits = (v) => {
  if (Number.isNaN(v)) return NAN_BITS;
  view.setFloat64(0, v);
  return view.getBigUint64(0).toString(16).toUpperCase().padStart(16, '0');
};
const fromHex = (hex) => {
  view.setBigUint64(0, BigInt(`0x${hex}`));
  return view.getFloat64(0);
};

// the table's function name -> the twin's call (a two-argument function gets b; the others get undefined)
const CALLS = {
  'EngineMath.Asin': (a) => engine.asin(a),
  'EngineMath.Atan2': (a, b) => engine.atan2(a, b),
  'EngineMath.Cbrt': (a) => engine.cbrt(a),
  'EngineMath.Sin': (a) => engine.sin(a),
  'EngineMath.Cos': (a) => engine.cos(a),
  'EngineMath.Tan': (a) => engine.tan(a),
  'EngineMath.SinCos.Sin': (a) => engine.sinCos(a)[0],
  'EngineMath.SinCos.Cos': (a) => engine.sinCos(a)[1],
  'EngineMath.Exp': (a) => engine.exp(a),
  'EngineMath.Exp10': (a) => engine.exp10(a),
  'EngineMath.Exp2': (a) => engine.exp2(a),
  'EngineMath.Tanh': (a) => engine.tanh(a),
  'EngineMath.Log': (a) => engine.log(a),
  'EngineMath.Log2': (a) => engine.log2(a),
  'EngineMath.Log10': (a) => engine.log10(a),
  'EngineMath.Pow': (a, b) => engine.pow(a, b),
  'DeterministicMath.Exp': (a) => det.exp(a),
  'DeterministicMath.Exp2': (a) => det.exp2(a),
  'DeterministicMath.Exp10': (a) => det.exp10(a),
  'DeterministicMath.Sin': (a) => det.sin(a),
  'DeterministicMath.Cos': (a) => det.cos(a),
  'DeterministicMath.SinAndCos.Sin': (a) => det.sinCos(a)[0],
  'DeterministicMath.SinAndCos.Cos': (a) => det.sinCos(a)[1],
};

// functions of the table that the browser has no twin for, each with its reason; the test asserts this set exactly (it can only shrink)
const NOT_IN_BROWSER = new Set();

const ROWS = readFileSync(new URL('../../../spec-tests/engine-math/golden-bits.tsv', import.meta.url), 'utf8').split('\n')
  .filter((line) => line && !line.startsWith('#') && !line.startsWith('function\t'))
  .map((line) => line.split('\t'));

test('the golden table is read whole: every row has four cells and the functions it names are the ones the twins have', () => {
  assert.ok(ROWS.length > 6000, `only ${ROWS.length} rows`);
  for (const row of ROWS) assert.equal(row.length, 4, row.join(' '));
  const missing = [...new Set(ROWS.map(([fn]) => fn))].filter((fn) => !(fn in CALLS));
  assert.deepEqual(missing.sort(), [...NOT_IN_BROWSER].sort());
});

test('every row of the golden table gives the recorded bits in the browser twin (EngineMath and DeterministicMath)', () => {
  const failures = [];
  for (const [fn, a, b, expected] of ROWS) {
    if (NOT_IN_BROWSER.has(fn)) continue;
    const got = bits(CALLS[fn](fromHex(a), b === '-' ? undefined : fromHex(b)));
    if (got !== expected) failures.push(`${fn}(${a}${b === '-' ? '' : `, ${b}`}): expected ${expected}, got ${got}`);
  }
  assert.deepEqual(failures, []);
});
