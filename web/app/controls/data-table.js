// A table with a head, columns that can be made wider and one chosen row (M25). The web version of DataTable. @ample:midi-devices
import { el } from '../ui.js';

const STORE = 'ample.tables', LEAST = 40;
const read = () => { try { return JSON.parse(localStorage.getItem(STORE) || '{}') ?? {}; } catch { return {}; } };
/**
 * dataTable(name, columns, { onChoose(row) }): columns are [{ head, width, number, cell(row) -> text or element, title(row) }]. An element with
 * show(rows, keyOf): rows that stay keep their element; chosen: the key of the chosen row.
 */
export function dataTable(name, columns, { onChoose = () => {} } = {}) {
  const widths = columns.map((column, i) => Math.max(LEAST, Number(read()[name]?.[i]) || column.width));
  const cols = widths.map((width) => { const col = el('col'); col.style.width = `${width}px`; return col; });
  const heads = columns.map((column, i) => {
    const grip = el('i', { className: 'mc-grip', 'aria-hidden': 'true' }), head = el('th', { scope: 'col', textContent: column.head, className: column.number ? 'number' : '' });
    grip.onpointerdown = (event) => {
      const from = event.clientX, was = widths[i];
      event.preventDefault(); grip.setPointerCapture(event.pointerId);
      grip.onpointermove = (e) => { widths[i] = Math.max(LEAST, was + e.clientX - from); cols[i].style.width = `${widths[i]}px`; };
      grip.onpointerup = () => { grip.onpointermove = null; try { localStorage.setItem(STORE, JSON.stringify({ ...read(), [name]: widths })); } catch { /* storage can be blocked */ } };
    };
    head.append(grip);
    return head;
  });
  const body = el('tbody'), table = el('table', { 'aria-label': name }, [el('colgroup', {}, cols), el('thead', {}, [el('tr', {}, heads)]), body]);
  const element = el('div', { className: 'mc-table', tabIndex: -1 }, [table]), made = new Map();
  let chosen = null, shown = [];
  const mark = () => { for (const [key, row] of made) { row.setAttribute('aria-selected', String(key === chosen)); row.tabIndex = key === (made.has(chosen) ? chosen : shown[0]) ? 0 : -1; } };
  const choose = (key, focus) => { chosen = key; mark(); if (focus) made.get(key)?.focus(); onChoose(made.get(key)?.row ?? null); };
  element.show = (rows, keyOf) => {
    const keep = new Set(rows.map(keyOf)), active = document.activeElement;
    for (const [key, row] of [...made]) if (!keep.has(key)) { row.remove(); made.delete(key); }
    shown = rows.map(keyOf);
    rows.forEach((data, i) => {
      const key = shown[i];
      let row = made.get(key);
      if (!row) {
        row = el('tr', {}, columns.map((column) => el('td', { className: column.number ? 'number' : '' })));
        row.onclick = () => choose(key);
        row.onkeydown = (event) => {
          const by = event.key === 'ArrowDown' ? 1 : event.key === 'ArrowUp' ? -1 : 0, next = shown[shown.indexOf(key) + by];
          if (event.target !== row) return;
          if (by && next !== undefined) { event.preventDefault(); choose(next, true); }
          else if (event.key === 'Enter' || event.key === ' ') { event.preventDefault(); choose(key); }
        };
        made.set(key, row);
      }
      row.row = data;
      columns.forEach((column, c) => {
        const cell = row.children[c], content = column.cell(data);
        if (typeof content !== 'string') { if (cell.firstChild !== content) cell.replaceChildren(content); return; }
        if (cell.textContent !== content) cell.textContent = content;
        cell.title = column.title?.(data) ?? content;
      });
      if (body.children[i] !== row) body.insertBefore(row, body.children[i] ?? null);
    });
    mark();
    if (active?.isConnected && active !== document.activeElement) active.focus();
  };
  Object.defineProperty(element, 'chosen', { get: () => chosen, set: (key) => choose(key) });
  return element;
}
