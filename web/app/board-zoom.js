// The board zoom settings ("Board zoom out to (%)" and "Board zoom in to (%)"): kept in this browser like the other view switches, applied to the geometry at once.
// A small dialog from the "?" menu edits them. The rule itself is in lib/board-zoom.mjs. @ample:canvas

import { el } from './ui.js';
import { setZoomLimits } from './geometry.js';
import { DEFAULT_IN_PERCENT, DEFAULT_OUT_PERCENT, SETTINGS, zoomLimits } from '../lib/board-zoom.mjs';

const STORE_KEY = 'ample.boardzoom';
const read = () => {
  const defaults = { out: DEFAULT_OUT_PERCENT, in: DEFAULT_IN_PERCENT };
  try { return { ...defaults, ...JSON.parse(localStorage.getItem(STORE_KEY) || '{}') }; } catch { return defaults; }
};
const apply = (values) => setZoomLimits(zoomLimits(values.out, values.in));
apply(read());

/** Stores the two limits and applies them; the board is told (ample:board-zoom) so it keeps its zoom inside them at once. */
export function setBoardZoom(values) {
  try { localStorage.setItem(STORE_KEY, JSON.stringify({ out: values.out, in: values.in })); } catch { /* storage may be blocked */ }
  apply(values);
  document.dispatchEvent(new CustomEvent('ample:board-zoom'));
}

/** Opens the dialog with the two settings (a change counts as soon as the field is left). */
export function showBoardZoomSettings() {
  let dialog = document.getElementById('board-zoom-dialog');
  dialog?.remove();
  dialog = el('dialog', { id: 'board-zoom-dialog', className: 'about-dialog', 'aria-label': 'Board zoom' });
  dialog.addEventListener('click', (event) => { if (event.target === dialog) dialog.close(); });
  const values = read();
  const rows = SETTINGS.map((setting) => {
    const input = el('input', { type: 'number', min: String(setting.min), max: String(setting.max), step: '1', value: String(values[setting.id]), 'aria-label': setting.title, title: setting.doc });
    input.onchange = () => {
      const v = Number(input.value);
      values[setting.id] = Number.isFinite(v) ? Math.min(setting.max, Math.max(setting.min, Math.round(v))) : setting.fallback;
      input.value = String(values[setting.id]);
      setBoardZoom(values);
    };
    return el('div', { className: 'board-zoom-row' }, [el('label', {}, [el('strong', { textContent: setting.title }), input]), el('small', { textContent: setting.doc })]);
  });
  const close = el('button', { type: 'button', className: 'primary', textContent: 'Close' });
  close.onclick = () => dialog.close();
  dialog.append(el('h2', { textContent: 'Appearance & layout' }), ...rows, close);
  document.body.append(dialog);
  dialog.showModal();
}
