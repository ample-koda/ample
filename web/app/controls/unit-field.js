// A number with its unit (M25). A value outside the range or no number is refused with the reason, and Escape or leaving the box puts the previous one back. The web version of UnitField.
// @ample:midi-devices
import { el } from '../ui.js';

/** unitField(name, { min, max, unit, decimals, step }, value, onChange): an element with value. */
export function unitField(name, { min, max, unit = '', decimals = 0, step = 1 }, value, onChange) {
  const box = el('input', { type: 'text', inputMode: decimals ? 'decimal' : 'numeric', 'aria-label': unit ? `${name} (${unit})` : name, autocomplete: 'off' });
  const element = el('span', { className: 'mc-unit' }, [box, ...(unit ? [el('span', { textContent: unit })] : [])]), text = (number) => String(Number(number.toFixed(decimals)) || 0);
  let now = value;
  const clear = () => { box.removeAttribute('aria-invalid'); box.title = `${text(min)} to ${text(max)}${unit ? ` ${unit}` : ''}`; };
  const show = () => { box.value = text(now); clear(); };
  const take = (typed) => {
    const number = Number(String(typed).trim().replace(',', '.').replace(new RegExp(`\\s*${unit}$`, 'i'), ''));
    if (String(typed).trim() === '' || !Number.isFinite(number) || number < min || number > max || Number(number.toFixed(decimals)) !== number) {
      box.setAttribute('aria-invalid', 'true');
      box.title = `"${typed}" is not used: ${decimals ? 'a number' : 'a whole number'} from ${text(min)} to ${text(max)}.`;
      return false;
    }
    const changed = number !== now;
    now = number; show();
    if (changed) onChange(now);
    return true;
  };
  box.addEventListener('keydown', (event) => {
    if (event.key === 'Enter') { event.preventDefault(); if (take(box.value)) box.select(); } else if (event.key === 'Escape') { event.stopPropagation(); show(); }
    else if (event.key === 'ArrowUp' || event.key === 'ArrowDown') { event.preventDefault(); take(text(Math.max(min, Math.min(max, now + (event.key === 'ArrowUp' ? step : -step))))); }
  });
  box.addEventListener('blur', () => { if (!take(box.value)) show(); });
  show();
  Object.defineProperty(element, 'value', { get: () => now, set: (next) => { now = next; show(); } });
  return element;
}
