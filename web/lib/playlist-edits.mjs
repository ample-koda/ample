// What the menus of the Playlist offer for a line, and the blocks a line is made of. Pure: the graph of the song (graph.js) and a line (playlist-model.mjs) go in. The
// native Studio does the same in PlaylistChoices.cs; spec-tests/twins/playlist-edits.json holds them together. The edits themselves are the shared ones of both
// Studios (line.* and clip.* of docs/song-edits.md). @ample:playlist-actions
import { kindOf } from './playlist-model.mjs';

const BUSES = new Set(['bus', 'mixer']);

/** Every block of a line: its chain, its sources, the steps of its notes and its lanes. */
export const blocksOf = (line) => new Set([...line.chain, ...line.sources.map((s) => s.block), ...line.noteSides.flatMap((n) => n.steps), ...line.lanes].filter(Boolean));

/** The block whose sound stands for the line: the last of its chain, else its first source. */
export const headOf = (line) => line.chain.at(-1) || line.sources.find((s) => s.block)?.block || null;

/** The blocks that go when a line is removed; what another line reads of them stays (line.remove). */
export const ownBlocks = (line) => [...new Set([...line.chain, ...line.sources.flatMap((s) => [...s.pre, s.block]), ...line.noteSides.flatMap((n) => n.steps), ...line.lanes])].filter(Boolean);

/** The effects that can be put in a chain, by type. */
export const effectTypes = (templates) => templates.filter((t) => !t.component && t.category === 'Effects' && kindOf(t.id, t) === 'chain' && !['group', 'variants'].includes(t.id)
  && t.inputs.some((p) => p.type === 'audio' && p.name !== 'key') && t.outputs.some((p) => p.type === 'audio')).map((t) => t.id).sort();

/** The sources a new line can start with, by type. */
export const sourceTypes = (templates) => templates.filter((t) => !t.component && kindOf(t.id, t) === 'source').map((t) => t.id).sort();

/** The buses a line can play into, or with `sends` the buses and sends it can feed as well (not one it feeds already). */
export function targetsOf(graph, line, sends = false) {
  const own = blocksOf(line), head = headOf(line);
  return graph.nodes.filter((n) => (BUSES.has(n.tpl) || (sends && n.tpl === 'send')) && !own.has(n.id)
    && !(sends && graph.links.some((l) => l.to === n.id && l.from === head))).map((n) => n.id);
}
