// The notes on the keys of the computer keyboard, by the PLACE of the key (`event.code`) and not by its letter, so the piano has the same shape on a qwerty, azerty
// and qwertz keyboard. Two layouts: two rows (the lower row from Z, the row above it an octave higher) and one row (A is the first C, on to P).
// Native twin: src/Ample.Serendipity/TypingLayout.cs; both read spec-tests/nectar/typing-layout.json. No DOM. @ample:typing-keys

/** The names of the layouts: the values of the behaviour `typing.layout`. */
export const TWO_ROWS = 'two-rows', ONE_ROW = 'one-row';

const run = (codes, from = 0) => codes.map((code, i) => [code, from + i]);
const LOWER = ['KeyZ', 'KeyS', 'KeyX', 'KeyD', 'KeyC', 'KeyV', 'KeyG', 'KeyB', 'KeyH', 'KeyN', 'KeyJ', 'KeyM'];
const UPPER = ['KeyQ', 'Digit2', 'KeyW', 'Digit3', 'KeyE', 'KeyR', 'Digit5', 'KeyT', 'Digit6', 'KeyY', 'Digit7', 'KeyU', 'KeyI', 'Digit9', 'KeyO', 'Digit0', 'KeyP'];
const SINGLE = ['KeyA', 'KeyW', 'KeyS', 'KeyE', 'KeyD', 'KeyF', 'KeyT', 'KeyG', 'KeyY', 'KeyH', 'KeyU', 'KeyJ', 'KeyK', 'KeyO', 'KeyL', 'KeyP'];

/** layout -> Map of the place of a key to its semitones above the first C. */
export const TYPING_LAYOUTS = Object.freeze({
  [TWO_ROWS]: new Map([...run(LOWER), ...run(UPPER, 12)]),
  [ONE_ROW]: new Map(run(SINGLE)),
});

/** The first C at or above a pitch: where the letters begin on a keyboard that shows its keys from `first`. */
export const firstC = (first) => Math.ceil(first / 12) * 12;

/** The pitch a key plays on a keyboard that starts at `first`, or null for a key that plays nothing or lies above 127. */
export function typingNote(code, layout, first) {
  const offset = (TYPING_LAYOUTS[layout] ?? TYPING_LAYOUTS[TWO_ROWS]).get(code);
  if (offset === undefined) return null;
  const pitch = firstC(first) + offset;
  return pitch >= 0 && pitch <= 127 ? pitch : null;
}

/** Whether a key moves the keyboard an octave: -1, 1 or 0. The two keys right of P. */
export const octaveStep = (code) => (code === 'BracketLeft' ? -1 : code === 'BracketRight' ? 1 : 0);

/** The letter that stands on a key: from the layout map of the browser when it gives one, else the letter of a qwerty keyboard. */
export const capOf = (code, map = null) => (map?.get?.(code) ?? code.replace(/^(Key|Digit)/, '')).toUpperCase();

/** The two keys that move the octave, for in a sentence: "[ or ]", "^ or $" on a Belgian keyboard. */
export const octaveKeysText = (map = null) => `${map?.get?.('BracketLeft') ?? '['} or ${map?.get?.('BracketRight') ?? ']'}`;

/** What is written on the piano keys: [{ pitch, code, row }], row 'low' or 'high' (an octave up). */
export function typingCaps(layout, first, last) {
  const base = firstC(first);
  return [...(TYPING_LAYOUTS[layout] ?? TYPING_LAYOUTS[TWO_ROWS])]
    .map(([code, offset]) => ({ pitch: base + offset, code, row: offset < 12 ? 'low' : 'high' }))
    .filter((cap) => cap.pitch <= Math.min(127, last));
}
