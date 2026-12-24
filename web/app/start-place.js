// Where the song starts: the bar somebody clicked on a ruler while it stood still (issue 46). It belongs to this page and this song, never to the text. Stop goes back to it, a second Stop to bar 1.
import { S, flat } from './store.js';
import { el } from './ui.js';
import { SongPlaces } from '../lib/song-places.mjs';
import { startIn } from '../lib/transport-place.mjs';

const places = new Map();   // song path -> bar
const listeners = new Set();
const songBars = () => Math.max(0, ...flat().nodes.flatMap((n) => (n.parts || []).map((p) => p.at + p.length - 1)));

export const startBar = () => startIn(places.get(S.path) ?? 1, songBars());
export function setStartBar(bar) {
  const next = startIn(bar, songBars());
  if (next === startBar()) return;
  if (next === 1) places.delete(S.path); else places.set(S.path, next);
  for (const listener of [...listeners]) listener(next);
}
/** The second of a take of the whole song at which Play starts. */
export const startSeconds = () => { const bar = startBar(); return bar > 1 ? new SongPlaces(S.doc?.project).secondsAt(bar) : 0; };
/** The mark on a ruler at the start place; leftOf(bar) gives its place in pixels. Null at bar 1, where every song starts. */
export function startMark(leftOf) {
  const bar = startBar();
  return bar === 1 ? null : el('div', { className: 'start-mark', style: `left:${leftOf(bar)}px`, title: `Space starts at bar ${bar}. Stop twice: bar 1` });
}
/** Runs listener(bar) after a change; gives back what ends it. */
export function onStartBar(listener) { listeners.add(listener); return () => listeners.delete(listener); }
