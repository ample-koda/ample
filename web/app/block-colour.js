// The colour of a block, the same wherever it shows (channel rack, Playlist, arrangement, mixer, Structure). In the three native themes it is the colour of
// the group of the block, as in Serendipity; in the other themes it stays a hue of its name. Its own tint goes before both.
import { familyColour, groupColours } from '../lib/group-colours.mjs';
import { tintColour, tintOf } from '../lib/tint.mjs';
import { S, blockById as nodeOf } from './store.js';

const hueOf = (id) => [...String(id)].reduce((h, c) => (h * 31 + c.charCodeAt(0)) % 360, 7);
const native = () => document.documentElement.hasAttribute('data-native');
// the groups of the song change only with a new S.groups (a view edit reads the text again): their colours are worked out once for it
const worked = new WeakMap();
function groups() {
  let colours = worked.get(S.groups);
  if (!colours) worked.set(S.groups, colours = groupColours(Object.values(S.groups)));
  return colours;
}
const tintColourOf = (id) => {
  const tint = tintOf(nodeOf(id)?.params);
  return tint ? tintColour(tint) : null;
};

/** A block by itself: null in a native theme when it has no tint and no group. */
export function blockColour(id, params) {
  const tint = tintOf(params);
  if (tint) return tintColour(tint);
  return native() ? groups().ofBlock(id) : `hsl(${hueOf(id)} 60% 58%)`;
}

/** The head of a group. */
export const groupColour = (id) => (native() ? groups().ofGroup(id) : null);

/** A line of the Playlist (PlaylistView.LineColour): the tint of its take or of its only sound, else the group of its take or of its first block. */
export function lineColour(line) {
  const take = line.clips[0]?.block;
  if (!native()) return take ? blockColour(take, nodeOf(take)?.params) : null;
  const sounds = new Set(line.sources.map((s) => s.block).filter((b) => b && line.clips.some((c) => c.source === b || c.block === b)));
  const tint = tintColourOf(take) ?? (sounds.size <= 1 ? line.blocks.map(tintColourOf).find(Boolean) : null);
  if (tint) return tint;
  const colours = groups();
  return colours.ofBlock(take) ?? line.blocks.map(colours.ofBlock).find(Boolean) ?? null;
}

/** A clip (PlaylistView.ClipColour): the tint of its block or instrument, else the group of its block, else the colour of its line or of its kind. */
export function clipColour(clip, line) {
  if (!native()) return blockColour(clip.block, nodeOf(clip.block)?.params);
  return tintColourOf(clip.block) ?? tintColourOf(clip.source) ?? groups().ofBlock(clip.block)
    ?? (line ? lineColour(line) : null) ?? familyColour(nodeOf(clip.block)?.tpl ?? '');
}

/** Gives an element its colour for the style sheets (--mc, class has-mc); none takes it away, so the sheet shows its own. */
export function setBlockColour(node, colour) {
  node.classList.toggle('has-mc', Boolean(colour));
  if (colour) node.style.setProperty('--mc', colour);
  else node.style.removeProperty('--mc');
}
