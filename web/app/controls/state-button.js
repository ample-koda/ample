// A button that shows a state with a sign and its words, never with a colour alone (M25). The web version of StateButton. @ample:midi-devices
import { el } from '../ui.js';

const GLYPHS = { none: '', record: '●', stop: '■', play: '▶', pause: '❚❚', learn: '◎' };
/** stateButton(text, { glyph, primary, tip, onClick }): an element with show({ text, glyph, lit, disabled, tip }). */
export function stateButton(text, { glyph = 'none', primary = false, tip = '', onClick = () => {} } = {}) {
  const sign = el('span', { className: 'mc-glyph', 'aria-hidden': 'true' }), words = el('span', { textContent: text });
  const button = el('button', { type: 'button', className: `mc-button${primary ? ' primary' : ''}`, title: tip, 'aria-label': text, 'aria-pressed': 'false', onclick: onClick }, [sign, words]);
  button.show = ({ text: next = words.textContent, glyph: shape, lit, disabled = button.disabled, tip: why, name = next }) => {
    if (words.textContent !== next) words.textContent = next;
    button.setAttribute('aria-label', name);
    if (shape !== undefined) { sign.textContent = GLYPHS[shape]; sign.hidden = shape === 'none'; button.dataset.glyph = shape; }
    if (lit !== undefined) { button.classList.toggle('lit', lit); button.setAttribute('aria-pressed', String(lit)); }
    if (why !== undefined) button.title = why;
    button.disabled = disabled;
  };
  button.show({ glyph });
  return button;
}
