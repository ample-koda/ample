// The way of a sound that is played live from its block to the master (M25): the effects, mixers and buses behind it, as the Fuse chain would run them
// (planChain decides per block whether it has a live form). A block without one lets the sound through as it is, and is named in `skipped`. Pure.
import { PASS_THROUGH, SUM_TYPES, planChain } from './live-chain-model.mjs';

const KEYS = new Set(['key', 'modulator', 'carrier', 'side']);   // inputs that listen to a sound and do not pass it on
/** What stands for the played block in the inputs of the items. */
export const PLAYED = '$played';

/**
 * livePath({ nodes, links, block, songVersion }) -> { items: [{ id, tpl, kind: 'effect' | 'sum', inputs: [{ from, lane }] }], outputs: [sound], skipped: [id] }.
 * Items stand in the order the sound passes them; `from` is PLAYED, an item, or `item:send` for the second output of a send; `outputs` are the sounds that go to the speakers.
 */
export function livePath({ nodes, links, block, songVersion }) {
  const byId = new Map(nodes.map((n) => [n.id, n]));
  const carries = links.filter((l) => l.type === 'audio' && !l.disabled && !l.expression && !KEYS.has(l.inName) && byId.has(l.from) && byId.has(l.to));
  const next = (id) => carries.filter((l) => l.from === id);
  const reached = new Set([block]), queue = [block];
  while (queue.length) for (const l of next(queue.shift())) if (!reached.has(l.to)) { reached.add(l.to); queue.push(l.to); }
  const inner = carries.filter((l) => reached.has(l.from) && reached.has(l.to) && l.to !== block);
  const waits = new Map([...reached].map((id) => [id, new Set(inner.filter((l) => l.to === id).map((l) => l.from))]));
  const sounds = new Map(), items = [], skipped = [], done = new Set();   // sounds: what leaves a block, per output
  const out = (l) => sounds.get(l.outName === 'send' && byId.get(l.from).tpl === 'send' ? `${l.from}:send` : l.from) ?? [];
  for (;;) {
    const id = [...reached].find((r) => !done.has(r) && [...waits.get(r)].every((w) => done.has(w)));
    if (id === undefined) break;   // done, or blocks in a loop: they are not heard
    done.add(id);
    if (id === block) { sounds.set(id, [PLAYED]); continue; }
    const feeds = inner.filter((l) => l.to === id), node = byId.get(id), through = [...new Set(feeds.flatMap(out))];
    const plan = PASS_THROUGH.has(node.tpl) ? null : planChain({ nodes, links, target: id, takeOf: () => 'live', songVersion });
    const item = plan?.ok ? plan.items.find((i) => i.id === id && (i.kind === 'effect' || i.kind === 'sum')) : null;
    if (!item) { sounds.set(id, through); if (!PASS_THROUGH.has(node.tpl)) skipped.push(id); continue; }
    const lane = (l) => (SUM_TYPES.has(node.tpl) ? Math.max(0, Number(/\d+$/.exec(l.inName)?.[0] ?? 1) - 1) : 0);
    items.push({ id, tpl: item.tpl, kind: item.kind, inputs: feeds.flatMap((l) => out(l).map((from) => ({ from, lane: lane(l) }))) });
    sounds.set(id, [id]);
    if (node.tpl === 'send') sounds.set(`${id}:send`, [`${id}:send`]);
  }
  const ends = [...done].filter((id) => !inner.some((l) => l.from === id));
  const outputs = [...new Set(ends.flatMap((id) => sounds.get(id)))];
  return { items, outputs: outputs.length ? outputs : [PLAYED], skipped };
}
