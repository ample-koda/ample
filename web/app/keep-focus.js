// A view that is emptied and drawn again gives the keyboard back to the control that had it. It never takes the keyboard from another place. @ample:focus
import { rememberFocus } from '../lib/focus-restore.mjs';

let mouse = false;   // whether the last act was with the mouse or a finger
addEventListener('pointerdown', () => { mouse = true; }, true);
addEventListener('keydown', () => { mouse = false; }, true);

const left = new WeakSet();
/** Whether Space plays the song on this control: a button that only has the keyboard because its view was drawn again does not take Space. */
export const leavesSpace = (node) => left.has(node);

/**
 * Call it before the view is emptied, and what it gives back after the view is drawn.
 * @param {HTMLElement} root the view that is drawn again
 * @param {string} leaves the controls that leave Space to the song, also after a key
 * @param {(gone: Element) => (() => Element | null) | null} instead where the keyboard goes when the control is gone: asked before the view is emptied, and answered after it is drawn
 */
export function keepFocus(root, leaves = '', instead = () => null) {
  const active = document.activeElement;
  // a fader or list that was used with the mouse lets the keyboard go: Space and the letters play again
  if (mouse && active?.matches('input, select, textarea')) return () => {};
  const find = rememberFocus(root, active), other = active && root.contains(active) ? instead(active) : null;
  return () => {
    const node = find() ?? other?.(), now = document.activeElement;
    if (!node || (now && now !== document.body && now !== active)) return;   // the person went on to another control while the view was made
    node.focus({ preventScroll: true });
    if (!mouse && !(leaves && node.matches(leaves))) return;
    left.add(node);
    node.addEventListener('blur', () => left.delete(node), { once: true });
  };
}
