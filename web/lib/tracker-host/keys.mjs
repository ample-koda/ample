// The keys of the pattern grid in four schemes: AMPLE's own and those of OpenMPT, FastTracker 2 and Impulse Tracker. Notes go by the place on the keyboard, commands by
// what is printed on the key, so both work on every layout. The twin of src/Ample.Serendipity/Tracker/TrackerKeys.cs, tested with spec-tests/tracker-ui/keys.json.
//
// A chord is { code, key, ctrl, shift, alt }, as a KeyboardEvent has them (Command counts as Ctrl).
const row = (id, title, noteColumn, ...keys) => Object.freeze({ id, title, noteColumn, keys });

/** The names of the schemes, as the setting tracker.keys has them. */
export const SCHEMES = Object.freeze(['ample', 'openmpt', 'ft2', 'it']);

/** Keys that a browser or Windows keeps for itself: no scheme uses one. */
export const FORBIDDEN = Object.freeze(
  ['Ctrl+Tab', 'Ctrl+Shift+Tab', 'Ctrl+W', 'Ctrl+Shift+W', 'Ctrl+T', 'Ctrl+Shift+T', 'Ctrl+N', 'Ctrl+Shift+N', 'F11', 'Ctrl+F4', 'Alt+F4', 'Alt+Tab']);

