// The list of every effect with a search box and stars, beside the + of a mixer strip (issues 34, 76). The stars are those of the block library.
import { S } from './store.js';
import { el } from './ui.js';
import { QUICK, effectGroups } from '../lib/effect-list.mjs';

const FAVOURITES = 'ample.lib.fav';
const readStars = () => { try { const list = JSON.parse(localStorage.getItem(FAVOURITES) ?? 'null'); return Array.isArray(list) ? list : null; } catch { return null; } };
const stars = () => readStars() ?? QUICK.map(([id]) => id);   // before the first star the four that were always there
const writeStars = (list) => { try { localStorage.setItem(FAVOURITES, JSON.stringify(list)); } catch { /* storage may be blocked */ } };
let open = null;
export const closeEffectPicker = () => open?.close();

/** Opens the list at a place of the window, always inside it. choose(type) adds the effect; back: what gets the focus when the list closes. */
export function openEffectPicker(x, y, { choose, back = document.activeElement } = {}) {
  closeEffectPicker();
  const input = el('input', { type: 'text', className: 'fxpick-q', placeholder: 'Search effects…', 'aria-label': 'Search effects', autocomplete: 'off',
    role: 'combobox', 'aria-expanded': 'true', 'aria-controls': 'fxpick-list' });
  const list = el('div', { id: 'fxpick-list', className: 'fxpick-list', role: 'listbox', 'aria-label': 'Effects' });
  const panel = el('div', { id: 'fxpick', className: 'fxpick', role: 'dialog', 'aria-label': 'All effects' }, [input, list]);
  let at = 0, rows = [];
  const close = () => { if (open?.panel !== panel) return; open = null; panel.remove(); document.removeEventListener('pointerdown', outside, true);
    if (back?.isConnected) back.focus?.({ preventScroll: true }); };
  const outside = (event) => { if (!panel.contains(event.target)) close(); };
  const mark = (scroll = true) => rows.forEach((row, i) => { row.classList.toggle('on', i === at); row.setAttribute('aria-selected', String(i === at));
    if (i === at) { input.setAttribute('aria-activedescendant', row.id); if (scroll) row.scrollIntoView({ block: 'nearest' }); } });
  const take = (id) => { close(); choose(id); };
  const draw = () => {
    const groups = effectGroups(S.tpl, { query: input.value, favourites: stars() });
    rows = [];
    list.replaceChildren(...groups.flatMap(({ group, effects }) => [el('div', { className: 'fxpick-group', textContent: group, role: 'presentation' }), ...effects.map((fx) => {
      const star = el('button', { type: 'button', className: `tplstar${fx.starred ? ' on' : ''}`, textContent: fx.starred ? '★' : '☆', tabIndex: -1,
        'aria-pressed': String(fx.starred), 'aria-label': `Favourite: ${fx.title}`, title: fx.starred ? 'Remove from the favourites' : 'Add to the favourites' });
      star.onclick = (event) => { event.stopPropagation(); writeStars(fx.starred ? stars().filter((id) => id !== fx.id) : [...stars(), fx.id]); const keep = at;
        draw(); at = Math.min(keep, rows.length - 1); mark(); input.focus(); };
      const row = el('div', { id: `fxpick-${group.replaceAll(' ', '-')}-${fx.id}`, className: 'fxpick-row', role: 'option', 'data-effect': fx.id,
        title: fx.description }, [el('span', { textContent: fx.title }), el('small', { textContent: fx.id }), star]);
      row.onclick = () => take(fx.id);
      const index = rows.push(row) - 1;
      row.onpointermove = () => { if (at !== index) { at = index; mark(false); } };
      return row;
    })]), ...(groups.length ? [] : [el('p', { className: 'note', textContent: `No effect is called “${input.value.trim()}”.` })]));
    at = Math.min(at, Math.max(0, rows.length - 1)); mark();
  };
  input.oninput = () => { at = 0; draw(); };
  panel.onkeydown = (event) => {
    event.stopPropagation();   // no key of the page while the list is open
    if (event.key === 'Escape') { event.preventDefault(); close(); }
    else if (event.key === 'ArrowDown' || event.key === 'ArrowUp') { event.preventDefault(); if (rows.length) {
      at = (at + (event.key === 'ArrowDown' ? 1 : -1) + rows.length) % rows.length; mark(); } }
    else if (event.key === 'Enter') { event.preventDefault(); if (rows[at]) take(rows[at].dataset.effect); }
  };
  const home = [...document.querySelectorAll('dialog[open]')].find((d) => d.matches(':modal')) ?? document.body;
  home.append(panel);
  open = { panel, close };
  draw();
  const box = panel.getBoundingClientRect();
  panel.style.left = `${Math.max(4, Math.min(x, innerWidth - box.width - 4))}px`;
  panel.style.top = `${Math.max(4, Math.min(y, innerHeight - box.height - 4))}px`;
  document.addEventListener('pointerdown', outside, true);
  input.focus({ preventScroll: true });
}
