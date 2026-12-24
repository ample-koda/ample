// The windows of the tracker editor: a question, the values of a command, a list to pick from, find and replace, and the help on effects. They stand on their own, so that
// Remix has them too. Twins: TrackerCommandDialog.cs, TrackerPickWindow.cs, TrackerFindWindow.cs of src/Ample.Serendipity/Tracker/. @ample:tracker-dialogs
import { trackerEffects } from '../../lib/tracker/index.mjs';
import { effectOf, effectLine, FORMAT_NAMES, cellAt } from '../../lib/tracker-host/cells.mjs';
import { findMatches, readFind, readReplace } from '../../lib/tracker-host/find-text.mjs';
import { rangeOf, selectionJson } from '../../lib/tracker-host/grid-model.mjs';
import { el } from './dom.js';
import { fieldBox, line } from './parts.js';

let made = 0;
const COLUMNS = ['Note', 'Instrument', 'Volume', 'Effect'];

/** A row with a name and a box; the name is a real label only for a plain input, never for a button or a dial. */
export const choiceRow = (text, box) => el('div', { className: 'tkrow' }, [el('span', { className: 'tklabel', textContent: text }), box]);

/** A window with a title, a body and buttons. `modal` false leaves the page usable. Gives { dialog, close, ended }. */
export function shell(title, body, buttons, modal) {
  const id = `tkdialog-${++made}`, opener = document.activeElement;
  const dialog = el('dialog', { className: `tkdialog${modal ? '' : ' floating'}`, 'aria-labelledby': id }, [
    el('h2', { id, textContent: title }), el('div', { className: 'tkdialogbody' }, body), el('div', { className: 'tkdialogbuttons' }, buttons),
  ]);
  let end;
  const ended = new Promise((done) => { end = done; });
  let answer;
  const close = (value) => { answer = value; dialog.close(); };
  dialog.addEventListener('close', () => { dialog.remove(); if (opener?.isConnected) opener.focus(); end(answer); }, { once: true });
  dialog.addEventListener('keydown', (e) => {
    if (e.key === 'Enter' && !e.isComposing && !e.defaultPrevented && e.target.tagName === 'INPUT' && e.target.type !== 'checkbox') {
      const main = dialog.querySelector('.tkdialogbuttons .primary');
      if (main) { e.preventDefault(); main.click(); }
    } else if (e.key === 'Escape' && !modal && !e.defaultPrevented) { e.preventDefault(); close(); }
    e.stopPropagation();
  });
  document.body.append(dialog);
  if (modal) dialog.showModal(); else dialog.show();
  dialog.querySelector('.tkdialogbody :is(input:not([type=checkbox]), textarea, select)')?.focus();
  return { dialog, close, ended };
}

/** Asks a question: buttons are [{ label, value, primary }]; closing the window gives undefined. */
export function ask(title, text, buttons, nodes = []) {
  const made2 = buttons.map((b) => el('button', { type: 'button', className: b.primary ? 'primary' : '', textContent: b.label }));
  const window = shell(title, [...(text ? [line(text, 'tkpre')] : []), ...nodes], made2, true);
  made2.forEach((button, i) => { button.onclick = () => window.close(buttons[i].value); });
  return window.ended;
}

/** Says something that a person has to read. */
export const tell = (title, text) => ask(title, text, [{ label: 'OK', value: true, primary: true }]);

/** Asks for the values of a command: an object with a text per field, or null. extra: something to show above them. */
export async function askValues(info, start = {}, { browse = null, extra = [] } = {}) {
  const fields = info.fields.filter((f) => f.kind !== 'context');
  const boxes = fields.map((f) => fieldBox(f, f.title, start[f.name] ?? f.initial, () => {}, { inDialog: true, browse }));
  const ok = el('button', { type: 'button', className: 'primary', textContent: 'OK' }), cancel = el('button', { type: 'button', textContent: 'Cancel' });
  const window = shell(info.title.replace(/\.+$/, ''), [
    line(info.help), ...extra, el('div', { className: 'tkfields' }, boxes.flatMap((box, i) => [el('span', { className: 'tklabel', textContent: fields[i].title }), box])),
  ], [ok, cancel], true);
  ok.onclick = () => {
    // a box with a wrong value says so itself, and the window stays
    const wrong = boxes.find((box) => box.problem);
    if (wrong) { wrong.check(); wrong.input.focus(); return; }
    window.close(Object.fromEntries(boxes.map((box, i) => [fields[i].name, box.text])));
  };
  cancel.onclick = () => window.close(null);
  return (await window.ended) ?? null;
}

