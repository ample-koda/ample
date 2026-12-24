// The Doctor: the health of the open song and its project (/api/doctor/song). It looks and tells; it changes nothing. A finding about a line of the song has a button
// that goes to that line in the source.

import { el, toast } from './ui.js';
import { api } from './api.js';
import { S } from './store.js';

const WORDS = { ok: 'fine', warn: 'look at', missing: 'missing' };

/** The checks as text, for a message to somebody who helps. */
export const reportText = (checks) => checks.map((c) => [
  `[${WORDS[c.state]}] ${c.name}: ${c.detail}`, ...(c.hint ? [`    ${c.hint}`] : []), ...c.items.map((i) => `    line ${i.line}: ${i.code ? `${i.code} ` : ''}${i.text}`),
].join('\n')).join('\n');

export async function openDoctor() {
  const path = S.path;
  if (!path) { toast('Open a song first.'); return; }
  document.querySelector('dialog.doctor')?.close();
  const body = el('div', { className: 'soundcheck-body', role: 'status' });
  const again = el('button', { type: 'button', textContent: 'Check again' });
  const copy = el('button', { type: 'button', textContent: 'Copy report', disabled: true });
  const close = el('button', { type: 'button', textContent: 'Close', onclick: () => dialog.close() });
  const dialog = el('dialog', { className: 'soundcheck doctor', 'aria-label': 'Doctor' }, [
    el('h2', { textContent: `Doctor: ${path}` }), body, el('div', { className: 'soundcheck-actions' }, [again, copy, close]),
  ]);
  let stop = null, checks = [];
  dialog.addEventListener('close', () => { stop?.abort(); dialog.remove(); });
  document.body.append(dialog);
  dialog.showModal();

  const goTo = async (line) => {
    dialog.close();
    try {
      const { showSongDiagnostic } = await import('./source.js');
      await showSongDiagnostic({ line, col: 1 });
    } catch (error) { toast(error.message); }
  };
  const row = (c) => el('section', { className: `doctor-check ${c.state}`, 'data-state': c.state }, [
    el('div', { className: `soundcheck-row ${{ ok: '', warn: 'warning', missing: 'error' }[c.state]}` }, [
      el('span', { className: 'soundcheck-severity', textContent: WORDS[c.state] }), el('strong', { textContent: c.name }), el('span', { className: 'soundcheck-message', textContent: c.detail }),
    ]),
    ...(c.hint && !c.items.length ? [el('p', { className: 'soundcheck-note', textContent: c.hint })] : []),
    ...(c.items.length ? [el('ul', { className: 'doctor-items' }, c.items.map((i) => el('li', {}, [
      el('button', { type: 'button', textContent: `Line ${i.line}`, title: 'Go to this line in the source', onclick: () => goTo(i.line) }), ` ${i.code ? `${i.code}: ` : ''}${i.text}`,
    ])))] : []),
  ]);
  const look = async () => {
    stop?.abort();
    const mine = stop = new AbortController();
    again.disabled = copy.disabled = true;
    body.replaceChildren(el('p', { textContent: 'Looking at the song, the packs and the project...' }));
    try {
      const answer = await api.get(`/api/doctor/song?path=${encodeURIComponent(path)}`, mine.signal);
      if (mine.signal.aborted) return;
      checks = answer.checks;
      body.replaceChildren(...checks.map(row));
      copy.disabled = false;
    } catch (error) {
      if (mine.signal.aborted) return;
      body.replaceChildren(el('p', { textContent: error.message }));
    }
    again.disabled = false;
  };
  again.onclick = look;
  copy.onclick = async () => {
    try { await navigator.clipboard.writeText(reportText(checks)); toast('The report is copied.'); } catch { toast('The browser did not allow copying.'); }
  };
  await look();
}
