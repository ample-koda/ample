// The order list: which pattern plays after which. The twin of src/Ample.Serendipity/Tracker/TrackerView.Orders.cs. @ample:tracker-orders
import { el } from './dom.js';
import { choice, tool } from './parts.js';
import { two } from '../../lib/tracker-host/cells.mjs';
import { goTo } from '../../lib/tracker-host/grid-model.mjs';
import { TrackerSequenceK } from '../../lib/tracker/model/pattern.mjs';

const wordOf = (module, order) => (order === TrackerSequenceK.Skip ? '+++ skip' : order === TrackerSequenceK.End ? '--- end'
  : `${two(order)} ${module.patterns[order]?.name ?? ''}`.trim());

export class TrackerOrders {
  #chosen = [0, 0]; #anchor = 0; #drag = null; #rows = [];

  constructor(view) {
    this.view = view;
    const { controller } = view;
    this.sequence = choice('Sequence', (n) => { controller.do((g, m) => ({ next: goTo({ ...g, sequence: n - 1, order: 0 }, m, 0, 0), command: null, status: '', notes: [], refused: false })); });
    this.list = el('div', { className: 'tkorderlist', role: 'listbox', tabIndex: 0, 'aria-label': 'Orders', 'aria-multiselectable': 'true' });
    this.element = el('section', { className: 'tkorders', 'aria-label': 'Order list' }, [
      this.sequence, this.list, el('div', { className: 'tkbar' }, [
        tool('+', 'Add an order', 'Puts the pattern on screen in behind this order (Insert)', () => this.insert()),
        tool('-', 'Delete orders', 'Takes the chosen orders out; their patterns stay (Delete)', () => this.remove()),
        tool('…', 'Order menu', 'Everything that changes the order list', () => { const box = this.list.getBoundingClientRect(); this.menu(box.left + 20, box.top + 20); }),
      ]),
    ]);
    this.list.addEventListener('keydown', (e) => this.#key(e));
    this.list.addEventListener('pointerdown', (e) => this.#down(e));
    this.list.addEventListener('pointermove', (e) => this.#move(e));
    this.list.addEventListener('pointerup', (e) => this.#up(e));
    this.list.addEventListener('pointercancel', () => { this.#drag = null; this.#mark(); });
    this.list.addEventListener('dblclick', (e) => { const at = this.#at(e); if (at >= 0) { this.#go(at); view.play('here'); } });
    this.list.addEventListener('contextmenu', (e) => { e.preventDefault(); const at = this.#at(e);
      if (at >= 0 && (at < this.#chosen[0] || at > this.#chosen[1])) this.#choose(at, false); this.menu(e.clientX, e.clientY); });
  }

  get #orders() { const { controller } = this.view; return controller.module?.sequences[controller.grid.sequence]?.orders ?? []; }

  /** The module is another one. */
  read() {
    const { module, grid } = this.view.controller;
    if (!module) return;
    this.sequence.fill(module.sequences.map((s, i) => [i + 1, s.name || 'Sequence']), grid.sequence + 1);
    const words = Array.from(this.#orders, (order) => wordOf(module, order));
    while (this.#rows.length > words.length) this.#rows.pop().remove();
    words.forEach((word, i) => {
      if (!this.#rows[i]) { this.#rows[i] = el('div', { role: 'option', className: 'tkorder', id: `${this.view.id}-order-${i}` }); this.list.append(this.#rows[i]); }
      const text = `${two(i)}  ${word}`;
      if (this.#rows[i].textContent !== text) { this.#rows[i].textContent = text; this.#rows[i].setAttribute('aria-label', `Order ${i}, ${word}`); }
    });
    this.show();
  }

  /** The cursor went to another order. */
  show() {
    const { grid } = this.view.controller, [first, last] = this.#chosen;
    if (Number(this.sequence.value) !== grid.sequence + 1) this.sequence.value = String(grid.sequence + 1);
    if (!this.#drag && (first === last || this.view.playing) && first !== grid.order) { this.#chosen = [grid.order, grid.order]; this.#anchor = grid.order; }
    this.#mark();
    const row = this.#rows[grid.order];
    if (row && this.shown !== grid.order) { this.shown = grid.order; row.scrollIntoView({ block: 'nearest' }); }
  }

  #mark() {
    const { grid } = this.view.controller, [first, last] = this.#chosen;
    this.#rows.forEach((row, i) => {
      row.setAttribute('aria-selected', String(i >= first && i <= last));
      row.classList.toggle('now', i === grid.order);
      row.classList.toggle('drop', this.#drag?.to === i);
    });
    this.list.setAttribute('aria-activedescendant', this.#rows[this.#anchor]?.id ?? '');
  }

  #at(e) { return this.#rows.findIndex((row) => { const box = row.getBoundingClientRect(); return e.clientY >= box.top && e.clientY < box.bottom; }); }
  #go(order) { this.view.controller.do((g, m) => ({ next: goTo(g, m, order, 0), command: null, status: '', notes: [], refused: false })); }

  #choose(at, more) {
    const to = Math.min(Math.max(0, at), this.#rows.length - 1);
    if (to < 0) return;
    if (!more) this.#anchor = to;
    this.#chosen = [Math.min(this.#anchor, to), Math.max(this.#anchor, to)];
    if (!more) this.#go(to); else this.#mark();
  }

  get chosen() { const [first, last] = this.#chosen; return { first, count: last - first + 1 }; }

  #key(e) {
    const { first, count } = this.chosen, end = this.#chosen[0] === this.#anchor ? this.#chosen[1] : this.#chosen[0];
    if (e.key === 'Insert') this.insert();
    else if (e.key === 'Delete') this.remove();
    else if (e.altKey && e.key === 'ArrowUp') this.moveTo(first - 1);
    else if (e.altKey && e.key === 'ArrowDown') this.moveTo(first + 1);
    else if (e.key === 'ArrowUp') this.#choose(end - 1, e.shiftKey);
    else if (e.key === 'ArrowDown') this.#choose(end + 1, e.shiftKey);
    else if (e.key === 'Home') this.#choose(0, e.shiftKey);
    else if (e.key === 'End') this.#choose(this.#rows.length - 1, e.shiftKey);
    else if (e.key === 'Enter') { this.#go(first); this.view.grid.element.focus(); }
    else if (e.key === 'ContextMenu' || (e.key === 'F10' && e.shiftKey)) { const box = (this.#rows[first + count - 1] ?? this.list).getBoundingClientRect(); this.menu(box.left + 20, box.bottom); }
    else return;
    e.preventDefault();
    e.stopPropagation();
  }

  #down(e) {
    const at = this.#at(e);
    if (at < 0 || e.button !== 0) return;
    this.list.focus({ preventScroll: true });
    const inside = at >= this.#chosen[0] && at <= this.#chosen[1];
    if (!inside || e.shiftKey) this.#choose(at, e.shiftKey);
    if (e.pointerType !== 'touch') { this.list.setPointerCapture(e.pointerId); this.#drag = { y: e.clientY, at, to: -1, inside }; }
  }

  #move(e) {
    if (!this.#drag || (this.#drag.to < 0 && Math.abs(e.clientY - this.#drag.y) < 6) || !this.view.controller.editable) return;
    this.#drag.to = this.#at(e) >= 0 ? this.#at(e) : this.#rows.length - 1;
    this.#mark();
  }

  #up() {
    const drag = this.#drag;
    this.#drag = null;
    if (!drag) return;
    if (drag.to < 0) { if (drag.inside && this.chosen.count > 1) this.#choose(drag.at, false); return; }
    const { first, count } = this.chosen, to = drag.to > first ? Math.max(first, drag.to - count + 1) : drag.to;
    this.#mark();
    if (to !== first) this.moveTo(to);
  }

  insert() {
    if (!this.view.allowed()) return;
    const { grid, module } = this.view.controller, count = module.sequences[grid.sequence]?.orders.length ?? 0;
    this.view.controller.run({ op: 'order-insert', order: Math.min(count, grid.order + 1), pattern: grid.pattern, sequence: grid.sequence });
  }

  remove() {
    if (!this.view.allowed()) return;
    const { first, count } = this.chosen;
    this.#chosen = [first, first];
    this.view.controller.run({ op: 'order-delete', order: first, count, sequence: this.view.controller.grid.sequence });
  }

  async moveTo(to) {
    const { first, count } = this.chosen;
    if (!this.view.allowed() || to < 0 || to + count > this.#rows.length) return;
    if (!(await this.view.controller.run({ op: 'order-move', order: first, to, count, sequence: this.view.controller.grid.sequence }))) return;
    this.#anchor = to;
    this.#chosen = [to, to + count - 1];
    this.#go(to);
  }

  menu(x, y) {
    const { view } = this, { first, count } = this.chosen, { grid } = view.controller, set = view.host.setBlock;
    view.menu(x, y, [
      ...view.commandItems('Orders', { count: String(count), to: String(first) }, { order: first }), '-',
      ...(set ? [
        { label: 'Start the block here', fn: () => set([['start', `${first}:0`]], 'The block starts here') },
        { label: 'End the block here', fn: () => set([['stop', String(first + count)]], 'The block ends here') },
        { label: 'Play this sequence in the song', fn: () => set([['subsong', String(grid.sequence)]], 'The block plays this sequence') },
      ] : []),
      { label: 'Play from this order', fn: () => { this.#go(first); view.play('here'); } },
    ]);
  }
}
