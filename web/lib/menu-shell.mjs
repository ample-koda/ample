// The shell of the right-click menus of the web: it draws a menu in #menu, handles its keys, and gives every view one way in, `openThingMenu`.
// A view gives its items in any order and the name of a plan (ThingMenus.txt); thing-menu.mjs puts them in the order of the plan, this draws the rows.
// An old menu (`showMenu(x, y, items)` without a plan) keeps its items as they are. It needs the page to have a `#menu` element and nothing else.
import { MENU_ICONS } from './menu-plan.gen.mjs';
import { actionsOf, arrange, matches, MOST, SEARCH_FROM } from './thing-menu.mjs';
import { createLongPress } from './touch-gestures.mjs';

const $menu = () => document.querySelector('#menu');

function h(tag, props = {}, kids = []) {
  const e = document.createElement(tag);
  for (const [key, value] of Object.entries(props)) {
    if (key.startsWith('aria-') || key.startsWith('data-') || key === 'role') {
      if (value !== '' && value !== undefined && value !== null && value !== false) e.setAttribute(key, String(value));
    } else e[key] = value;
  }
  for (const k of kids) e.append(k);
  return e;
}

const svg = (markup, className, box = '0 0 24 24', width = '1.7') => {
  const icon = document.createElementNS('http://www.w3.org/2000/svg', 'svg');
  icon.setAttribute('class', className); icon.setAttribute('viewBox', box); icon.setAttribute('aria-hidden', 'true'); icon.setAttribute('fill', 'none');
  icon.setAttribute('stroke', 'currentColor'); icon.setAttribute('stroke-width', width); icon.setAttribute('stroke-linecap', 'round'); icon.setAttribute('stroke-linejoin', 'round');
  icon.innerHTML = markup;
  return icon;
};

const menuIconPaths = {
  add: '<path d="M12 5v14M5 12h14"/>', open: '<path d="M3 7h7l2 2h9v10H3zM3 7V5h7l2 2"/>', folder: '<path d="M3 7h7l2 2h9v10H3z"/>',
  delete: '<path d="M4 7h16M9 7V4h6v3m3 0-1 13H7L6 7m4 4v5m4-5v5"/>', edit: '<path d="m4 16-.8 4.8L8 20l11-11-4-4zM13.5 6.5l4 4"/>',
  move: '<path d="M12 3v18m0-18L8 7m4-4 4 4m-4 14-4-4m4 4 4-4M3 12h18m-18 0 4-4m-4 4 4 4m14-4-4-4m4 4-4 4"/>',
  copy: '<path d="M8 8h12v13H8zM4 16V4h12"/>', duplicate: '<path d="M8 8h12v13H8zM4 16V4h12"/><path d="M12 14h4m-2-2v4"/>',
  export: '<path d="M12 3v12m-5-5 5 5 5-5M4 17v4h16v-4"/>', import: '<path d="M12 16V4m-5 5 5-5 5 5M4 17v4h16v-4"/>',
  view: '<path d="M2.5 12s3.3-6 9.5-6 9.5 6 9.5 6-3.3 6-9.5 6-9.5-6-9.5-6z"/><circle cx="12" cy="12" r="2.5"/>',
  play: '<path d="m8 5 11 7-11 7z"/>', stop: '<rect x="6" y="6" width="12" height="12" rx="1"/>',
  build: '<path d="m14 6 4 4m-7 7 8-8a3 3 0 0 0-4-4l-8 8m0 0-3 3 4 4 3-3m-4-1 2 2"/>',
  settings: '<circle cx="12" cy="12" r="3"/><path d="m19.4 15 .1.1 1.4 1.1-1.5 2.6-1.7-.7a8 8 0 0 1-1.7 1l-.3 1.9h-3l-.3-1.9a8 8 0 0 1-1.7-1l-1.7.7'
    + '-1.5-2.6 1.4-1.1a7 7 0 0 1 0-2l-1.4-1.1L7 9.3l1.7.7a8 8 0 0 1 1.7-1l.3-1.9h3l.3 1.9a8 8 0 0 1 1.7 1l1.7-.7 1.5 2.6-1.4 1.1a7 7 0 0 1-.1 2z"/>',
  undo: '<path d="M9 7 4 12l5 5M4 12h10a6 6 0 0 1 6 6"/>', redo: '<path d="m15 7 5 5-5 5m5-5H10a6 6 0 0 0-6 6"/>',
  accept: '<path d="m4 12 5 5L20 6"/>', cancel: '<path d="m6 6 12 12M18 6 6 18"/>', toggle: '<rect x="3" y="7" width="18" height="10" rx="5"/><circle cx="15" cy="12" r="3"/>',
  reset: '<path d="M4 10a8 8 0 1 1 1 7M4 4v6h6"/>', fit: '<path d="M8 3H3v5m13-5h5v5M3 16v5h5m13-5v5h-5"/>',
  branch: '<circle cx="6" cy="5" r="2"/><circle cx="18" cy="19" r="2"/><circle cx="18" cy="5" r="2"/><path d="M6 7v10a2 2 0 0 0 2 2h8M8 5h6a4 4 0 0 1 4 4v8"/>',
  columns: '<rect x="3" y="4" width="18" height="16" rx="1"/><path d="M9 4v16m6-16v16"/>', select: '<path d="m5 3 14 10-7 1-3 7z"/>',
  connect: '<circle cx="6" cy="12" r="3"/><circle cx="18" cy="12" r="3"/><path d="M9 12h6"/>', info: '<circle cx="12" cy="12" r="9"/><path d="M12 11v5m0-8h.01"/>',
  more: '<circle cx="5" cy="12" r="1"/><circle cx="12" cy="12" r="1"/><circle cx="19" cy="12" r="1"/>',
};

