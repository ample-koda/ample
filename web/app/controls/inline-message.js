// A message at the place of the action: what, where, what to do, with one button (M25). A screen reader says it. The web version of InlineMessage. @ample:midi-devices
import { el } from '../ui.js';

const GLYPHS = { info: 'i', done: '✓', warning: '!', error: '×' };
/**
 * inlineMessage(): an element with show(kind, text, { action, act, until, cancel }) and clear(); kind is info, done, warning or error; until: milliseconds; cancel: a question, so it has a
 * button Cancel too. */
export function inlineMessage() {
  const element = el('div', { className: 'mc-message', role: 'status', 'aria-live': 'polite', hidden: true });
  let timer = 0;
  element.clear = () => { clearTimeout(timer); element.hidden = true; element.replaceChildren(); };
  element.show = (kind, text, { action = null, act = () => {}, until = 0, cancel = false } = {}) => {
    clearTimeout(timer);
    element.dataset.kind = kind; element.hidden = false;
    element.replaceChildren(el('span', { className: 'mc-glyph', 'aria-hidden': 'true', textContent: GLYPHS[kind] }), el('span', { textContent: text }),
      ...(action ? [el('button', { type: 'button', className: 'mc-button', textContent: action, onclick: () => { element.clear(); act(); } })] : []),
      ...(cancel ? [el('button', { type: 'button', className: 'mc-button', textContent: 'Cancel', onclick: () => element.clear() })] : []));
    if (until) timer = setTimeout(element.clear, until);
  };
  return element;
}
/** How long an undo is offered. */
export const UNDO_MS = 8000;
