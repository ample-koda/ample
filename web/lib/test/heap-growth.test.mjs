// The measuring of the garbage gates (heap-growth.mjs): what makes nothing is quiet, and what makes something every block is seen, also when a full collection falls in the measuring.
import test from 'node:test';
import assert from 'node:assert/strict';
import v8 from 'node:v8';
import vm from 'node:vm';
import { heapGrowth } from './heap-growth.mjs';

v8.setFlagsFromString('--expose-gc');
const collect = vm.runInNewContext('gc'), BLOCKS = 344, kept = { last: null, sum: new Float64Array(1) };

test('a block that makes an array is seen, whatever is collected meanwhile', async () => {
  let garbage = Array.from({ length: 50_000 }, (_, i) => [i]);   // what a full collection finds from before
  let second = 0;
  const { grown } = await heapGrowth(() => {
    for (let b = 0; b < BLOCKS; b++) kept.last = [b];
    second++;
    if (second === 4) { garbage = null; collect(); }
  }, 2, 1, 4096);
  assert.equal(garbage, null, 'the collection fell in a window');
  assert.ok(grown >= BLOCKS * 16, `the heap grew ${grown} bytes: at least 16 a block`);
});

test('a block that makes nothing is quiet', async () => {
  // this block is so small that V8 does not compile it within ten seconds of it, and keeps its sum in boxes until
  // then (11 KB a second; 0.3 KB from the 20th second on): warm it longer
  const { grown, collections } = await heapGrowth(() => { for (let b = 0; b < BLOCKS; b++) kept.sum[0] += b; }, 200, 1, 4096);
  assert.ok(grown < 4096 && collections === 0, `the heap grew ${grown} bytes`);
});