/** The icon that an old menu gets in front of a row, guessed from its text. A menu with a plan has icon rows instead. */
export function menuIcon(label) {
  const text = label.toLowerCase();
  const rules = [
    [/\b(delete|remove|discard|reject|deny)\b/, 'delete'], [/\b(cancel|close)\b/, 'cancel'], [/\b(rename|edit|change|modify)\b/, 'edit'],
    [/\b(move|relocate)\b/, 'move'], [/\b(duplicate|clone)\b/, 'duplicate'], [/\b(copy|cut)\b/, 'copy'], [/\b(export|download)\b/, 'export'],
    [/\b(import|upload)\b/, 'import'], [/\b(play|listen|preview)\b/, 'play'], [/\b(stop)\b/, 'stop'], [/\b(build|render|check|compile)\b/, 'build'],
    [/\b(undo)\b/, 'undo'], [/\b(redo)\b/, 'redo'], [/\b(accept|approve|apply|save|yes)\b/, 'accept'], [/\b(enable|disable|toggle|bypass|mute)\b/, 'toggle'],
    [/\b(reset|restore)\b/, 'reset'], [/\b(fit|zoom)\b/, 'fit'], [/\b(branch|line|track|sequence)\b/, 'branch'], [/\b(column|sort)\b/, 'columns'],
    [/\b(select|group)\b/, 'select'], [/\b(connect|link|route)\b/, 'connect'], [/\b(open|reveal|show|view|look|go to|find|search|where used|source)\b/, 'view'],
    [/\b(add|new|create|insert)\b/, 'add'], [/\b(setting|parameter|property|detail|info|help|about)\b/, 'settings'],
  ];
  const kind = rules.find(([pattern]) => pattern.test(text))?.[1] || 'more';
  return svg(menuIconPaths[kind], 'menu-icon');
}

let menuOpenedAt = 0;
let menuState = null;   // what the open menu is about: { opener, thing, actions, search, field, found, chosen, readOnly, ids }
let keyboardLast = false;   // the last thing the person did was a key: a menu that opens now is a keyboard menu
let focusBefore = null;   // what had the focus just before the last press: a right click moves it to the page before the menu opens
let rowCount = 0;
addEventListener('keydown', () => { keyboardLast = true; }, true);
addEventListener('pointerdown', (event) => { keyboardLast = false; focusBefore = menuState?.menu?.contains(event.target) ? focusBefore : document.activeElement; }, true);
addEventListener('mousedown', () => { if (!menuState) focusBefore = document.activeElement; }, true);

/** A small screen (a phone) has no room for a menu beside the finger or a list beside a list: the menu becomes a sheet at the bottom and submenus unfold under their item. */
export const compactMenus = () => innerWidth <= 700 || (matchMedia('(pointer: coarse)').matches && innerWidth <= 900);

const isOpen = () => { const m = $menu(); return Boolean(m && m.style.display === 'block'); };
const isEditable = (node) => Boolean(node?.closest?.('input, textarea, select, [contenteditable=""], [contenteditable="true"], [role="textbox"]'));
const visible = (node) => !node.classList.contains('menu-away');

// ---- the keys of an open menu --------------------------------------------------------------------------------------------------------------------------