/** The commands: id, title, whether it works only in the note column, and the keys in ample, openmpt, ft2 and it. */
export const KEY_ROWS = Object.freeze([
  row('octave-down', 'Octave down', false, 'Ctrl+- [NumpadDivide]', '[NumpadDivide]', '', '[NumpadDivide]'),
  row('octave-up', 'Octave up', false, 'Ctrl+= [NumpadMultiply]', '[NumpadMultiply]', '', '[NumpadMultiply]'),
  row('octave-0', 'Octave 0', false, '', '', 'F1', ''),
  row('octave-1', 'Octave 1', false, '', '', 'F2', ''),
  row('octave-2', 'Octave 2', false, '', '', 'F3', ''),
  row('octave-3', 'Octave 3', false, '', '', 'F4', ''),
  row('octave-4', 'Octave 4', false, '', '', 'F5', ''),
  row('octave-5', 'Octave 5', false, '', '', 'F6', ''),
  row('octave-6', 'Octave 6', false, '', '', 'F7', ''),
  row('step-down', 'Edit step less', false, 'Alt+-', 'Alt+-', 'Shift+[Backquote]', ''),
  row('step-up', 'Edit step more', false, 'Alt+=', 'Alt+=', '[Backquote]', ''),
  row('step-0', 'Edit step 0', false, '', '', '', 'Alt+0'),
  row('step-1', 'Edit step 1', false, '', '', '', 'Alt+1'),
  row('step-2', 'Edit step 2', false, '', '', '', 'Alt+2'),
  row('step-3', 'Edit step 3', false, '', '', '', 'Alt+3'),
  row('step-4', 'Edit step 4', false, '', '', '', 'Alt+4'),
  row('step-5', 'Edit step 5', false, '', '', '', 'Alt+5'),
  row('step-6', 'Edit step 6', false, '', '', '', 'Alt+6'),
  row('step-7', 'Edit step 7', false, '', '', '', 'Alt+7'),
  row('step-8', 'Edit step 8', false, '', '', '', 'Alt+8'),
  row('step-9', 'Edit step 9', false, '', '', '', 'Alt+9'),
  row('record', 'Record on or off', false, 'Ctrl+Space', 'Ctrl+Space', 'Space', 'Ctrl+Space'),
  row('left', 'Column to the left', false, 'Left', 'Left', 'Left', 'Left'),
  row('right', 'Column to the right', false, 'Right', 'Right', 'Right', 'Right'),
  row('up', 'Row up', false, 'Up', 'Up', 'Up', 'Up'),
  row('down', 'Row down', false, 'Down', 'Down', 'Down', 'Down'),
  row('page-up', '16 rows up', false, 'PageUp', 'PageUp', 'PageUp', 'PageUp'),
  row('page-down', '16 rows down', false, 'PageDown', 'PageDown', 'PageDown', 'PageDown'),
  row('row-first', 'First row', false, 'Home', 'Home', 'Home', 'Home'),
  row('row-last', 'Last row', false, 'End', 'End', 'End', 'End'),
  row('channel-next', 'Next channel', false, 'Tab', 'Tab', 'Tab', 'Tab'),
  row('channel-previous', 'Previous channel', false, 'Shift+Tab', 'Shift+Tab', 'Shift+Tab', 'Shift+Tab'),
  row('channel-first', 'First channel', false, 'Ctrl+Home', 'Ctrl+Home', 'Ctrl+Home', 'Ctrl+Home'),
  row('channel-last', 'Last channel', false, 'Ctrl+End', 'Ctrl+End', 'Ctrl+End', 'Ctrl+End'),
  row('order-next', 'Next pattern in the order', false, 'Ctrl+Right', 'Ctrl+Right', 'Ctrl+Up', '+'),
  row('order-previous', 'Previous pattern in the order', false, 'Ctrl+Left', 'Ctrl+Left', 'Ctrl+Down', '-'),
  row('note-off', 'Note off', true, '1 [Digit1]', '= [Equal]', '[CapsLock]', '` [Backquote]'),
  row('note-cut', 'Note cut', true, '^', '^', '', '1 [Digit1]'),
  row('note-fade', 'Note fade', true, '~', '~', '', ''),
  row('clear', 'Clear', false, 'Delete', 'Delete', 'Delete', '.'),
  row('clear-close', 'Clear and close up', false, 'Backspace', 'Backspace', 'Backspace', 'Delete'),
  row('insert', 'Insert a row in the channel', false, 'Insert', 'Insert', 'Insert', 'Insert'),
  row('row-close', 'Delete the whole row', false, 'Shift+Backspace', 'Shift+Backspace', 'Shift+Backspace', 'Alt+Delete'),
  row('row-insert', 'Insert a whole row', false, 'Shift+Insert', 'Shift+Insert', 'Shift+Insert', 'Alt+Insert'),
  row('select-left', 'Select to the left', false, 'Shift+Left', 'Shift+Left', 'Alt+Left', 'Shift+Left'),
  row('select-right', 'Select to the right', false, 'Shift+Right', 'Shift+Right', 'Alt+Right', 'Shift+Right'),
  row('select-up', 'Select up', false, 'Shift+Up', 'Shift+Up', 'Alt+Up', 'Shift+Up'),
  row('select-down', 'Select down', false, 'Shift+Down', 'Shift+Down', 'Alt+Down', 'Shift+Down'),
  row('select-page-up', 'Select 16 rows up', false, 'Shift+PageUp', 'Shift+PageUp', 'Alt+PageUp', 'Shift+PageUp'),
  row('select-page-down', 'Select 16 rows down', false, 'Shift+PageDown', 'Shift+PageDown', 'Alt+PageDown', 'Shift+PageDown'),
  row('select-row-first', 'Select to the first row', false, 'Shift+Home', 'Shift+Home', 'Alt+Home', 'Shift+Home'),
  row('select-row-last', 'Select to the last row', false, 'Shift+End', 'Shift+End', 'Alt+End', 'Shift+End'),
  row('select-more', 'Select the channel, then the pattern', false, 'Ctrl+A', 'Ctrl+L', 'Ctrl+A', 'Alt+L'),
  row('mark-begin', 'Begin of the block', false, '', '', '', 'Alt+B'),
  row('mark-end', 'End of the block', false, '', '', '', 'Alt+E'),
  row('copy', 'Copy', false, 'Ctrl+C', 'Ctrl+C', 'Ctrl+C', 'Alt+C'),
  row('cut', 'Cut', false, 'Ctrl+X', 'Ctrl+X', 'Alt+F3 Ctrl+X', 'Alt+Z'),
  row('paste', 'Paste', false, 'Ctrl+V', 'Ctrl+V', 'Alt+F5 Ctrl+V', 'Alt+O'),
  row('paste-mix', 'Paste in the empty columns', false, 'Ctrl+Shift+V', 'Ctrl+Shift+V', 'Ctrl+Shift+V', 'Alt+M'),
  row('paste-overflow', 'Paste on into the next patterns', false, 'Ctrl+Alt+V', 'Ctrl+Alt+V', 'Ctrl+Alt+V', ''),
  row('paste-insert', 'Paste and push the rows down', false, '', '', '', 'Alt+P'),
  row('transpose-up', 'Semitone up', false, 'Ctrl+Up', 'Ctrl+Q', 'Ctrl+F2', 'Alt+Q'),
  row('transpose-down', 'Semitone down', false, 'Ctrl+Down', 'Ctrl+A', 'Ctrl+F1', 'Alt+A'),
  row('transpose-octave-up', 'Octave up in the selection', false, 'Ctrl+Shift+Up', 'Ctrl+Shift+Q', 'Ctrl+Shift+F2', 'Alt+Shift+Q'),
  row('transpose-octave-down', 'Octave down in the selection', false, 'Ctrl+Shift+Down', 'Ctrl+Shift+A', 'Ctrl+Shift+F1', 'Alt+Shift+A'),
  row('interpolate-volume', 'Interpolate volumes', false, 'Ctrl+J', 'Ctrl+J', '', 'Alt+K'),
  row('interpolate-effect', 'Interpolate effects', false, 'Ctrl+K', 'Ctrl+K', '', 'Alt+X'),
  row('interpolate-note', 'Interpolate notes', false, 'Ctrl+G', '', '', ''),
  row('amplify', 'Amplify', false, 'Ctrl+M', 'Ctrl+M', '', 'Alt+J'),
  row('set-instrument', 'Set the instrument', false, 'Ctrl+I', 'Ctrl+I', '', 'Alt+S'),
  row('pick-instrument', 'Take the instrument under the cursor', false, 'Enter', 'Enter', 'Enter', 'Enter'),
  row('play-row-note', 'Play the row (note column)', true, '', '', '', '8 [Digit8]'),
  row('play-row', 'Play the row', false, 'Ctrl+Enter', 'Ctrl+Enter', '', ''),
  row('play-here', 'Play from here', false, 'F7', 'F7', '[ControlRight]', 'F7'),
  row('play-pattern', 'Play the pattern', false, 'Shift+F6', 'Shift+F6', '[AltRight]', 'F6'),
  row('stop', 'Stop', false, 'F8', 'F8', 'F8', 'F8'),
  row('mute', 'Mute the channel', false, 'Alt+M', 'F10', '', 'Alt+F9'),
  row('solo', 'Solo the channel', false, 'Alt+S', 'Ctrl+F10', '', 'Alt+F10'),
  row('follow', 'Follow the playing row', false, 'ScrollLock Ctrl+Shift+F', 'ScrollLock', 'ScrollLock', 'ScrollLock'),
  row('go-to', 'Go to a row, pattern or order', false, 'Ctrl+L', 'Alt+G', '', 'Alt+G'),
  row('find', 'Find and replace', false, 'Ctrl+F', 'Ctrl+F', 'Ctrl+F', 'Ctrl+F'),
  row('effect-help', 'Help on the effect', false, 'Ctrl+F1', 'F1', '', 'F1'),
  row('area-next', 'To the next area', false, 'Ctrl+F6', 'Ctrl+F6', 'Ctrl+F6', 'Ctrl+F6'),
  row('area-previous', 'To the previous area', false, 'Ctrl+Shift+F6', 'Ctrl+Shift+F6', 'Ctrl+Shift+F6', 'Ctrl+Shift+F6'),
]);

