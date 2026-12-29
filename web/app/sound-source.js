// The sounds of the server. They ask for the token of the tab in a header, as every other call does; an <audio> element cannot send a header, and the cookie of the
// page opens the event stream and nothing else (security finding 254), so an element that got a bare address stayed silent. Here a sound is read with the token and
// given to the element as an object URL, which is let go when the element gets another sound. No token stands in an address.
// Guard: web/lib/test/sound-addresses.test.mjs (no file of the page gives an address of the server to an element or reads a sound without the token). @ample:sound-source

import { getToken } from './api.js';
import { wavSlice } from '../lib/listen-segments.mjs';

/** The address as the browser reads it, when it is one of the API of this server; anything else is refused, because the token goes along (some addresses come from an answer). */
function ownAddress(address) {
  const here = new URL(globalThis.location.href), to = new URL(address, here);
  if (to.origin !== here.origin || !to.pathname.startsWith('/api/')) throw new Error('This address is not one of this server.');
  return to.pathname + to.search;
}

/** Reads a file of the server with the token; the caller looks at `ok`. A redirect is refused: it would take the token along. @param {string} address @param {RequestInit} [options] */
export async function readSound(address, options = {}) {
  return fetch(ownAddress(address), { ...options, redirect: 'error', headers: { ...options.headers, 'X-Ample-Token': getToken() } });
}

const WHOLE_LIMIT = 8 * 1024 * 1024, AT_ONCE = 3;
const waiting = [];
let reading = 0;
function next() {
  while (reading < AT_ONCE && waiting.length) { reading++; waiting.shift()().finally(() => { reading--; next(); }); }
}

/**
 * How long a sound lasts, in seconds, from its first 64 KB: the head of a WAV file says it. Another kind of file is read whole when it is small; for a large one the answer is null.
 * A few at a time; `wanted` is asked before each read, so a list that is gone reads nothing more (null).
 */
export const soundSeconds = (address, wanted = () => true) => new Promise((resolve, reject) => {
  waiting.push(async () => {
    try { resolve(wanted() ? await lengthOf(address) : null); } catch (error) { reject(error); }
  });
  next();
});

async function lengthOf(address) {
  const head = await readSound(address, { headers: { Range: 'bytes=0-65535' } });
  if (!head.ok) throw new Error(`The sound could not be read (${head.status}).`);
  const total = Number(/\/(\d+)$/.exec(head.headers.get('Content-Range') || '')?.[1] || head.headers.get('Content-Length') || 0);
  if (head.status !== 206 && total > WHOLE_LIMIT) { await head.body?.cancel(); return null; }
  const seconds = wavSlice(await head.arrayBuffer(), total, 0, Infinity)?.seconds;
  if (seconds !== undefined) return seconds;
  if (!total || total > WHOLE_LIMIT) return null;
  const probe = new Audio();
  probe.preload = 'metadata';
  try {
    const known = new Promise((resolve, reject) => { probe.onloadedmetadata = () => resolve(probe.duration); probe.onerror = () => reject(new Error('unreadable')); });
    known.catch(() => { /* setSound says it first */ });
    await setSound(probe, address);
    return await known;
  } finally { clearSound(probe); }
}

/** Reads a sound and gives it an object URL; who asks for one lets it go with URL.revokeObjectURL. */
export async function soundUrl(address, options) {
  const answer = await readSound(address, options);
  if (!answer.ok) throw new Error(`The sound could not be read (${answer.status}).`);
  return URL.createObjectURL(await answer.blob());
}

const held = new WeakMap();   // element -> { url, stop }: the object URL it plays, or the read that is under way

/** Lets go of what setSound gave an element: a read that is under way ends, the object URL is freed and the element is empty. */
export function clearSound(audio) {
  const old = held.get(audio);
  held.delete(audio);
  old?.stop?.abort();
  if (old?.url) URL.revokeObjectURL(old.url);
  audio.removeAttribute('src');
}

/**
 * Gives an element a sound of the server. Resolves with true when the element has it, and with false when another sound (or clearSound) came first: then nothing may play.
 * A sound that cannot be read also gives the element its `error` event, as a bad address does.
 */
export async function setSound(audio, address) {
  clearSound(audio);
  const mine = { url: '', stop: new AbortController() };
  held.set(audio, mine);
  try {
    const url = await soundUrl(address, { signal: mine.stop.signal });
    if (held.get(audio) !== mine) { URL.revokeObjectURL(url); return false; }
    mine.url = url;
    audio.src = url;
    return true;
  } catch (error) {
    if (held.get(audio) !== mine) return false;
    held.delete(audio);
    audio.dispatchEvent(new Event('error'));
    throw error;
  }
}

/**
 * An element with controls reads its sound when somebody goes to it (pointer or keyboard), so a page with many of them reads nothing by itself. A finger does not come near first:
 * on a screen without a pointer the sound is read when the element comes into view, so that one tap plays it.
 */
export function soundOnApproach(audio, address) {
  const read = () => { if (!held.has(audio)) setSound(audio, address).catch(() => { /* the element shows its error; going to it again reads it again */ }); };
  for (const name of ['pointerenter', 'pointerdown', 'focus']) audio.addEventListener(name, read);
  if (globalThis.matchMedia?.('(hover: none)').matches && globalThis.IntersectionObserver) {
    const seen = new IntersectionObserver((entries) => { if (entries.some((entry) => entry.isIntersecting)) { seen.disconnect(); read(); } });
    seen.observe(audio);
  }
  return audio;
}

/** The name that the server gives a download (`filename*` with UTF-8 before the plain one), without any folder. */
export function nameOf(disposition) {
  const wide = /filename\*=UTF-8''([^;]+)/i.exec(disposition || '')?.[1], plain = /filename="?([^";]+)"?/i.exec(disposition || '')?.[1];
  let name = plain || '';
  if (wide) { try { name = decodeURIComponent(wide); } catch { /* the plain one is left */ } }
  return name.split(/[\\/]/).pop().trim();
}

/** Saves a file of the server under a name, or under the one the server gives it. */
export async function saveFile(address, name) {
  const answer = await readSound(address);
  if (!answer.ok) throw new Error(`The file could not be read (${answer.status}).`);
  const url = URL.createObjectURL(await answer.blob()), link = document.createElement('a');
  link.href = url; link.download = name || nameOf(answer.headers.get('Content-Disposition')) || 'download';
  document.body.append(link); link.click(); link.remove();
  setTimeout(() => URL.revokeObjectURL(url), 60000);   // the browser still reads it after the click
}
