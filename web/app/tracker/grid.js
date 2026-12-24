// The pattern as a picture: one canvas for the rows that are visible, a bar for the row that sounds, and a real element on the cell of the cursor for a screen reader.
// It knows nothing about the song: keys, clicks and touches come out as events. The twin of src/Ample.Serendipity/Tracker/TrackerGrid.cs. @ample:tracker-grid
import { el } from './dom.js';
import { onTheme } from './parts.js';
import { cellAt, cellWords, effectLine, isEmptyCell, spokenCell } from '../../lib/tracker-host/cells.mjs';
import { fillsTouching, hasFill } from '../../lib/tracker-host/fill.mjs';
import { gridLayout } from '../../lib/tracker-host/grid-layout.mjs';
import { accent, channelsOf, click, rangeOf, rowsOf, spoken } from '../../lib/tracker-host/grid-model.mjs';
import { chordOf, keyMeaning, ownsKey, pianoOf } from '../../lib/tracker-host/keys.mjs';

const FACE = 'ui-monospace, "Cascadia Mono", Consolas, "DejaVu Sans Mono", monospace';
const LONG_PRESS = 450, SAY_AFTER = 160, MOST_KEPT = 200;
const clamp = (n, low, high) => Math.min(high, Math.max(low, n));
const only = (next) => ({ next, command: null, status: '', notes: [], refused: false });
const inRange = (s, row, channel, column) => row >= s.row1 && row <= s.row2 && (channel - s.channel1 || column - s.column1) >= 0 && (channel - s.channel2 || column - s.column2) <= 0;

/** settings: { scheme, ownKeys, fontSize } read at every use; on: { command(id), piano(offset, down), typed(character), menu(x, y), fontSize(n), laidOut() }. */
export class TrackerGrid {
  #colours = null; #layout = null; #playing = null; #down = new Set(); #filled = new Set(); #drawing = 0; #tipWait = 0; #sayWait = 0; #pointers = new Map(); #gesture = null;
  #kept = [];   // the keys that came before there was a module to answer them; null when they are answered

  constructor(controller, settings, on) {
    this.controller = controller;
    this.settings = settings;
    this.on = on;
    this.canvas = el('canvas', { className: 'tkcanvas', 'aria-hidden': 'true' });
    this.bar = el('div', { className: 'tkplaying', hidden: true, 'aria-hidden': 'true' });
    this.cell = el('div', { className: 'tkcursor', id: `tkcell-${Math.random().toString(36).slice(2, 8)}`, role: 'gridcell', 'aria-selected': 'true' });
    this.row = el('div', { role: 'row', className: 'tkcursorrow' }, [this.cell]);
    this.says = el('div', { className: 'sr-only', role: 'status', 'aria-live': 'polite' });
    this.tip = el('div', { className: 'tktip', role: 'tooltip', hidden: true });
    this.handles = [0, 1].map((end) => el('button', { className: 'tkhandle', hidden: true, 'aria-label': end === 0 ? 'Start of the selection' : 'End of the selection', tabIndex: -1 }));
    this.element = el('div', { className: 'tkgrid', role: 'grid', tabIndex: 0, 'aria-label': 'Pattern', 'aria-activedescendant': this.cell.id, 'aria-busy': 'true' },
      [this.canvas, this.bar, this.row, this.says, this.tip, ...this.handles]);
    this.#listen();
    this.observer = new ResizeObserver(() => this.layOut());
    this.observer.observe(this.element);
    this.stopTheme = onTheme(() => this.restyle());
  }

