// The head of a section: its name, a line to the edge, and at the right its actions and the button that shows what is advanced (M25). The web version of SectionHead. @ample:midi-devices
import { el } from '../ui.js';

const STORE = 'ample.sections';
const read = () => { try { return JSON.parse(localStorage.getItem(STORE) || '{}') ?? {}; } catch { return {}; } };
/** sectionHead(title, { advanced, key, actions }): advanced is an element that opens in place and stays open (remembered by key). */
export function sectionHead(title, { advanced = null, key = title, actions = [] } = {}) {
  const parts = [el('h3', { textContent: title }), el('i', { className: 'mc-line' }), ...actions], head = el('div', { className: 'mc-section' }, parts);
  if (advanced) {
    const button = el('button', { type: 'button', className: 'mc-link', textContent: 'Advanced' });
    const show = (open) => { advanced.hidden = !open; button.setAttribute('aria-expanded', String(open)); };
    button.onclick = () => { const open = advanced.hidden; show(open); try { localStorage.setItem(STORE, JSON.stringify({ ...read(), [key]: open })); } catch { /* storage can be blocked */ } };
    show(read()[key] === true); head.append(button);
  }
  return head;
}
