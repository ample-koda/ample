// A few choices side by side, one of them chosen (M25). Arrow keys go through them. The web version of SegmentedChoice. @ample:midi-devices
import { el } from '../ui.js';

/** segmentedChoice(name, segments, value, onChange): segments are [value, text, tip]; an element with set(value). */
export function segmentedChoice(name, segments, value, onChange) {
  const buttons = segments.map(([id, text, tip = '']) => el('button', { type: 'button', role: 'radio', textContent: text, title: tip, 'data-value': id }));
  const element = el('span', { className: 'mc-segments', role: 'radiogroup', 'aria-label': name }, buttons);
  element.set = (now) => buttons.forEach((button, i) => { const on = segments[i][0] === now; button.setAttribute('aria-checked', String(on)); button.tabIndex = on ? 0 : -1; });
  buttons.forEach((button, i) => {
    button.onclick = () => { element.set(segments[i][0]); onChange(segments[i][0]); };
    button.onkeydown = (event) => {
      const by = { ArrowRight: 1, ArrowDown: 1, ArrowLeft: -1, ArrowUp: -1 }[event.key];
      if (!by) return;
      event.preventDefault();
      const next = buttons[(i + by + buttons.length) % buttons.length];
      next.focus(); next.click();
    };
  });
  element.set(value);
  return element;
}
