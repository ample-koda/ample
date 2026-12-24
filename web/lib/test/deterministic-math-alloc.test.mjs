// deterministic-math makes no garbage (#2744): the mda twins, modal and others ask it per block or per sample (the SubSynth oscillator takes sin per
// sample), and an AudioWorklet may not allocate. Its double-doubles now live in the slots of one Float64Array (deterministic-math.mjs). The rework kept
// the steps and their order: the hashes below are those of the functions before it (origin/main 2ad9c9089; measured as well: the same bits on 12
// million inputs, and the same errors outside the reach).
import test from 'node:test';
import assert from 'node:assert/strict';
import { createHash } from 'node:crypto';
import * as m from '../deterministic-math.mjs';
import { heapGrowth } from './heap-growth.mjs';

function inputSet(reach) {
  const values = [0, -0, 1, -1, 0.5, Math.PI, -Math.PI, 2 * Math.PI, 1e-20, 5e-324, reach, -reach];
  let seed = 2744;
  const next = () => { seed = (Math.imul(seed, 1664525) + 1013904223) >>> 0; return seed / 4294967296; };
  for (let i = 0; i < 4000; i++) values.push((next() * 2 - 1) * reach, (next() * 2 - 1) * reach * 2 ** -Math.floor(next() * 40), next() * 40 - 20);
  return values;
}

const BEFORE = { exp: 'bb6c1bd97b3c6f5c', exp2: 'acf94a1c54583d96', exp10: 'db61589d2145abf0', sin: 'f72c44ba042ca6e3', cos: '5ab7aec71c674280' };
const REACH = { exp: 700, exp2: 1009, exp10: 303, sin: 1e6, cos: 1e6 };

// one block of 128 calls per function, each its own function so V8 compiles it on its own as a voice's block is; the sum is kept in SINK (a number
// returned to a caller that does not inline the block would be boxed)
const SINK = new Float64Array(1);
const BLOCKS = {
  exp: (b) => { let s = 0; for (let i = 0; i < 128; i++) s += m.exp((b + i) * 1e-4 - 3); SINK[0] += s; },
  exp2: (b) => { let s = 0; for (let i = 0; i < 128; i++) s += m.exp2((b + i) * 1e-4); SINK[0] += s; },
  exp10: (b) => { let s = 0; for (let i = 0; i < 128; i++) s += m.exp10((b + i) * 1e-5); SINK[0] += s; },
  sin: (b) => { let s = 0; for (let i = 0; i < 128; i++) s += m.sin((b + i) * 1e-3); SINK[0] += s; },
  cos: (b) => { let s = 0; for (let i = 0; i < 128; i++) s += m.cos((b + i) * 1e-3); SINK[0] += s; },
};

test('deterministic-math makes no garbage once warm: 344 blocks of 128 calls a second for 3 s, per function (the gate of an AudioWorklet)', async () => {
  // the loop calls every block once before the measuring, as a host calls process() of many processors: with one block alone V8 compiles that block into the loop,
  // in its middle tier, and there each result of exp is a number in a box (704768 bytes a second, 16 a call; the block by itself makes none)
  let block = null;
  const second = (s) => { for (let b = 0; b < 344; b++) block((s * 344 + b) % 100000); };
  for (block of Object.values(BLOCKS)) second(0);
  for (const [name, own] of Object.entries(BLOCKS)) {
    block = own;
    const { grown, collections } = await heapGrowth(second, 2, 3, 4096);
    assert.equal(collections, 0, `${name}: no collection while it runs`);
    assert.ok(grown < 4096, `${name}: the heap grew ${grown} bytes for 132,096 calls`);
  }
});

test('deterministic-math gives the bits it gave before it was made free of garbage, on 12,012 inputs per function', () => {
  for (const [name, hash] of Object.entries(BEFORE)) {
    const xs = inputSet(REACH[name]), results = new Float64Array(xs.length);
    for (let i = 0; i < xs.length; i++) results[i] = m[name](xs[i]);
    assert.equal(createHash('sha256').update(new Uint8Array(results.buffer)).digest('hex').slice(0, 16), hash, name);
  }
  assert.deepEqual(m.sinCos(0.75), [m.sin(0.75), m.cos(0.75)]);
  assert.throws(() => m.exp(701), /The exponent must be a number whose power fits a double/);
  assert.throws(() => m.exp10(Number.NaN), /The exponent must be a number whose power fits a double/);
  assert.throws(() => m.sin(1e6 + 1), /The angle must be a number from -1,000,000 to 1,000,000 radians/);
});
