// The "?" menu: Guide, Help and the About dialog (version, build time and who made it).
import { $, el } from './ui.js';
import { api } from './api.js';

const AUTHOR = { name: 'Tinne', site: 'https://www.youtube.com/@EuphoriaRises', siteLabel: '@EuphoriaRises' };
const PROJECT = { site: 'https://github.com/ample-koda/ample', siteLabel: 'github.com/ample-koda/ample' };

const when = (iso) => { const d = new Date(iso); return Number.isNaN(d.getTime()) ? String(iso) : d.toLocaleString([], { dateStyle: 'medium', timeStyle: 'short' }); };

/** Opens the About dialog (built once, filled with what the server says each time it opens). */
export async function showAbout() {
  let dialog = $('#about-dialog');
  if (!dialog) {
    dialog = el('dialog', { id: 'about-dialog', className: 'about-dialog', 'aria-labelledby': 'about-title' });
    dialog.addEventListener('click', (event) => { if (event.target === dialog) dialog.close(); });   // a click on the backdrop closes it
    document.body.append(dialog);
  }
  dialog.replaceChildren(el('p', { textContent: 'Loading...' }));
  if (!dialog.open) dialog.showModal();
  let info = null;
  try { info = await api.get('/api/about'); } catch { /* shown below */ }
  const rows = info ? [
    ['Version', info.version],
    ['Built', when(info.builtAt)],
    ['Server started', when(info.startedAt)],
    ['Runtime', info.runtime],
    ['System', info.os],
    ['Language spec', info.spec],
    ['This page', location.host],
  ] : [['Version', 'unknown (the server did not answer)']];
  const text = `AMPLE ${rows.map(([k, v]) => `${k}: ${v}`).join(' | ')}`;
  const copy = el('button', { type: 'button', className: 'about-copy', textContent: 'Copy details', title: 'Copies the version details, handy in a bug report' });
  copy.onclick = async () => { try { await navigator.clipboard.writeText(text); copy.textContent = 'Copied'; } catch { copy.textContent = 'Could not copy'; } setTimeout(() => { copy.textContent = 'Copy details'; }, 1600); };
  const close = el('button', { type: 'button', className: 'primary', textContent: 'Close' });
  close.onclick = () => dialog.close();
  dialog.replaceChildren(
    el('img', { className: 'about-logo', src: 'assets/logo/ample-logo.svg', alt: 'AMPLE', width: 220 }),
    el('p', { id: 'about-title', className: 'about-tag', textContent: 'Assisted Music Programming Language Experience' }),
    el('dl', { className: 'about-facts' }, rows.flatMap(([k, v]) => [el('dt', { textContent: k }), el('dd', { textContent: String(v) })])),
    el('p', { className: 'about-author' }, [
      document.createTextNode('Made by '), el('strong', { textContent: AUTHOR.name }), document.createTextNode(' ('),
      el('a', { href: AUTHOR.site, target: '_blank', rel: 'noopener', textContent: AUTHOR.siteLabel }),
      document.createTextNode(') and the AMPLE contributors'),
    ]),
    el('p', { className: 'about-author' }, [
      el('a', { href: PROJECT.site, target: '_blank', rel: 'noopener', textContent: PROJECT.siteLabel }),
    ]),
    el('div', { className: 'about-actions' }, [copy, close]),
  );
}

export function initHelpMenu() {
  const button = $('#btn-help'), menu = $('#help-popup');
  if (!button || !menu) return;
  const close = () => { menu.hidden = true; button.setAttribute('aria-expanded', 'false'); };
  button.onclick = () => { menu.hidden = !menu.hidden; button.setAttribute('aria-expanded', String(!menu.hidden)); if (!menu.hidden) menu.querySelector('[role="menuitem"]')?.focus(); };
  document.addEventListener('pointerdown', (event) => { if (!button.parentElement.contains(event.target)) close(); });
  button.parentElement.addEventListener('keydown', (event) => { if (event.key === 'Escape') { close(); button.focus(); } });
  menu.addEventListener('click', (event) => { if (event.target.closest('[role="menuitem"]')) close(); });   // the switch for text selection stays open: it shows its state
  $('#btn-about').onclick = () => { showAbout(); };
  for (const [text, title, open] of [
    ['Doctor…', 'The health of the open song and its project', () => import('./doctor.js').then((m) => m.openDoctor())],
    ['Analyse the sound…', 'Key, tempo, loudness and spectrum of the built song', () => import('./analysis.js').then((m) => m.openAnalysis())],
  ]) {
    const item = el('button', { type: 'button', textContent: text, title });
    item.setAttribute('role', 'menuitem');
    menu.append(item);
    item.onclick = open;
  }
  const zoom = el('button', { type: 'button', textContent: 'Board zoom…', title: 'How far the board of blocks zooms out and in' });
  zoom.setAttribute('role', 'menuitem');
  menu.append(zoom);
  zoom.onclick = () => import('./board-zoom.js').then((m) => m.showBoardZoomSettings());
  const hover = el('button', { type: 'button', textContent: 'Hover details…', title: 'When the hover of a value in the code shows its details' });
  hover.setAttribute('role', 'menuitem');
  menu.append(hover);
  hover.onclick = () => import('./value-details.js').then((m) => m.showHoverDetailsSettings());
  const playlist = $('#btn-playlist-view');
  if (playlist) {
    const sync = () => document.querySelectorAll('[data-playlist-view-state]').forEach((item) => item.setAttribute('aria-checked', String(localStorage.getItem('ample.playlist.on') === '1')));
    sync();
    playlist.onclick = () => {
      const on = localStorage.getItem('ample.playlist.on') !== '1';
      try { localStorage.setItem('ample.playlist.on', on ? '1' : '0'); } catch { /* storage may be blocked */ }
      sync();
      import('./playlist.js').then((m) => m.setPlaylistEnabled(on));
    };
  }
  if (playlist) {
    // the Performance switch sits under the Playlist one; it is built here so the menu markup stays as it is
    const item = el('button', {
      id: 'btn-performance-view', type: 'button', textContent: 'Performance (beta)',
      title: 'Turns on the Performance tab: put built blocks on lanes and launch them at the next bar. It changes nothing in the song.',
    });
    item.setAttribute('role', 'menuitemcheckbox');
    item.setAttribute('data-performance-view-state', '');
    playlist.after(item);
    const isOn = () => localStorage.getItem('ample.performance.enabled') === '1';
    const sync = () => document.querySelectorAll('[data-performance-view-state]').forEach((i) => i.setAttribute('aria-checked', String(isOn())));
    sync();
    item.onclick = () => {
      const on = !isOn();
      import('./performance-view.js').then((m) => { m.setPerformanceOn(on); sync(); });
    };
  }
}