// the lower row from Z is an octave, the upper row from Q goes on from the next C
const LOWER = ['KeyZ', 'KeyS', 'KeyX', 'KeyD', 'KeyC', 'KeyV', 'KeyG', 'KeyB', 'KeyH', 'KeyN', 'KeyJ', 'KeyM'];
const UPPER = ['KeyQ', 'Digit2', 'KeyW', 'Digit3', 'KeyE', 'KeyR', 'Digit5', 'KeyT', 'Digit6', 'KeyY', 'Digit7', 'KeyU', 'KeyI', 'Digit9', 'KeyO',
  'Digit0', 'KeyP'];
const NAMED = { Up: 'ArrowUp', Down: 'ArrowDown', Left: 'ArrowLeft', Right: 'ArrowRight', Space: ' ', Esc: 'Escape' };

/** The semitones of a piano key above the C of the octave, 0 to 28, or -1. */
export function pianoOf(code) {
  const low = LOWER.indexOf(code), high = UPPER.indexOf(code);
  return low >= 0 ? low : high < 0 ? -1 : high + 12;
}

/** The keys of a command, with spaces between them; own holds the person's own keys by command. */
export const keysOf = (r, scheme, own = null) => (own && Object.hasOwn(own, r.id) ? own[r.id] : r.keys[Math.max(0, SCHEMES.indexOf(scheme))]);
const each = (r, scheme, own) => keysOf(r, scheme, own).split(' ').filter(Boolean);

