import { clamp, denormalize, formatValue, knobDragValue, normalize, snap } from '../../lib/studio-math.js';
import { el } from '../ui.js';
import { attachLearn } from '../midi-learn.js';
import { openControlMenu } from '../control-menu.js';
import { curveHeld, curveValue, heldValue, knobCancelled, knobHeld, knobMoved } from '../knob-tape.js';
import { behaviour } from '../workflow.js';

const ns = 'http://www.w3.org/2000/svg';
let knobId = 0;
// when the wheel turned somewhere else than on a knob: that is a scroll, also when a knob ends up under the mouse. The time of the turn itself counts, not the moment a busy page gets to it
let scrolledAt = -1000;
const scrolling = (event) => event.timeStamp - scrolledAt < 300;
addEventListener('wheel', (event) => {
  if (!event.target.closest?.('.studio-dialog .studio-knob') || scrolling(event)) scrolledAt = event.timeStamp;
}, { capture: true, passive: true });

export function knob(options) {
  // a recording holds a knob back and a turned curve keeps its value: a knob that is drawn again meanwhile stands where it was left, not where the song still has it
  let value = clamp(Number(heldValue(options.learn) ?? curveValue(options.learn) ?? options.value), options.min, options.max);
  let startValue = value;
  let dragPosition = 0;
  let startX = 0;
  let startY = 0;
  let active = false;
  let bubble = null;   // the value next to the knob while it is dragged
  const size = options.size || 82;
  const decimals = options.decimals || 0;
  const svg = document.createElementNS(ns, 'svg');
  svg.setAttribute('viewBox', '0 0 100 100'); svg.setAttribute('width', String(size)); svg.setAttribute('height', String(size));
  svg.setAttribute('role', 'slider'); svg.setAttribute('tabindex', options.disabled ? '-1' : '0'); svg.setAttribute('aria-disabled', String(Boolean(options.disabled))); svg.setAttribute('aria-orientation', 'vertical');
  svg.setAttribute('aria-label', options.label); svg.setAttribute('aria-valuemin', String(options.min)); svg.setAttribute('aria-valuemax', String(options.max));
  svg.style.setProperty('--knob-accent', options.accent || 'var(--acc)');
  const add = (tag, attrs) => { const node = document.createElementNS(ns, tag); Object.entries(attrs).forEach(([key, item]) => node.setAttribute(key, String(item))); svg.append(node); return node; };
  const defs = document.createElementNS(ns, 'defs');
  const gradient = document.createElementNS(ns, 'linearGradient'); gradient.id = `studio-knob-gradient-${knobId++}`; gradient.setAttribute('x1', '0'); gradient.setAttribute('y1', '0'); gradient.setAttribute('x2', '1'); gradient.setAttribute('y2', '1');
  [['0%', 'var(--panel2)'], ['55%', 'var(--bg)'], ['100%', 'var(--panel)']].forEach(([offset, color]) => { const stop = document.createElementNS(ns, 'stop'); stop.setAttribute('offset', offset); stop.setAttribute('stop-color', color); gradient.append(stop); });
  defs.append(gradient); svg.append(defs);
  add('circle', { cx: 50, cy: 50, r: 43, class: 'studio-knob-bezel' });
  const body = add('circle', { cx: 50, cy: 50, r: 36, class: 'studio-knob-body' }); body.setAttribute('fill', `url(#${gradient.id})`);
  const arc = add('path', { class: 'studio-knob-arc' });
  const indicator = add('path', { class: 'studio-knob-indicator' });
  const ticks = document.createElementNS(ns, 'g'); ticks.setAttribute('class', 'studio-knob-ticks');
  for (let index = 0; index <= 10; index++) {
    const angle = (-135 + index * 27) * Math.PI / 180;
    const line = document.createElementNS(ns, 'line');
    line.setAttribute('x1', String(50 + Math.cos(angle) * 39)); line.setAttribute('y1', String(50 + Math.sin(angle) * 39));
    line.setAttribute('x2', String(50 + Math.cos(angle) * 42)); line.setAttribute('y2', String(50 + Math.sin(angle) * 42)); ticks.append(line);
  }
  svg.append(ticks);
  // the value is a visible field to click or press Enter on, not a gesture to find: it types the value in place (issue 188)
  const readout = el('button', { type: 'button', className: 'studio-knob-value', textContent: '', title: 'Click to type a value', 'aria-label': `Edit ${options.label} value`, disabled: Boolean(options.disabled) });
  readout.onclick = () => { if (!options.disabled) enterValue(); };
  const root = el('div', { className: `studio-knob studio-knob-${options.sizeName || 'm'}` }, [svg, el('span', { className: 'studio-knob-label', textContent: options.label }), readout]);
  const point = (angle, radius) => [50 + Math.cos(angle * Math.PI / 180) * radius, 50 + Math.sin(angle * Math.PI / 180) * radius];
  const path = (from, to) => { const [x1, y1] = point(from, 30); const [x2, y2] = point(to, 30); return `M${x1} ${y1} A30 30 0 ${to - from > 180 ? 1 : 0} 1 ${x2} ${y2}`; };
  const draw = () => {
    const p = normalize(value, options.min, options.max, options.scale);
    const angle = -135 + p * 270;
    arc.setAttribute('d', path(-135, angle));
    const [x1, y1] = point(angle, 17); const [x2, y2] = point(angle, 29);
    indicator.setAttribute('d', `M${x1} ${y1}L${x2} ${y2}`);
    const formatted = options.format ? options.format(value) : formatValue(value, decimals, options.unit || '');
    readout.textContent = formatted;
    if (bubble) bubble.textContent = formatted;
    svg.setAttribute('aria-valuenow', String(value)); svg.setAttribute('aria-valuetext', formatted);
  };
  const preview = (next) => {
    if (!Number.isFinite(next)) return;   // a value that is not a number is never drawn or written
    value = snap(clamp(next, options.min, options.max), options.step || 0, options.min, options.max);
    draw();
    if (options.onPreview) options.onPreview(value);
    knobMoved(options.learn, value);   // a take that is recorded keeps the movement
  };
  const takeBack = () => { preview(startValue); knobCancelled(options.learn); };   // Esc: the old value is heard again and the movement does not count
  // typed: a number somebody typed takes the place of a curve; a knob that is turned there is heard and not written
  const commit = (typed = false) => { if (options.onCommit && !options.disabled && !knobHeld(options.learn, value) && (typed || !curveHeld(options.learn, value))) options.onCommit(value); };
  // the drag ends on the window too: a knob that is drawn again while it is dragged (a card of a block that redraws itself) loses its pointer events, and without this the hidden cursor stays hidden
  const end = () => { window.removeEventListener('pointerup', end); window.removeEventListener('pointercancel', end); window.removeEventListener('blur', end); if (!active) return; const gone = !svg.isConnected; clearDrag(); if (gone && value !== startValue) commit(); };
  const clearDrag = () => { if (!active) return; bubble?.remove(); bubble = null; active = false; document.body.classList.remove('studio-dragging'); };
  svg.onpointerdown = (event) => {
    if (options.disabled || event.button !== 0) return;
    // Alt+click: back to the default, and nothing when this knob has no default to go back to
    if (event.altKey) { event.preventDefault(); if (Number.isFinite(options.defaultValue)) { preview(options.defaultValue); commit(); } return; }
    active = true; startValue = value; dragPosition = normalize(value, options.min, options.max, options.scale); startX = event.clientX; startY = event.clientY;
    svg.setPointerCapture(event.pointerId); document.body.classList.add('studio-dragging'); event.preventDefault();
    bubble = el('span', { className: 'studio-knob-bubble', role: 'status', textContent: readout.textContent }); root.append(bubble);
    window.addEventListener('pointerup', end); window.addEventListener('pointercancel', end);   // bubbling: the knob's own handler commits first window.addEventListener('blur', end);
  };
  svg.onpointermove = (event) => {
    if (!active) return;
    const delta = (event.clientX - startX) - (event.clientY - startY);
    startX = event.clientX; startY = event.clientY;
    dragPosition = knobDragValue(dragPosition, delta, 0, 1, event.shiftKey);
    preview(denormalize(dragPosition, options.min, options.max, options.scale));
  };
  svg.onpointerup = () => { if (!active) return; clearDrag(); if (value !== startValue) commit(); };   // a click that moved nothing writes nothing (it would redraw the knob under a double click)
  svg.onpointercancel = () => { if (!active) return; takeBack(); clearDrag(); };
  svg.onlostpointercapture = () => clearDrag();
  svg.onkeydown = (event) => {
    if (options.disabled) return;
    if (event.key === 'Escape' && active) { takeBack(); clearDrag(); event.preventDefault(); return; }
    const amount = event.shiftKey ? .001 : .01;
    // a knob that moves in whole steps (bits, hold, milliseconds) must move by at least one step per key press, or a small range would swallow the key
    const move = (sign) => { const target = denormalize(normalize(value, options.min, options.max, options.scale) + sign * amount, options.min, options.max, options.scale); return options.step && Math.abs(target - value) < options.step ? value + sign * options.step : target; };
    if (event.key === 'ArrowRight' || event.key === 'ArrowUp') preview(move(1));
    else if (event.key === 'ArrowLeft' || event.key === 'ArrowDown') preview(move(-1));
    else if (event.key === 'PageUp') preview(move(10));   // a coarse step: ten times the arrow key (WAI-ARIA slider)
    else if (event.key === 'PageDown') preview(move(-10));
    else if (event.key === 'Home') preview(options.min);
    else if (event.key === 'End') preview(options.max);
    else return;
    event.preventDefault(); commit();
  };
  // the wheel moves a knob only once it has the focus: passing over it with the wheel scrolls the panel and changes nothing. In the window of an instrument or an effect the
  // person can choose that the mouse over the knob is enough (knob.wheel); a scroll that ends up on a knob stays a scroll until the wheel has rested 300 ms. A turn is one write, after 400 ms
  const hovers = () => Boolean(root.closest('.studio-dialog')) && behaviour('knob.wheel') === 'hover';
  let wheelTimer = 0, wheelFrom = null;
  const endWheel = () => { clearTimeout(wheelTimer); wheelTimer = 0; wheelBubble(false); const from = wheelFrom; wheelFrom = null; if (from !== null && value !== from) commit(); };
  const wheelBubble = (on) => {
    if (on && !bubble) { bubble = el('span', { className: 'studio-knob-bubble', role: 'status', textContent: readout.textContent }); root.append(bubble); }
    else if (!on && !active) { bubble?.remove(); bubble = null; }
  };
  svg.addEventListener('wheel', (event) => {
    const focused = document.activeElement === svg;
    if (options.disabled || active || (!focused && (!hovers() || scrolling(event)))) return;
    event.preventDefault(); event.stopPropagation();
    if (wheelFrom === null) wheelFrom = value;
    const up = event.deltaY < 0, part = event.shiftKey ? 0.1 : 1, step = options.step || (options.max - options.min) / 100;
    const along = normalize(value, options.min, options.max, options.scale) + (up ? 0.01 : -0.01) * part;
    const target = options.scale === 'log' ? denormalize(along, options.min, options.max, options.scale) : value + step * part * (up ? 1 : -1);
    preview(options.step && Math.abs(target - value) < options.step ? value + options.step * (up ? 1 : -1) : target);   // a knob in whole steps moves at least one
    wheelBubble(true);
    clearTimeout(wheelTimer); wheelTimer = setTimeout(endWheel, 400);
  }, { passive: false });
  svg.addEventListener('blur', () => { if (wheelTimer) endWheel(); });

  // a double click opens a small field to type the value yourself (Enter applies, Esc cancels); Alt+click gives the default value back
  svg.ondblclick = (event) => { event.stopPropagation(); if (options.disabled) return; enterValue(); };
  // typing a value: a small numeric field in place of the readout (Enter on the knob or a right-click); Enter applies, Esc or leaving cancels
  const enterValue = () => {
    if (options.disabled || root.querySelector('.studio-knob-entry')) return;
    const input = el('input', { type: 'text', inputMode: 'decimal', className: 'studio-knob-entry', value: String(value), 'aria-label': `${options.label} value`, title: `A number from ${options.min} to ${options.max}${options.unit ? ' ' + options.unit : ''}` });
    let done = false;
    const finish = (apply) => {
      if (done) return; done = true;
      const text = input.value.trim();
      if (apply && (text === '' || !Number.isFinite(Number(text)))) {
        // a value that is not a number stays open and says so, instead of closing without a word
        done = false;
        input.classList.add('invalid'); input.setAttribute('aria-invalid', 'true');
        input.title = `'${text}' is not a number. Type a number from ${options.min} to ${options.max}${options.unit ? ' ' + options.unit : ''}, or press Escape to keep ${String(value)}.`;
        return;
      }

      input.replaceWith(readout);
      if (apply) { startValue = value; preview(Number(text)); commit(true); }
      svg.focus({ preventScroll: true });
    };
    input.onkeydown = (event) => { event.stopPropagation(); if (event.key === 'Enter') { event.preventDefault(); finish(true); } else if (event.key === 'Escape') { event.preventDefault(); finish(false); } };
    input.onblur = () => finish(false);
    readout.replaceWith(input); input.focus(); input.select();
  };
  // the menu of the knob: automation, type a value, reset, learn, copy and paste (control-menu.js); a knob without a block has the lines that make sense for it. Shift + right-click is the
  // MIDI-learn gesture (midi-learn.js)
  const menuAt = (x, y) => openControlMenu(x, y, {
    label: options.menuLabel || options.label, unit: options.unit || '', target: options.menuTarget ?? options.learn ?? null, noCurve: options.noCurve,
      block: options.block ?? options.learn?.block, element: root, disabled: Boolean(options.disabled),
    text: () => readout.textContent, value: () => value, type: enterValue, defaultValue: Number.isFinite(options.defaultValue) ? options.defaultValue : null,
    set: (next) => { startValue = value; preview(Number(next)); commit(true); },
  });
  svg.oncontextmenu = (event) => {
    event.preventDefault(); event.stopPropagation();
    if (event.shiftKey && options.learn) return;
    const box = svg.getBoundingClientRect(), byKey = event.button !== 2 && event.clientX === 0;
    menuAt(byKey ? box.left + box.width / 2 : event.clientX, byKey ? box.bottom : event.clientY);
  };
  svg.addEventListener('keydown', (event) => { if (event.key === 'ContextMenu' || (event.key === 'F10' && event.shiftKey)) { event.preventDefault();
    const box = svg.getBoundingClientRect(); menuAt(box.left + box.width / 2, box.bottom); } });
  if (options.learn && !options.disabled) {
    attachLearn(root, svg, options.learn, {
      // a controller moves the knob like a drag: heard at once, one write when the burst of messages has ended (400 ms)
      move: (norm) => { dragPosition = norm; preview(denormalize(norm, options.min, options.max, options.scale)); },
      at: () => normalize(value, options.min, options.max, options.scale),   // where the knob is, for a controller that takes it over
      commit: () => { if (value !== startValue) { startValue = value; commit(); } },
      isConnected: () => svg.isConnected,
    });
  }
  svg.addEventListener('keydown', (event) => { if (event.key === 'Enter' && !options.disabled) { event.preventDefault(); enterValue(); } });
  draw();
  return root;
}
