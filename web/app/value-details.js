// The details of the hover of a value in the web editor and in Remix (owner request 2026-12-08): the title, a row for each fact (value-hover.mjs, the twin of
// the server's ValueHover) and Play and Loop when the value can be heard. One audition at a time: a new one, Stop, a closed popup and a song that starts to
// play end it. The popup is placed by tip-place.mjs: never over the hovered line or token. The delay before the details is one setting with the same key in
// the Studio, the web and Remix (hoverDetailsDelay). @ample:value-hover

import { placeTip } from '../lib/tip-place.mjs';

/** The key of the setting: seconds before the hover of a value shows its details (0: at once). */
export const DELAY_KEY = 'ample.hoverDetailsDelay';
export const DEFAULT_DELAY = 0.6, MAX_DELAY = 5;

/** The seconds before the details (the setting, else 0.6). */
export function hoverDetailsDelay() {
  let stored = null;
  try { stored = localStorage.getItem(DELAY_KEY); } catch { /* storage can be blocked */ }
  const v = stored === null || stored.trim() === '' ? NaN : Number(stored);
  return Number.isFinite(v) ? Math.min(MAX_DELAY, Math.max(0, v)) : DEFAULT_DELAY;
}

/** Keeps the setting (seconds, 0 to 5). */
export function setHoverDetailsDelay(seconds) {
  const v = Math.min(MAX_DELAY, Math.max(0, Number(seconds) || 0));
  try { localStorage.setItem(DELAY_KEY, String(v)); } catch { /* not kept */ }
  return v;
}

let current = null;   // { stop(), owner } of what plays now

/** Stops what the hover of a value plays. */
export function stopValuePlay() {
  const was = current;
  current = null;
  try { was?.stop(); } catch { /* already stopped */ }
  was?.owner?.reset?.();
}

// a song that starts to play ends the audition: the page's own players say so, and so does an <audio> element (Remix)
if (typeof window !== 'undefined') {
  window.addEventListener('ample:song-plays', stopValuePlay);
  document.addEventListener('play', (e) => { if (!e.target?.dataset?.valuePlay) stopValuePlay(); }, true);
}

const el = (tag, props = {}, children = []) => { const n = Object.assign(document.createElement(tag), props); n.append(...children); return n; };

/**
 * The details as an element: the title, the rows and, with a play target, Play and Loop. audition: { blocked(play) → reason or null,
 * start(play, loop) → Promise of { stop() } }.
 */
export function detailsView(detail, audition) {
  const box = el('div', { className: 'vh-details' });
  box.append(el('div', { className: 'vh-title', textContent: detail.title }));
  const rows = el('div', { className: 'vh-rows' });
  for (const [label, value] of detail.rows) rows.append(el('span', { className: 'vh-label', textContent: label }), el('span', { className: 'vh-value', textContent: value }));
  box.append(rows);
  if (!detail.play) return box;
  const reason = audition ? audition.blocked(detail.play) : 'No audition here';
  const play = el('button', { type: 'button', className: 'vh-play', textContent: '▶ Play' });
  const loop = el('button', { type: 'button', className: 'vh-loop', textContent: '⟳ Loop' });
  loop.setAttribute('aria-pressed', 'false');
  // a button that cannot play stays hoverable (a disabled button shows no tooltip in every browser): aria-disabled and the reason as its tooltip
  if (reason) for (const b of [play, loop]) { b.title = reason; b.setAttribute('aria-disabled', 'true'); }
  const seconds = Math.max(0.3, detail.play.beats * 60 / (audition?.tempo?.() || 120));
  let until = 0;
  const owner = { reset() { until = 0; loop.setAttribute('aria-pressed', 'false'); } };
  const mine = () => current?.owner === owner;
  const start = async (looped) => {
    stopValuePlay();
    const token = { owner, stop() {} };
    current = token;
    try {
      const playing = await audition.start(detail.play, looped);
      if (current !== token) { playing?.stop(); return; }
      token.stop = () => playing?.stop();
    } catch (error) { if (current === token) current = null; play.title = error.message || String(error); }
  };
  play.onmousedown = loop.onmousedown = (e) => e.preventDefault();   // the editor keeps its caret
  play.onclick = () => {
    if (reason) return;
    if (mine() && (loop.getAttribute('aria-pressed') === 'true' || performance.now() < until)) { stopValuePlay(); return; }   // a second click stops it
    until = performance.now() + seconds * 1000;
    start(false);
  };
  loop.onclick = () => {
    if (reason) return;
    if (mine() && loop.getAttribute('aria-pressed') === 'true') { stopValuePlay(); return; }
    start(true);
    loop.setAttribute('aria-pressed', 'true');
  };
  box.append(el('div', { className: 'vh-buttons' }, [play, loop]));
  return box;
}

/**
 * Places a popup (position: fixed) by the rule of tip-place.mjs. anchor: { line: { top, bottom }, token: { left, right, top, bottom } } in the
 * coordinates of the window. A popup that is capped scrolls inside.
 */
export function placePopup(popup, anchor) {
  popup.style.maxWidth = '';
  popup.style.maxHeight = '';
  const view = { left: 0, top: 0, right: innerWidth, bottom: innerHeight };
  let size = { w: popup.offsetWidth, h: popup.offsetHeight };
  let p = placeTip({ size, line: anchor.line, token: anchor.token, view });
  if (p.maxWidth !== null) {
    popup.style.maxWidth = `${p.maxWidth}px`;
    size = { w: popup.offsetWidth, h: popup.offsetHeight };
    p = placeTip({ size, line: anchor.line, token: anchor.token, view });
  }
  if (p.maxHeight !== null) { popup.style.maxHeight = `${p.maxHeight}px`; popup.style.overflow = 'auto'; }
  popup.style.left = `${p.left}px`;
  popup.style.top = `${p.top}px`;
  popup.dataset.side = p.side;
  return p;
}

/** The dialog of the setting (the web's "?" menu; Remix has its own field): seconds before the hover of a value shows its details. */
export function showHoverDetailsSettings() {
  document.getElementById('hover-details-dialog')?.remove();
  const dialog = el('dialog', { id: 'hover-details-dialog', className: 'about-dialog' });
  dialog.setAttribute('aria-label', 'Hover details');
  dialog.addEventListener('click', (event) => { if (event.target === dialog) dialog.close(); });
  const input = el('input', { type: 'number', min: '0', max: String(MAX_DELAY), step: '0.1', value: String(hoverDetailsDelay()) });
  input.setAttribute('aria-label', 'Hover details after (s)');
  input.onchange = () => { input.value = String(setHoverDetailsDelay(input.value)); };
  const close = el('button', { type: 'button', className: 'primary', textContent: 'Close' });
  close.onclick = () => dialog.close();
  dialog.append(el('h2', { textContent: 'Editor' }),
    el('div', { className: 'board-zoom-row' }, [el('label', {}, [el('strong', { textContent: 'Hover details after (s)' }), input]),
      el('small', { textContent: 'Seconds before the hover of a value shows its details with Play and Loop. 0: at once.' })]),
    close);
  document.body.append(dialog);
  dialog.showModal();
}
