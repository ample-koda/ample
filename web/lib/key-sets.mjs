// The keys of every command of the Studio page, in the two sets a person can choose: `ample` is what the page has always done, `nectar` goes with the Nectar workflow.
// A person's own keys (web/app/keymap.js) win over both. No DOM. The commands both Studios have, with their Nectar keys, are in spec-tests/workflow/commands.json.
// A browser keeps Ctrl+T, Ctrl+N and Ctrl+W for itself, so they are in no set. Ctrl with Alt is AltGr on many keyboards, so it is in no set either.

/** Where the keys of a command work. The same key may stand in two scopes; a key of `everywhere` stands alone. */
export const SCOPES = Object.freeze(['everywhere', 'board', 'rack', 'playlist', 'roll', 'code']);

/** What both Studios call a command (plan/nectar/CONTRACTS.md) and the id this page has had for it: people's own keys are kept under the latter. */
export const ALIASES = Object.freeze({
  'view-playlist': 'view.playlist',
  'view-rack': 'view.sequencer',
  'view-roll': 'view.jam',
  'view-browser': 'view.browser',
  'view-mixer': 'view.mixer',
  'tracker-window': 'view.tracker',
  'command-palette': 'palette',
});
export const commandId = (id) => ALIASES[id] ?? id;

// one row per command: its scope, its keys in the set `ample`, and its keys in `nectar` where they differ
const row = (scope, ample, nectar) => Object.freeze({ scope, ample: Object.freeze(ample), ...(nectar ? { nectar: Object.freeze(nectar) } : {}) });
export const COMMAND_KEYS = Object.freeze({
  palette: row('everywhere', ['Ctrl+Shift+P']),
  'help.keys': row('everywhere', ['?', 'F1']),
  'view.playlist': row('everywhere', ['F5']),
  'view.sequencer': row('everywhere', ['F6']),
  'view.tracker': row('everywhere', ['Shift+F9']),
  'view.jam': row('everywhere', ['F7']),
  'view.browser': row('everywhere', ['F8', '/']),
  'view.mixer': row('everywhere', ['F9']),
  'play-pause': row('everywhere', ['Space']),
  build: row('everywhere', ['Ctrl+B'], ['Ctrl+Shift+B']),
  'pattern-song': row('everywhere', [], ['L']),
  record: row('everywhere', [], ['R']),
  metronome: row('everywhere', [], ['Ctrl+M']),
  'count-in': row('everywhere', [], ['Ctrl+P']),
  'typing-keyboard': row('everywhere', [], ['Alt+Shift+T']),
  'export-wav': row('everywhere', [], ['Ctrl+R']),
  'export-mp3': row('everywhere', [], ['Ctrl+Shift+R']),
  'save-new-version': row('everywhere', [], ['Alt+Shift+N']),
  'close-windows': row('everywhere', [], ['F12']),
  duplicate: row('everywhere', [], ['Ctrl+B']),
  deselect: row('everywhere', [], ['Ctrl+D']),
  'board-delete': row('board', ['Delete', 'Backspace']),
  'board-delete-links': row('board', ['Ctrl+Delete', 'Ctrl+Backspace']),
  'board-fit': row('board', ['F']),
  'board-group': row('board', ['Ctrl+G']),
  'board-ungroup': row('board', ['Ctrl+Shift+G']),
  'board-select-all': row('board', ['Ctrl+A']),
  'board-up': row('board', ['Alt+ArrowUp']),
});

export const KEY_SETS = Object.freeze(['ample', 'nectar']);
export const KEY_SET_TITLES = Object.freeze({ ample: 'AMPLE', nectar: 'Nectar' });

/** The keys of a command in a set, or null for a command that is in no set (then the keys it was registered with hold). */
export function setKeysOf(set, id) {
  const entry = COMMAND_KEYS[commandId(id)];
  if (!entry) return null;
  return set === 'nectar' ? entry.nectar ?? entry.ample : entry.ample;
}
export const scopeOf = (id) => COMMAND_KEYS[commandId(id)]?.scope ?? 'everywhere';
/** Whether two commands with the same key get in each other's way. */
export const scopesMeet = (a, b) => a === b || a === 'everywhere' || b === 'everywhere';

/** The commands of a list that share a key with another one: [{ key, ids: [a, b] }], each pair once. `keysOf` gives the keys that hold for an id. */
export function clashes(ids, keysOf, scope = scopeOf) {
  const found = [], bound = [];
  for (const id of ids) {
    for (const key of keysOf(id)) {
      for (const other of bound) if (other.key === key && other.id !== id && scopesMeet(scope(other.id), scope(id))) found.push({ key, ids: [other.id, id] });
      bound.push({ key, id });
    }
  }
  return found;
}

/** "Ctrl+K", "Shift+F9", "R", "Space": the text of a key press, the way the sets write it. */
export function keyText(event) {
  const key = event.key === ' ' ? 'Space' : event.key.length === 1 ? event.key.toUpperCase() : event.key;
  const ctrl = event.ctrlKey || event.metaKey;
  // a sign such as ? already is what Shift made of the key; a letter with Shift is another key than the letter
  const shift = event.shiftKey && (key.length > 1 || ctrl || event.altKey || /^\p{L}$/u.test(key));
  return [ctrl ? 'Ctrl' : '', event.altKey ? 'Alt' : '', shift ? 'Shift' : '', key].filter(Boolean).join('+');
}
