// The garbage gate of every live worklet under a smaller inlining budget than V8's (#2744), shared by the worklet-gates-tight-*.test.mjs files.
// Which calls V8 inlines depends on the order it compiles them in, and a number passed to or from a call it does not inline is boxed: the
// ensemble went red in 7 runs of 40 that way. Under this budget a path that leans on inlining goes red on every run, so a compile order cannot
// make one red now and then; a block that passes no number to a call, keeps its per-sample state in a class of its own or a typed array and
// makes no closure per call stays green under it. Importing this module sets the flag, before the test file loads a worklet (its other imports
// are node's own); each file is its own process (node --test), so the flag and the globals of worklet-gate.mjs are its own.
import v8 from 'node:v8';

// the budget every gated worklet meets (V8's own is 920); a worklet that could not meet it without a deep rework would be listed in LOOSE with
// its reason and played at 600 in a file of its own: none is
export const TIGHT = 300;
export const LOOSE = [];
v8.setFlagsFromString(`--max-inlined-bytecode-size-cumulative=${TIGHT}`);

/** The gate tests of these groups (worklet-gate-specs.mjs) under the budget, all in this process, one after another, as a page plays its blocks. */
export async function tightGates(...groups) {
  const { gateTests } = await import('./worklet-gate-specs.mjs');
  gateTests(groups, ` under the inlining budget ${TIGHT}`);
}
