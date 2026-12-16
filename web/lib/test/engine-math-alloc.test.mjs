// engine-math makes no garbage (#2744): a live voice calls exp, pow and the others per block, and an AudioWorklet may not allocate. Its functions put
// their numbers through a Float64Array register (engine-math.mjs), so a warm caller boxes nothing. The rework kept the steps and their order: the
// hashes below are those of the functions before it (origin/main 01c81e945, measured: the same bits on 13.7 million inputs as well).
import test from 'node:test';
import assert from 'node:assert/strict';
import { createHash } from 'node:crypto';
import * as m from '../engine-math.mjs';
import { scaledIncrement, centsToRatioQ16 } from '../synth-one.mjs';
import { heapGrowth } from './heap-growth.mjs';

function inputSet() {
  const values = [0, -0, 1, -1, 0.5, -0.5, 2, 10, Math.PI, -Math.PI, 709, 709.5, 710, -745, -745.2, -746, 1e-300, 5e-324, 2.2250738585072014e-308,
    1.7976931348623157e308, Infinity, -Infinity, NaN, 2 ** 51, 2 ** 52, 1e16, 1e300, 0.9999999999999999, 1.0000000000000002];
  let seed = 2744;
  const next = () => { seed = (Math.imul(seed, 1664525) + 1013904223) >>> 0; return seed / 4294967296; };
  for (let i = 0; i < 20000; i++) values.push((next() * 2 - 1) * 2 ** (Math.floor(next() * 120) - 60), (next() * 2 - 1) * 1500, next() * 4 - 2);
  return values;
}

const BEFORE = {
  exp: 'a25eb122ff66d582', exp2: '3a32a6b4cd760df1', exp10: '79f367b72ac024dc', log: 'f41dfcef4ed4f159', log2: '3a5832969f5bc2fb', log10: 'd428876f962976e9',
  sin: 'd7ba6712c13f597a', cos: 'b7b56f5213a5d489', tan: '4ebc39d91e037473', tanh: 'd8d3d6a4be6ea55f', asin: '21b0e5fab9aa76e4', cbrt: 'ac5e2e9bc8a4151f',
  pow: 'eb2bca29a74d1b44', atan2: '9723b91cc4e9cc5a', magnitude: 'd3010da5b03b8004',
};

// one block of 128 calls per function, each its own function so V8 compiles it on its own as a voice's block is
const SINK = new Float64Array(1);   // a block keeps its sum here: a number it returned to a caller that does not inline it would be boxed
const BLOCKS = {
  exp: (b) => { let s = 0; for (let i = 0; i < 128; i++) s += m.exp((b + i) * 1e-4 - 3); SINK[0] += s; },
  exp2: (b) => { let s = 0; for (let i = 0; i < 128; i++) s += m.exp2((b + i) * 1e-4); SINK[0] += s; },
  exp10: (b) => { let s = 0; for (let i = 0; i < 128; i++) s += m.exp10((b + i) * 1e-5); SINK[0] += s; },
  log: (b) => { let s = 0; for (let i = 0; i < 128; i++) s += m.log(1 + (b + i) * 1e-4); SINK[0] += s; },
  // log2 through its core: the wrapper, once compiled on its own (as by the warm-up above), is past the size V8 inlines and boxes its numbers, so a
  // caller that may not allocate uses m.log2Core with REGISTER (#2767)
  log2: (b) => { let s = 0; for (let i = 0; i < 128; i++) { m.REGISTER[0] = 1 + (b + i) * 1e-4; m.log2Core(); s += m.REGISTER[0]; } SINK[0] += s; },
  log10: (b) => { let s = 0; for (let i = 0; i < 128; i++) s += m.log10(1 + (b + i) * 1e-4); SINK[0] += s; },
  pow: (b) => { let s = 0; for (let i = 0; i < 128; i++) s += m.pow(1.5 + (b % 7), (b + i) * 1e-5); SINK[0] += s; },
  sin: (b) => { let s = 0; for (let i = 0; i < 128; i++) s += m.sin((b + i) * 1e-3); SINK[0] += s; },
  cos: (b) => { let s = 0; for (let i = 0; i < 128; i++) s += m.cos((b + i) * 1e-3); SINK[0] += s; },
  tan: (b) => { let s = 0; for (let i = 0; i < 128; i++) s += m.tan((b + i) * 1e-5); SINK[0] += s; },
  tanh: (b) => { let s = 0; for (let i = 0; i < 128; i++) s += m.tanh((b + i) * 1e-4 - 2); SINK[0] += s; },
  asin: (b) => { let s = 0; for (let i = 0; i < 128; i++) s += m.asin(((b + i) % 1000) * 1e-3); SINK[0] += s; },
  atan2: (b) => { let s = 0; for (let i = 0; i < 128; i++) s += m.atan2((b + i) * 1e-3 - 1, 0.7); SINK[0] += s; },
  cbrt: (b) => { let s = 0; for (let i = 0; i < 128; i++) s += m.cbrt(1 + (b + i) * 1e-3); SINK[0] += s; },
  magnitude: (b) => { let s = 0; for (let i = 0; i < 128; i++) s += m.magnitude((b + i) * 1e-3, 0.7); SINK[0] += s; },
};

