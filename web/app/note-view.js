// The note view and the quick actions of the source editors (the web editor and Remix share it): hint chips, folded notes lines, the controls in
// the gutter (fold, expand, collapse), the quick-action list at the caret (Alt+Enter, Ctrl+.) and the question before a big expansion. The text
// changes come from the language server (code actions with data.id, src/Ample.Language/LineActions.cs); the hints and the folds never change the text.
import { NOTE_VIEW_DEFAULTS, noteViewOf, viewCommandsAt } from '../lib/note-view-model.mjs';
import { placeTip } from '../lib/tip-place.mjs';
import { groupAutoFixes, isAutoFix } from '../lib/quick-fixes.mjs';

const SETTINGS_KEY = 'ample.noteView';

// A browser driven by a test (Playwright, the screenshot runs) starts with hints and folds off, so the tests and pictures of other features read
// the text as it is; a test of the note view stores its settings first (spec-tests/parity/notes-expand.spec.ts).
const AUTOMATED_DEFAULTS = Object.freeze({ ...NOTE_VIEW_DEFAULTS, hints: false, foldWide: false });

// Puts a box by the one rule of the editor tips (web/lib/tip-place.mjs): below the line, else above, else the side with more room, capped; never over the line.
function placeBeside(box, line) {
  box.style.position = 'fixed';
  const at = placeTip({ size: { w: box.offsetWidth, h: box.offsetHeight }, line, token: line, view: { left: 0, top: 0, right: innerWidth, bottom: innerHeight } });
  box.style.top = `${at.top}px`;
  box.style.left = `${at.left}px`;
  if (at.maxWidth) box.style.maxWidth = `${at.maxWidth}px`;
  if (at.maxHeight) Object.assign(box.style, { maxHeight: `${at.maxHeight}px`, overflowY: 'auto' });
}

/** The note view settings of this browser. */
export function noteViewSettings() {
  const defaults = typeof navigator !== 'undefined' && navigator.webdriver ? AUTOMATED_DEFAULTS : NOTE_VIEW_DEFAULTS;
  try {
    return { ...defaults, ...JSON.parse(localStorage.getItem(SETTINGS_KEY) || '{}') };
  } catch {
    return { ...defaults };
  }
}

/** Stores the note view settings of this browser. */
export function saveNoteViewSettings(settings) {
  try { localStorage.setItem(SETTINGS_KEY, JSON.stringify(settings)); } catch { /* a private window keeps them for this page only */ }
}

const STYLE = `
.qa-menu{position:fixed;z-index:9000;min-width:200px;max-width:420px;padding:4px;background:var(--panel,var(--bg,#1e1e1e));
color:var(--text,#ddd);border:1px solid var(--border,#555);border-radius:6px;box-shadow:0 6px 18px rgba(0,0,0,.35);
font:13px/1.45 system-ui,sans-serif}
.qa-menu button{display:block;width:100%;text-align:left;padding:3px 10px 4px;border:0;border-radius:4px;background:none;
color:inherit;font:inherit;line-height:1.45;cursor:pointer}
.qa-menu button[aria-selected=true],.qa-menu button:hover{background:color-mix(in srgb,var(--acc,#4a8) 30%,transparent)}
.qa-menu .qa-empty{padding:3px 10px 4px;color:var(--dim,#999)}
.qa-menu button.qa-group::after{content:'\u25B8';float:right;margin-left:12px;opacity:.7}
.qa-sub{z-index:9001}
.qa-ask{position:fixed;inset:0;z-index:9100;display:flex;align-items:center;justify-content:center;background:rgba(0,0,0,.35)}
.qa-ask>div{min-width:280px;padding:14px 16px 12px;background:var(--panel,var(--bg,#1e1e1e));color:var(--text,#ddd);
border:1px solid var(--border,#555);border-radius:8px;font:14px/1.45 system-ui,sans-serif}
.qa-ask p{margin:0 0 12px}
.qa-ask .qa-buttons{display:flex;gap:8px;justify-content:flex-end}
.qa-ask button{padding:4px 12px 5px;font:inherit;line-height:1.4;border-radius:4px;border:1px solid var(--border,#555);
background:none;color:inherit;cursor:pointer}
.qa-ask button.qa-go{background:color-mix(in srgb,var(--acc,#4a8) 45%,transparent)}
`;

function ensureStyle() {
  if (document.getElementById('qa-style')) return;
  const style = document.createElement('style');
  style.id = 'qa-style';
  style.textContent = STYLE;
  document.head.append(style);
}

