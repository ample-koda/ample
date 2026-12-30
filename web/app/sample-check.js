// The sample check of a song that was opened. Serendipity reads the samples of an opened song in the background; the web says which sounds the song names that are
// not on this computer, once for a song and only then. It starts when the page is ready and idle, so opening is not slowed. @ample:rack
import { api } from './api.js';
import { $, el } from './ui.js';
import { S, select } from './store.js';
import { missingPacks, offerPacks } from './packs-card.js';

const MOST = 5;   // files the card names; the others are counted
const asked = new Set();   // songs with what they missed, that were told in this page
let card = null;
export function closeSampleCard() { card?.remove(); card = null; }

const whenIdle = (run) => (globalThis.requestIdleCallback ? requestIdleCallback(run, { timeout: 3000 }) : setTimeout(run, 500));

export function initSampleCheck({ again, play }) {
  const soon = () => { closeSampleCard(); whenIdle(() => check(again, play).catch(() => {})); };   // a server that cannot say: Build says what is wrong
  document.addEventListener('ample:song-opened', soon);
  soon();
}

async function check(again, play) {
  const path = S.path;
  if (!path?.endsWith('.amplet')) return;
  const [{ files }, packs] = await Promise.all([api.get(`/api/samples/missing?path=${encodeURIComponent(path)}`), missingPacks()]);
  const key = JSON.stringify([path, files, packs.map((p) => p.id)]);
  if (S.path !== path || !(files.length || packs.length) || asked.has(key) || $('#packs-card')) return;
  asked.add(key);
  show(files, packs, again, play);
}

function show(files, packs, again, play) {
  closeSampleCard();
  const lines = [...files.slice(0, MOST).map((f) => `${f.file} (block ${f.block})`), ...packs.map((p) => `Sound pack ${p.title}`)];
  if (files.length > MOST) lines.push(`and ${files.length - MOST} more files`);
  const later = el('button', { type: 'button', textContent: 'Not now', onclick: closeSampleCard });
  const buttons = [];
  if (files.length) {
    buttons.push(el('button', { type: 'button', className: 'primary', textContent: 'Show the block', onclick: () => { closeSampleCard(); showBlock(files[0].block); } }));
  }
  if (packs.length) {
    const get = () => { closeSampleCard(); offerPacks({ again, play, force: true }); };
    buttons.push(el('button', { type: 'button', className: files.length ? '' : 'primary', textContent: 'Get the sound packs', onclick: get }));
  }
  card = el('div', { id: 'samples-card', role: 'dialog', 'aria-label': 'Sounds that are missing' }, [
    el('h3', { textContent: 'Some sounds of this song are not on this computer' }),
    el('ul', {}, lines.map((textContent) => el('li', { textContent }))),
    el('div', { className: 'packs-buttons' }, [...buttons, later]),
  ]);
  card.onkeydown = (event) => { if (event.key !== 'Escape') return; event.preventDefault(); event.stopPropagation(); closeSampleCard(); };
  document.body.append(card);   // whatever view is in front
}

// the block is chosen and its properties, where the file is set, are in sight
function showBlock(block) {
  select(block);
  const toggle = $('#tg-right');   // on a phone too: there it slides the panel in
  if (toggle?.getAttribute('aria-pressed') !== 'true') toggle?.click();
}
