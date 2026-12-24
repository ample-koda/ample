// The menu of a control (issues 1, 15, 77): one list for every knob and fader of the page, so it is the same everywhere. controlItems gives the lines, so they can also stand behind those of
// another menu (MIDI Learn); openControlMenu shows them. The Studio has the same lines in ControlMenu.cs.
import { showMenu, toast } from './ui.js';
import { readOnly } from './store.js';
import * as learn from './midi-learn.js';
import { createCurve, editCurve, hasCurve, noCurveReason, removeCurve } from './automation-actions.js';
import { showBlockSource } from './open-block.js';
import { copiedValue, pasteable } from '../lib/control-values.mjs';

let copied = null;   // { value, unit }: the last value that was copied from a control of this page

// the lines about MIDI: those of the learn module when it has them, else the gesture it knows (Shift + right click)
function learnItems(learnTarget, element) {
  if (!learnTarget) return [];
  if (typeof learn.learnMenu === 'function') return learn.learnMenu(learnTarget);
  const svg = element?.querySelector?.('svg') ?? element;
  if (!svg) return [];
  const linked = element?.getAttribute?.('data-midi') || svg.getAttribute?.('data-midi');
  return [{ label: linked ? `Unlink ${linked}` : 'Link to controller…', hint: 'Shift+right click',
    fn: () => svg.dispatchEvent(new MouseEvent('contextmenu', { bubbles: true, cancelable: true, shiftKey: true })) }];
}

/**
 * The lines of the menu of a control.
 * @param {{ label: string, unit?: string, target?: { block: string, name: string } | null, element?: Element, disabled?: boolean, text: () => string, value: () => number,
 *   set: (value: number) => void, type?: () => void, defaultValue?: number | null, reset?: () => void }} control
 *   noCurve: why a control without a parameter of its own (a lane of a mixer) gets no curve; learnTarget: what MIDI Learn calls it; block: whose line "Show in the song text" shows
 * target: the block and the parameter it turns, null for a control without one; set writes a value as one step of Undo; type opens the field to type
 * in; reset is for a control whose default is no number
 */
export function controlItems(control) {
  const { target = null, unit = '', element, defaultValue = null, noCurve = null, learnTarget = target, block = target?.block ?? null } = control, off = Boolean(control.disabled) || readOnly();
  const curve = target && hasCurve(target), why = target ? noCurveReason(target) : null, isDefault = defaultValue !== null && Math.abs(control.value() - defaultValue) < 1e-9;
  const automation = !target ? (noCurve ? [{ label: 'Create automation clip', disabled: true, title: noCurve, hint: 'cannot be automated', fn: () => {} }] : []) : curve ? [
    { label: 'Edit automation…', fn: () => editCurve(target), disabled: off },
    { label: 'Remove automation', fn: () => removeCurve(target), disabled: off },
  ] : [{ label: 'Create automation clip', fn: () => createCurve(target), disabled: off || Boolean(why), title: why ?? 'Makes a flat curve at the value it has now',
    hint: why ? 'cannot be automated' : '' }];
  return [
    { head: `${control.label}: ${control.text()}` },
    '-',
    ...automation,
    ...(control.type ? [{ label: 'Type value…', hint: 'Enter', fn: control.type, disabled: off }] : []),
    ...(off ? [] : learnItems(learnTarget, element)),
    '-',
    { label: 'Copy value', fn: () => { copied = { value: control.value(), unit }; navigator.clipboard?.writeText(copiedValue(copied)).catch(() => {}); } },
    { label: 'Paste value', disabled: off || !pasteable(copied, unit), title: copied && !pasteable(copied, unit)
      ? `The copied value is in ${copied.unit || 'no unit'}` : copied ? copiedValue(copied) : 'Copy a value first', fn: () => control.set(copied.value) },
    ...(control.reset || defaultValue !== null ? [{ label: 'Reset to default', hint: 'Alt+click', disabled: off || isDefault,
      fn: () => (control.reset ? control.reset() : control.set(defaultValue)) }] : []),
    ...(block ? ['-', { label: 'Show in the song text', fn: () => showBlockSource(block) }] : []),
  ];
}

/** Opens the menu of a control; the control under it has a ring until the menu closes. more: lines of the control itself, after the others. */
export function openControlMenu(x, y, control, more = []) {
  const { element } = control;
  element?.classList?.add('control-menu-open');
  document.addEventListener('ample:menu-closed', () => element?.classList?.remove('control-menu-open'), { once: true });
  try { showMenu(x, y, [...controlItems(control), ...(more.length ? ['-', ...more] : [])]); } catch (error) { element?.classList?.remove('control-menu-open'); toast(error.message || String(error)); }
}
