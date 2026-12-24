// How Play makes the song when its build is out of date (transport.start): exact, the whole song is built first and sounds as the export; live, the browser plays what it can make itself at once and
// only the rest comes from the server. A song that is built already is played as it is, in both ways. The web has no engine of the name Fuse or Pulse: both are its live way.
import { behaviour, onBehaviour } from './workflow.js';
import { playWay } from '../lib/transport-place.mjs';

const KEY = 'ample.play.last';
let chosen = null, setting = null;   // chosen: a choice of this visit; it holds until the setting changes
const kept = () => { try { return localStorage.getItem(KEY); } catch { return null; } };

/** 'exact' or 'live'. */
export const wayToPlay = () => playWay({ start: behaviour('transport.start'), last: kept(), chosen });
/** The person chose a way: it holds now, and next time where Play starts with the one used last. */
export function chooseWay(way) {
  chosen = way;
  try { localStorage.setItem(KEY, way); } catch { /* storage may be blocked: for this visit only */ }
  for (const listener of listeners) listener();
}
const listeners = new Set();
/** Runs listener after a choice; the setting itself tells through onBehaviour. */
export function onWay(listener) { listeners.add(listener); return () => listeners.delete(listener); }
onBehaviour(() => { const now = behaviour('transport.start'); if (setting !== null && setting !== now) chosen = null; setting = now; });
setting = behaviour('transport.start');