/** A KeyboardEvent as a chord. A modifier on its own carries no flag of itself, and a dead ^ on its own place is ^. */
export function chordOf(event) {
  const dead = event.key === 'Dead' && (event.code === 'BracketLeft' || event.code === 'Digit6');
  const key = dead ? '^' : event.key;
  return {
    code: event.code, key, ctrl: (event.ctrlKey || event.metaKey) && key !== 'Control' && key !== 'Meta',
    shift: event.shiftKey && key !== 'Shift', alt: event.altKey && key !== 'Alt',
  };
}

/** Whether a chord is the one that a text names (Ctrl+Shift+V, PageUp, ^; [Digit1] is a place on the keyboard). */
export function keyMatches(chord, text) {
  let ctrl = false, shift = false, alt = false, main = text;
  for (let plus = main.indexOf('+'); plus > 0 && plus < main.length - 1; plus = main.indexOf('+')) {
    const word = main.slice(0, plus);
    if (word === 'Ctrl') ctrl = true;
    else if (word === 'Shift') shift = true;
    else if (word === 'Alt') alt = true;
    else return false;
    main = main.slice(plus + 1);
  }
  // a sign without Ctrl or Alt is the character that comes out, however the layout makes it
  if (main.length === 1 && !ctrl && !alt && !shift && !/\p{L}/u.test(main)) return !chord.ctrl && !chord.alt && chord.key === main;
  if (!!chord.ctrl !== ctrl || !!chord.alt !== alt || !!chord.shift !== shift) return false;
  if (main[0] === '[') return main === `[${chord.code}]`;
  if (main.length > 1) return chord.key === (NAMED[main] ?? main);
  if (chord.key.toUpperCase() === main.toUpperCase()) return true;
  // with Alt some systems give another character: then the place decides
  return !!chord.alt && (chord.code === `Key${main}` || chord.code === `Digit${main}` || (main === '-' && chord.code === 'Minus')
    || (main === '=' && chord.code === 'Equal'));
}

const meaning = (command, piano = -1, character = '') => ({ command, piano, character });

/** What a key means: { command, piano, character }; an empty command, -1 and '' for nothing. column is 0 (note) to 4. */
export function keyMeaning(chord, scheme, column, own = null) {
  for (const r of KEY_ROWS) {
    if (r.noteColumn && column !== 0) continue;
    for (const text of each(r, scheme, own)) if (keyMatches(chord, text)) return meaning(r.id);
  }
  if (chord.ctrl || chord.alt) return meaning('');
  if (column === 0) return meaning('', chord.shift ? -1 : pianoOf(chord.code), chord.key === '.' ? '.' : '');
  return meaning('', -1, chord.key.length === 1 && chord.key > ' ' ? chord.key : '');
}

/** Whether the grid keeps a key for itself while it has the focus: the shortcuts of the page skip it then. */
export function ownsKey(chord, scheme, column, own = null) {
  const m = keyMeaning(chord, scheme, column, own);
  return m.command !== '' || m.piano >= 0 || m.character !== '';
}

/** Two commands that one key would start: a line per clash with the key and both commands. */
export function keyClashes(scheme, own = null) {
  const seen = new Map(), found = [];
  for (const r of KEY_ROWS) {
    for (const text of each(r, scheme, own)) {
      const name = text.toUpperCase();
      if (seen.has(name)) found.push(`${text}: ${seen.get(name)} and ${r.id}`);
      else seen.set(name, r.id);
    }
  }
  return found;
}