/** Asks for one text; check(text) gives what is wrong with it, or null. */
export async function askText(title, text, start, check) {
  const input = el('input', { type: 'text', value: start, 'aria-label': title, spellcheck: false }), said = el('p', { className: 'tkwrong', role: 'alert', hidden: true });
  const ok = el('button', { type: 'button', className: 'primary', textContent: 'OK' }), cancel = el('button', { type: 'button', textContent: 'Cancel' });
  const window = shell(title, [line(text), input, said], [ok, cancel], true);
  ok.onclick = () => { const wrong = check(input.value.trim()); if (wrong) { said.textContent = wrong; said.hidden = false; input.select(); } else window.close(input.value.trim()); };
  cancel.onclick = () => window.close(null);
  return (await window.ended) ?? null;
}

/** Picks one text of a list, with a filter; one alone is picked at once. */
export async function pick(title, all) {
  if (all.length < 2) return all[0] ?? null;
  const filter = el('input', { type: 'search', 'aria-label': 'Filter', placeholder: 'Filter' }), list = el('select', { size: 12, 'aria-label': title });
  const fill = () => {
    const words = filter.value.toLowerCase().split(/\s+/).filter(Boolean), some = all.filter((text) => words.every((w) => text.toLowerCase().includes(w)));
    list.replaceChildren(...some.map((text) => el('option', { value: text, textContent: text })));
    list.selectedIndex = some.length > 0 ? 0 : -1;
  };
  const ok = el('button', { type: 'button', className: 'primary', textContent: 'OK' }), cancel = el('button', { type: 'button', textContent: 'Cancel' });
  fill();
  filter.oninput = fill;
  const window = shell(title, [filter, list], [ok, cancel], true);
  ok.onclick = () => { if (list.value) window.close(list.value); };
  list.ondblclick = ok.onclick;
  cancel.onclick = () => window.close(null);
  return (await window.ended) ?? null;
}

/** Asks for a file of this computer: a File, or null. */
export function pickLocal(accept) {
  return new Promise((done) => {
    const input = el('input', { type: 'file', accept });
    input.onchange = () => done(input.files[0] ?? null);
    input.oncancel = () => done(null);
    input.click();
  });
}

/** The help on the effects of the format, the one under the cursor first. */
export function openEffectHelp(controller) {
  const { module, grid } = controller, format = module.profile.format, cell = cellAt(module, grid.pattern, grid.row, grid.channel), now = effectOf(cell, format);
  const row = (e) => el('div', { role: 'listitem', className: 'tkeffect' }, [
    el('b', { textContent: e.letter }), el('span', { textContent: `${e.name}. ${e.help}${e.range ? ` ${e.range}.` : ''}${e.memory ? ` ${e.memory}` : ''}` }),
  ]);
  return ask(`Effects of ${FORMAT_NAMES[format]}`, now ? `Under the cursor: ${effectLine(cell, format)}` : '', [{ label: 'Close', value: true, primary: true }], [
    el('div', { role: 'list', className: 'tkeffects', tabIndex: 0, 'aria-label': 'All effects' }, trackerEffects.for(format).map(row)),
  ]);
}

/** Find and replace in the cells. It stays open next to the pattern. */
export class TrackerFind {
  constructor(view) {
    this.view = view;
    const box = (name) => el('input', { type: 'text', 'aria-label': name, spellcheck: false, autocomplete: 'off' });
    this.find = COLUMNS.map((c) => box(`Find ${c.toLowerCase()}`));
    this.gets = COLUMNS.map((c) => box(`Replace ${c.toLowerCase()}`));
    this.where = el('select', { 'aria-label': 'Where' }, ['In this pattern', 'In the whole song', 'In the selection'].map((text, i) => el('option', { value: String(i), textContent: text })));
    this.where.value = view.controller.grid.selection ? '2' : '0';
    this.said = el('p', { className: 'tkline', role: 'status' });
    const next = el('button', { type: 'button', className: 'primary', textContent: 'Find next', title: 'Goes to the next one behind the cursor', onclick: () => this.next() });
    const all = el('button', { type: 'button', textContent: 'Replace all', title: 'Changes every one, as one step of Undo', onclick: () => this.replaceAll() });
    const shut = el('button', { type: 'button', textContent: 'Close', onclick: () => this.close() });
    const grid = el('div', { className: 'tkfind' }, [
      el('span'), el('span', { textContent: 'Find' }), el('span', { textContent: 'Gets' }),
      ...COLUMNS.flatMap((c, i) => [el('span', { textContent: c }), this.find[i], this.gets[i]]),
    ]);
    this.window = shell('Find and replace in the pattern', [
      grid, this.where, line('Empty is anything. C-4..B-4 or 1..8 is a range. In "Gets": empty leaves it, a full stop empties it, +12 or -1 adds.'), this.said,
    ], [next, all, shut], false);
    /** Ends when the window is closed. */
    this.ended = this.window.ended;
  }

