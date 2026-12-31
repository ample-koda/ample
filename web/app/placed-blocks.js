// The blocks of the open song with what range-take.mjs needs to say where each lies, for the preview and the live chain.
import { songVersion } from '../lib/drum-grid.mjs';
import { effectWindowOf } from '../lib/live-chain-model.mjs';
import { flat, S } from './store.js';

/** The blocks of the song. `window`: an effect that plays only its own bars behind a mixer (effectWindowOf). `bars`: the length a block without clips names itself. */
export function placedBlocks() {
  const { nodes, links } = flat(), byId = new Map(nodes.map((n) => [n.id, n])), version = songVersion(S.doc?.project);
  return (S.doc?.blocks || []).map((b) => {
    const node = byId.get(b.name);
    if (b.parts?.length) return node && effectWindowOf(node, byId, links, version) ? { ...b, window: true } : b;
    const bars = Math.trunc(Number.parseFloat(node?.params?.bars));
    return Number.isFinite(bars) ? { ...b, bars: Math.max(1, bars) } : b;
  });
}
