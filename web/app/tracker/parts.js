// The small parts of the tracker editor: buttons, lines, boxes that refuse a wrong value, dials, and the panel that shows the values of one thing.
// Twins: TrackerFieldBox.cs, TrackerFieldPanel.cs, TrackerDial.cs and TrackerPanel.cs of src/Ample.Serendipity/Tracker/. @ample:tracker-parts
import { el } from './dom.js';
import { commandOf, panelOf } from '../../lib/tracker-host/command-table.mjs';
import { readField, setPanelValue } from '../../lib/tracker-host/commands.mjs';
import { panelValues } from '../../lib/tracker-host/panel-values.mjs';

const clamp = (n, low, high) => Math.min(high, Math.max(low, n));
const shown = (n) => String(Math.round(n * 10000) / 10000);

/** A button. */
export const tool = (text, name, title, onclick) => el('button', { type: 'button', className: 'tktool', textContent: text, title, 'aria-label': name, onclick });

/** A button that stays down. */
export function toggle(text, name, title, changed) {
  const button = el('button', { type: 'button', className: 'tktool tktoggle', textContent: text, title, 'aria-label': name, 'aria-pressed': 'false' });
  button.show = (on) => button.setAttribute('aria-pressed', String(Boolean(on)));
  button.onclick = () => { const on = button.getAttribute('aria-pressed') !== 'true'; button.show(on); changed(on); };
  return button;
}

export const line = (text = '', className = 'note') => el('p', { className: `tkline ${className}`, textContent: text });
export const title = (text) => el('h3', { className: 'tktitle', textContent: text });
export const bar = (...parts) => el('div', { className: 'tkbar' }, parts);

/** A list of numbered things: fill(items as [number, name], now) keeps what is chosen. */
export function choice(name, chosen) {
  const box = el('select', { className: 'tkchoice', 'aria-label': name });
  box.onchange = () => chosen(Number(box.value));
  box.fill = (items, now) => {
    const wanted = items.map(([number, text]) => `${String(number).padStart(2, '0')} ${text}`.trim());
    if (box.options.length !== items.length || wanted.some((text, i) => box.options[i].text !== text || Number(box.options[i].value) !== items[i][0])) {
      box.replaceChildren(...items.map(([number], i) => el('option', { value: String(number), textContent: wanted[i] })));
    }
    box.value = String(now);
  };
  return box;
}

/** Puts members on an element. A getter stays a getter: Object.assign would read it once and keep that value, so a box would give what it began with. */
export function extend(element, members) { return Object.defineProperties(element, Object.getOwnPropertyDescriptors(members)); }

/**
 * A box for one field of the command table. A value that the field does not take is never written: Enter says why and keeps it, leaving the box or Esc puts the value of
 * the song back. While a person types, a value from outside waits.
 */
export function fieldBox(field, name, value, write, { inDialog = false, browse = null } = {}) {
  const range = field.min !== null && field.max !== null && ['int', 'number'].includes(field.type) ? `${shown(field.min)} to ${shown(field.max)}${field.optional ? ', or empty' : ''}` : '';
  let now = value, waiting = null;
  const take = (next) => { if (next === now) return; now = next; waiting = null; write(next); };
  const element = el('span', { className: 'tkfield', 'data-field': field.name });
  const listed = field.type === 'choice' || (field.type === 'bool' && field.optional), check = field.type === 'bool' && !field.optional;
  if (check || listed) {
    const input = check ? el('input', { type: 'checkbox', 'aria-label': name }) : el('select', { 'aria-label': name }, [
      ...(field.optional ? [el('option', { value: '', textContent: 'as it is' })] : []),
      ...(field.type === 'bool' ? ['true', 'false'] : field.words)
        .map((word) => el('option', { value: word, textContent: field.type === 'bool' ? (word === 'true' ? 'on' : 'off') : word.replaceAll('-', ' ') })),
    ]);
    const put = (next) => { if (check) input.checked = next === 'true'; else input.value = next; };
    input.onchange = () => take(check ? String(input.checked) : input.value);
    put(value);
    element.append(input);
    return extend(element, {
      input, field, get text() { return now; }, get problem() { return null; }, show(next) { now = next; put(next); }, enable(on) { input.disabled = !on; },
    });
  }
  const input = field.type === 'lines' ? el('textarea', { rows: 5, spellcheck: false }) : el('input', { type: 'text', spellcheck: false, autocomplete: 'off' });
  if (['int', 'number'].includes(field.type)) input.inputMode = field.type === 'int' && field.min >= 0 ? 'numeric' : 'text';
  input.setAttribute('aria-label', name);
  input.title = range;
  const says = el('span', { className: 'tkwrong', role: 'alert', hidden: true });
  const clear = () => { input.removeAttribute('aria-invalid'); says.hidden = true; says.textContent = ''; };
  const put = (next) => { waiting = null; if (input.value !== next) input.value = next; };
  const enter = (leave) => {
    const typed = field.type === 'lines' ? input.value : input.value.trim();
    if (typed === now) { if (leave && waiting !== null) { now = waiting; put(waiting); } clear(); return true; }
    const { problem } = readField(field, input.value);
    if (!problem) { clear(); take(typed); return true; }
    if (leave && !inDialog) { clear(); now = waiting ?? now; put(now); return true; }
    input.setAttribute('aria-invalid', 'true');
    says.textContent = problem;
    says.hidden = false;
    if (!leave) input.select();
    return false;
  };
  input.addEventListener('keydown', (e) => {
    if (e.key === 'Enter' && (field.type !== 'lines' || e.ctrlKey)) { const good = enter(false); if (!good || !inDialog) { e.preventDefault(); e.stopPropagation(); } }
    else if (e.key === 'Escape' && input.value !== now) { clear(); now = waiting ?? now; put(now); input.select(); e.preventDefault(); e.stopPropagation(); }
  });
  input.addEventListener('blur', () => enter(true));
  input.value = value;
  element.append(input);
  if (field.type === 'path' && browse) {
    element.append(tool('Browse…', `Browse for ${name}`, 'Choose a file', async () => { const path = await browse(); if (path) { input.value = path; clear(); take(path); } }));
  }
  element.append(says);
  return extend(element, {
    input, field, get text() { return input.value; }, get problem() { return readField(field, input.value).problem; }, check: () => enter(false), enable(on) { input.disabled = !on; },
    show(next) {
      if (next === now && waiting === null) return;
      if (document.activeElement === input && input.value !== now) { waiting = next; return; }
      now = next;
      clear();
      put(next);
    },
  });
}

