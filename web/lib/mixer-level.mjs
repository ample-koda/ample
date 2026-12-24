// The level rules of a mixer strip in one place: what a gain may be (the language: -60 to +48 dB), where the fader ends (+12 dB) and what a step, a typed value
// and the fader do with a level above the end of the scale. Twin of src/Ample.Serendipity/MixerLevels.cs; both read spec-tests/twins/mixer-level.json.

export const MIN_DB = -60;
/** The highest level the language allows for a mixer gain: what can be typed. */
export const MAX_DB = 48;
/** The top of the fader scale: a higher level is shown at the top, marked as above the scale. */
export const SCALE_MAX_DB = 12;

const tenth = (db) => Math.sign(db) * Math.round(Math.abs(db) * 10 + 1e-9) / 10;
/** A level cut to the limits of the language and rounded to a tenth (halves away from zero). */
export const clampLevel = (db) => Math.min(MAX_DB, Math.max(MIN_DB, tenth(db))) + 0;

const NUMBER = /^[+-]?(\d+\.?\d*|\.\d+)$/;
const stripUnit = (text) => String(text ?? '').trim().replace(/\s*dB$/i, '').trim();

/** A level from the text of a song ("-6", "-6dB", "-6 dB"), cut to the limits like the build does; a missing or unreadable value is 0. */
export function readLevel(text) {
  const t = stripUnit(text);
  return NUMBER.test(t) ? clampLevel(Number(t)) : 0;
}

/** A level someone typed: the number when it is inside the limits, else null (it is refused, never cut). */
export function typedLevel(text) {
  const t = stripUnit(text).replace(',', '.');
  if (!NUMBER.test(t)) return null;
  const db = Number(t);
  return db < MIN_DB || db > MAX_DB ? null : tenth(db) + 0;
}

/** Where the fader stands for a level: at the top for a level above the scale. */
export const faderAt = (db) => Math.min(db, SCALE_MAX_DB);

/** Whether a level is above the end of the fader scale. */
export const aboveScale = (db) => db > SCALE_MAX_DB;

/** The level after a step: from the real level, so a step on a level above the scale never starts from +12. */
export const stepLevel = (db, by) => clampLevel(db + by);

/**
 * The level of a fader whose thumb stands where `real` puts it: the real level while the thumb has not moved, the thumb's own value once it has. A browser
 * range cannot hold a value above its max, so the real level is kept next to it.
 */
export const levelOfFader = (real, thumb) => (real !== null && real !== undefined && thumb === faderAt(real) ? real : thumb);

/** What a screen reader hears for a level: the whole number, and when it is above the scale, that. */
export const spokenLevel = (db) => `${db > 0 ? '+' : ''}${db} dB${aboveScale(db) ? ', above the fader scale' : ''}`;
