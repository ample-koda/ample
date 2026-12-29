// Options of a menu that are read again each time it opens (a getter: the shell copies the options when it opens a menu, not when it is wired).
import { readOnly } from './store.js';

/** The options of openThingMenu or wireThingMenu with `readOnly` that follows the song at the moment the menu opens. */
export function liveMenu(extra = {}) {
  return Object.defineProperty({ ...extra }, 'readOnly', { get: () => readOnly(), enumerable: true });
}
