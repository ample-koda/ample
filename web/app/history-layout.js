// The drawings and texts of the history views, worked out without a page: the tree of the branch manager, the graph and the list of revisions, and
// what the detail pane says. The twin of src/Ample.Serendipity/HistoryLayout.cs; spec-tests/twins/history-layout.json holds the two together.

import { fmtTime, lineChain, lineParent, mergedInto, shortId, startingAt, visibleNodes } from './history-model.js';

const MARGIN = 20, LEVEL_WIDTH = 260, ROW_HEIGHT = 130, MAX_DOTS = 8;

/** The branches that are shown, and the nearest shown branch each one hangs under (a branch whose parent was dropped still exists). */
function shownTree(m, withDropped) {
  const lines = m.lines.filter((l) => withDropped || !l.archived), shown = new Set(lines.map((l) => l.name));
  const parent = new Map(lines.map((l) => {
    let p = lineParent(m, l.name);
    while (p && !shown.has(p)) p = lineParent(m, p);
    return [l.name, p];
  }));
  return { lines, parent, children: (name) => lines.filter((l) => parent.get(l.name) === name) };
}

/** The branches that have branches of their own (what "Fold all" folds). */
export function foldable(m, withDropped) {
  const tree = shownTree(m, withDropped);
  return tree.lines.filter((l) => tree.children(l.name).length).map((l) => l.name);
}

/**
 * The tree of branches: one row per branch, one column per level.
 * @returns {{ boxes: { line, parent, x, y, tip, dots, hasChildren, folded, onPath, match }[], width: number, height: number }} `match` is null when nothing is searched
 */
export function branchTree(m, { chosen = null, folded = new Set(), withDropped = false, query = '' } = {}) {
  const tree = shownTree(m, withDropped), needle = String(query ?? '').trim().toUpperCase();
  const path = new Set(m.lines.some((l) => l.name === chosen) ? lineChain(m, chosen) : []);
  const has = (text) => String(text ?? '').toUpperCase().includes(needle);
  const boxes = [];
  const walk = (line, parent, depth) => {
    const tip = m.byId.get(line.head) ?? null, children = tree.children(line.name), shut = folded.has(line.name) && children.length > 0;
    boxes.push({
      line, parent, x: MARGIN + depth * LEVEL_WIDTH, y: MARGIN + boxes.length * ROW_HEIGHT, tip,
      dots: m.h.nodes.filter((n) => m.lineOf.get(n.nodeId) === line.name).slice(-MAX_DOTS),
      hasChildren: children.length > 0, folded: shut, onPath: path.has(line.name), match: needle ? has(line.name) || has(tip?.message) : null,
      mergedInto: mergedInto(m, line.name),
    });
    if (!shut) children.forEach((child) => walk(child, line.name, depth + 1));
  };
  tree.lines.filter((l) => !tree.parent.get(l.name)).forEach((l) => walk(l, null, 0));
  const edge = (key, room) => (boxes.length ? Math.max(...boxes.map((b) => b[key])) + room + MARGIN : 0);
  return { boxes, width: edge('x', LEVEL_WIDTH), height: edge('y', ROW_HEIGHT) };
}

/**
 * The revisions in the order they are drawn, each with its lane and the revision its line runs to: the nearest one before it that is shown.
 * `dashed` says that revisions between the two are left out. Revisions that no branch reaches any more have a lane of their own, with an empty name.
 */
