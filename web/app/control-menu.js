// The menu of a control (issues 1, 15, 77): one list for every knob and fader of the page, so it is the same everywhere. controlItems gives the lines, so they can also stand behind those of
// another menu (MIDI Learn); openControlMenu shows them. The Studio has the same lines in ControlMenu.cs.
import { openThingMenu, toast, wireThingMenu } from './ui.js';
import { readOnly } from './store.js';
import { liveMenu } from './menu-options.js';
import * as learn from './midi-learn.js';
import { createCurve, editCurve, hasCurve, keptValue, noCurveReason, removeCurve } from './automation-actions.js';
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
  const { target = null, unit = '', element, defaultValue = null, noCurve = null, learnTarget = target, block = target?.block ?? null } = control, steered = Boolean(control.disabled);
  const off = steered || readOnly(), moved = steered ? 'A control moves this value, so it is not set here.' : '';
  const curve = target && hasCurve(target), why = target ? noCurveReason(target) : null, isDefault = defaultValue !== null && Math.abs(control.value() - defaultValue) < 1e-9;
  const kept = keptValue(target, control.label);
  const automation = !target ? (noCurve ? [{ label: 'Create automation clip', disabled: true, reason: noCurve, fn: () => {} }] : []) : curve ? [
    { label: 'Edit automation…', fn: () => editCurve(target), disabled: steered, reason: moved, edits: true },
    { label: 'Remove automation', fn: () => removeCurve(target), disabled: steered, reason: moved, edits: true },
  ] : [{ label: 'Create automation clip', fn: () => createCurve(target), disabled: steered || Boolean(why), reason: why ?? moved, edits: true, info: 'Makes a flat curve at the value it has now' }];
  return [
    { head: `${control.label}: ${control.text()}` },
    ...(control.type ? [{ label: 'Type value…', hint: 'Enter', fn: control.type, disabled: steered, reason: moved, edits: true }] : []),
    ...automation,
    ...(off ? [] : learnItems(learnTarget, element)),
    { label: 'Copy value', fn: () => { copied = { value: control.value(), unit }; navigator.clipboard?.writeText(copiedValue(copied)).catch(() => {}); } },
    { label: 'Paste value', disabled: steered || !pasteable(copied, unit), edits: true, reason: steered ? moved : !copied ? 'Copy a value first' : !pasteable(copied, unit)
      ? `The copied value is in ${copied.unit || 'no unit'}` : '', info: copied && pasteable(copied, unit) ? copiedValue(copied) : undefined, fn: () => control.set(copied.value) },
    ...(control.reset || defaultValue !== null ? [{ label: 'Reset to default', hint: 'Alt+click', disabled: steered || Boolean(kept) || isDefault, edits: true,
      reason: steered ? moved : kept || (isDefault ? 'It is at its default already' : ''), fn: () => (control.reset ? control.reset() : control.set(defaultValue)) }] : []),
    ...(block ? [{ label: 'Show in the song text', fn: () => showBlockSource(block) }] : []),
  ];
}

/** The items of the menu of a control, with a ring on the control while its menu is open. more: lines of the control itself, after the others. */
function itemsWithRing(control, more = []) {
  const { element } = control;
  element?.classList?.add('control-menu-open');
  document.addEventListener('ample:menu-closed', () => element?.classList?.remove('control-menu-open'), { once: true });
  return [...controlItems(control), ...more];
}

/** Opens the menu of a control at a place (a control without an element of its own to wire); the control under it has a ring until the menu closes. */
export function openControlMenu(x, y, control, more = []) {
  const { element } = control;
  try { openThingMenu('control', element ?? null, { clientX: x, clientY: y, preventDefault() {} }, () => itemsWithRing(control, more), liveMenu({ label: `Actions of ${control.label}` })); }
  catch (error) { element?.classList?.remove('control-menu-open'); toast(error.message || String(error)); }
}

/**
 * Wires the menu of a control to the element that is pressed (right click, Shift+F10, the menu key, a long press). `controlOf()` gives the control as it is now, so the
 * lines are read when the menu opens. Shift with the right button stays for MIDI Learn. Returns the function that takes the wiring away.
 */
export function wireControlMenu(pressed, controlOf, more = () => [], options = {}) {
  return wireThingMenu(pressed, 'control', () => pressed, () => { const control = controlOf(); return itemsWithRing(control, more()); },
    liveMenu({ label: 'Actions of this control', ...options }));
}