/** A round control for a whole number: drag, wheel with the focus, arrows, or type. It writes when the hand lets go, and what comes from outside waits for that. */
export function dial(name, low, high, write, { unit = '', help = '' } = {}) {
  let value = low, held = null, wait = 0;
  const face = el('span', { className: 'tkdialface', tabIndex: 0, role: 'slider', title: help || name, 'aria-label': name, 'aria-valuemin': low, 'aria-valuemax': high });
  const box = fieldBox({ name: 'dial', title: name, type: 'int', optional: false, min: low, max: high, words: [] }, `${name} value`, String(low), (text) => put(Number(text), true));
  const element = el('span', { className: 'tkdial' }, [face, box]);
  const draw = () => {
    face.style.setProperty('--turn', `${-135 + 270 * (value - low) / Math.max(1, high - low)}deg`);
    face.setAttribute('aria-valuenow', String(value));
    face.setAttribute('aria-valuetext', `${value}${unit ? ` ${unit}` : ''}`);
    box.show(String(value));
  };
  const put = (next, done) => {
    const to = clamp(Math.round(next), low, high), other = to !== value;
    value = to;
    draw();
    clearTimeout(wait);
    if (done === true && (other || held !== null)) Promise.resolve(write(value)).catch(() => {});
    else if (done === 'soon' && other) wait = setTimeout(() => write(value), 250);
  };
  const fine = (e) => (e.shiftKey ? 1 : Math.max(1, (high - low) / 32));
  face.addEventListener('pointerdown', (e) => { if (element.off || e.button !== 0) return; face.setPointerCapture(e.pointerId); face.focus();
    held = { y: e.clientY, value, was: value }; e.preventDefault(); });
  face.addEventListener('pointermove', (e) => { if (held) put(held.value + (held.y - e.clientY) * (high - low) / (e.shiftKey ? 1200 : 200), false); });
  const letGo = () => { if (!held) return; const { was } = held; held = null; if (value !== was) write(value); };
  face.addEventListener('pointerup', letGo);
  face.addEventListener('pointercancel', () => { if (held) { ({ was: value } = held); held = null; draw(); } });
  face.addEventListener('wheel', (e) => { if (document.activeElement !== face || element.off) return; put(value - Math.sign(e.deltaY) * fine(e), 'soon'); e.preventDefault(); }, { passive: false });
  face.addEventListener('keydown', (e) => {
    if (element.off) return;
    const by = { ArrowUp: 1, ArrowRight: 1, ArrowDown: -1, ArrowLeft: -1, PageUp: 8, PageDown: -8 }[e.key];
    if (by) put(value + by, 'soon');
    else if (e.key === 'Home') put(low, 'soon');
    else if (e.key === 'End') put(high, 'soon');
    else return;
    e.preventDefault();
    e.stopPropagation();
  });
  draw();
  return extend(element, {
    get value() { return value; },
    show(next) {
      if (held || next === value) return;
      clearTimeout(wait);
      value = clamp(Math.round(next), low, high);
      element.classList.toggle('outside', next < low || next > high);   // a value that the dial cannot hold stays in the text and is shown faded
      draw();
    },
    enable(on) { element.off = !on; face.setAttribute('aria-disabled', String(!on)); face.tabIndex = on ? 0 : -1; box.enable(on); },
  });
}

