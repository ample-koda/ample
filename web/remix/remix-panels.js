// The panels of a wide screen: the Files column can be resized and hidden, the bottom panel can be folded to its tab row.
// Both are kept between visits. A phone has its own Files button and log drawer (remix-compact.js) and is left alone.
import { COMPACT_QUERY } from './studio.mjs';

export const FILES_WIDTH_KEY = 'ample-remix.files-width';
export const FILES_HIDDEN_KEY = 'ample-remix.files-hidden';
export const FOOT_HIDDEN_KEY = 'ample-remix.panel-hidden';
export const FILES_MIN = 160;

/** The Files width kept between FILES_MIN and 45 % of the window; a bad value gives null (the default). */
export const clampFiles = (width, windowWidth) => {
  const value = Number(width);
  if (width === null || width === undefined || width === '' || !Number.isFinite(value)) return null;
  return Math.round(Math.max(FILES_MIN, Math.min(Math.max(FILES_MIN, windowWidth * 0.45), value)));
};

const read = (key) => { try { return localStorage.getItem(key); } catch { return null; } };
const write = (key, value) => { try { value === null ? localStorage.removeItem(key) : localStorage.setItem(key, value); } catch { /* storage blocked: for this visit only */ } };

export function createPanels() {
  const body = document.body, compact = matchMedia(COMPACT_QUERY), $ = (s) => document.querySelector(s);
  const files = $('#lite-files'), split = $('#rx-files-split'), hide = $('#rx-files-collapse'), show = $('#rx-files-expand');
  const footButton = $('#rx-foot-collapse'), tabs = $('#lite-console .lite-tabs');

  // ---- Files: width and hidden
  const setWidth = (value, keep) => {
    const width = clampFiles(value, window.innerWidth);
    if (width === null) { body.style.removeProperty('--files-w'); split?.removeAttribute('aria-valuenow'); }
    else { body.style.setProperty('--files-w', `${width}px`); split?.setAttribute('aria-valuenow', String(width)); }
    if (keep) write(FILES_WIDTH_KEY, width === null ? null : String(width));
  };
  const setFilesHidden = (hidden, keep) => {
    body.classList.toggle('rx-files-hidden', hidden);
    hide?.setAttribute('aria-expanded', String(!hidden));
    show?.setAttribute('aria-expanded', String(!hidden));
    if (keep) write(FILES_HIDDEN_KEY, hidden ? '1' : '0');
  };
  const width = () => Math.round(files?.getBoundingClientRect().width ?? 0);
  if (split) {
    let drag = null;
    split.addEventListener('pointerdown', (event) => { drag = { x: event.clientX, w: width() }; split.setPointerCapture(event.pointerId); event.preventDefault(); });
    split.addEventListener('pointermove', (event) => { if (drag) setWidth(drag.w + event.clientX - drag.x, false); });
    const end = () => { if (drag) { drag = null; setWidth(width(), true); } };
    split.addEventListener('pointerup', end);
    split.addEventListener('pointercancel', end);
    split.addEventListener('dblclick', () => { setFilesHidden(true, true); show?.focus(); });
    split.addEventListener('keydown', (event) => {
      const step = event.shiftKey ? 80 : 20;
      const delta = { ArrowLeft: -step, ArrowRight: step }[event.key];
      if (delta !== undefined) { event.preventDefault(); setWidth(width() + delta, true); }
      else if (event.key === 'Home') { event.preventDefault(); setWidth(0, true); }
      else if (event.key === 'End') { event.preventDefault(); setWidth(99999, true); }
    });
  }
  if (hide) hide.onclick = () => { setFilesHidden(true, true); show?.focus(); };
  if (show) show.onclick = () => { setFilesHidden(false, true); hide?.focus(); };
  setWidth(read(FILES_WIDTH_KEY), false);
  setFilesHidden(read(FILES_HIDDEN_KEY) === '1', false);
  window.addEventListener('resize', () => { const now = body.style.getPropertyValue('--files-w'); if (now) setWidth(parseFloat(now), false); });

  // ---- the bottom panel: folded to its tab row by its button or by the tab that is already open
  const setFootHidden = (hidden, keep) => {
    body.classList.toggle('rx-foot-hidden', hidden);
    footButton?.setAttribute('aria-expanded', String(!hidden));
    footButton?.setAttribute('aria-label', hidden ? 'Expand' : 'Collapse');
    if (footButton) footButton.title = hidden ? 'Show the panel' : 'Hide the panel';
    if (keep) write(FOOT_HIDDEN_KEY, hidden ? '1' : '0');
  };
  if (footButton) footButton.onclick = () => setFootHidden(!body.classList.contains('rx-foot-hidden'), true);
  if (tabs) {
    let before = null;
    tabs.addEventListener('click', (event) => {
      const tab = event.target.closest('[role="tab"]');
      before = tab ? tab.getAttribute('aria-selected') === 'true' : null;
    }, true);
    tabs.addEventListener('click', () => {
      if (before === null || compact.matches) return;
      if (before) setFootHidden(!body.classList.contains('rx-foot-hidden'), true);
      else if (body.classList.contains('rx-foot-hidden')) setFootHidden(false, true);
    });
  }
  setFootHidden(read(FOOT_HIDDEN_KEY) === '1', false);
}