export function revisionGraph(m, advanced, newestFirst) {
  const nodes = [...visibleNodes(m, advanced)];
  if (newestFirst) nodes.reverse();
  const branchOf = (n) => m.lineOf.get(n.nodeId) ?? null, used = new Set(nodes.map((n) => branchOf(n) ?? ''));
  const lanes = [...m.lines.map((l) => l.name), ''].filter((name) => used.has(name)), shown = new Set(nodes.map((n) => n.nodeId));
  const drawn = (id) => {
    let node = m.byId.get(id), skipped = false;
    while (node && !shown.has(node.nodeId)) { node = m.byId.get(node.parentId); skipped = true; }
    return [node?.nodeId ?? null, !!node && skipped];
  };
  const slots = nodes.map((n, i) => {
    const [parent, dashed] = drawn(n.parentId), [other, otherDashed] = drawn(n.otherId);
    const merges = other !== null && other !== parent && other !== n.nodeId;
    const branch = branchOf(n), tags = m.tagsAt.get(n.nodeId) ?? [], starts = startingAt(m, n.nodeId);
    const here = n.nodeId === m.hereId, studio = n.nodeId === m.studioId, name = branch ?? 'no branch';
    const marks = [name, ...starts.map((b) => `branch: ${b}`), here && 'here', studio && '★ studio', n.reduxRef, ...tags.map((t) => `tag: ${t}`)].filter(Boolean);
    return {
      node: n, branch, lane: lanes.indexOf(branch ?? ''), parent, dashed, here, studio, dropped: m.archived.has(branch),
      merged: merges ? other : null, mergedDashed: (merges && otherDashed) || null,   // the revision of the other branch that a merge brought in
      above: i % 2 === 1,   // the labels alternate: one below the dot, the next above it, so a label has two columns of room instead of one
      labels: [n.message.length > 21 ? `${n.message.slice(0, 20)}…` : n.message, ...starts.map((b) => `branch ${b}`), ...tags.map((t) => `tag ${t}`)],
      name: `Checkpoint ${shortId(n.nodeId)}: ${n.message} (${name})`,
      meta: `${shortId(n.nodeId)}  ${marks.join(' · ')}  ·  ${fmtTime(n.at)}`,
    };
  });
  return { lanes, slots };
}

/** What a revision holds and what it does not. */
export const REVISION_SCOPE = 'A checkpoint holds the source files of the project (songs, components, lyrics, sequences, text). '
  + 'Audio samples and project settings are not part of it, so going back to it does not bring them back.';

/** The facts of a revision, `[name, value]` in order; the ids only when `advanced`. */
export function revisionFacts(m, n, advanced) {
  const branch = m.lineOf.get(n.nodeId) ?? null, tip = branch !== null && m.headOf(branch) === n.nodeId;
  const is = [n.nodeId === m.hereId && 'here', n.nodeId === m.studioId && 'studio'].filter(Boolean).join(', ');
  return [
    ['message', n.message],
    ['branch', `${branch ?? 'none'}${tip ? ' (tip)' : ''}${m.archived.has(branch) ? ' (dropped)' : ''}`],
    ['kind', n.kind || '-'],
    ['time', fmtTime(n.at)],
    ['files', `${n.files} source file${n.files === 1 ? '' : 's'}`],
    ['AMPLE Redux', n.reduxRef || '-'],
    ['is', is || '-'],
    ['tags', (m.tagsAt.get(n.nodeId) ?? []).join(', ') || '-'],
    ...(advanced ? [['id', n.nodeId], ['parent', n.parentId || '-']] : []),
  ];
}

const SWITCH = 'Switch the open work to the branch that ends at this checkpoint. Open work is saved or put aside first.';

/** The Go button of a revision for an answer of goTargets: its text, its tip, and whether there is anywhere to go. */
export function goButton(target) {
  if (target.kind === 'current') return { label: 'You are on this branch', tip: 'The project is at this checkpoint already.', enabled: false };
  if (target.kind === 'one') return { label: `Switch to ${target.name}`, tip: SWITCH, enabled: true };
  if (target.kind === 'many') return { label: 'Switch to a branch here...', tip: SWITCH, enabled: true };
  const tip = 'No branch ends at this checkpoint: a new branch is made from it and you switch to it. Open work is saved or put aside first.';
  return { label: 'Create a branch here and switch...', tip, enabled: true };
}
