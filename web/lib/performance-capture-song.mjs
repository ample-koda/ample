// The capture of a performance as a NEW song (Z123, the web twin of the native CaptureEdit; owner, 2026-11-26: "record your performance into a
// new song", the clips that were not played are emptied). Pure: the caller makes the song, opens it and applies the edits in one step.
// A played block gets the parts it was played for; every other placed block gets the header flag `disabled` (a block without a placement plays on
// every bar, so emptying is written as disabled), except the blocks that feed a played block or that it feeds, else the played sound would go silent.

/**
 * The played blocks and every block linked to them up or down the song (what feeds them and what they feed).
 * @param {{from: string, to: string, disabled?: boolean}[]} links
 * @param {Iterable<string>} played
 * @returns {Set<string>}
 */
export function connectedBlocks(links, played) {
  const up = new Map(), down = new Map();
  for (const l of links) {
    if (l.disabled) continue;
    if (!up.has(l.to)) up.set(l.to, []);
    up.get(l.to).push(l.from);
    if (!down.has(l.from)) down.set(l.from, []);
    down.get(l.from).push(l.to);
  }
  const keep = new Set(played);
  for (const way of [up, down]) {
    const todo = [...played], seen = new Set();
    while (todo.length) {
      const at = todo.pop();
      if (seen.has(at)) continue;
      seen.add(at);
      keep.add(at);
      for (const next of way.get(at) || []) todo.push(next);
    }
  }
  return keep;
}

/**
 * A free name for the new song: `<song>-performance-N` with the first N that is not taken (only letters, digits, `_` and `-`, as /api/songs wants).
 * @param {string} songPath the song it comes from, relative to the project
 * @param {(name: string) => boolean} taken whether `<name>.amplet` exists
 */
export function freeSongName(songPath, taken) {
  const stem = String(songPath || 'song').replace(/\\/g, '/').split('/').pop().replace(/\.amplet$/i, '').replace(/[^A-Za-z0-9_-]/g, '-').slice(0, 40) || 'song';
  for (let n = 1; ; n++) {
    const name = `${stem}-performance-${n}`;
    if (!taken(name)) return name;
  }
}

/**
 * The edits that turn a copy of the song into the captured performance.
 * @param {Record<string, {at: number, length: number, name: string}[]>} parts the parts per block (capturedParts)
 * @param {{id: string, parts?: unknown[], flags?: string[], isModule?: boolean}[]} nodes the blocks of the song
 * @param {{from: string, to: string, disabled?: boolean}[]} links its links
 * @returns {{ops: object[], emptied: string[]}}
 */
export function captureSongOps(parts, nodes, links) {
  // a clip of a block's chain (chain:block) places the block itself; a block played both ways gets one merged list
  const byBlock = {};
  for (const [clip, list] of Object.entries(parts)) {
    const block = clip.startsWith('chain:') ? clip.slice(6) : clip;
    (byBlock[block] ||= []).push(...list);
  }
  const played = Object.keys(byBlock);
  const ops = played.sort().map((block) => ({ type: 'setParts', block, parts: mergeParts(byBlock[block]) }));
  const keep = connectedBlocks(links, played);
  const emptied = nodes
    .filter((n) => !n.isModule && (n.parts?.length || 0) > 0 && !keep.has(n.id) && !(n.flags || []).includes('disabled'))
    .map((n) => n.id);
  for (const block of emptied) ops.push({ type: 'addFlag', block, flag: 'disabled' });
  return { ops, emptied };
}

// overlapping parts of one block become one
function mergeParts(list) {
  const out = [];
  for (const p of [...list].sort((a, b) => a.at - b.at || a.length - b.length)) {
    const last = out[out.length - 1];
    if (last && p.at < last.at + last.length) last.length = Math.max(last.at + last.length, p.at + p.length) - last.at;
    else out.push({ ...p });
  }
  return out;
}