const rowsOf = (list) => [...list.children].filter((c) => visible(c) && (c.getAttribute?.('role')?.startsWith('menuitem') || c.classList.contains('menu-iconrow')));
const buttonsOf = (group) => [...group.querySelectorAll(':scope > [role="menuitem"], :scope > [role="menuitemcheckbox"]')];
const focusRow = (row) => {
  if (!row) return;
  if (!row.classList.contains('menu-iconrow')) { row.focus(); return; }
  const buttons = buttonsOf(row);
  (buttons.find((b) => b === row._last) ?? buttons.find((b) => b.getAttribute('aria-disabled') !== 'true') ?? buttons[0])?.focus();
};
const rowOfFocus = (node) => {
  const hit = node?.closest?.('[role="menuitem"], [role="menuitemcheckbox"]');
  if (!hit) return null;
  return hit.parentElement?.classList.contains('menu-iconrow') ? hit.parentElement : hit;
};

function choose(row) {
  const state = menuState;
  if (!state) return;
  state.chosen?.classList.remove('chosen');
  state.chosen = row ?? null;
  row?.classList.add('chosen');
  if (state.field) {
    if (row?.id) state.field.setAttribute('aria-activedescendant', row.id); else state.field.removeAttribute('aria-activedescendant');
  }
}

function closeList(list) {
  const parent = list.parentElement;
  parent.classList.remove('open');
  parent.setAttribute('aria-expanded', 'false');
  parent.focus();
}

function openList(item) {
  item.click();
  const list = item.querySelector(':scope > .flyout');
  focusRow(rowsOf(list ?? item)[0]);
}

/** The keys of an open context menu: Up and Down (Tab too), Home and End, Left and Right in a row of buttons and in lists, Enter or Space to choose, Escape to close; letters go to the search. */
function menuKey(event) {
  const menu = $menu();
  if (!isOpen() || event.isComposing) return;
  const state = menuState;
  const inside = menu.contains(event.target);
  const printable = event.key.length === 1 && !event.ctrlKey && !event.metaKey && !event.altKey;
  const field = state?.field;
  // keys while the focus is in the page (a menu that a mouse opened): only what a menu must own
  if (!inside) {
    if (event.key === 'Escape') { event.preventDefault(); event.stopPropagation(); closeMenu(); return; }
    if (isEditable(event.target)) return;
    if (printable && field && event.key !== ' ') { field.focus(); return; }   // the letter goes into the field that has the focus now
    if (!['ArrowDown', 'ArrowUp', 'Home', 'End'].includes(event.key)) return;
    event.preventDefault(); event.stopPropagation();
    const list = rowsOf(menu);
    focusRow(event.key === 'ArrowUp' || event.key === 'End' ? list.at(-1) : list[0]);
    return;
  }
  const inField = event.target === field;
  const typedHere = field && field.value.trim().length > 0;
  const list = event.target.closest('.flyout') ?? menu;
  if (inField) {
    if (event.key === 'Escape') { event.preventDefault(); event.stopPropagation(); if (field.value) { field.value = ''; find(''); } else closeMenu(); return; }
    if (['ArrowDown', 'ArrowUp', 'Tab', 'Home', 'End'].includes(event.key)) {
      event.preventDefault(); event.stopPropagation();
      const rows = typedHere ? rowsOf(menu).filter((r) => r.classList.contains('menu-found')) : rowsOf(menu);
      const at = rows.indexOf(state.chosen);
      const back = event.key === 'ArrowUp' || (event.key === 'Tab' && event.shiftKey);
      const goto = event.key === 'Home' ? 0 : event.key === 'End' ? rows.length - 1 : (at + (back ? -1 : 1) + rows.length) % rows.length;
      if (typedHere) { choose(rows[at < 0 && !back ? 0 : goto]); state.chosen?.scrollIntoView?.({ block: 'nearest' }); } else focusRow(rows[at < 0 && back ? rows.length - 1 : goto < 0 ? 0 : goto]);
      return;
    }
    if (event.key === 'Enter' && typedHere) { event.preventDefault(); event.stopPropagation(); (state.chosen ?? rowsOf(menu).find((r) => r.classList.contains('menu-found')))?.click(); }
    return;   // the rest is typing
  }
  const row = rowOfFocus(document.activeElement);
  const items = rowsOf(list);
  const at = items.indexOf(row);
  const go = (index) => focusRow(items[(index + items.length) % items.length]);
  const inRow = row?.classList.contains('menu-iconrow');
  const isSub = row?.classList.contains('sub');
  const leave = list !== menu;
  if (event.key === 'ArrowDown' || (event.key === 'Tab' && !event.shiftKey)) go(at + 1);
  else if (event.key === 'ArrowUp' || (event.key === 'Tab' && event.shiftKey)) go(at < 0 ? -1 : at - 1);
  else if (event.key === 'Home') go(0);
  else if (event.key === 'End') go(-1);
  else if (inRow && (event.key === 'ArrowRight' || event.key === 'ArrowLeft')) {
    const buttons = buttonsOf(row);
    const now = buttons.indexOf(document.activeElement.closest('[role^="menuitem"]'));
    buttons[(now + (event.key === 'ArrowRight' ? 1 : -1) + buttons.length) % buttons.length].focus();
  } else if (event.key === 'ArrowRight' && isSub) openList(row);
  else if (event.key === 'ArrowLeft' && leave) closeList(list);
  else if ((event.key === 'Enter' || event.key === ' ') && row) {
    const target = document.activeElement.closest('[role^="menuitem"]');
    if (event.key === ' ' && typedHere) return;
    if (isSub) openList(row); else target.click();
  } else if (event.key === 'Escape') { if (leave) closeList(list); else if (typedHere) { field.value = ''; find(''); } else closeMenu(); }
  else if (printable && field) {
    // a letter goes into the field: it has the focus from now on, and the letter follows it
    if (event.key === ' ' && field.value.length === 0) return;
    field.focus();
    return;
  } else if (event.key === 'Backspace' && field?.value) { field.focus(); return; }
  else if (printable && !field && items.some((r) => r.dataset.access === event.key.toLowerCase())) {
    // a menu of the menu bar: the underlined letter chooses its row
    const hit = items.find((r) => r.dataset.access === event.key.toLowerCase());
    focusRow(hit);
    if (hit.classList.contains('sub')) openList(hit); else hit.click();
  } else return;
  event.preventDefault();
  event.stopPropagation();
}

