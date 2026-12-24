// The state of a device as a shape and a word; the colour only supports (M25, contract part 4). The web version of StatusMark. @ample:midi-devices
import { el } from '../ui.js';
import { STATUS_WORDS } from '../../lib/midi-devices.mjs';

const SVG = 'http://www.w3.org/2000/svg';
// the shapes in a box of 12 (a line: not known): dashed ring, ring, full dot, dot in a ring, ring with a bar, triangle, half dot, cross
const SHAPES = {
  notConnected: '<circle cx="6" cy="6" r="4.3" fill="none" stroke="currentColor" stroke-width="1.4" stroke-dasharray="2 1.6"/>',
  unknown: '<path d="M3 6h6" stroke="currentColor" stroke-width="1.4"/>',
  ready: '<circle cx="6" cy="6" r="4.3" fill="none" stroke="currentColor" stroke-width="1.4"/>',
  connected: '<circle cx="6" cy="6" r="4.6" fill="currentColor"/>',
  active: '<circle cx="6" cy="6" r="5.2" fill="none" stroke="currentColor" stroke-width="1.2"/><circle cx="6" cy="6" r="2.8" fill="currentColor"/>',
  off: '<circle cx="6" cy="6" r="4.3" fill="none" stroke="currentColor" stroke-width="1.4"/><path d="M3 9 9 3" stroke="currentColor" stroke-width="1.4"/>',
  busy: '<path d="M6 1.2 11.2 10.6H.8Z" fill="none" stroke="currentColor" stroke-width="1.2"/><path d="M6 4.6v3M6 8.8v.6" stroke="currentColor" stroke-width="1.2"/>',
  partial: '<circle cx="6" cy="6" r="4.3" fill="none" stroke="currentColor" stroke-width="1.4"/><path d="M6 1.7a4.3 4.3 0 0 0 0 8.6Z" fill="currentColor"/>',
  failed: '<path d="M2.4 2.4 9.6 9.6M9.6 2.4 2.4 9.6" stroke="currentColor" stroke-width="1.8"/>',
};
/** statusMark(of, { showWord }): an element with set(status); of: the device, for the name a screen reader says. */
export function statusMark(of, { showWord = true } = {}) {
  const shape = document.createElementNS(SVG, 'svg'), word = el('span', { className: 'mc-status-word', hidden: !showWord });
  shape.setAttribute('viewBox', '0 0 12 12'); shape.setAttribute('aria-hidden', 'true');
  const element = el('span', { className: 'mc-status', role: 'img' }, [shape, word]);
  let now = '';
  element.set = (status) => {
    if (status === now) return;
    now = status;
    shape.innerHTML = SHAPES[status === 'sending' ? 'active' : status] ?? SHAPES.failed;
    element.dataset.status = status; word.textContent = element.title = STATUS_WORDS[status];
    element.setAttribute('aria-label', `${of}, ${STATUS_WORDS[status]}`);
  };
  return element;
}
