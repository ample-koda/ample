// Listening to a sound file before it is used: one sound at a time, on a player of its own, so the song that plays goes on. The newest click wins: a sound that was still loading never
// starts over a newer one. @ample:sounds
import { getToken } from './api.js';
import { registerPlaybackAudio } from './playback-volume.js';
import { soundUrl } from './sound-source.js';

const audio = typeof Audio === 'undefined' ? null : new Audio();
if (audio) audio.preload = 'auto';
const listeners = new Set();
let path = null, turn = 0, blobUrl = null, problem = '';

const tell = () => { for (const listener of [...listeners]) listener(state()); };
/** What is chosen and what is heard: { path, playing, time, duration, error }. */
export const state = () => ({
  path, playing: !!audio && !audio.paused && !audio.ended, time: audio?.currentTime || 0, duration: Number.isFinite(audio?.duration) ? audio.duration : 0, error: problem,
});
/** Runs listener at every change; gives back what ends it. */
export function onSound(listener) { listeners.add(listener); return () => listeners.delete(listener); }
if (audio) for (const name of ['play', 'pause', 'ended', 'timeupdate', 'loadedmetadata']) audio.addEventListener(name, tell);

/** The address a sound is read from; read whole, with the token. */
async function sourceOf(file) {
  if (!file.startsWith('pack:')) return soundUrl(`/api/project/audio?path=${encodeURIComponent(file)}`);
  const cut = file.lastIndexOf('/'), query = new URLSearchParams({ folder: file.slice(0, cut), name: file.slice(cut + 1).replace(/\.wav$/i, '') });
  const answer = await fetch(`/api/sampleset/file?${query}`, { headers: { 'X-Ample-Token': getToken() } });
  if (!answer.ok) throw new Error(`${file} cannot be played.`);
  return URL.createObjectURL(await answer.blob());
}

/** Plays a sound from its start, or from a fraction of it. */
export async function play(file, from = 0) {
  if (!audio) throw new Error('This browser cannot play sounds.');
  const mine = ++turn;
  audio.pause();
  path = file; problem = '';
  tell();
  try {
    const src = await sourceOf(file);
    if (mine !== turn) { if (src.startsWith('blob:')) URL.revokeObjectURL(src); return false; }
    if (blobUrl) URL.revokeObjectURL(blobUrl);
    blobUrl = src.startsWith('blob:') ? src : null;
    registerPlaybackAudio(audio);
    audio.src = src;
    if (from > 0) {
      await new Promise((resolve, reject) => { audio.addEventListener('loadedmetadata', resolve, { once: true });
        audio.addEventListener('error', () => reject(new Error('unreadable')), { once: true }); });
      if (mine !== turn) return false;
      audio.currentTime = from * (audio.duration || 0);
    }
    await audio.play();
    return mine === turn;
  } catch (error) {
    if (mine !== turn || error.name === 'AbortError') return false;   // a newer click stopped this one: that is no fault
    problem = `${file.split('/').pop()} cannot be played here.`;
    tell();
    throw new Error(problem);
  }
}

export function stop() { turn++; audio?.pause(); tell(); }
/** A click on a sound: it plays; a click on the one that plays stops it. */
export const toggle = (file) => { const now = state(); if (now.playing && now.path === file) { stop(); return Promise.resolve(false); } return play(file); };
/** Plays on from a fraction (0..1) of the chosen sound. */
export function seek(fraction) {
  if (!path) return Promise.resolve(false);
  const at = Math.max(0, Math.min(1, fraction));
  if (state().playing && audio.duration) { audio.currentTime = at * audio.duration; return Promise.resolve(true); }
  return play(path, at);
}
addEventListener('pagehide', () => stop());
