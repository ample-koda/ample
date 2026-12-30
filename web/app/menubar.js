// The menu bar of the Studio (plan/web-serendipity.md B1): the menus of Serendipity, drawn with the shell of the right-click menus (web/lib/menu-shell.mjs),
// so that keys, submenus, check marks and grey rows with their reason work the same everywhere. What is in the menus is web/lib/menubar-plan.mjs.
// Every row runs a command of keymap.js or a function the page already has; nothing is done a second way here.
import { $, el, showMenu, toast } from './ui.js';
import { api } from './api.js';
import { S, flat, readOnly, select, notify } from './store.js';
import { closeMenu } from '../lib/menu-shell.mjs';
import { MENUS, access, plain } from '../lib/menubar-plan.mjs';
import { keysOf, listCommands, runCommand } from './keymap.js';
import { ACTIONS, rememberView } from './menubar-actions.js';

const FIXED_KEYS = { save: 'Ctrl+S', 'save-all': 'Ctrl+Shift+S', undo: 'Ctrl+Z', redo: 'Ctrl+Shift+Z' };
const narrow = () => matchMedia('(max-width:900px)').matches;

let bar = null, open = -1;
let asked = 0;   // the menu that was asked for last: an answer of the server for an earlier one draws nothing
let target = null;   // what had the focus before the menu: the Edit menu works on that

const commandOf = (id) => listCommands().find((c) => c.id === id);

/** A row of the plan as an item of the menu shell. */
function itemOf(row) {
  if (row === '-') return '-';
  const at = access(row.label);
  const base = { label: plain(row.label), access: at };
  if (row.sub) return { ...base, children: row.sub.map(itemOf) };
  if (row.dyn) return { ...base, children: listOf(row.dyn) };
  if (row.cmd) {
    const command = commandOf(row.cmd);
    if (!command) return null;
    const why = command.why?.() ?? null;
    return { ...base, hint: FIXED_KEYS[row.cmd] ?? keysOf(row.cmd)[0] ?? '', disabled: Boolean(why), reason: why ?? '', fn: () => runCommand(row.cmd, { show: true }) };
  }
  const action = ACTIONS[row.act];
  const why = action.why?.() ?? null;
  return { ...base, hint: row.keys ?? '', disabled: Boolean(why), reason: why ?? '', ...(action.checked ? { checked: Boolean(action.checked()) } : {}),
    fn: () => (async () => action.run(target))().catch((error) => { if (!error?.toasted) toast(error?.message || String(error)); }) };
}

const rowsOf = (menu) => menu.rows.map(itemOf).filter(Boolean);
const buttons = () => [...bar.querySelectorAll(':scope > [role="menuitem"]')];
const shownButtons = () => buttons().filter((b) => b.offsetParent !== null);

function keepTarget() {
  const now = document.activeElement;
  if (now && !bar.contains(now) && !$('#menu').contains(now)) target = now;
}

// a list that the server gives: the menu is drawn at once with a plain row in its place, and drawn again when the answer is there
const lists = new Map();   // the name of a list -> 'loading', 'failed' or 'ready'
const plainRow = (label, reason) => [{ label, disabled: true, reason }];
function listOf(name) {
  const state = lists.get(name);
  if (state === 'loading') return plainRow('Loading…', 'The list is asked from the server.');
  return state === 'failed' ? plainRow('The list could not be read', 'The server did not answer. Open the menu again to try once more.') : ACTIONS[name].items();
}
const listsOf = (index) => (index === 'all' ? MENUS : [MENUS[index]]).flatMap((m) => m.rows).filter((row) => row.dyn && ACTIONS[row.dyn].refresh).map((row) => row.dyn);

function show(button, index, { keyboard = false } = {}) {
  keepTarget();
  open = index;
  const mine = ++asked, names = listsOf(index);
  for (const name of names) lists.set(name, 'loading');
  draw(button, index, keyboard);
  if (!names.length) return;
  Promise.all(names.map((name) => Promise.resolve().then(() => ACTIONS[name].refresh())
    .then(() => lists.set(name, 'ready'), () => lists.set(name, 'failed')))).then(() => {
    if (mine !== asked || open !== index) return;   // closed, or another menu was chosen while the list came
    const at = $('#menu').contains(document.activeElement) ? document.activeElement.textContent : null;
    draw(button, index, false);
    if (at !== null) ([...$('#menu').querySelectorAll('[role^="menuitem"]')].find((r) => r.textContent === at) ?? $('#menu')).focus();
  });
}

