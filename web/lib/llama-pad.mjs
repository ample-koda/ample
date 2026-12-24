// The vowel pad and the knobs of the Delay Llama window: a value of the song as a place on the pad and back, and the curves a recording writes.
// Pure rules, no DOM. The twin of src/Ample.Serendipity/LlamaPad.cs; both are held to spec-tests/twins/llama-pad.json.

const clean = (value) => String(value ?? '').trim().replace(/^"|"$/g, '').trim();
const NUMBER = /^[+-]?(\d+\.?\d*|\.\d+)/;
const place = (percent) => Math.max(0, Math.min(1, percent / 100));
const hundredths = (value) => Math.round(value * 100) / 100;

/** The number a value starts with (60 ms, 30%, -6 dB), or the fallback. */
export function knobValue(value, fallback) {
  const found = NUMBER.exec(clean(value));
  return found ? Number(found[0]) : fallback;
}

/** A knob value as it is written: a whole number with its unit (" ms", "%", " dB" or empty). */
export const knobText = (value, unit) => `${Math.round(value) + 0}${unit}`;

/** The vowel of a value as a place from 0 (a) to 1 (u): a letter, a number 0 to 100, or the middle for anything else (a curve). */
export function vowelPlace(value) {
  const text = clean(value).toLowerCase();
  return /^[aeiou]$/.test(text) ? 'aeiou'.indexOf(text) / 4 : place(knobValue(text, 50));
}

/** The mouth of a value as a place from 0 (closed) to 1 (open). */
export const mouthPlace = (value) => place(knobValue(value, 60));

/** Whether a value is a curve: the Set mode leaves it alone and its knob is off. */
export const isCurve = (value) => /^(auto|lfo|env)\(/.test(clean(value));

/** What the Set mode writes for a place on the pad: whole numbers, and never over a curve. */
export const setValues = (at, now) => ['vowel', 'mouth'].filter((name) => !isCurve(now[name]))
  .map((name) => ({ name, value: String(Math.round(Math.max(0, Math.min(1, at[name])) * 100)) }));

/**
 * The curve a recording `[{ t, vowel, mouth }]` (t in seconds) writes for 'vowel' or 'mouth': a point in bars of the song wherever the value moved
 * 4 or more, and the last point; a single point is a plain number. Bars keep two decimals and always go up.
 * barAt gives the bar of a second of the recording, for a song with later tempos or meters.
 */
export function padCurve(points, key, { firstBar, tempo, beatsPerBar = 4, barAt = (seconds) => firstBar + (seconds * tempo) / (beatsPerBar * 60) }) {
  const kept = [];
  points.forEach((p, i) => {
    const value = Math.round(p[key] * 100), bar = hundredths(barAt(p.t)), last = kept.at(-1);
    if (last && Math.abs(value - last.value) < 4 && i < points.length - 1) return;
    kept.push({ bar: last && bar <= last.bar ? hundredths(last.bar + 0.01) : bar, value });
  });
  if (!kept.length) return key === 'vowel' ? '50' : '60';
  return kept.length === 1 ? `${kept[0].value}` : `auto(${kept.map((k) => `${Math.max(1, k.bar)}:${k.value}`).join(', ')})`;
}
