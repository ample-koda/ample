// What the history views draw, derived from GET /api/history/graph. Pure, no DOM. @ample:history @ample:branches

import { byName } from '../lib/fuzzy.mjs';

/** Orders lines: studio, garage, then the others by name. */
const order = (a, b) => (a.name === 'studio' ? -1 : b.name === 'studio' ? 1 : a.name === 'garage' ? -1 : b.name === 'garage' ? 1 : byName(a.name, b.name));

export function histModel(h) {
  if (!h) return null;
  const byId = new Map(h.nodes.map((n) => [n.nodeId, n]));
  const lines = [...h.lines].sort(order);
  const lineOf = new Map();
  for (const l of lines) {
    let id = l.head;
    while (id && !lineOf.has(id)) {
      lineOf.set(id, l.name);
      const n = byId.get(id);
      id = n ? n.parentId : null;
    }
  }
  const tagsAt = new Map();
  h.tags.forEach((t) => tagsAt.set(t.nodeId, [...(tagsAt.get(t.nodeId) || []), t.name]));
  const headOf = (name) => (h.lines.find((l) => l.name === name) || {}).head;
  const archived = new Set(h.lines.filter((l) => l.archived).map((l) => l.name));
  return { h, byId, lines, lineOf, tagsAt, archived, hereId: headOf(h.current), studioId: headOf('studio'), headOf };
}

/** The revisions to draw: everything in advanced view, otherwise the recent ones and what matters. */
export function visibleNodes(m, advanced) {
  if (advanced) return m.h.nodes;
  const tips = new Set(m.lines.filter((l) => !l.archived).map((l) => l.head));
  const matters = (n) => tips.has(n.nodeId) || n.nodeId === m.studioId || n.nodeId === m.hereId || m.tagsAt.has(n.nodeId) || n.parentId === null;
  // a checkpoint that AMPLE made by itself before a switch of branch is left out unless it matters
  const nodes = m.h.nodes.filter((n) => !m.archived.has(m.lineOf.get(n.nodeId)) && (n.kind !== 'auto' || matters(n)));
  return nodes.filter((n, i) => i >= nodes.length - 14 || matters(n));
}

/** The branches that start at a revision of another branch and have no revision of their own yet. */
export const startingAt = (m, nodeId) => m.lines.filter((l) => !l.archived && l.head === nodeId && m.lineOf.get(nodeId) !== l.name).map((l) => l.name);

/** The line a line was forked from (the line of the parent of its first revision), or null. */
export function lineParent(m, name) {
  const mine = m.h.nodes.filter((n) => m.lineOf.get(n.nodeId) === name);
  const first = mine[0];
  if (!first) {
    // A line that has no revision of its own yet starts at a revision that belongs to another line.
    const head = m.h.lines.find((l) => l.name === name);
    const owner = head ? m.lineOf.get(head.head) : null;
    return owner && owner !== name ? owner : null;
  }
  if (!first.parentId) return null;
  const pl = m.lineOf.get(first.parentId);
  return pl && pl !== name ? pl : null;
}

/** The branch that the newest checkpoint of a branch was merged into (of several, the newest merge), or null when it has something no merge brought anywhere. */
export function mergedInto(m, name) {
  const head = m.headOf(name);
  if (!head) return null;
  const into = m.h.nodes.filter((n) => n.kind === 'merge' && n.otherId === head && !n.undone).map((n) => holder(m, n, name));
  return into.filter((line) => line && line !== name && !m.archived.has(line)).at(-1) ?? null;
}

// The branch that holds a merge: the one it is drawn on when that one still has it, else the first open branch that has it (the branch it
// was made on took it back with a restore, or was dropped, and a branch that was made after the merge kept it). A history that does not say
// who holds it: the branch it is drawn on.
function holder(m, merge, merged) {
  const drawn = m.lineOf.get(merge.nodeId);
  if (!Array.isArray(merge.heldBy)) return drawn;
  return drawn && merge.heldBy.includes(drawn) ? drawn : m.lines.map((l) => l.name).find((l) => l !== merged && merge.heldBy.includes(l));
}

/** From the root line down to the given line. */
export function lineChain(m, name) {
  const chain = [name];
  let p = lineParent(m, name);
  while (p && !chain.includes(p)) { chain.unshift(p); p = lineParent(m, p); }
  return chain;
}

/** Lines forked directly from the given line. */
export function lineChildren(m, name, withArchived) {
  return m.lines.filter((l) => (withArchived || !l.archived) && lineParent(m, l.name) === name).map((l) => l.name);
}

export const shortId = (id) => (id ? id.replace(/^node:/, '').slice(0, 8) : '-');
/** A time of the history (UTC) in the time of this computer, cut to minutes; a text that is no time is cut only. */
export function fmtTime(t) {
  if (!t) return '-';
  const at = String(t).includes('T') ? new Date(t) : null;
  if (!at || Number.isNaN(at.getTime())) return String(t).slice(0, 16).replace('T', ' ');
  const two = (n) => String(n).padStart(2, '0');
  return `${at.getFullYear()}-${two(at.getMonth() + 1)}-${two(at.getDate())} ${two(at.getHours())}:${two(at.getMinutes())}`;
}

/** Recent compare choices plus any older revision supplied by the action that opened Compare. */
/** A reference the way the server wants it when a line and a tag may share a name: line:NAME or tag:NAME. A revision id stays as it is. */
export function qualifyRef(m, ref) {
  if (!ref || /^(line|tag):/.test(ref)) return ref;
  if (m.lines.some((l) => l.name === ref)) return `line:${ref}`;
  if (m.h.tags.some((t) => t.name === ref)) return `tag:${ref}`;
  return ref;
}

/** The revisions the Compare picker lists: every named checkpoint, whatever its age, and the latest twenty of the others, in their order. */
export function comparableNodes(nodes, recent = 20) {
  const keep = new Set(nodes.slice(-recent).map((n) => n.nodeId));
  return nodes.filter((n) => keep.has(n.nodeId) || n.kind === 'checkpoint');
}

export function compareRefs(m, refA, refB) {
  const refs = [
    ...m.lines.map((l) => [`line:${l.name}`, `branch ${l.name} (newest checkpoint)`]),
    ...m.h.tags.map((t) => [`tag:${t.name}`, `tag ${t.name}`]),
    ...comparableNodes(m.h.nodes).map((n) => [n.nodeId, `${shortId(n.nodeId)} ${n.message}`]),
  ];
  for (const ref of [refA, refB].map((r) => qualifyRef(m, r))) if (ref && !refs.some(([value]) => value === ref)) {
    const node = m.byId.get(ref);
    refs.push([ref, node ? `${shortId(node.nodeId)} ${node.message}` : ref]);
  }
  return refs;
}
