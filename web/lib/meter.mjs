// The meter of the song that is open, for the code that draws and edits bars (piano roll, grids, transport): how many quarter-note beats a bar has.
// 4 for 4/4 (the default and the value without a meter), 3 for 3/4 and 6/8, 5 for 5/4, 3.5 for 7/8. The song says it on its composition line (meter 3/4); the
// server sends it as project.beatsPerBar and the Lite reads it from the text. Code that used to write 4 * ppq writes barBeats() * ppq. The twin of NotePipeline.Bar / RenderRequest.BeatsPerBar.
let beats = 4;

/** Gets the beats of a bar in quarter notes (4 unless the open song has another meter). */
export const barBeats = () => beats;
let even = true;
/** The beats of a bar in a song whose bars are all as long, 0 in one with a later meter: what places something inside a bar needs one length. */
export const evenBeats = () => (even ? beats : 0);

/** Sets the beats of a bar; anything that is not a positive number up to 32 (16/2, the largest meter the server takes) means 4/4. */
export function setBarBeats(value, sameBars = true) {
  even = sameBars;
  const n = Number(value);
  beats = Number.isFinite(n) && n > 0 && n <= 32 ? n : 4;
}

/** The beats of a meter as the server takes it (Parser AMP1120): 1 to 16 over 2, 4, 8 or 16; any other meter is 4/4 there (bug 11: 9/2 was drawn as 4/4, 3/5 as 2.4). */
export function meterBeats(top, bottom) {
  const n = Number(top), d = Number(bottom);
  return Number.isInteger(n) && n >= 1 && n <= 16 && [2, 4, 8, 16].includes(d) ? (4 * n) / d : 4;
}

/**
 * The last number a pattern finds in the braces of the composition line of a song text (`composition "x" { tempo 120, ample 3 }`), or null. One walk over the text: the search
 * goes on after the braces, so a page can ask it on every key (security finding 208: a pattern that starts with \s* reads a run of empty lines again from every line of it).
 */
export function compositionFact(text, pattern) {
  const head = /^[ \t]*(?:project|composition)\s(?:"[^"\n]*"|[^"{\n])*\{/gm;
  while (head.exec(text)) {
    const close = text.indexOf('}', head.lastIndex), end = close < 0 ? text.length : close;
    const found = [...text.slice(head.lastIndex, end).matchAll(pattern)].at(-1);
    if (found) return found[1];
    head.lastIndex = end;
  }
  return null;
}

/** Reads the meter of a song text (the composition line) and sets it: meter 3/4 gives 3, 6/8 gives 3, none gives 4. Returns the beats. */
export function setBarBeatsFromText(text) {
  const m = /^[ \t]*(?:composition|project)\s+"(?:[^"\\]|\\.)*"\s*\{[^}\n]*?\bmeter\s+(\d+)\/(\d+)\b(?!\s+at\b)/m.exec(String(text ?? ''));
  setBarBeats(m ? meterBeats(m[1], m[2]) : 4);
  return beats;
}

/** The sixteenth-note steps of a bar: 16 in 4/4, 12 in 3/4 and 6/8, 20 in 5/4. */
export const stepsPerBar = () => Math.max(1, Math.round(4 * beats));

/** The length of a bar in milliseconds at a tempo, for the meter of the open song (or the beats given): 2000 for 4/4 at 120, 1500 for 3/4. */
export const barMilliseconds = (tempo, beatsPerBar = beats) => Math.round((beatsPerBar * 60000) / Math.max(1, Number(tempo) || 120));

/** A number of quarters as a fraction over a power of two (3.5 is 7 over 2), as MidiMeter.Fraction (the bar of MIDI notes); anything else is 4 over 1. */
export function barFraction(quarters) {
  for (let over = 1; over <= 64; over *= 2) {
    const scaled = quarters * over;
    if (scaled >= 1 && scaled <= 1 << 20 && Number.isInteger(scaled)) return { quarters: scaled, over };
  }
  return { quarters: 4, over: 1 };
}