/** The values of one thing (an instrument, a sample, the song …), a row per field of the command table. `only`: the names of the fields, or null for all. */
export function fieldPanel(controller, place, only = null) {
  const info = panelOf(place), element = el('div', { className: 'tkfields', 'data-place': place });
  let number = null, boxes = [];
  // the box shows what was typed until the text is read again; a refusal puts the value of the song back
  const write = async (target, field, text) => {
    const done = await controller.run((module) => {
      const { command, problem } = setPanelValue(module, place, target, field.name, text);
      return problem ? { refused: problem } : command;
    }, `${place[0].toUpperCase()}${place.slice(1)}: ${field.title.toLowerCase()}`);
    if (!done && target === number) element.show(number);
  };
  element.show = (next) => {
    const values = controller.module && next !== null ? panelValues(controller.module, place, next) : {};
    const there = Object.keys(values).length > 0;
    if (next === number && there && boxes.length > 0) {
      for (const box of boxes) { box.show(values[box.field.name] ?? box.field.initial); box.enable(controller.editable); }
      return;
    }
    number = next;
    boxes = [];
    element.replaceChildren();
    if (!there) { number = null; return; }
    for (const field of info.fields) {
      if (only && !only.includes(field.name)) continue;
      const box = fieldBox(field, field.title, values[field.name] ?? field.initial, (text) => write(next, field, text));
      box.enable(controller.editable);
      boxes.push(box);
      element.append(el('span', { className: 'tklabel', textContent: field.title }), box);
    }
  };
  return element;
}

/** A button that runs a command of the table; it asks for its fields first when it has any. */
export const commandButton = (view, text, op) => {
  const info = commandOf(op);
  return tool(text, info.title.replace(/\.+$/, ''), info.help, () => view.askCommand(op));
};

/** A button that opens the rest of the menu. */
export function moreButton(view, ...menus) {
  const button = tool('More…', `More for ${menus[0].toLowerCase()}`, 'Everything else that can be done here', () => {
    const box = button.getBoundingClientRect();
    view.menu(box.left, box.bottom, menus.flatMap((name, i) => [...(i ? ['-'] : []), ...view.commandItems(name)]));
  });
  return button;
}

/** Tells when the page gets another theme, chosen or by the system: a canvas keeps its colours until it is drawn again. Gives the function that stops it. */
export function onTheme(tell) {
  const seen = new MutationObserver(tell), dark = matchMedia('(prefers-color-scheme: dark)');
  seen.observe(document.documentElement, { attributes: true, attributeFilter: ['data-theme'] });
  dark.addEventListener('change', tell);
  return () => { seen.disconnect(); dark.removeEventListener('change', tell); };
}

/** A canvas that keeps the size of its box: draw(context, width, height, colours) in the pixels of the page. */
export function drawing(name, height, draw) {
  const canvas = el('canvas', { className: 'tkdrawing', tabIndex: 0, role: 'application', 'aria-label': name });
  canvas.style.height = `${height}px`;
  let asked = 0;
  const paint = () => {
    asked = 0;
    const width = canvas.clientWidth, scale = globalThis.devicePixelRatio || 1;
    if (width === 0) return;
    if (canvas.width !== Math.round(width * scale) || canvas.height !== Math.round(height * scale)) { canvas.width = Math.round(width * scale); canvas.height = Math.round(height * scale); }
    const g = canvas.getContext('2d'), style = getComputedStyle(canvas), of = (token) => style.getPropertyValue(token).trim();
    g.setTransform(scale, 0, 0, scale, 0, 0);
    g.clearRect(0, 0, width, height);
    g.font = '10px system-ui, sans-serif';
    g.textBaseline = 'top';
    draw(g, width, height, {
      back: of('--panel3'), line: of('--line'), text: of('--text'), muted: of('--dim'), wave: of('--midi'), loop: of('--warn'), sustain: of('--acc'), select: of('--tk-select'),
      cursor: of('--focus'), bad: of('--bad'), light: of('--tk-beat'), dark: of('--tk-bar'),
    });
  };
  canvas.redraw = () => { if (!asked) asked = requestAnimationFrame(paint); };
  const seen = new ResizeObserver(() => { canvas.resized?.(); canvas.redraw(); });
  seen.observe(canvas);
  const stop = onTheme(canvas.redraw);
  canvas.close = () => { stop(); seen.disconnect(); cancelAnimationFrame(asked); };
  canvas.at = (e) => { const box = canvas.getBoundingClientRect(); return { x: e.clientX - box.left, y: e.clientY - box.top }; };
  canvas.say = (text) => canvas.setAttribute('aria-description', text);
  return canvas;
}
