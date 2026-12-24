// A label left of its control (M25). The web version of FieldRow. A knob is never inside a label, so the row is a div and the control has its own name. @ample:midi-devices
import { el } from '../ui.js';

export function fieldRow(label, control, tip = '', after = []) {
  return el('div', { className: 'mc-field', title: tip }, [el('span', { className: 'mc-label', textContent: label }), control, ...after]);
}
/** A choice from a list. options: [value, text]. */
export function choiceBox(name, options, value, onChange, tip = '') {
  const box = el('select', { 'aria-label': name, title: tip }, options.map(([v, text]) => el('option', { value: String(v), textContent: text })));
  box.value = String(value);
  box.onchange = () => onChange(box.value);
  return box;
}
/** A switch: on or off. */
export function switchBox(name, checked, onChange, text = '') {
  const box = el('input', { type: 'checkbox', checked, 'aria-label': name });
  box.onchange = () => onChange(box.checked);
  return el('label', { className: 'mc-switch' }, [box, ...(text ? [text] : [])]);
}
