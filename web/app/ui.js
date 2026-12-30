// Small DOM helpers shared by the panels: element builder, toast, context menu and the confirm dialog.
import './theme-boot.js';

export const $ = (s) => document.querySelector(s);

const sessionWarning = $('#session-warning');
document.addEventListener('ample:session-lost', () => {
  document.getElementById('boot')?.remove();   // the loading overlay has nothing left to wait for
  const info = () => { if (!sessionWarning.open) sessionWarning.showModal(); };
  // a server with a sign-in (--login): go there at once, no dialog and no toast. A server without one: one information box, nothing else.
  fetch('/login', { cache: 'no-store' }).then((r) => { if (r.ok) location.replace(location.pathname.startsWith('/remix') ? '/login?next=/remix/' : '/login'); else info(); }).catch(info);
});
sessionWarning.addEventListener('cancel', (event) => event.preventDefault());

// The themes live in theme-boot.js, which index.html also runs before the first paint. A change fires 'ample:theme' on the document.
export const THEMES = globalThis.ampleTheme.THEMES;
export const currentTheme = () => globalThis.ampleTheme.current();
export const setTheme = (name) => globalThis.ampleTheme.set(name);

/** Draws a canvas again when the theme changes, for as long as it is on the page: a canvas keeps the colours it was drawn with. */
export function redrawOnTheme(canvas, draw) {
  let shown = false;
  const redraw = () => {
    shown ||= canvas.isConnected;
    if (canvas.isConnected) draw();
    else if (shown) document.removeEventListener('ample:theme', redraw);
  };
  requestAnimationFrame(() => { shown ||= canvas.isConnected; });
  document.addEventListener('ample:theme', redraw);
}

export function el(tag, props = {}, kids = []) {
  const e = document.createElement(tag);
  for (const [key, value] of Object.entries(props)) {
    // aria-*, data-* and the read-only "list" of an input are attributes; assigning them as properties does nothing (or throws)
    if (key.startsWith('aria-') || key.startsWith('data-') || key === 'list') { if (value !== '' && value !== undefined && value !== null) e.setAttribute(key, String(value)); } else e[key] = value;
  }
  // an icon-only button (▶ × ✕ …) with a title gets the title as its accessible name
  if (tag === 'button' && typeof props.title === 'string' && props.title && !props['aria-label'] && typeof props.textContent === 'string' && !/[A-Za-z0-9]{2,}/.test(props.textContent)) e.setAttribute('aria-label', props.title);
  kids.forEach((k) => e.append(k));
  return e;
}

/** Makes a clickable non-button element usable from the keyboard: focusable, announced as a button, Enter/Space click it. */
export function activatable(node, label) {
  node.tabIndex = 0;
  node.setAttribute('role', 'button');
  if (label) node.setAttribute('aria-label', label);
  node.addEventListener('keydown', (e) => { if (e.target === node && (e.key === 'Enter' || e.key === ' ')) { e.preventDefault(); node.click(); } });
  return node;
}

let toastTimer = 0;
const recentMessages = [];   // what the toast said lately, newest last: an explanation that was replaced by the next message can be read again (issue 130)

/** The latest messages of the toast. */
export const messageHistory = () => recentMessages.map((entry) => ({ ...entry }));

/** Shows the latest messages in a dialog, newest first. */
export function showRecentMessages() {
  const list = messageHistory().reverse();
  const body = list.length
    ? el('ol', { className: 'toast-history' }, list.map((entry) => el('li', {}, [el('time', { textContent: entry.at.toLocaleTimeString() }), document.createTextNode(` ${entry.text}`)])))
    : el('p', { className: 'note', textContent: 'No messages yet.' });
  return ask('Recent messages', 'The last messages of this session, newest first.', [{ label: 'Close', value: true, primary: true }], [body]);
}

/** A text that names the right button, for the person who has a finger: there it is a long press. */
export const forPointer = (text) => (matchMedia('(pointer: coarse)').matches
  ? text.replace(/Right[- ]click/g, 'Long press').replace(/right[- ]click/g, 'long press') : text);