/** Asks before a big change: resolves true for the action, false for Cancel or Escape. */
export function askFirst(question, go = 'Expand', near = null) {
  ensureStyle();
  return new Promise((resolve) => {
    const back = document.createElement('div');
    back.className = 'qa-ask';
    const box = document.createElement('div');
    box.setAttribute('role', 'dialog');
    box.setAttribute('aria-modal', 'true');
    box.setAttribute('aria-label', question);
    const p = document.createElement('p');
    p.textContent = question;
    const row = document.createElement('div');
    row.className = 'qa-buttons';
    const cancel = document.createElement('button');
    cancel.type = 'button';
    cancel.textContent = 'Cancel';
    const ok = document.createElement('button');
    ok.type = 'button';
    ok.className = 'qa-go';
    ok.textContent = go;
    row.append(cancel, ok);
    box.append(p, row);
    back.append(box);
    const done = (value) => { back.remove(); resolve(value); };
    cancel.onclick = () => done(false);
    ok.onclick = () => done(true);
    back.onkeydown = (e) => { if (e.key === 'Escape') { e.preventDefault(); done(false); } };
    back.onmousedown = (e) => { if (e.target === back) done(false); };
    document.body.append(back);
    if (near) placeBeside(box, near);   // under the line it is about, or above it: never over it
    ok.focus();
  });
}

let openMenu = null;
const closeMenu = () => { openMenu?.close(); openMenu = null; };

/**
 * A list of actions under a line (never over it): below the line box, or above it when there is no room below.
 * items: [{ label, run }]; box: the rectangle of the line ({ top, bottom, left }).
 */
/** Places a quick list again after its caller added rows (a heading, a rule), by the same rule. */
export const placeQuickList = (menu, box) => placeBeside(menu, box);

/**
 * items: [{ label, run }] or a group { label, children: [{ label, run }] } (the autofixes, see groupAutoFixes): a group opens a submenu beside its row
 * (a click, Enter or the right arrow; the left arrow or Escape goes back), and each row of it runs its own action.
 */
export function showQuickList(items, box, onClose = () => {}) {
  ensureStyle();
  closeMenu();
  const menu = document.createElement('div');
  menu.className = 'qa-menu';
  menu.setAttribute('role', 'menu');
  menu.setAttribute('aria-label', 'Quick actions');
  const rows = (host, list, onPick) => list.map((item) => {
    const b = document.createElement('button');
    b.type = 'button';
    b.setAttribute('role', 'menuitem');
    b.textContent = item.label;
    b.onmousedown = (e) => e.preventDefault();
    b.onclick = () => onPick(item, b);
    host.append(b);
    return b;
  });
  if (!items.length) {
    const empty = document.createElement('div');
    empty.className = 'qa-empty';
    empty.textContent = 'No quick actions';
    menu.append(empty);
  }
  let sub = null;   // the open submenu: { menu, buttons, at }
  const closeSub = () => { sub?.menu.remove(); sub = null; };
  const mark = (list, k) => list.forEach((b, j) => b.setAttribute('aria-selected', String(j === k)));
  function openSub(item, row) {
    closeSub();
    const inner = document.createElement('div');
    inner.className = 'qa-menu qa-sub';
    inner.setAttribute('role', 'menu');
    inner.setAttribute('aria-label', item.label);
    const buttons = rows(inner, item.children, (child) => { close(); child.run(); });
    document.body.append(inner);
    const r = row.getBoundingClientRect();
    // beside its row: to the right, else to the left when there is no room; level with the row, kept inside the window
    const left = r.right + 2 + inner.offsetWidth <= window.innerWidth ? r.right + 2 : Math.max(4, r.left - inner.offsetWidth - 2);
    Object.assign(inner.style, { position: 'fixed', left: `${left}px`, top: `${Math.max(4, Math.min(r.top, window.innerHeight - inner.offsetHeight - 4))}px` });
    sub = { menu: inner, buttons, at: 0 };
    mark(buttons, 0);
    row.setAttribute('aria-expanded', 'true');
  }
  const pick = (item, b) => {
    if (item.children) { openSub(item, b); return; }
    close();
    item.run();
  };
  const buttons = rows(menu, items, pick);
  items.forEach((item, k) => { if (item.children) { buttons[k].classList.add('qa-group'); buttons[k].setAttribute('aria-haspopup', 'menu'); } });
  let at = 0;
  const select = (k) => { at = (k + buttons.length) % buttons.length; mark(buttons, at); };
  if (buttons.length) select(0);
  const key = (e) => {
    if (e.key === 'Escape') { e.preventDefault(); e.stopPropagation(); if (sub) { closeSub(); return; } close(); return; }
    if (!buttons.length) { close(); return; }
    const arrows = e.key === 'ArrowDown' || e.key === 'ArrowUp';
    if (sub) {
      e.preventDefault(); e.stopPropagation();
      if (arrows) { sub.at = (sub.at + (e.key === 'ArrowDown' ? 1 : -1) + sub.buttons.length) % sub.buttons.length; mark(sub.buttons, sub.at); }
      else if (e.key === 'ArrowLeft') closeSub();
      else if (e.key === 'Enter') sub.buttons[sub.at].click();
      return;
    }
    if (arrows) { e.preventDefault(); e.stopPropagation(); select(at + (e.key === 'ArrowDown' ? 1 : -1)); }
    else if (e.key === 'Enter' || (e.key === 'ArrowRight' && items[at]?.children)) { e.preventDefault(); e.stopPropagation(); buttons[at].click(); }
  };
  const away = (e) => { if (!menu.contains(e.target) && !sub?.menu.contains(e.target)) close(); };
  function close() {
    closeSub();
    menu.remove();
    document.removeEventListener('keydown', key, true);
    document.removeEventListener('mousedown', away, true);
    if (openMenu?.menu === menu) openMenu = null;
    onClose();
  }
  document.body.append(menu);
  placeBeside(menu, box);
  document.addEventListener('keydown', key, true);
  setTimeout(() => document.addEventListener('mousedown', away, true), 0);
  openMenu = { menu, close };
  return menu;
}

