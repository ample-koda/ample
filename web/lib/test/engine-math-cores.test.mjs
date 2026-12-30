// The cores of engine-math make no garbage in the worst case for a caller: V8 inlines no function at all. Which calls it inlines depends on the order in which it compiles
// them, and on a busy machine the compiler comes late: the galactic then made 2 MB a second, for a sine that boxed its numbers between two functions of the core. A run with
// the usual flags shows that once in a while, this one always. The flag is of this process (node --test runs each file alone) and is set before the module is loaded.
import test from 'node:test';
import assert from 'node:assert/strict';
import v8 from 'node:v8';
import { heapGrowth } from './heap-growth.mjs';

v8.setFlagsFromString('--no-turbo-inlining');
const m = await import('../engine-math.mjs');

const R = m.REGISTER, SINK = new Float64Array(1);
// each core in a loop of its own; a and b go in as whole numbers, so the loop itself has no number in a box
const LOOPS = {
  sinCosCore: (n) => { for (let i = 0; i < 128; i++) { R[0] = (n + i) * 1e-3; m.sinCosCore(); SINK[0] += R[0] + R[1]; } },
  expCore: (n) => { for (let i = 0; i < 128; i++) { R[0] = ((n + i) % 3000) * 1e-3; m.expCore(); SINK[0] += R[0]; } },
  exp2Core: (n) => { for (let i = 0; i < 128; i++) { R[0] = ((n + i) % 3000) * 1e-3; m.exp2Core(); SINK[0] += R[0]; } },
  exp10Core: (n) => { for (let i = 0; i < 128; i++) { R[0] = ((n + i) % 3000) * 1e-3; m.exp10Core(); SINK[0] += R[0]; } },
  logCore: (n) => { for (let i = 0; i < 128; i++) { R[0] = 1 + (n + i) * 1e-3; m.logCore(); SINK[0] += R[0]; } },
  log2Core: (n) => { for (let i = 0; i < 128; i++) { R[0] = 1 + (n + i) * 1e-3; m.log2Core(); SINK[0] += R[0]; } },
  tanhCore: (n) => { for (let i = 0; i < 128; i++) { R[0] = ((n + i) % 3000) * 1e-3; m.tanhCore(); SINK[0] += R[0]; } },
  powCore: (n) => { for (let i = 0; i < 128; i++) { R[0] = 1.5 + (n % 7); R[1] = ((n + i) % 3000) * 1e-3; m.powCore(); SINK[0] += R[0]; } },
  cbrtCore: (n) => { for (let i = 0; i < 128; i++) { R[0] = 1 + (n + i) * 1e-3; m.cbrtCore(); SINK[0] += R[0]; } },
};

test('a core of engine-math makes no garbage where V8 inlines nothing', async (t) => {
  for (const [name, block] of Object.entries(LOOPS)) {
    await t.test(name, async () => {
      const { grown, collections } = await heapGrowth((s) => { for (let b = 0; b < 344; b++) block((s * 344 + b) % 100000); }, 2, 1, 4096);
      assert.equal(collections, 0, `${name}: no collection while it runs`);
      assert.ok(grown < 4096, `${name}: the heap grew ${grown} bytes for 44,032 calls`);
    });
  }
});
