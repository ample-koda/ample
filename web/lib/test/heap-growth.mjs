// The garbage gate of a live path (an AudioWorklet may not make garbage: a young-generation collection on the audio thread is a click). Shared by the
// sf2 twin, the piano worklet and the pitched-sample worker tests.

import { setFlagsFromString } from 'node:v8';

// V8 compiles a hot path on a thread of its own, and until that is done the path keeps its numbers in boxes. In a full round that thread waits for a core: all eight windows
// were over before it had one, and the striking keys counted 66 KB (alone 21 KB). So each window starts when the compiler has no work left. (Switching the thread off with
// a flag does nothing here: V8 reads that one at its start.)
// The flag stays on in this test process: a collection may drop the compiled text of the function, and it is parsed again then.
setFlagsFromString('--allow-natives-syntax');
const compiled = new Function('%FinalizeOptimization();');

// heap growth while `render(second)` runs: windows of `seconds` after `warm` seconds, until one is quiet (V8 compiles the paths while they run, and
// until then it keeps numbers in boxes; how long that takes depends on the load of the machine). Returns the quietest window: { grown, collections }.
// A window with a full collection in it measures nothing: the heap shrinks by what was made long before, and a path that makes garbage in every block
// looked quiet (the piano with 56 bytes a block was green). Such a window is played again, at most `windows` times; without one good window grown is Infinity.
// Bound 0 compares two numbers and is no gate: every window counts then, and the test looks itself at a number below zero.
export async function heapGrowth(render, warm, seconds, bound, windows = 8) {
  const { PerformanceObserver } = await import('node:perf_hooks');
  let s = 0;
  for (; s < warm; s++) render(s);
  let best = null, again = windows;
  for (let w = 0; w < windows; w++) {
    let collections = 0, full = false;
    // a young-generation collection (1) is what garbage on the audio thread causes; a full one (4) is of the memory reducer (after a font was read)
    const observer = new PerformanceObserver((list) => { for (const e of list.getEntries()) if (e.detail?.kind === 1) collections++; else if (e.detail?.kind === 4) full = true; });
    observer.observe({ entryTypes: ['gc'] });
    compiled();
    const before = process.memoryUsage().heapUsed;
    for (let k = 0; k < seconds; k++) render(s++);
    const grown = process.memoryUsage().heapUsed - before;
    await new Promise((resolve) => setTimeout(resolve, 20));
    observer.disconnect();
    if (bound > 0 && (full || grown < 0)) { if (again-- > 0) w--; continue; }
    if (!best || (collections === 0 && (best.collections > 0 || grown < best.grown))) best = { grown, collections, window: w };
    if (collections === 0 && grown < bound) break;
  }
  return best ?? { grown: Infinity, collections: 0, window: windows };
}
