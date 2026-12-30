// "This song needs one sound pack" (issue 60): when blocks fail because a sound pack is not on this computer, a card says which one, fetches it, or plays the song without those blocks.
// The names come from the server (/api/packs/missing), which looks at the song and at its own list; the page never gives an address. The song is not changed.
import { api } from './api.js';
import { el, toast } from './ui.js';
import { S } from './store.js';
import { cardText, progressText } from '../lib/packs-card.mjs';

let card = null, asked = '';   // asked: the song and packs that "Not now" was said to, in this page
export function closePacksCard() { card?.remove(); card = null; }

/** The packs the open song misses, or an empty list (also when the server cannot say). */
export async function missingPacks() {
  if (!S.path) return [];
  try { return (await api.get(`/api/packs/missing?path=${encodeURIComponent(S.path)}`)).packs || []; } catch { return []; }
}

/**
 * Looks after a build whether a missing pack is why blocks failed, and shows the card then. Gives whether it is shown. `again` builds and plays the song; `play` plays a take.
 * With force the card also comes back after "Not now" (the label at the top was clicked).
 */
export async function offerPacks({ again, play, force = false }) {
  const path = S.path, packs = await missingPacks();
  if (S.path !== path || !packs.length) { closePacksCard(); return false; }
  const key = `${path}|${packs.map((p) => p.id).join(' ')}`;
  if (!force && asked === key) return false;
  show(path, packs, key, again, play);
  return true;
}

function show(path, packs, key, again, play) {
  document.querySelector('#samples-card')?.remove();   // the card about a missing pack after a build says more than the one of the opening
  closePacksCard();
  const text = cardText(packs);
  const said = el('p', { id: 'packs-step', className: 'note', role: 'status', 'aria-live': 'polite' });
  const bar = el('progress', { max: 100, hidden: true, 'aria-label': 'Download' });
  const get = el('button', { type: 'button', id: 'packs-get', className: 'primary', textContent: text.get, hidden: !packs.some((p) => p.known) });
  const without = el('button', { type: 'button', id: 'packs-without', textContent: text.without });
  const later = el('button', { type: 'button', id: 'packs-later', textContent: 'Not now' });
  const box = el('div', { id: 'packs-card', role: 'dialog', 'aria-label': text.title }, [
    el('h3', { textContent: text.title }), el('p', { textContent: text.body }), said, bar, el('div', { className: 'packs-buttons' }, [get, without, later]),
  ]);
  card = box;
  const here = () => card === box && S.path === path;
  let fetching = false;
  later.onclick = async () => {
    if (fetching) { try { await api.post('/api/packs/install/cancel', {}); } catch (error) { toast(error.message); } return; }
    asked = key;
    closePacksCard();
  };
  get.onclick = async () => {
    fetching = true;
    get.disabled = without.disabled = true;
    later.textContent = 'Cancel';
    bar.hidden = false;
    let problem = '';
    for (const pack of packs.filter((p) => p.known)) {
      try {
        let job = await api.post('/api/packs/install', { pack: pack.id });
        while (job.state === 'running') {
          if (job.percent == null) bar.removeAttribute('value'); else bar.value = job.percent;
          said.textContent = progressText(job);
          await new Promise((resolve) => setTimeout(resolve, 400));
          job = await api.get('/api/packs/install');
        }
        if (job.state !== 'ready') problem = job.step;
      } catch (error) { problem = error.message || 'No connection. Try again.'; }
      if (problem) break;
    }
    fetching = false;
    get.disabled = without.disabled = false;
    get.textContent = 'Try again';
    later.textContent = 'Not now';
    bar.hidden = true;
    if (problem) { said.textContent = problem; return; }
    if (!here()) return;
    closePacksCard();
    await again();
  };
  without.onclick = async () => {
    without.disabled = true;
    said.textContent = 'Building the rest...';
    try {
      const draft = await api.post('/api/packs/without', { path });
      const report = await api.post('/api/build/text', { text: draft.text, intent: 'bake' });
      const take = report.masterTakeId ?? report.MasterTakeId;
      if (!here()) return;
      if (!take) { said.textContent = 'Without these blocks there is nothing to hear.'; return; }
      said.textContent = `Playing without ${draft.blocks.join(' and ')}. The song is not changed.`;
      await play(take);
    } catch (error) { said.textContent = error.message || String(error); } finally { without.disabled = false; }
  };
  box.onkeydown = (event) => { if (event.key !== 'Escape') return; event.preventDefault(); event.stopPropagation(); later.click(); };
  document.querySelector('#canvaswrap').append(box);
  (get.hidden ? without : get).focus({ preventScroll: true });
}
