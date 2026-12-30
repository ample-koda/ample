// Tools > Get sound packs: the packs that are on this computer and the ones the open song misses. A missing pack is fetched with the card of packs-card.js.
import { api } from './api.js';
import { $, el } from './ui.js';
import { missingPacks, offerPacks } from './packs-card.js';
import { previewSong } from './arrangement.js';
import { play } from './player.js';

/** The installed packs as [name, number of sounds], from the pack:<pack>/<name> values of the server. */
function installed(files) {
  const count = new Map();
  for (const file of files) {
    const value = String(file.path ?? file.value ?? file).replace(/^pack:/, '');
    const pack = value.split('/')[0];
    count.set(pack, (count.get(pack) ?? 0) + 1);
  }
  return [...count].sort(([a], [b]) => a.localeCompare(b));
}

export async function openSoundPacks() {
  let dialog = $('#soundpacks-dialog');
  if (!dialog) {
    dialog = el('dialog', { id: 'soundpacks-dialog', className: 'ask-dialog', 'aria-labelledby': 'soundpacks-title' });
    document.body.append(dialog);
  }
  const close = el('button', { type: 'button', className: 'primary', textContent: 'Close', onclick: () => dialog.close() });
  const body = el('div', { className: 'soundpacks-body' }, [el('p', { textContent: 'Loading...' })]);
  dialog.replaceChildren(el('h3', { id: 'soundpacks-title', textContent: 'Sound packs' }), body, el('div', { className: 'row' }, [close]));
  if (!dialog.open) dialog.showModal();
  let packs = [], missing = [];
  try {
    packs = installed((await api.get('/api/packs/files')).files);
    missing = await missingPacks();
  } catch (error) { body.replaceChildren(el('p', { className: 'error', textContent: error.message || String(error) })); return; }
  const rows = packs.map(([name, sounds]) => el('li', {}, [el('strong', { textContent: name }), ` ${sounds} ${sounds === 1 ? 'sound' : 'sounds'}`]));
  const parts = [
    el('h4', { textContent: 'On this computer' }),
    rows.length ? el('ul', { className: 'soundpacks-list' }, rows) : el('p', { className: 'note', textContent: 'No sound pack is installed yet.' }),
    el('h4', { textContent: 'This song' }),
  ];
  if (missing.length) {
    const get = el('button', { type: 'button', textContent: 'Get what is missing', onclick: () => { dialog.close(); offerPacks({ again: () => previewSong(), play, force: true }); } });
    parts.push(el('p', { textContent: `Missing: ${missing.map((p) => p.id).join(', ')}` }), get);
  } else parts.push(el('p', { className: 'note', textContent: 'Every sound pack this song plays is here.' }));
  parts.push(el('p', { className: 'note', textContent: 'The command ample packs available lists every pack that can be fetched.' }));
  body.replaceChildren(...parts);
}
