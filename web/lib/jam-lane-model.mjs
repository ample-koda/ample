// What the lanes under the AMPLE Jam roll show: the parts of a clip and the blocks its notes reach. Pure. @ample:pianoroll-lite
// The native twin is src/Ample.Serendipity/JamLanes.cs; both read spec-tests/twins/jam-lanes.json.

/** The parts of a block in the arrangement; a block without parts shows one part from bar 1 for its bars. */
export function partsOf(node) {
  if (node.parts?.length) return node.parts;
  const bars = Number(node.params.bars);
  return [{ at: 1, length: bars >= 1 ? Math.floor(bars) : 1, name: '' }];
}

/** The blocks after a block, nearest first, as nodes: the ones its output reaches, link by link (a cable that is switched off is no way through). */
export function blocksAfter(id, nodes, links) {
  const seen = new Set([id]), order = [];
  for (const queue = [id]; queue.length;) {
    const from = queue.shift(), reached = new Set(links.filter((l) => l.from === from && !l.disabled && !l.expression).map((l) => l.to));
    for (const n of nodes) if (reached.has(n.id) && !seen.has(n.id)) { seen.add(n.id); order.push(n); queue.push(n.id); }
  }
  return order;
}
