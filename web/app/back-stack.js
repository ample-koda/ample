// What the system Back button closes on a phone or a narrow tablet, one thing for each press: menu, window, slide-in panel, bottom sheet, full-screen editor,
// and under them the views that were in view before.
// The page is watched instead of each of them having to say when it opens and closes: however it was closed, its history entry goes with it. @ample:mobile-ui
import { backAction, createDialogHistory } from '../lib/dialog-history.mjs';
import { $, closeMenu, toast } from './ui.js';
import { viewBack, viewTrail } from './phone-frame.js';

const shown = (node) => Boolean(node) && !node.hidden && node.checkVisibility();
// only sheets that Esc is known to close: a layer that stays open would keep its entry, and Back would seem to do nothing
const SHEETS = ['#tabs-popup', '#keysheet', '#cmdk', '.koda-details', '#rack-window', '#fxpick', '#packs-card', '#samples-card', '#browser-view', '#fr', '.port-preview',
  '.sqsound', '.keys-sound-pop', '#ai-advanced-panel'].join(', ');
// Esc is asked where the sheet listens for it: in its search field, except where a field has an Esc of its own
const escape = (sheet) => {
  const at = (sheet.matches('.keys-sound-pop') ? null : sheet.querySelector('input')) ?? sheet;
  at.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape', bubbles: true, cancelable: true }));
};

/** The layers that are open now, lowest first, each with the way to close it. */
function openLayers() {
  const layers = [];
  const add = (open, key, close) => { if (open) layers.push([key, close]); };
  for (const entry of viewTrail()) add(true, entry, () => { viewBack(entry).catch((error) => toast(error.message)); });
  const drawer = $('#work').matches('.dr-L, .dr-R');
  add(drawer, 'panel', () => $('#drawer-back').click());
  add(Boolean(document.body.dataset.frame) && !$('#bottom').classList.contains('min'), 'sheet', () => $('#b-min').click());
  for (const dialog of document.querySelectorAll('dialog[open]')) {
    if (dialog.id === 'session-warning') continue;
    // the Jam window refuses Escape on purpose (a take runs): Back asks it to close the way its own button does
    const own = dialog.querySelector('.mls-close');
    add(true, dialog, () => (own ? own.click() : backAction(dialog)));
  }
  // a sheet that is no <dialog> (the open files of the phone, Keys, the command palette, the details of Koda) closes the way Esc closes it
  for (const sheet of document.querySelectorAll(SHEETS)) add(shown(sheet), sheet, () => escape(sheet));
  const more = $('#more-popup');
  add(shown(more), more, () => { more.hidden = true; $('#btn-more').setAttribute('aria-expanded', 'false'); });
  add(shown($('#menu')), 'menu', closeMenu);
  return layers;
}

/** active() says whether this screen has a Back button to answer to. */
export function initBackStack(active) {
  const browser = { push: () => history.pushState({ ampleLayer: true }, ''), go: (n) => history.go(n) };
  const stack = createDialogHistory(browser);
  let open = new Map();
  const scan = () => {
    const now = new Map(active() ? openLayers() : []);
    for (const key of open.keys()) if (!now.has(key)) stack.closed(key);
    for (const key of now.keys()) if (!open.has(key)) stack.opened(key);
    open = now;
  };
  let waiting = false;
  new MutationObserver(() => { if (!waiting) { waiting = true; queueMicrotask(() => { waiting = false; scan(); }); } })
    .observe(document.body, { subtree: true, childList: true, attributes: true, attributeFilter: ['open', 'class', 'hidden', 'style'] });
  addEventListener('popstate', () => {
    const key = stack.popstate();
    if (key === null) return;
    const close = open.get(key);
    open.delete(key);   // what refuses to close is found open again and gets its entry back
    close?.();
    scan();
  });
  scan();
}