function draw(button, index, keyboard) {
  const box = button.getBoundingClientRect();
  const items = index === 'all' ? MENUS.map((m) => ({ label: plain(m.label), access: access(m.label), children: rowsOf(m) })) : rowsOf(MENUS[index]);
  if (keyboard) button.focus();   // the shell takes the focus into a menu that keys opened, and gives it back to the bar
  showMenu(box.left, box.bottom + 2, items, { search: false, icons: false, opener: keyboard || !target?.isConnected ? button : target, label: index === 'all' ? 'Menu' : plain(MENUS[index].label) });
  // the keys are the menu's while it is open, also one opened by the mouse: a letter plays no note and runs no shortcut of the editor below
  const menu = $('#menu');
  menu.tabIndex = -1;
  if (!menu.contains(document.activeElement)) menu.focus({ preventScroll: true });
  for (const b of buttons()) b.setAttribute('aria-expanded', String(b === button));
}

function hide() {
  open = -1;
  asked++;
  closeMenu();
  for (const b of buttons()) b.setAttribute('aria-expanded', 'false');
}

/** Leaves the bar: the focus goes back to what the person was working in. */
function leave() {
  hide();
  document.body.classList.remove('mb-keys');
  if (bar.contains(document.activeElement)) { if (target?.isConnected) target.focus({ preventScroll: true }); else document.activeElement.blur(); }
}

function labelled(label) {
  const at = access(label), text = plain(label);
  return at ? [text.slice(0, at.at), el('u', { textContent: text[at.at] }), text.slice(at.at + 1)] : [text];
}

/** Moves along the bar; with a menu open the next menu opens. */
function step(by) {
  const all = shownButtons();
  const from = open >= 0 ? all.indexOf(buttons()[open]) : all.indexOf(document.activeElement);
  const next = all[(from + by + all.length) % all.length];
  rove(next);
  if (open >= 0) { hide(); show(next, buttons().indexOf(next), { keyboard: true }); } else next.focus();
}

/** Exactly one button that is shown takes the Tab key: the chosen one, else the first. */
function rove(chosen) {
  const shown = shownButtons();
  const one = chosen ?? shown.find((b) => b.tabIndex === 0) ?? shown[0];
  for (const b of buttons()) b.tabIndex = b === one ? 0 : -1;
}

function build() {
  bar = $('#menubar');
  const made = MENUS.map((menu, index) => {
    const button = el('button', {
      type: 'button', role: 'menuitem', className: 'mb-item', tabIndex: -1, 'aria-haspopup': 'menu', 'aria-expanded': 'false', 'data-menu': menu.id,
    }, labelled(menu.label));
    button.onmousedown = (e) => { e.preventDefault(); keepTarget(); };   // the focus stays where the person works
    button.onclick = (e) => { e.stopPropagation(); if (open === index) hide(); else show(button, index, { keyboard: e.detail === 0 }); };
    button.onmouseenter = () => { if (open >= 0 && open !== 'all' && open !== index) { hide(); show(button, index); } };
    return button;
  });
  const all = el('button', {
    type: 'button', role: 'menuitem', className: 'mb-all', tabIndex: -1, textContent: '☰', title: 'Menu',
    'aria-haspopup': 'menu', 'aria-expanded': 'false', 'aria-label': 'Menu',
  });
  all.onmousedown = (e) => { e.preventDefault(); keepTarget(); };
  all.onclick = (e) => { e.stopPropagation(); if (open === 'all') hide(); else show(all, 'all', { keyboard: e.detail === 0 }); };
  bar.replaceChildren(...made, all);
  rove();
  new ResizeObserver(() => rove()).observe(bar);   // the bar becomes one button on a narrow screen
  bar.onkeydown = (event) => {
    if (open >= 0 || open === 'all') return;   // the menu shell has the keys of an open menu
    const index = buttons().indexOf(document.activeElement);
    if (index < 0) return;
    const hit = MENUS.findIndex((m) => access(m.label)?.letter === event.key.toLowerCase());
    if (event.key === 'ArrowRight') step(1);
    else if (event.key === 'ArrowLeft') step(-1);
    else if (event.key === 'ArrowDown' || event.key === 'Enter' || event.key === ' ') show(buttons()[index], index < MENUS.length ? index : 'all', { keyboard: true });
    else if (event.key === 'Escape') leave();
    else if (hit >= 0 && !event.ctrlKey && !event.metaKey) show(buttons()[hit], hit, { keyboard: true });
    else return;
    event.preventDefault(); event.stopPropagation();
  };
}