  get layout() { return this.#layout; }
  get #grid() { return this.controller.grid; }
  get #module() { return this.controller.module; }

  /** The theme or the size of the text changed. */
  restyle() { this.#colours = null; this.layOut(); }

  /** Another module or pattern, or another size: how many rows and channels fit. */
  layOut() {
    const module = this.#module, grid = this.#grid;
    if (!module) return;
    const fontSize = clamp(this.settings().fontSize, 9, 24), context = this.canvas.getContext('2d');
    context.font = `${fontSize}px ${FACE}`;
    const charWidth = context.measureText('0000000000').width / 10;
    this.#layout = gridLayout({ fontSize, charWidth, rows: rowsOf(grid, module), channels: channelsOf(grid, module), wideInstruments: module.instruments.length > 99 || module.samples.length > 99 });
    const { rowHeight, gutter, channelWidth } = this.#layout, { clientWidth, clientHeight } = this.element;
    const rowsShown = Math.max(1, Math.floor(clientHeight / rowHeight)), channelsShown = Math.max(1, Math.floor((clientWidth - gutter) / channelWidth));
    const text = this.controller.document?.isText ? this.controller.document.text : '';
    this.#filled.clear();
    if (text && hasFill(text)) {
      const { rows, channels } = this.#layout;
      const lines = text.split(/\r?\n/);
      for (const line of fillsTouching(text, grid.pattern, [0, rows - 1], [1, channels])) this.#markFill(lines[line] ?? '');
    }
    if (rowsShown !== grid.rowsShown || channelsShown !== grid.channelsShown) {
      this.controller.set((g) => ({
        ...g, rowsShown, channelsShown, firstRow: clamp(g.firstRow, 0, Math.max(0, this.#layout.rows - rowsShown)),
        firstChannel: clamp(g.firstChannel, 0, Math.max(0, this.#layout.channels - channelsShown)),
      }));
    }
    this.on.laidOut?.();
    this.draw();
  }

  // the cells between the rows of a fill line that have something are its notes
  #markFill(line) {
    const m = /channel\s+(\d+)\s+rows\s+(\d+)\.\.(\d+)/.exec(line);
    if (m) for (let row = Number(m[2]); row <= Number(m[3]); row++) this.#filled.add(`${row}:${Number(m[1])}`);
  }

  /** The row that sounds ({ pattern, row }), or null. Only the bar moves. */
  play(row) {
    this.#playing = row;
    this.#placeBar();
  }

  #placeBar() {
    const l = this.#layout, at = this.#playing, grid = this.#grid;
    const shown = l && at && at.pattern === grid.pattern && at.row >= grid.firstRow && at.row < grid.firstRow + grid.rowsShown;
    this.bar.hidden = !shown;
    if (shown) { this.bar.style.height = `${l.rowHeight}px`; this.bar.style.transform = `translateY(${(at.row - grid.firstRow) * l.rowHeight}px)`; }
  }

  /** Draws in the next frame; asking more often costs nothing. */
  draw() { if (!this.#drawing) this.#drawing = requestAnimationFrame(() => { this.#drawing = 0; this.drawNow(); }); }

  #readColours() {
    const style = getComputedStyle(this.element), of = (name) => style.getPropertyValue(name).trim();
    this.#colours = {
      back: of('--panel3'), beat: of('--tk-beat') || of('--panel'), bar: of('--tk-bar') || of('--panel2'), note: of('--text'), muted: of('--dim'), line: of('--line'),
      instrument: of('--midi'), volume: of('--acc'), effect: of('--warn'), select: of('--tk-select'), fill: of('--render'),
    };
    return this.#colours;
  }

  drawNow() {
    const module = this.#module, l = this.#layout, grid = this.#grid;
    if (!module || !l) return;
    const c = this.#colours ?? this.#readColours(), { clientWidth: width, clientHeight: height } = this.element, scale = globalThis.devicePixelRatio || 1;
    const { canvas } = this, g = canvas.getContext('2d'), { rowHeight, charWidth, gutter, channelWidth } = l;
    if (canvas.width !== Math.round(width * scale) || canvas.height !== Math.round(height * scale)) {
      canvas.width = Math.round(width * scale);
      canvas.height = Math.round(height * scale);
      canvas.style.width = `${width}px`;
      canvas.style.height = `${height}px`;
    }
    g.setTransform(scale, 0, 0, scale, 0, 0);
    g.fillStyle = c.back;
    g.fillRect(0, 0, width, height);
    g.font = `${clamp(this.settings().fontSize, 9, 24)}px ${FACE}`;
    g.textBaseline = 'middle';
    const { format } = module.profile, selection = grid.selection ? rangeOf(grid) : null, hex = this.settings().hexRows;
    const last = Math.min(l.rows, grid.firstRow + grid.rowsShown + 1), channels = Math.min(l.channels, grid.firstChannel + grid.channelsShown + 1);
    const colours = [c.note, c.instrument, c.volume, c.effect], end = gutter + (l.channels - grid.firstChannel) * channelWidth;
    for (let row = grid.firstRow; row < last; row++) {
      const y = (row - grid.firstRow) * rowHeight, middle = y + rowHeight / 2, weight = accent(module, grid.pattern, row);
      if (weight > 0) { g.fillStyle = weight === 2 ? c.bar : c.beat; g.fillRect(0, y, Math.min(width, end), rowHeight); }
      // a beat has a line as well: colour is never the only sign
      if (weight === 2) { g.fillStyle = c.line; g.fillRect(0, y, Math.min(width, end), 1); }
      g.fillStyle = weight > 0 ? c.note : c.muted;
      const number = hex ? row.toString(16).toUpperCase().padStart(2, '0') : String(row);
      g.fillText(number, gutter - (number.length + 1) * charWidth, middle);
      for (let channel = grid.firstChannel + 1; channel <= channels; channel++) {
        const x = gutter + (channel - 1 - grid.firstChannel) * channelWidth, cell = cellAt(module, grid.pattern, row, channel);
        if (selection) this.#shade(g, c, l, selection, row, channel, x, y);
        const words = cellWords(cell, format), made = this.#filled.has(`${row}:${channel}`);
        for (let i = 0; i < 4; i++) {
          const empty = /^[.\s]*$/.test(words[i]);
          g.fillStyle = empty ? c.muted : made ? c.fill : colours[i];
          g.globalAlpha = empty ? 0.55 : 1;
          g.fillText(words[i], x + l.starts[i] * charWidth, middle);
          g.globalAlpha = 1;
        }
        g.fillStyle = c.line;
        g.fillRect(x, y, 1, rowHeight);
      }
    }
    this.#cursor(l);
    this.#placeBar();
  }

  #shade(g, c, l, s, row, channel, x, y) {
    if (row < s.row1 || row > s.row2) return;
    let from = -1, to = -1;
    for (let i = 0; i < 5; i++) if (inRange(s, row, channel, i)) { if (from < 0) from = i; to = i; }
    if (from < 0) return;
    g.fillStyle = c.select;
    const left = from === 0 ? 0 : l.starts[from] * l.charWidth, right = to === 4 ? l.channelWidth : (l.starts[to] + l.lengths[to]) * l.charWidth;
    g.fillRect(x + left, y, right - left, l.rowHeight);
  }

  /** The box of a cell on the screen of the grid. */
  boxOf(place) {
    const box = this.#layout.boxOf(place);
    return { ...box, x: box.x - this.#grid.firstChannel * this.#layout.channelWidth, y: box.y - this.#grid.firstRow * this.#layout.rowHeight };
  }

  #cursor(l) {
    const grid = this.#grid, module = this.#module, box = this.boxOf(grid), { cell, element } = this;
    const seen = box.y >= 0 && box.y < element.clientHeight && box.x >= l.gutter && box.x < element.clientWidth;
    cell.style.cssText = `transform:translate(${box.x}px,${box.y}px);width:${box.width}px;height:${box.height}px`;
    cell.classList.toggle('away', !seen);
    cell.classList.toggle('record', grid.record);
    element.setAttribute('aria-rowcount', String(l.rows));
    element.setAttribute('aria-colcount', String(l.channels));
    const name = module.patterns[grid.pattern]?.name;
    element.setAttribute('aria-label', `Pattern ${grid.pattern}${name ? ` ${name}` : ''}, ${l.rows} rows, ${l.channels} channels`);
    this.row.setAttribute('aria-rowindex', String(grid.row + 1));
    cell.setAttribute('aria-colindex', String(grid.channel));
    const text = spoken(grid, module);
    if (cell.getAttribute('aria-label') !== text) {
      cell.setAttribute('aria-label', text);
      clearTimeout(this.#sayWait);   // moving fast says only the last cell
      this.#sayWait = setTimeout(() => { if (document.activeElement === element) this.says.textContent = text; }, SAY_AFTER);
    }
    this.#placeHandles();
  }

  #placeHandles() {
    const s = this.#grid.selection && this.element.classList.contains('touch') ? rangeOf(this.#grid) : null;
    this.handles.forEach((handle, end) => {
      handle.hidden = !s;
      if (!s) return;
      const box = this.boxOf(end === 0 ? { row: s.row1, channel: s.channel1, column: s.column1 } : { row: s.row2, channel: s.channel2, column: s.column2 });
      handle.style.transform = `translate(${end === 0 ? box.x - 36 : box.x + box.width - 8}px,${end === 0 ? box.y - 36 : box.y + box.height - 8}px)`;
    });
  }

  /** The cell under a point of the page. */
  placeAt(clientX, clientY) {
    const l = this.#layout, box = this.element.getBoundingClientRect(), grid = this.#grid;
    if (!l) return null;
    return l.placeAt(Math.max(l.gutter, clientX - box.left) + grid.firstChannel * l.channelWidth, clientY - box.top + grid.firstRow * l.rowHeight);
  }

  scrollTo(row, channel) {
    const l = this.#layout;
    if (l) this.controller.set((g) => ({ ...g, firstRow: clamp(row, 0, Math.max(0, l.rows - g.rowsShown)), firstChannel: clamp(channel, 0, Math.max(0, l.channels - g.channelsShown)) }));
  }

  /** Whether the grid keeps a key for itself now: the shortcuts of the page skip it. */
  owns(event) { const { scheme, ownKeys } = this.settings(); return document.activeElement === this.element && ownsKey(chordOf(event), scheme, this.#grid.column, ownKeys); }

  /**
   * The module was read, or cannot be: the keys that were pressed meanwhile are done now, in their order. Without a module there is nothing they could mean.
   */
  answer() {
    const kept = this.#kept;
    if (!kept) return;
    this.#kept = null;
    this.element.removeAttribute('aria-busy');
    if (!this.#module) return;
    for (const { chord, repeat, up } of kept) if (up) this.#up(chord.code); else this.press(chord, repeat);
    if (document.activeElement !== this.element) this.#letGo();   // nobody holds a key of the piano any more
  }

  // which part of a cell the cursor will be on is not known yet, so a key is kept when it means something on any of them
  #keep(chord, repeat) {
    const { scheme, ownKeys } = this.settings();
    const means = [0, 1, 2, 3, 4].map((column) => keyMeaning(chord, scheme, column, ownKeys)).some((m) => m.command || m.piano >= 0 || m.character);
    if (means && this.#kept.length < MOST_KEPT) this.#kept.push({ chord, repeat, up: false });
    return means;
  }

  /** Does what a key means; false when it is not for the grid. */
  press(chord, repeat = false) {
    if (this.#kept) return this.#keep(chord, repeat);
    this.#hideTip();
    const { scheme, ownKeys } = this.settings(), meaning = keyMeaning(chord, scheme, this.#grid.column, ownKeys);
    if (meaning.command) this.on.command(meaning.command);
    else if (meaning.piano >= 0) {
      if (!repeat && !this.#down.has(chord.code)) { this.#down.add(chord.code); this.on.piano(meaning.piano, true); }
    } else if (meaning.character) this.on.typed(meaning.character);
    else return false;
    return true;
  }

  #up(code) { if (this.#down.delete(code)) this.on.piano(pianoOf(code), false); }

  #letGo() { for (const code of this.#down) this.on.piano(pianoOf(code), false); this.#down.clear(); this.#hideTip(); }

  #listen() {
    const { element } = this, listen = (type, f, options) => element.addEventListener(type, f, options);
    listen('keydown', (e) => {
      if (e.target !== element || e.isComposing) return;
      if (e.key === 'ContextMenu' || (e.key === 'F10' && e.shiftKey)) {
        if (!this.#layout) return;
        const box = this.boxOf(this.#grid), page = element.getBoundingClientRect();
        this.on.menu(page.left + box.x, page.top + box.y + box.height);
      } else if (!this.press(chordOf(e), e.repeat)) return;
      e.preventDefault();
      e.stopPropagation();
    });
    listen('keyup', (e) => { const chord = chordOf(e); if (!this.#kept) this.#up(chord.code); else if (this.#kept.length < 2 * MOST_KEPT) this.#kept.push({ chord, up: true }); });
    listen('blur', () => this.#letGo());
    listen('focus', () => this.draw());
    listen('contextmenu', (e) => { e.preventDefault(); if (e.pointerType !== 'touch') this.on.menu(e.clientX, e.clientY); });
    listen('wheel', (e) => {
      this.#hideTip();
      const by = Math.sign(e.deltaY || e.deltaX), sideways = e.shiftKey || (e.deltaX !== 0 && e.deltaY === 0);
      if (by === 0) return;
      if (e.ctrlKey || e.metaKey) this.on.fontSize(this.settings().fontSize - by);
      else if (sideways) this.scrollTo(this.#grid.firstRow, this.#grid.firstChannel + by);
      else this.scrollTo(this.#grid.firstRow + 4 * by, this.#grid.firstChannel);
      e.preventDefault();
    }, { passive: false });
    listen('pointerdown', (e) => this.#pointerDown(e));
    listen('pointermove', (e) => this.#pointerMove(e));
    listen('pointerup', (e) => this.#pointerUp(e));
    listen('pointercancel', (e) => { this.#pointers.delete(e.pointerId); this.#endGesture(); });
    listen('pointerleave', () => this.#hideTip());
  }

  #go(place, more) {
    this.controller.do((g, m) => { const next = click(g, m, place, more); return only(this.#playing ? { ...next, follow: false } : next); });
  }

  #pointerDown(e) {
    this.#hideTip();
    const handle = this.handles.indexOf(e.target), touch = e.pointerType === 'touch';
    element: {
      if (e.button > 0 && e.button !== 2) break element;
      this.element.focus({ preventScroll: true });
      this.element.classList.toggle('touch', touch);
      const place = this.placeAt(e.clientX, e.clientY), grid = this.#grid;
      if (!place) return;
      this.#pointers.set(e.pointerId, { x: e.clientX, y: e.clientY });
      if (touch && this.#pointers.size === 2) { this.#startPinch(); break element; }
      if (e.button === 2) { if (!grid.selection || !inRange(rangeOf(grid), place.row, place.channel, place.column)) this.#go(place, false); return; }
      this.element.setPointerCapture(e.pointerId);
      if (handle >= 0) {
        // the other end stays where it is
        const s = rangeOf(grid), other = handle === 0 ? { row: s.row2, channel: s.channel2, column: s.column2 } : { row: s.row1, channel: s.channel1, column: s.column1 };
        this.#go(other, false);
        this.#gesture = { kind: 'select' };
      } else if (touch) {
        const press = setTimeout(() => {
          if (this.#gesture?.kind !== 'wait') return;
          this.#gesture = { kind: 'select' };
          this.#go(place, false);
          this.#go({ ...place, column: 4 }, true);
          navigator.vibrate?.(10);
        }, LONG_PRESS);
        this.#gesture = { kind: 'wait', x: e.clientX, y: e.clientY, press, firstRow: grid.firstRow, firstChannel: grid.firstChannel };
      } else {
        this.#go(place, e.shiftKey);
        this.#gesture = { kind: 'select' };
      }
    }
    e.preventDefault();
  }

  #startPinch() {
    this.#endGesture();
    const [a, b] = [...this.#pointers.values()];
    this.#gesture = { kind: 'pinch', from: Math.hypot(a.x - b.x, a.y - b.y) || 1, fontSize: this.settings().fontSize };
  }

  #pointerMove(e) {
    if (this.#pointers.has(e.pointerId)) this.#pointers.set(e.pointerId, { x: e.clientX, y: e.clientY });
    const now = this.#gesture;
    if (!now) { if (e.pointerType === 'mouse') this.#waitTip(e); return; }
    if (now.kind === 'pinch' && this.#pointers.size === 2) {
      const [a, b] = [...this.#pointers.values()];
      this.on.fontSize(Math.round(now.fontSize * Math.hypot(a.x - b.x, a.y - b.y) / now.from));
    } else if (now.kind === 'wait' || now.kind === 'scroll') {
      const dx = e.clientX - now.x, dy = e.clientY - now.y;
      if (now.kind === 'wait' && Math.hypot(dx, dy) < 8) return;
      clearTimeout(now.press);
      now.kind = 'scroll';
      const { rowHeight, channelWidth } = this.#layout;
      this.scrollTo(now.firstRow - Math.round(dy / rowHeight), now.firstChannel - Math.round(dx / channelWidth * 1.6));
    } else if (now.kind === 'select') {
      const place = this.placeAt(e.clientX, e.clientY), grid = this.#grid;
      if (place && (place.row !== grid.row || place.channel !== grid.channel || place.column !== grid.column)) this.#go(place, true);
    }
  }

  #pointerUp(e) {
    this.#pointers.delete(e.pointerId);
    if (this.#gesture?.kind === 'wait') { const place = this.placeAt(e.clientX, e.clientY); if (place) this.#go(place, false); }
    if (this.#gesture?.kind !== 'pinch' || this.#pointers.size === 0) this.#endGesture();
  }

  #endGesture() { clearTimeout(this.#gesture?.press); this.#gesture = null; }

  #waitTip(e) {
    this.#hideTip();
    const { clientX, clientY } = e;
    this.#tipWait = setTimeout(() => {
      const module = this.#module, place = module && this.placeAt(clientX, clientY), grid = this.#grid;
      if (!place) return;
      const cell = cellAt(module, grid.pattern, place.row, place.channel), { format } = module.profile;
      if (isEmptyCell(cell)) return;
      const lines = [spokenCell(cell, format)];
      if (place.column >= 3) lines.push(effectLine(cell, format));
      if (this.#filled.has(`${place.row}:${place.channel}`)) lines.push('Made by a fill line. Bake it to change this cell by hand.');
      const box = this.boxOf(place);
      this.tip.textContent = lines.join('\n');
      this.tip.hidden = false;
      const under = box.y + box.height + this.tip.offsetHeight + 4 < this.element.clientHeight;
      this.tip.style.left = `${clamp(box.x, 0, Math.max(0, this.element.clientWidth - this.tip.offsetWidth - 4))}px`;
      this.tip.style.top = `${under ? box.y + box.height + 4 : box.y - this.tip.offsetHeight - 4}px`;
    }, 500);
  }

  #hideTip() { clearTimeout(this.#tipWait); this.tip.hidden = true; }

  close() {
    this.#letGo();
    this.observer.disconnect();
    this.stopTheme();
    cancelAnimationFrame(this.#drawing);
    clearTimeout(this.#sayWait);
    this.#endGesture();
  }
}
