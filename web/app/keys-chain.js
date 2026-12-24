// A block that is played live is heard through what stands behind it in the song: its filter, its reverb, the mixer and the master (M25). The same live effects as the Fuse chain, in a chain of
// their own, so keys sound while nothing plays. A chain per played block is made ahead and kept (the last two); until it is ready, and when the switch is off, the sound goes out as it is.
// @ample:virtual-keyboard
import { S, flat, subscribe } from './store.js';
import { api } from './api.js';
import { playbackOutput } from './playback-volume.js';
import { playerState } from './player.js';
import { liveNodes, liveParamsOf, liveVersionOf, onChainPreview } from './live-chain.js';
import { decodeImpulseBlob, liveEffectGraph, prepareWorklets } from './studio/preview/audio.js';
import { soloInPlan } from '../lib/live-chain-model.mjs';
import { mixerGraph, regionMergeGraph, sendGraph } from '../lib/live-mixer.mjs';
import { PLAYED, livePath } from '../lib/live-path.mjs';
import { isAutomation } from '../lib/automation-model.mjs';
import { gainAtSeconds } from '../lib/live-auto.mjs';
import { barBeats } from '../lib/meter.mjs';
import { songVersion } from '../lib/drum-grid.mjs';

const STORE = 'ample.keys.effects', MOST = 2;
const chains = new Map();   // block -> { ctx, input, signature, graphs, dispose, ... }, the oldest first
const over = new Map();     // block -> values that a knob shows and the song does not have yet
const listeners = new Set();
/** What the keys go through after their instrument; fast: what adds at most 1 ms. The old switch on is "fast", off is "off". */
export const EFFECT_CHOICES = [['all', 'All effects'], ['fast', 'Fast effects only'], ['off', 'No effects']];
const FAST_SECONDS = 0.001;
let choice = (() => { try { const saved = localStorage.getItem(STORE); return saved === '0' ? 'off' : EFFECT_CHOICES.some(([id]) => id === saved) ? saved : 'fast'; } catch { return 'fast'; } })();
const tell = () => { for (const listener of listeners) listener(); };

const tempo = () => Number(S.doc?.project?.tempo) || 120;
const pathOf = (block) => livePath({ nodes: liveNodes(), links: flat().links, block, songVersion: songVersion(S.doc?.project) });
const signatureOf = (path) => JSON.stringify([path.items, path.outputs, path.items.map((i) => (i.tpl === 'convolution' ? [liveParamsOf(i.id).ir, liveParamsOf(i.id).file] : 0)), tempo()]);
const paramsOf = (id) => {
  const params = liveParamsOf(id, over.get(id) ?? {});
  if (!isAutomation(params.gain)) return params;
  const db = gainAtSeconds(params.gain, playerState().time || 0, (barBeats() * 60) / tempo());   // a volume that moves stands where the song is
  return db === null ? params : { ...params, gain: `${Math.round(Math.max(-60, db) * 10) / 10} dB` };
};