test('engine-math makes no garbage once warm: 344 blocks of 128 calls a second for 3 s, per function (the gate of an AudioWorklet)', async () => {
  // each function first runs 60,000 times on its own, as the bit test below does and as another caller in the process may: V8 then compiles it on its
  // own, and a block compiled after that inlines it only while it is small. log2 was not (its steps were in the wrapper) and boxed its numbers (#2767).
  const xs = inputSet();
  for (const name of Object.keys(BLOCKS)) {
    const f = m[name];
    for (let i = 0; i < xs.length; i++) SINK[0] += f.length === 2 ? f(xs[i], 0.5) || 0 : f(xs[i]) || 0;
  }
  for (const [name, block] of Object.entries(BLOCKS)) {
    const second = (s) => { for (let b = 0; b < 344; b++) block((s * 344 + b) % 100000); };
    const { grown, collections } = await heapGrowth(second, 2, 3, 4096);
    assert.equal(collections, 0, `${name}: no collection while it runs`);
    assert.ok(grown < 4096, `${name}: the heap grew ${grown} bytes for 132,096 calls`);
  }
});

test('engine-math gives the bits it gave before it was made free of garbage, for every function on 60,029 inputs and their edges', () => {
  const xs = inputSet();
  for (const [name, hash] of Object.entries(BEFORE)) {
    const f = m[name], results = new Float64Array(xs.length);
    for (let i = 0; i < xs.length; i++) results[i] = f.length === 2 ? f(xs[i], xs[(i * 7919 + 13) % xs.length]) : f(xs[i]);
    assert.equal(createHash('sha256').update(new Uint8Array(results.buffer)).digest('hex').slice(0, 16), hash, name);
  }
  const [s, c] = m.sinCos(1.25);
  assert.deepEqual([s, c], [m.sin(1.25), m.cos(1.25)]);
});

test('the step of a synth voice in a glide is the BigInt product of before, in whole numbers of a double (no BigInt per sample)', () => {
  const old = (base, ratio) => { const product = (BigInt(base) * BigInt(ratio)) >> 16n; return Number(BigInt.asUintN(32, product < 1n ? 1n : product)); };
  for (const base of [0, 1, 2, 65535, 65536, 2147483648, 4294967294, 4294967295, 97391549, 3123456789]) {
    for (let cents = -12000; cents <= 12000; cents += 7) assert.equal(scaledIncrement(base, centsToRatioQ16(cents)), old(base, centsToRatioQ16(cents)), `${base} ${cents}`);
  }
  assert.equal(scaledIncrement(-5, 65536), old(-5, 65536));   // outside the whole-number reach: the BigInt way
  const sink = new Float64Array(1);
  return heapGrowth((s) => { for (let i = 0; i < 44100; i++) sink[0] += scaledIncrement(97391549 + s, centsToRatioQ16(i % 2400 - 1200)); }, 2, 3, 4096)
    .then(({ grown, collections }) => { assert.equal(collections, 0); assert.ok(grown < 4096, `the heap grew ${grown} bytes`); });
});
