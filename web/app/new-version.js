// Another version of the page is on the server than the one that is open: a tab that stayed open during an update says so, and one press loads the new one.
import { el } from './ui.js';
import { api } from './api.js';

const mine = document.querySelector('meta[name="ample-version"]')?.content ?? '';
let refused = '';   // the version the person said Later to

/** Asked at every (new) connection with the server: a server that was updated always broke the one before. */
export async function askNewVersion() {
  if (!mine) return;   // a page that was not made by the server (a test, a file)
  const { web } = await api.get('/api/about');
  if (!web || web === mine || web === refused || document.querySelector('#new-version')) return;
  const bar = el('div', { id: 'new-version', role: 'status' }, [
    el('span', { textContent: 'AMPLE was updated. Reload to use the new version.' }),
    // unsaved work: the page itself asks before it goes, as at any reload
    el('button', { type: 'button', className: 'primary', textContent: 'Reload', onclick: () => location.reload() }),
    el('button', { type: 'button', textContent: 'Later', onclick: () => { refused = web; bar.remove(); } }),
  ]);
  document.body.append(bar);
}