// Alt and the access letter open a menu, Alt alone or F10 goes to the bar (the habits of a desktop menu). Keys are heard after the views had them:
// a view with its own Alt keys (the piano roll) keeps them
let altAlone = false;
function onKeyDown(event) {
  if (event.defaultPrevented || document.querySelector('dialog:modal') || event.target.closest?.('dialog, [role="dialog"]')) return;
  if (event.key === 'F10' && !event.shiftKey && !event.ctrlKey && !event.altKey) { toBar(); event.preventDefault(); event.stopPropagation(); return; }
  if (!event.altKey || event.ctrlKey || event.metaKey || event.shiftKey || !/^Key[A-Z]$/.test(event.code)) return;
  const letter = event.code.slice(3).toLowerCase();
  const hit = MENUS.findIndex((m) => access(m.label)?.letter === letter);
  if (hit < 0) return;
  event.preventDefault(); event.stopPropagation();
  keepTarget();
  document.body.classList.add('mb-keys');
  if (open >= 0) hide();
  const button = shownButtons().includes(buttons()[hit]) ? buttons()[hit] : bar.querySelector('.mb-all');
  show(button, narrow() ? 'all' : hit, { keyboard: true });
}
function toBar() {
  if (bar.contains(document.activeElement) || open !== -1) { leave(); return; }
  keepTarget();
  document.body.classList.add('mb-keys');
  (shownButtons().find((b) => b.tabIndex === 0) ?? shownButtons()[0])?.focus();
}
function onKeyUp(event) {
  if (event.key !== 'Alt' || !altAlone) return;
  altAlone = false;
  if (document.querySelector('dialog:modal')) return;
  event.preventDefault();
  toBar();
}

// left and right in an open menu that the shell did not use go to the neighbour menu
function sideways(event) {
  if (open === -1 || open === 'all' || event.defaultPrevented || !['ArrowLeft', 'ArrowRight'].includes(event.key)) return;
  if (!$('#menu').contains(event.target) && !bar.contains(event.target)) return;
  event.preventDefault(); event.stopPropagation();
  step(event.key === 'ArrowRight' ? 1 : -1);
}

// the shell takes the keys that move in the menu; the others stop here, so that nothing behind the menu hears them
function guard(event) {
  if (open === -1 || event.altKey || event.key === 'F10' || event.key === 'Alt' || event.key === 'Tab') return;
  if (!$('#menu').contains(event.target) && !bar.contains(event.target)) return;
  event.stopImmediatePropagation();
  if (event.key.length === 1 && !event.ctrlKey && !event.metaKey) event.preventDefault();
}

export function initMenuBar() {
  build();
  rememberView();
  addEventListener('keydown', (event) => { altAlone = event.key === 'Alt' && !event.ctrlKey && !event.shiftKey; }, true);
  addEventListener('keydown', onKeyDown);
  // Alt held for a drag is not Alt alone
  const used = () => { altAlone = false; };
  addEventListener('pointerup', used, true);
  addEventListener('pointermove', (event) => { if (event.buttons) used(); }, true);
  addEventListener('wheel', used, { capture: true, passive: true });
  addEventListener('keydown', sideways, true);
  addEventListener('keydown', guard, true);
  addEventListener('keyup', onKeyUp, true);
  addEventListener('pointerdown', (event) => {
    altAlone = false;
    if (bar.contains(event.target)) return;
    document.body.classList.remove('mb-keys');
    if (!$('#menu').contains(event.target)) asked++;   // a press outside: a list that comes later opens nothing
  }, true);
  document.addEventListener('ample:menu-closed', () => {
    open = -1;
    asked++;
    for (const b of buttons()) b.setAttribute('aria-expanded', 'false');
  });
}
