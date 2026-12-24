// A tracker block next to the other views of the song: its patterns and channels on the Playlist, and its lanes and patterns as pads of the Performance workspace.
// What a block plays is worked out once per text of the song and drawn when it is there. @ample:tracker-lanes
import { $, el } from './ui.js';
import { flat, S } from './store.js';
import { trackerState } from './tracker-source.js';
import { notesPath, padNames, trackerArrangement } from '../lib/tracker-host/arrangement.mjs';
import { trackerPadSound } from '../lib/tracker-host/sound-file.mjs';

const RATE = 44_100, MOST_CHANNELS = 64, HEIGHT = 20;
const made = new Map();   // block -> { text, files, played: null while it is worked out, or false when it cannot play }
let files = 0;
document.addEventListener('ample:files-changed', () => { files++; });

const stateOf = (node) => trackerState(node, node.params, { rate: RATE, bars: 0 });

/** What a block plays, or null while it is worked out (then() is called when it is there) and when it cannot play. */
export function playedOf(node, then) {
  const known = made.get(node.id), text = S.doc?.text ?? '', path = S.path;
  if (known && known.text === text && known.files === files && known.path === path) return known.played || null;
  // the last picture stays until the new one is there, unless it is of another song
  const entry = { text, files, path, played: null }, last = known?.path === path ? known.played : null;
  made.set(node.id, entry);
  stateOf(node).then((state) => trackerArrangement(state)).catch(() => false).then((played) => {
    if (made.get(node.id) !== entry) return;   // the song went on
    entry.played = played;
    then();
  });
  return last || null;
}

/** Fills the rows of a block. subRow(label, kind) gives { row, track }; axis: the bars of the view (BarAxis); first: the first bar of the block. */
export function trackerRows(node, { subRow, axis, first, colour, select }) {
  const played = playedOf(node, () => { if ($('#b-playlist')?.classList.contains('on')) import('./playlist.js').then((m) => m.renderPlaylist()); });
  if (!played) return [];
  const { row, track } = subRow(`${node.id} patterns`, 'patterns'), rows = [row];
  const open = (order) => import('./tracker.js').then((m) => m.openTracker(node.id, { order, row: 0 }));
  for (const span of played.spans) {
    const at = first + span.at, words = `Order ${span.order}, pattern ${span.pattern}${span.name === String(span.pattern) ? '' : ` ${span.name}`}, from bar ${Math.round(at * 100) / 100}`;
    const piece = el('div', { className: 'pl-pattern', title: `${words}. Double-click or Enter opens it.`, textContent: span.name, tabIndex: 0 });
    piece.setAttribute('role', 'button');
    piece.setAttribute('aria-label', words);
    piece.style.left = `${axis.x(at)}px`;
    piece.style.width = `${axis.width(at, span.bars)}px`;
    piece.style.setProperty('--pattern', `var(--sectl-${colour(span.name)}, var(--acc))`);
    piece.onclick = () => select(node.id);
    piece.ondblclick = () => open(span.order);
    piece.onkeydown = (e) => { if (e.key === 'Enter') { e.preventDefault(); open(span.order); } };
    track.append(piece);
  }
  for (const channel of played.channels.slice(0, MOST_CHANNELS)) {
    const line = subRow(`${node.id} · ${channel.name}`, 'channel'), last = channel.notes.at(-1), xOf = (bars) => axis.width(first, bars), wide = Math.ceil(xOf(last.at + last.bars)) + 1;
    const svg = document.createElementNS('http://www.w3.org/2000/svg', 'svg'), path = document.createElementNS('http://www.w3.org/2000/svg', 'path');
    svg.setAttribute('class', 'pl-notes');
    svg.setAttribute('width', wide);
    svg.setAttribute('height', HEIGHT);
    svg.setAttribute('role', 'img');
    svg.setAttribute('aria-label', `${channel.notes.length} note${channel.notes.length === 1 ? '' : 's'} of channel ${channel.name}`);
    svg.style.left = `${axis.x(first)}px`;
    path.setAttribute('d', notesPath(channel.notes, xOf, HEIGHT));
    svg.append(path);
    line.track.append(svg);
    rows.push(line.row);
  }
  return rows;
}

const nodeOf = (id) => flat().nodes.find((n) => n.id === id && n.tpl === 'tracker');

/** The names of the pads of a tracker block; [] when it cannot be read (the check of the song says why). */
export const trackerPads = async (node) => { try { return padNames(await stateOf(node)); } catch { return []; } };

/** What the pads are made of, so that a view knows when to ask again. */
export const trackerPadKey = () => JSON.stringify([S.path, files, S.doc?.text ?? '']);

const sounds = new Map();
/** The sound of a pad as an AudioBuffer of this context, cut to its loop. */
export async function trackerPadBuffer(id, name, context) {
  const node = nodeOf(id);
  if (!node) throw new Error(`The block ${id} is not in the song.`);
  const key = `${id}|${name}|${trackerPadKey()}`;
  if (!sounds.has(key)) {
    for (const old of sounds.keys()) if (old.startsWith(`${id}|${name}|`)) sounds.delete(old);
    const sound = await trackerPadSound(await stateOf(node), name), buffer = context.createBuffer(2, sound.left.length, sound.rate);
    buffer.copyToChannel(sound.left, 0);
    buffer.copyToChannel(sound.right, 1);
    sounds.set(key, buffer);
  }
  return sounds.get(key);
}