addEventListener('keydown', menuKey, true);

/** Closes the context menu (and says so: something may have been put aside while it was open, like the keyboard). */
export function closeMenu() {
  const menu = $menu();
  if (!menu || menu.style.display === 'none' || menu.style.display === '') return;
  const state = menuState;
  menuState = null;
  const focusWasInside = menu.contains(document.activeElement);
  menu.style.display = 'none';
  if (state?.field) state.field.value = '';
  // the focus goes back to what had it before the press, if that is still there; else to the thing that was pressed
  const back = [state?.opener, state?.thing].find((n) => n?.isConnected && n !== document.body && typeof n.focus === 'function');
  if (focusWasInside && back) back.focus({ preventScroll: true });
  document.dispatchEvent(new CustomEvent('ample:menu-closed'));
}

/** Puts the menu back in the page: call before a dialog that held it is removed. */
export function rescueMenu() {
  const menu = $menu();
  if (menu && menu.parentElement !== document.body) { menu.style.display = 'none'; menuState = null; document.body.append(menu); }
}

// ---- rows ---------------------------------------------------------------------------------------------------------------------------------------------

// an old item list as rows: nothing is renamed or moved
function legacyRows(items) {
  return items.filter(Boolean).map((it) => {
    if (it === '-') return { type: 'line' };
    if (it.head) return { type: 'caption', name: it.head };
    if (it.children) return { type: 'submenu', name: it.label, children: legacyRows(it.children), item: it, info: it.title || '' };
    return { type: 'item', name: it.label, keys: it.hint || '', item: it, info: it.title || '' };
  });
}

function iconOf(button) {
  if (button.icon === 'sample') {
    return h('span', { className: `menu-swatch${button.sample ? '' : ' mixed'}`, style: button.sample ? `background:${button.sample}` : '' });
  }
  if (button.text) return h('span', { className: 'menu-ibtn-text', textContent: button.text });
  const path = button.path ?? MENU_ICONS[button.icon];
  return path ? svg(`<path d="${path}"/>`, 'menu-ibtn-icon', '0 0 18 18', '1.5') : h('span', { className: 'menu-ibtn-text', textContent: button.name.slice(0, 2) });
}

// the info text of a row is its tooltip and, for a screen reader, its description: a hidden element beside the menu holds it, so the name of the row stays its name
function describe(node, text) {
  if (!text) return;
  let store = document.getElementById('menu-infos');
  if (!store) { store = h('div', { id: 'menu-infos', hidden: true }); document.body.append(store); }
  const id = `menu-info-${++rowCount}`;
  store.append(h('span', { id, textContent: text }));
  node.setAttribute('aria-describedby', id);
}

// the name of a row: plain text, or, for a row with an access letter, one span with that letter underlined
function nameNodes(name, it, tail = '') {
  const at = it.access?.at;
  if (at === undefined) return [document.createTextNode(name + tail)];
  const text = h('span', { className: 'menu-name' }, [name.slice(0, at), h('u', { textContent: name.slice(at, at + 1) }), name.slice(at + 1)]);
  return tail ? [text, h('span', { className: 'menu-arrow', textContent: tail, 'aria-hidden': 'true' })] : [text];
}