  close() { this.window.close(); }
  focus() { this.find[0].focus(); }

  #scope() {
    const { grid } = this.view.controller, at = Number(this.where.value);
    if (at === 2) return grid.selection ? { selection: rangeOf(grid), pattern: null } : null;
    return { selection: null, pattern: at === 0 ? grid.pattern : null };
  }

  // the question, or null with the reason in the window
  #question() {
    const { find, problem } = readFind(...this.find.map((b) => b.value.trim())), scope = this.#scope();
    if (!find) { this.said.textContent = problem ?? 'Say what to look for.'; return null; }
    if (!scope) { this.said.textContent = 'Nothing is selected.'; return null; }
    return { find, ...scope, places: findMatches(this.view.controller.module, find, scope.selection, scope.pattern) };
  }

  /** Goes to the next cell that matches, round the end. */
  next() {
    const question = this.view.controller.module ? this.#question() : null;
    if (!question) return false;
    const { places } = question, { grid } = this.view.controller;
    if (places.length === 0) { this.said.textContent = 'Nothing found.'; return false; }
    const behind = (p) => p.pattern - grid.pattern || p.row - grid.row || p.channel - grid.channel, at = Math.max(0, places.findIndex((p) => behind(p) > 0));
    this.said.textContent = `${at + 1} of ${places.length}.`;
    const focus = document.activeElement;
    this.view.goTo(places[at]);
    focus?.focus();   // the pattern takes the keyboard when it goes somewhere; Enter must find the next one
    return true;
  }

  /** Changes every cell that matches. */
  async replaceAll() {
    if (!(await this.view.allowed())) return false;
    const question = this.view.controller.module ? this.#question() : null;
    if (!question) return false;
    const { replace, problem } = readReplace(...this.gets.map((b) => b.value.trim()), this.view.controller.module.profile.format), count = question.places.length;
    if (!replace) { this.said.textContent = problem ?? 'Say what a cell gets.'; return false; }
    if (count === 0) { this.said.textContent = 'Nothing found.'; return false; }
    const command = { op: 'find-replace', find: question.find, replace, sel: question.selection ? selectionJson(question.selection) : null, pattern: question.pattern };
    const done = await this.view.controller.run(command, `Changed ${count} cells`);
    this.said.textContent = done ? `Changed ${count} cells.` : this.view.statusText;
    return done;
  }
}

/** A menu for a page that has none: items as ui.js showMenu takes them. */
export function openMenu(x, y, items) {
  document.querySelector('.tkmenu')?.remove();
  const opener = document.activeElement, menu = el('div', { className: 'tkmenu', role: 'menu', tabIndex: -1 });
  const shut = () => { menu.remove(); removeEventListener('pointerdown', outside, true); if (opener?.isConnected) opener.focus(); };
  const outside = (e) => { if (!menu.contains(e.target)) shut(); };
  const show = (list, back) => {
    menu.replaceChildren(...(back ? [button({ label: '‹ Back', fn: () => show(back, null) }, true)] : []), ...list.map((it) => {
      if (it === '-') return el('hr');
      if (it.head) return el('div', { className: 'hd', textContent: it.head });
      return it.children ? button({ label: `${it.label} ›`, fn: () => show(it.children, list) }, true) : button(it, false);
    }));
    menu.querySelector('button')?.focus();
  };
  const button = (it, stays) => el('button', {
    type: 'button', role: 'menuitem', textContent: it.label, title: it.title ?? '', className: it.danger ? 'danger' : '', onclick: () => { if (!stays) shut(); it.fn(); },
  });
  menu.addEventListener('keydown', (e) => {
    const all = [...menu.querySelectorAll('button')], at = all.indexOf(document.activeElement), to = { ArrowDown: at + 1, ArrowUp: at - 1, Home: 0, End: all.length - 1 }[e.key];
    if (to !== undefined) all[(to + all.length) % all.length]?.focus();
    else if (e.key === 'Escape') shut();
    else return;
    e.preventDefault();
    e.stopPropagation();
  });
  document.body.append(menu);
  show(items, null);
  menu.style.left = `${Math.max(4, Math.min(x, innerWidth - menu.offsetWidth - 4))}px`;
  menu.style.top = `${Math.max(4, Math.min(y, innerHeight - menu.offsetHeight - 4))}px`;
  addEventListener('pointerdown', outside, true);
  return shut;
}