/**
 * Attaches the note view to an editor made by createAmpleEditor (the `mirror` it filled).
 * options: text() -> the text; codeActions(line, character) -> the code actions of the language server at that place (with data.id for a line
 * action); apply(action) -> applies the edit of a code action as one change; readOnly() -> true when the text may not change.
 * Returns { refresh, quickItems(line, character), openQuickActions() }.
 */
export function attachNoteView(mirror, { text, codeActions, apply, readOnly = () => false }) {
  const settings = noteViewSettings();
  const folded = new Set(), unfolded = new Set();
  let frame = 0;
  const lineText = (line) => (text().split('\n')[line] ?? '').replace(/\r$/, '');
  const isFolded = (line) => {
    const t = lineText(line);
    return folded.has(t) || (settings.foldWide && t.trimEnd().length > (mirror.columns?.() ?? Infinity) && !unfolded.has(t));
  };
  function draw() {
    frame = 0;
    if (typeof mirror.setNoteView !== 'function') return;
    mirror.setNoteView(noteViewOf(text(), { ...settings, columns: mirror.columns?.() ?? Infinity, folded, unfolded }));
  }
  const refresh = () => { if (!frame) frame = requestAnimationFrame(draw); };
  function toggleFold(line) {
    const t = lineText(line);
    if (isFolded(line)) { folded.delete(t); unfolded.add(t); } else { unfolded.delete(t); folded.add(t); }
    draw();
  }
  function toggleHints() {
    settings.hints = !settings.hints;
    saveNoteViewSettings(settings);
    draw();
  }
  async function run(action, line = null) {
    if (readOnly() || !action?.edit) return;
    const items = action.data?.items ?? 0;
    const near = line === null ? null : mirror.lineBox?.(line) ?? null;
    if (items > settings.askAbove && action.data?.question && !(await askFirst(action.data.question, action.data.go ?? 'Expand', near))) return;
    apply(action);
  }
  async function runLineAction(line, id) {
    const actions = await codeActions(line, 0).catch(() => []);
    const action = (actions || []).find((a) => a.data?.id === id);
    if (action) await run(action, line);
  }
  /** The quick actions at a place: the code actions of the server (quick fixes first), then the view commands. */
  async function quickItems(line, character) {
    const actions = readOnly() ? [] : await codeActions(line, character).catch(() => []);
    const items = groupAutoFixes((actions || []).filter((a) => a.edit && a.kind !== 'source.fixAll').map((a) => ({ label: a.title, run: () => run(a, line), autofix: isAutoFix(a) })));
    for (const c of viewCommandsAt(text(), line, { hints: settings.hints, folded: isFolded(line) })) {
      items.push({ label: c.label, run: c.id === 'view.fold' ? () => toggleFold(line) : toggleHints });
    }
    return items;
  }
  function caret() {
    const before = text().slice(0, mirror.selectionStart ?? 0).split('\n');
    return { line: before.length - 1, character: before[before.length - 1].length };
  }
  async function openQuickActions() {
    const { line, character } = caret();
    const items = await quickItems(line, character);
    const box = mirror.lineBox?.(line) ?? { top: 100, bottom: 120, left: 100, right: 100 };
    showQuickList(items, box, () => mirror.focus?.());
  }
  mirror.onQuickActions = () => { openQuickActions(); };
  mirror.onFoldClick = toggleFold;
  mirror.onLineControl = (line, kind) => {
    if (kind === 'fold') { toggleFold(line); return; }
    const mark = noteViewOf(text(), { hints: false }).controls[line + 1]?.find((m) => m.kind === kind);
    if (mark?.actionId) runLineAction(line, mark.actionId);
  };
  mirror.onViewChange = refresh;
  refresh();
  return { refresh, quickItems, openQuickActions, settings, toggleHints };
}