/** Folds the lists that are open beside the rows of `list`, but not the one of `keep`. */
function foldLists(list, keep = null) {
  for (const row of list.children) if (row !== keep && row.classList.contains('open')) { row.classList.remove('open'); row.setAttribute('aria-expanded', 'false'); }
}

function renderRows(rows, into, ctx) {
  for (const row of rows) {
    if (row.type === 'line') { into.append(h('hr')); continue; }
    if (row.type === 'caption') { into.append(h('div', { className: 'hd', textContent: row.name, role: 'presentation' })); continue; }
    if (row.type === 'icons') { into.append(iconRowOf(row, ctx)); continue; }
    const it = row.item ?? {};
    const reason = ctx.readOnly && it.edits && !it.disabled ? 'The song is read-only' : (it.reason || '');
    const disabled = Boolean(it.disabled || reason);
    const icon = ctx.icons ? [it.icon || menuIcon(row.name)] : (it.icon ? [it.icon] : []);
    if (row.type === 'submenu') {
      const d = h('div', { className: 'sub menu-item-with-icon', title: row.info || '', role: 'menuitem', 'aria-haspopup': 'menu', 'aria-expanded': 'false', tabIndex: -1 },
        [...icon, ...nameNodes(row.name, it, ' ›')]);
      if (it.access) d.dataset.access = it.access.letter;
      d.onmousedown = (e) => e.preventDefault();
      const fly = h('div', { className: 'flyout', role: 'menu' });
      renderRows(row.children, fly, ctx);
      d.append(fly);
      const foldOthers = () => foldLists(d.parentElement, d);
      d.onmouseenter = () => { if (ctx.sheet) return; foldOthers(); d.classList.add('open'); d.setAttribute('aria-expanded', 'true'); ctx.fits(fly, d); };
      d.onclick = (e) => {
        e.stopPropagation(); it.onOpen?.();
        const was = d.classList.contains('open');
        foldOthers();
        d.classList.toggle('open', !(ctx.sheet && was));   // on a sheet a second tap folds the list again
        d.setAttribute('aria-expanded', String(d.classList.contains('open')));
        ctx.fits(fly, d);
      };
      into.append(d);
      continue;
    }
    const d = h('div', { className: `${it.danger ? 'danger ' : ''}${disabled ? 'disabled ' : ''}menu-item-with-icon`,
      title: disabled && reason ? reason : row.info || '', role: 'menuitem', tabIndex: -1 });
    d.append(...icon, ...nameNodes(row.name, it), ...(row.keys ? [h('span', { className: 'menu-hint', textContent: row.keys })] : []));
    if (it.access) d.dataset.access = it.access.letter;
    if (disabled) d.setAttribute('aria-disabled', 'true');
    if (ctx.planned) describe(d, disabled ? reason || row.info : row.info);   // an old menu has its title only
    if (it.checked !== undefined) { d.setAttribute('role', 'menuitemcheckbox'); d.setAttribute('aria-checked', String(Boolean(it.checked))); }
    d.onmousedown = (e) => e.preventDefault();
    d.onclick = (e) => { e.stopPropagation(); if (disabled) return; it.leave?.(); closeMenu(); it.fn?.(); };
    // a row without a list of its own folds the list that is open beside it; the short wait lets the mouse cross this row on its way into that list
    d.addEventListener('mouseenter', () => setTimeout(() => { if (!ctx.sheet && d.matches(':hover')) foldLists(into); }, 200));
    if (it.hover) { d.onmouseenter = () => it.hover(); d.onmouseleave = () => it.leave?.(); }   // a menu item can do something while the pointer is on it (hear a sound)
    into.append(d);
  }
}