async function build(chain, block) {
  const path = pathOf(block), signature = signatureOf(path);
  if (chain.signature === signature || chain.making === signature) { update(chain); return; }
  chain.making = signature;
  const { ctx } = chain, impulses = new Map();
  try {
    await prepareWorklets(ctx);
    for (const item of path.items.filter((i) => i.tpl === 'convolution')) {
      impulses.set(item.id, await decodeImpulseBlob(await api.effectImpulse({ path: S.path, block: item.id, params: liveParamsOf(item.id) })));
    }
  } catch { /* the convolution stays dry */ }
  if (chain.making !== signature || chain.gone) return;   // the song changed while it was made: a newer one is on its way
  const nodes = [], graphs = new Map(), sounds = new Map([[PLAYED, chain.input]]), make = () => { const node = ctx.createGain(); nodes.push(node); return node; };
  const left = [];   // effects that are left out because they delay the sound: { id, ms }
  chain.input.disconnect();
  chain.dispose?.();
  for (const item of path.items) {
    const out = make();
    sounds.set(item.id, out);
    if (item.kind === 'effect') {
      const input = make(), wet = make(), graph = liveEffectGraph(ctx, input, wet, item.tpl, paramsOf(item.id), tempo(), impulses.get(item.id), null, liveVersionOf(item.id));
      const slow = choice === 'fast' && graph.latency > FAST_SECONDS;
      if (slow) { left.push({ id: item.id, ms: graph.latency * 1000 }); graph.dispose(); } else { graphs.set(item.id, { sum: false, graph }); wet.connect(out); }
      for (const { from } of item.inputs) sounds.get(from)?.connect(slow ? out : input);
      continue;
    }
    const lanes = Math.max(4, ...item.inputs.map((i) => i.lane + 1));
    const graph = item.tpl === 'region-merge' ? regionMergeGraph(ctx) : item.tpl === 'send' ? sendGraph(ctx, lanes) : mixerGraph(ctx, lanes, { bus: item.tpl === 'bus' });
    for (const { from, lane } of item.inputs) sounds.get(from)?.connect(graph.lanes[lane]);
    graph.output.connect(out);
    if (graph.sendOutput) { const send = make(); graph.sendOutput.connect(send); sounds.set(`${item.id}:send`, send); }
    graphs.set(item.id, { sum: true, graph });
  }
  for (const id of path.outputs) sounds.get(id)?.connect(playbackOutput(ctx));
  Object.assign(chain, { signature, making: null, graphs, last: new Map(), skipped: path.skipped, left, dispose() {
    for (const { graph } of graphs.values()) graph.dispose();
    for (const node of nodes) node.disconnect();
  } });
  update(chain);
  tell();
}
function update(chain) {
  if (!chain.graphs) return;
  const anySolo = soloInPlan(flat().nodes, new Set(chain.graphs.keys()));
  for (const [id, { sum, graph }] of chain.graphs) {
    if (!flat().nodes.some((n) => n.id === id)) continue;
    const params = paramsOf(id), key = JSON.stringify([params, anySolo]);
    if (chain.last.get(id) === key) continue;
    chain.last.set(id, key);
    if (sum) graph.update(params, { anySolo }); else graph.update(params);
  }
}
const drop = (block) => {
  const chain = chains.get(block);
  if (!chain) return;
  chains.delete(block); chain.gone = true;
  chain.input.disconnect(); chain.dispose?.();
};

/** Where the live sound of a block goes: into the effects behind it, or straight out for a sound without a block. */
export function liveDestination(ctx, block) {
  if (choice === 'off' || !block || !flat().nodes.some((n) => n.id === block)) return playbackOutput(ctx);
  let chain = chains.get(block);
  if (chain && chain.ctx === ctx) { chains.delete(block); chains.set(block, chain); update(chain); return chain.input; }
  drop(block);
  chain = { ctx, input: ctx.createGain() };
  chain.input.connect(playbackOutput(ctx));   // as it is, until the effects are there
  chains.set(block, chain);
  while (chains.size > MOST) drop(chains.keys().next().value);
  build(chain, block);
  return chain.input;
}
/** "Effects while playing": all, fast or off; what stands behind a block that has no live form, and what "Fast effects only" leaves out for it. */
export const keysEffects = {
  get choice() { return choice; },
  set(value) { choice = value; try { localStorage.setItem(STORE, value); } catch { /* storage can be blocked */ } for (const block of [...chains.keys()]) drop(block); tell(); },
  skipped: (block) => chains.get(block)?.skipped ?? [],
  /** [{ id, ms }], calculated from the settings of each effect. */
  left: (block) => chains.get(block)?.left ?? [],
  onChange(listener) { listeners.add(listener); return () => listeners.delete(listener); },
};

let timer = 0;
subscribe(() => {
  if (!chains.size) return;
  clearTimeout(timer);
  timer = setTimeout(() => {
    over.clear();   // the song has the value of the knob now
    for (const [block, chain] of [...chains]) if (flat().nodes.some((n) => n.id === block)) build(chain, block); else drop(block);
  }, 60);
});
onChainPreview((block, name, value) => {
  if (!chains.size) return;
  const values = { ...(over.get(block) ?? {}) };
  if (value === null) delete values[name]; else values[name] = value;
  over.set(block, values);
  for (const chain of chains.values()) update(chain);
});