/** A message for a few seconds. With `action` ({ label, run }) it has a button that does the thing the message asks for, and stays a little longer. */
export function toast(msg, action = null) {
  recentMessages.push({ text: String(msg), at: new Date() });
  if (recentMessages.length > 40) recentMessages.shift();
  const t = $('#toast');
  t.setAttribute('role', 'status'); t.setAttribute('aria-atomic', 'true');
  t.setAttribute('aria-live', /error|failed|could not|cannot|can't/i.test(String(msg)) ? 'assertive' : 'polite');
  t.textContent = msg;
  t.classList.toggle('has-action', Boolean(action));
  for (const { label, run } of action ? [action].flat() : []) {   // one button, or several
    const button = document.createElement('button');
    button.type = 'button'; button.className = 'toast-action'; button.textContent = label;
    button.onclick = () => { t.classList.remove('on'); clearTimeout(toastTimer); run(); };
    t.append(' ', button);
  }
  t.classList.add('on');
  try {
    if (t.hidePopover && t.hasAttribute('popover')) { t.hidePopover(); t.showPopover(); }
    else { const open = [...document.querySelectorAll('dialog[open]')].pop(); const home = open || document.body; if (t.parentElement !== home) home.append(t); }   // no popover support: ride inside the open dialog so it is not hidden behind it
  } catch { /* the toast stays a plain layer */ }
  clearTimeout(toastTimer);
  const failure = /error|failed|could not|cannot|can't/i.test(String(msg));
  toastTimer = setTimeout(() => t.classList.remove('on'), Math.min(14000, Math.max(failure || action ? 8000 : 0, 2800 + String(msg).length * 45)));   // a long message stays long enough to read, a failure a little longer
}

/** Hides the toast when it still shows `msg`: a notice that is no longer true (the chain it refused has started since). */
export function clearToast(msg) {
  const t = $('#toast');
  if (!t?.classList.contains('on') || t.textContent !== String(msg)) return;
  t.classList.remove('on'); clearTimeout(toastTimer);
}

// the shell of the right-click menus lives in web/lib/menu-shell.mjs (it needs nothing of the app, so Remix and Lite can load it too)
export { closeMenu, compactMenus, openThingMenu, rescueMenu, showMenu, wireThingMenu } from '../lib/menu-shell.mjs';

/** Shows the dialog; resolves with the value of the clicked button (undefined when closed). */
let askTail = null;
export function ask(...args) {
  // one shared #dlg: an ask opened while another is showing waits until that one closes, so no promise can hang
  const p = askTail ? askTail.then(() => askNow(...args)) : askNow(...args);
  const tail = p.then(() => {}, () => {});
  askTail = tail;
  tail.then(() => { if (askTail === tail) askTail = null; });
  return p;
}

function askNow(title, body, buttons, extraNodes = []) {
  return new Promise((res) => {
    const d = $('#dlg');
    d.setAttribute('aria-labelledby', 'dlg-t');   // the dialog is announced by the action in its heading
    d.setAttribute('aria-describedby', 'dlg-b');
    d.classList.add('ask-dialog');
    d.classList.toggle('ask-wide', buttons.length > 2);   // three choices sit in one row
    $('#dlg-t').textContent = title;
    $('#dlg-b').textContent = body;
    const ex = $('#dlg-extra');
    ex.innerHTML = '';
    extraNodes.forEach((n) => ex.append(n));
    const bb = $('#dlg-btns');
    bb.innerHTML = '';
    buttons.forEach((b) => {
      const x = el('button', { textContent: b.label, type: 'button', className: b.primary ? 'primary' : '' });
      x.onclick = () => { d.close(); res(b.value); };
      bb.append(x);
    });
    // A close event from the previous dialog can still arrive after this one was opened: ignore it while open.
    d.onclose = () => { if (d.open) return; d.classList.remove('ask-dialog', 'ask-wide'); res(undefined); };
    // Enter in a text field of the dialog presses its main button
    d.onkeydown = (event) => {
      if (event.key !== 'Enter' || event.isComposing || event.shiftKey || event.target.tagName !== 'INPUT' || ['checkbox', 'radio', 'button'].includes(event.target.type)) return;
      const main = bb.querySelector('button.primary');
      if (main) { event.preventDefault(); main.click(); }
    };
    d.showModal();
    // the answer that Enter gives at once, when a question names one (else the browser chooses the first button)
    bb.children[buttons.findIndex((b) => b.focus)]?.focus();
    ex.querySelector('input[type=text], input:not([type])')?.focus();
  });
}