function iconRowOf(row, ctx) {
  const group = h('div', { className: 'menu-iconrow', role: 'group', 'aria-label': row.label || 'Quick actions' });
  if (row.label) group.append(h('span', { className: 'menu-iconrow-label', textContent: row.label, 'aria-hidden': 'true' }));
  let picker = null;
  for (const button of row.buttons) {
    const it = button.item ?? {};
    const reason = ctx.readOnly && it.edits && !it.disabled ? 'The song is read-only' : (it.reason || '');
    const disabled = Boolean(it.disabled || reason);
    const checkable = it.checked !== undefined;
    const tip = `${button.name}${button.keys ? ` (${button.keys})` : ''}${disabled && reason ? `: ${reason}` : button.info ? `: ${button.info}` : ''}`;
    const node = h('button', { type: 'button', className: `menu-ibtn${button.on || it.checked ? ' on' : ''}${disabled ? ' disabled' : ''}`, title: tip,
      role: checkable ? 'menuitemcheckbox' : 'menuitem',
      'aria-label': button.name, 'aria-checked': checkable ? String(Boolean(it.checked)) : '', 'aria-disabled': disabled ? 'true' : '', tabIndex: -1 }, [iconOf(button)]);
    node.onmousedown = (e) => e.preventDefault();
    node.onfocus = () => { group._last = node; };
    if (button.icon === 'sample' && row.colour) {
      node.setAttribute('aria-haspopup', 'dialog');
      node.onclick = (e) => {
        e.stopPropagation();
        if (picker) { picker.remove(); picker = null; return; }
        const input = h('input', { type: 'color', value: /^#[0-9a-f]{6}$/i.test(row.colour.now ?? '') ? row.colour.now : '#808080', 'aria-label': 'Colour' });
        input.onchange = () => { closeMenu(); row.colour.set(input.value); };
        picker = h('div', { className: 'menu-colourpick' }, [input]);   // inside the menu, under its row
        group.after(picker);
        input.focus();
      };
    } else {
      node.onclick = (e) => { e.stopPropagation(); if (disabled) return; it.leave?.(); closeMenu(); it.fn?.(); };
    }
    group.append(node);
  }
  return group;
}

// ---- the search ---------------------------------------------------------------------------------------------------------------------------------------

function find(typed) {
  const menu = $menu();
  const state = menuState;
  if (!menu || !state) return;
  menu.querySelectorAll('.menu-found').forEach((n) => n.remove());
  const own = [...menu.children].filter((c) => !c.classList.contains('menu-search') && !c.classList.contains('menu-found'));
  menu.querySelectorAll('.sub.open').forEach((n) => { n.classList.remove('open'); n.setAttribute('aria-expanded', 'false'); });
  if (typed.trim().length === 0) {
    own.forEach((n) => n.classList.remove('menu-away'));
    choose(null);
    return;
  }
  own.forEach((n) => n.classList.add('menu-away'));
  const hits = matches(state.actions, typed).slice(0, MOST);
  const found = hits.map((action) => {
    const it = action.item ?? {};
    const reason = state.readOnly && it.edits && !it.disabled ? 'The song is read-only' : (it.reason || '');
    const disabled = Boolean(it.disabled || reason);
    const d = h('div', { className: `menu-found menu-item-with-icon${disabled ? ' disabled' : ''}`, role: 'menuitem', tabIndex: -1,
      id: `menu-found-${++rowCount}`, title: reason || action.hint || '' },
      [document.createTextNode(action.name), h('span', { className: 'menu-hint', textContent: action.keys || action.inside })]);
    if (disabled) d.setAttribute('aria-disabled', 'true');
    d.onmousedown = (e) => e.preventDefault();
    d.onclick = (e) => {
      e.stopPropagation();
      if (disabled) return;
      if (it.colour) { state.field.value = ''; find(''); menu.querySelector('.menu-iconrow[aria-label="Colour"] .menu-ibtn')?.click(); return; }
      it.leave?.(); closeMenu(); it.fn?.();
    };
    return d;
  });
  if (found.length === 0) found.push(h('div', { className: 'menu-found disabled', textContent: 'No action found', 'aria-disabled': 'true', role: 'menuitem', id: `menu-found-${++rowCount}` }));
  found.forEach((n) => menu.append(n));
  choose(found.find((n) => n.getAttribute('aria-disabled') !== 'true') ?? null);
}

// ---- the menu -----------------------------------------------------------------------------------------------------------------------------------------

/**
 * Shows a menu at a place. `items` are the items of the view: `'-'`, `{ head }`, `{ label, fn, disabled, reason, hint, title, danger, icon, hover, leave, checked, edits }`,
 * `{ label, children }`, and with a plan `{ colour: { now, own, set } }`. Without `options.plan` the items stay as they are (the old menus).
 * `options`: `plan` (a name of ThingMenus.txt), `thing` (what was pressed: gets the focus back), `readOnly` (a row with `edits: true` is grey).
 */
export function showMenu(x, y, items, options = {}) {
  const menu = $menu();
  const sheet = compactMenus();
  menu.classList.toggle('sheet', sheet);
  menuOpenedAt = performance.now();
  const planned = options.plan ? arrange(options.plan, items) : null;
  const rows = planned ? planned.rows : legacyRows(items);
  const actions = planned ? planned.actions : actionsOf(rows);
  const place = () => {
    if (sheet) { menu.style.maxHeight = ''; menu.style.left = ''; menu.style.top = ''; menu.style.overflowY = 'auto'; return; }   // the css puts the sheet at the bottom
    menu.style.maxHeight = `${Math.max(120, innerHeight - 16)}px`;
    menu.style.overflowY = 'auto';
    menu.style.left = `${Math.max(4, Math.min(x, innerWidth - 230))}px`;
    menu.style.top = `${Math.max(4, Math.min(y, innerHeight - menu.offsetHeight - 8))}px`;
  };
  const fits = (fly, sub) => {
    if (sheet) return;
    // beside the item, on the right unless there is no room, and never below the bottom of the window
    const r = sub.getBoundingClientRect(), w = fly.offsetWidth;
    const left = r.right + w > innerWidth - 4 && r.left - w > 4;
    fly.classList.toggle('left', left);
    fly.style.position = 'fixed';
    fly.style.left = `${left ? r.left - w + 2 : r.right - 2}px`;
    fly.style.right = 'auto';
    fly.style.maxHeight = `${Math.max(120, innerHeight - 16)}px`;
    fly.style.overflowY = 'auto';
    fly.style.top = `${Math.max(8, Math.min(r.top - 5, innerHeight - fly.offsetHeight - 8))}px`;
  };
  const opener = options.opener ?? (menu.contains(document.activeElement) || document.activeElement === document.body ? focusBefore : document.activeElement);
  document.getElementById('menu-infos')?.replaceChildren();
  menu.innerHTML = '';   // a menu that opens again starts closed inside and with an empty field
  menuState = { menu, opener, thing: options.thing instanceof Element ? options.thing : null, actions, field: null, chosen: null, readOnly: Boolean(options.readOnly) };
  if (options.search !== false && actions.length >= SEARCH_FROM) {
    const field = h('input', { type: 'text', className: 'menu-search-field', placeholder: 'Find an action', autocomplete: 'off', spellcheck: false, 'aria-label': 'Find an action',
      role: 'searchbox', 'aria-controls': 'menu' });
    field.setAttribute('autocapitalize', 'off');
    field.oninput = () => find(field.value);
    field.onmousedown = (e) => e.stopPropagation();   // a tap in the field is no click on the page behind it
    field.onclick = (e) => e.stopPropagation();
    menuState.field = field;
    menu.append(h('div', { className: 'menu-search' }, [field]));
  }
  // a menu with a plan, the plain one too, shows only the icons it brings; a menu without one still guesses them
  renderRows(rows, menu, { sheet, fits, planned: Boolean(planned), icons: !planned && options.icons !== false, readOnly: Boolean(options.readOnly) });
  menu.dataset.plan = options.plan ?? '';
  menu.dataset.unplanned = planned ? planned.unplanned.join(' | ') : '';   // the rows of the view that no line of the plan names (the specs read it)
  menu.style.display = 'block';
  // a menu opened inside a modal dialog (the file picker) goes into that dialog: the rest of the page is inert and below it
  // only a real modal dialog: a floating window (AMPLE Jam) is not the page's top layer, and as a transformed box it would clip and shift the menu
  const modal = [...document.querySelectorAll('dialog[open]')].find((d) => d.matches(':modal'));
  const home = modal || document.body;
  if (menu.parentElement !== home) home.append(menu);
  place();
  menu.setAttribute('role', 'menu');
  menu.setAttribute('aria-label', options.label || 'Actions');
  menu.onkeydown = null;
  // opened from the keyboard (Shift+F10, the menu key): the focus goes to the first row, and back to where it was when the menu closes
  if (keyboardLast) focusRow(rowsOf(menu)[0]);
}

addEventListener('click', () => closeMenu());
// a menu stays where it was opened, so it closes when the page behind it moves (zooming or scrolling outside the menu, a finger dragging the page) or changes size (the keyboard of a phone opens)
const closeWhenOutside = (event) => { const menu = $menu(); if (menu && menu.style.display === 'block' && performance.now() - menuOpenedAt > 400 && !menu.contains(event.target)) closeMenu(); };
for (const type of ['wheel', 'scroll', 'touchmove']) addEventListener(type, closeWhenOutside, { passive: true, capture: true });
// the keyboard that a tap in the search field opens makes the page smaller: the menu stays while the field has the focus
const closeOnResize = () => { if (menuState?.field && document.activeElement === menuState.field) return; closeMenu(); };
addEventListener('resize', closeOnResize);
window.visualViewport?.addEventListener('resize', closeOnResize);

// ---- one way in ---------------------------------------------------------------------------------------------------------------------------------------

const isTextTarget = (node) => isEditable(node);

function pointOf(event, thing) {
  if (event && typeof event.clientX === 'number' && !(event.clientX === 0 && event.clientY === 0 && event.detail === 0 && event.type !== 'pointerdown')) return { x: event.clientX, y: event.clientY };
  if (event && typeof event.x === 'number' && typeof event.y === 'number') return { x: event.x, y: event.y };
  const box = (event?.target instanceof Element ? event.target : thing instanceof Element ? thing : null)?.getBoundingClientRect();
  return box ? { x: box.left + Math.min(24, box.width / 2), y: box.top + box.height / 2 } : { x: innerWidth / 2, y: innerHeight / 2 };
}

/**
 * Opens the menu of a thing. `plan` is the name of its plan in ThingMenus.txt, `thing` what it is about (an element gets the focus back), `event` the right click, key
 * or touch that asks (the browser's own menu is blocked), `items` the items of the view in any order (or a function that gives them when the menu opens).
 */
export function openThingMenu(plan, thing, event, items, options = {}) {
  event?.preventDefault?.();
  const list = typeof items === 'function' ? items(thing, event) : items;
  if (!list || list.filter?.(Boolean).length === 0) return false;
  const at = pointOf(event, thing instanceof Element ? thing : null);
  showMenu(at.x, at.y, list, { ...options, plan, thing: thing instanceof Element ? thing : options.thing });
  return true;
}

/**
 * Wires the one way in to an element: a right click, Shift+F10 and the menu key, and a long press on a touch screen all open the menu of the thing under them.
 * `thingOf(event)` says what that is (null: not a thing, the event goes on), `itemsOf(thing, event)` gives its items. The browser's menu is blocked on a thing,
 * but a text field keeps it (unless `options.text`), and Shift with the right button stays for MIDI Learn. Returns a function that takes the wiring away.
 */
export function wireThingMenu(element, plan, thingOf, itemsOf, options = {}) {
  const find = typeof thingOf === 'function' ? thingOf : () => thingOf;
  let lastLong = -Infinity;
  const open = (event, point) => {
    const thing = find(event);
    if (thing === null || thing === undefined || thing === false) return false;
    const asked = point ? { ...point, preventDefault() {}, type: 'long-press' } : event;
    return openThingMenu(plan, thing, asked, (t, e) => itemsOf(t, e), { ...options, thing: thing instanceof Element ? thing : event.target });
  };
  const onContext = (event) => {
    if (isTextTarget(event.target) && !options.text) return;
    if (event.shiftKey && event.button === 2) return;   // MIDI Learn
    if (performance.now() - lastLong < 900) { event.preventDefault(); return; }   // the long press already opened it; the browser sends this one after it
    if (open(event)) event.stopPropagation();
  };
  const onKey = (event) => {
    if (!(event.key === 'ContextMenu' || (event.key === 'F10' && event.shiftKey))) return;
    if (isTextTarget(event.target) && !options.text) return;
    if (open(event)) { event.preventDefault(); event.stopPropagation(); keyboardLast = true; }   // the thing inside another thing (a knob in a strip) takes the key
  };
  let swallow = null;
  const press = createLongPress({
    onPress: (point) => {
      lastLong = performance.now();
      const eat = (e) => { e.stopImmediatePropagation(); e.preventDefault(); };
      swallow = eat;
      addEventListener('click', eat, { capture: true, once: true });   // the click that the lifted finger would make
      setTimeout(() => { removeEventListener('click', eat, true); if (swallow === eat) swallow = null; }, 800);
      open({ target: document.elementFromPoint(point.x, point.y) ?? element, type: 'long-press' }, point);
    },
  });
  const onDown = (event) => {
    if (event.pointerType !== 'touch' || !event.isPrimary || (isTextTarget(event.target) && !options.text)) return;
    press.down({ x: event.clientX, y: event.clientY });
  };
  const onMove = (event) => { if (event.isPrimary) press.move({ x: event.clientX, y: event.clientY }); };
  const onTouchStart = (event) => { if (event.touches.length > 1) press.cancel(); };
  element.addEventListener('contextmenu', onContext);
  element.addEventListener('keydown', onKey);
  element.addEventListener('pointerdown', onDown, true);
  element.addEventListener('pointermove', onMove, true);
  element.addEventListener('pointerup', press.cancel, true);
  element.addEventListener('pointercancel', press.cancel, true);
  element.addEventListener('touchstart', onTouchStart, { capture: true, passive: true });
  if (!options.text) element.classList.add('thing-menu-target');   // no selection and no callout of a touch screen on a thing
  return () => {
    press.cancel();
    element.removeEventListener('contextmenu', onContext);
    element.removeEventListener('keydown', onKey);
    element.removeEventListener('pointerdown', onDown, true);
    element.removeEventListener('pointermove', onMove, true);
    element.removeEventListener('pointerup', press.cancel, true);
    element.removeEventListener('pointercancel', press.cancel, true);
    element.removeEventListener('touchstart', onTouchStart, true);
    element.classList.remove('thing-menu-target');
  };
}
