// The garbage gate of a live path (an AudioWorklet may not make garbage: a young-generation collection on the audio thread is a click). Shared by the
// sf2 twin, the piano worklet and the pitched-sample worker tests.

// heap growth while `render(second)` runs: windows of `seconds` after `warm` seconds, until one is quiet (V8 compiles the paths while they run, and
// until then it keeps numbers in boxes; how long that takes depends on the load of the machine). Returns the quietest window: { grown, collections }.
export async function heapGrowth(render, warm, seconds, bound, windows = 8) {
  const { PerformanceObserver } = await import('node:perf_hooks');
  let s = 0;
  for (; s < warm; s++) render(s);
  let best = null;
  for (let w = 0; w < windows; w++) {
    let collections = 0;
    // a young-generation collection is what garbage on the audio thread causes; a full one of the memory reducer (after a font was read) is not counted
    const observer = new PerformanceObserver((list) => { for (const e of list.getEntries()) if (e.detail?.kind === 1) collections++; });
    observer.observe({ entryTypes: ['gc'] });
    const before = process.memoryUsage().heapUsed;
    for (let k = 0; k < seconds; k++) render(s++);
    const grown = process.memoryUsage().heapUsed - before;
    await new Promise((resolve) => setTimeout(resolve, 20));
    observer.disconnect();
    if (!best || (collections === 0 && (best.collections > 0 || grown < best.grown))) best = { grown, collections, window: w };
    if (collections === 0 && grown < bound) break;
  }
  return best;
}
