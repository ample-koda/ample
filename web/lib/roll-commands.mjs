// The commands of the piano roll AMPLE Jam in one table: the id, the name, where the menu shows it, and its keys per key set (the behaviour `keys.profile`).
// The window looks a key up here and draws its menu from the same rows, so a key in the menu is the key that works. The sheet of keys (keymap.js) reads it too.
// Pure, no DOM. Tested in web/lib/test/roll-commands.test.mjs. @ample:pianoroll-lite

/** The key sets, the values of the behaviour `keys.profile`. */
export const ROLL_KEY_SETS = Object.freeze(['ample', 'nectar']);

const row = (id, label, menu, ample, nectar, more = {}) => Object.freeze({ id, label, menu, keys: Object.freeze({ ample, nectar }), ...more });

/**
 * menu: the section it stands in ('selected', 'create', 'selection', 'view' or 'main'). form: it opens a small window first.
 * needs: 'selection' does nothing without chosen notes and says so; 'any' works on the chosen notes, else on all of them.
 */
export const ROLL_COMMANDS = Object.freeze([
  row('quantize', 'Quantize', 'selected', ['Ctrl+Q'], ['Ctrl+Q'], { needs: 'any' }),
  row('quantize-form', 'Quantize with choices…', 'selected', [], ['Alt+Q'], { needs: 'any', form: true }),
  row('legato', 'Legato', 'selected', [], ['Ctrl+L'], { needs: 'any' }),
  row('glue', 'Join neighbours', 'main', ['J'], ['Ctrl+G'], { needs: 'any' }),
  row('split', 'Split long notes into steps', 'main', ['S'], ['Ctrl+U'], { needs: 'any' }),
  row('chop', 'Hi-hat roll chopper…', 'selected', [], ['Alt+U'], { needs: 'selection', form: true }),
  row('strum', 'Strum the selected chord…', 'selected', [], ['Alt+S'], { needs: 'selection', form: true }),
  row('arpeggio', 'Arpeggiate the selected chord…', 'create', [], ['Alt+A'], { needs: 'selection', form: true }),
  row('humanize', 'Humanize…', 'selected', [], ['Alt+R'], { form: true }),
  row('riff', 'Riff machine…', 'create', [], ['Alt+E'], { form: true }),
  row('chord-select', 'Select the chords of the selected notes', 'selection', ['Alt+A'], ['Alt+Shift+A'], { needs: 'selection' }),
  row('drum-kit', 'Drum kit sound', 'main', ['K'], [], { needs: 'any' }),
  row('duplicate', 'Duplicate to the right', 'selection', ['Ctrl+B'], ['Ctrl+B'], { needs: 'selection' }),
  row('deselect', 'Deselect', 'selection', ['Ctrl+D'], ['Ctrl+D']),
  row('ghosts', 'Show the clips behind as outlines', 'view', [], ['Alt+V']),
]);

const known = (set) => (ROLL_KEY_SETS.includes(set) ? set : 'ample');

/** The command with this id. An unknown id is a mistake in the code. */
export function rollCommand(id) {
  const found = ROLL_COMMANDS.find((command) => command.id === id);
  if (!found) throw new RangeError(`There is no roll command ${id}.`);
  return found;
}

/** The keys of a command in a key set. */
export const rollKeysOf = (id, set) => rollCommand(id).keys[known(set)];

/** The command a key text ("Alt+S") starts in a key set, or null. */
export const rollCommandFor = (text, set) => ROLL_COMMANDS.find((command) => command.keys[known(set)].includes(text)) ?? null;

/**
 * The text of a key press, written as in the table. With Alt some systems give another sign than the letter ("ß" for Alt+S on a Mac): then the place of the key says the letter.
 * AltGr is no Alt: it types the third sign of a key.
 */
export function rollKeyText(event) {
  if (event.getModifierState?.('AltGraph')) return '';
  const plain = /^[a-z0-9]$/i.test(event.key), place = /^Key([A-Z])$/.exec(event.code ?? '')?.[1];
  const name = event.key === ' ' ? 'Space' : event.altKey && !plain && place ? place : event.key.length === 1 ? event.key.toUpperCase() : event.key;
  return [event.ctrlKey || event.metaKey ? 'Ctrl' : '', event.altKey ? 'Alt' : '', event.shiftKey ? 'Shift' : '', name].filter(Boolean).join('+');
}

/**
 * Whether a command does nothing now because no note is chosen. letters: the behaviour `roll.letters`. 'all' (AMPLE): S and K work on every note of the clip when none is chosen.
 * 'selection' (Nectar): a plain letter never changes every note at once.
 */
export const wantsSelection = (command, key, letters) => command.needs === 'selection'
  || (letters === 'selection' && /^[A-Z]$/.test(key) && (command.id === 'split' || command.id === 'drum-kit'));

/** What the status line says when a command needs chosen notes and there are none; the key is the one that was pressed. */
export const nothingSelected = (id, key) => ({
  split: `${key} splits the selected notes. Nothing is selected: Ctrl+A selects all.`,
  'drum-kit': `${key} turns the selected notes into drum notes. Nothing is selected: Ctrl+A selects all.`,
}[id] ?? 'Nothing is selected: Ctrl+A selects all.');

/** "5 notes changed." for the status line. */
export const notesChanged = (count, what = 'changed') => (count === 0 ? 'No notes changed.' : `${count} note${count === 1 ? '' : 's'} ${what}.`);
