// The metronome while the song plays (issue 71). It is heard only: it is planned on the clock of the audio beside the player and never touches the
// song, a build, an export or a take. Which beats: clicksBetween
// (web/lib/transport-place.mjs), so it follows later tempos and meters, a jump and a loop. A take has clicks of its own (click.js) while this one is silent: one switch and one level for both.
import { S } from './store.js';
import { onPlayer, playerState } from './player.js';
import { songBarNow } from './play-fx.js';
import { onLoopPlayer } from './loopplayer.js';
import { liveAudioContext } from './live-play.js';
import { playbackOutput } from './playback-volume.js';
import { SongPlaces } from '../lib/song-places.mjs';
import { clicksBetween } from '../lib/transport-place.mjs';

const KEYS = { on: 'ample.click', db: 'ample.click.db' };
const AHEAD = 0.15, EVERY_MS = 25, JUMP = 0.08;   // seconds
const read = (key) => { try { return localStorage.getItem(key); } catch { return null; } };
const write = (key, value) => { try { localStorage.setItem(key, value); } catch { /* storage may be blocked */ } };
const listeners = new Set();

export const clickOn = () => read(KEYS.on) === '1';
/** Whether a take clicks: as the switch says; before somebody used it a take clicks and a song that plays does not. before: what the dock kept until there was one switch. */
export const clickOfTake = (before) => (read(KEYS.on) === null ? before !== false : clickOn());
export const clickDb = () => { const db = Number(read(KEYS.db) ?? -12); return Number.isFinite(db) ? Math.max(-40, Math.min(0, db)) : -12; };
/** Runs listener when the metronome or its level changes; gives back what ends it. */
export function onClick(listener) { listeners.add(listener); return () => listeners.delete(listener); }
const tell = () => { for (const listener of [...listeners]) listener(); };
export function setClick(on) { write(KEYS.on, on ? '1' : '0'); follow(); tell(); }
export function setClickDb(db) { write(KEYS.db, String(Math.max(-40, Math.min(0, Number(db) || 0)))); tell(); }

let looped = () => null;   // the bar of a pattern that loops by itself, or null
let timer = 0, planned = [], until = null, mapped = null, silenced = () => false;   // until: the song time (s) that is planned; mapped: song time minus the clock of the audio

/** Gives what says that a take runs: it has clicks of its own, so this one is silent. */
export function silenceClickWhile(rule) { silenced = rule; }

function silence() { for (const osc of planned) { try { osc.stop(); } catch { /* it ended */ } } planned = []; until = null; mapped = null; }
function sound(ctx, at, strong) {
  const osc = ctx.createOscillator(), gain = ctx.createGain(), peak = 10 ** (clickDb() / 20);
  osc.frequency.value = strong ? 1500 : 1000;
  gain.gain.setValueAtTime(0.0001, at); gain.gain.linearRampToValueAtTime(peak, at + 0.002); gain.gain.exponentialRampToValueAtTime(0.0001, at + 0.04);
  osc.connect(gain).connect(playbackOutput(ctx)); osc.start(at); osc.stop(at + 0.06);
  planned.push(osc);
  osc.onended = () => { planned = planned.filter((one) => one !== osc); gain.disconnect(); };
}

function turn() {
  const state = playerState();
  const loop = looped();
  if (!clickOn() || (!state.playing && loop === null) || silenced()) { silence(); return; }
  const places = new SongPlaces(S.doc?.project), bar = loop ?? songBarNow() ?? (state.auditionBlock || state.source ? null : places.barsAt(state.time));
  if (bar === null) { silence(); return; }   // a file or a block on its own: no song, no beats
  const ctx = liveAudioContext(), now = places.secondsAt(bar), map = now - ctx.currentTime;
  if (mapped === null || Math.abs(map - mapped) > JUMP) { silence(); mapped = map; until = now; }   // the start, a jump, a loop that came round
  const to = now + AHEAD;
  for (const { at, strong } of clicksBetween(places, places.barsAt(until), places.barsAt(to))) sound(ctx, Math.max(ctx.currentTime, places.secondsAt(at) - mapped), strong);
  until = to;
}
function stop() { clearInterval(timer); timer = 0; silence(); }
function follow() { if (clickOn() && (playerState().playing || looped() !== null)) { if (!timer) { turn(); timer = setInterval(turn, EVERY_MS); } } else if (timer) stop(); }

/** Called once when the page starts. */
export function initSongClick(loopBar = looped) { looped = loopBar; onPlayer(follow); onLoopPlayer(follow); }
