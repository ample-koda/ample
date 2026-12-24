// What a person does with the groups of the canvas and the Playlist, as edits of the song text: the rules are in src/Ample.Language/SongEdits/ViewEdits.Groups.cs
// (docs/song-edits.md), this file only says what was done and what is chosen after it. @ample:view-edits
import { S, edit, flat, notify, viewEdits, viewWritable } from './store.js';
import { toast } from './ui.js';

/** Groups these blocks. Returns the id of the new group, or null when it was refused. */
export async function makeGroup(ids, title) {
  if (S.moduleStack.length) { toast('Groups are made at the song level.'); return null; }
  const wanted = new Set(ids);
  const blocks = flat().nodes.filter((n) => wanted.has(n.id)).map((n) => ({ name: n.id, x: n.x, y: n.y }));
  const made = await viewEdits([{ type: 'view.group', blocks, title: title || null }]);
  return made?.selection?.kind === 'group' ? made.selection.names[0] : null;
}

export const removeGroups = (ids) => viewEdits(ids.map((group) => ({ type: 'view.ungroup', group })));
export const renameGroup = (group, title) => viewEdits([{ type: 'view.rename-group', group, title }]);

/** Shows or hides the contents of a group on its card; while a state is only being looked at, on the page alone. */
export function expandGroup(group, on) {
  if (viewWritable()) return viewEdits([{ type: 'view.expand', group, on }]);
  S.groups[group].expanded = on;
  notify();
  return Promise.resolve(null);
}

/** Moves blocks ({ id, x, y }) and cards of groups ({ group, side, x, y }; side 'in' or 'out' for the cards inside a group) as one step. */
export function moveOnCanvas(blocks, cards) {
  if (!cards.length) return edit(blocks.map(({ id, x, y }) => ({ type: 'setLayout', block: id, x, y })));
  return viewEdits([{ type: 'view.place', blocks: blocks.map(({ id, x, y }) => ({ name: id, x, y })), cards }]);
}

export const nameGroupPort = (group, key, name) => viewEdits([{ type: 'view.port-name', group, key, name }]);
export const exposeInput = (group, block, input, portType, on) => viewEdits([{ type: 'view.expose-input', group, block, input, portType, on }]);
export const exposeOutput = (group, block, out, name, portType, on) => viewEdits([{ type: 'view.expose-output', group, block, out, name, portType, on }]);

/** Chooses what the play button of a group plays. */
export const playGroupOutput = (group, key) => {
  if (viewWritable()) return viewEdits([{ type: 'view.play-output', group, key }]);
  S.groups[group].playOut = key;
  notify();
  return Promise.resolve(null);
};
